using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using OpCodes = System.Reflection.Emit.OpCodes;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    // The Compendium normally hides Run History until a profile has finished a run.
    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.CanBeShown))]
    private static class HistoryAvailable
    {
        private static void Postfix(ref bool __result) => __result = true;
    }

    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.OnSubmenuOpened))]
    private static class OpenLibrary
    {
        private static bool Prefix(NRunHistory __instance) => __instance.GetNode<HistoryBar>("RunLibrary").Open();
    }

    // Only the screen's reader changes. SaveManager, statistics and cloud sync always see personal runs.
    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NRunHistory), "RefreshAndSelectRun")]
    private static class LibraryReader
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(SaveManager) && m.Name == nameof(SaveManager.LoadRunHistory),
                AccessTools.Method(typeof(LibraryReader), nameof(Load)), loadArguments: () => [new(OpCodes.Ldarg_0)]);

        private static ReadSaveResult<RunHistory> Load(SaveManager saves, string name, NRunHistory screen)
        {
            if (screen.GetNode<HistoryBar>("RunLibrary").Source == HistorySource.Personal)
                return saves.LoadRunHistory(name);
            return RunBundle.Read(name) is { } run ? new(run) : new(ReadSaveStatus.FileAccessError);
        }
    }

    private static NRunHistory? ActiveHistory()
    {
        var current = ActiveScreenContext.Instance.GetCurrentScreen();
        var history = (current is NCapstoneSubmenuStack menu ? menu.Stack.Peek() : current) as NRunHistory;
        return history != null && history.IsVisibleInTree() && !history.HasNode("SeedlineComparison") ? history : null;
    }

    // The game handles .run drops itself and reports other extensions as errors.
    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(FileDropHandler), nameof(FileDropHandler.OnFilesDropped))]
    private static class DropRun
    {
        private static bool Prefix(string[] files)
        {
            if (files is not [var path] || !path.EndsWith(".seedline", StringComparison.OrdinalIgnoreCase)) return true;
            ActiveHistory()?.GetNode<HistoryBar>("RunLibrary").Drop(path);
            return false;
        }
    }

    internal sealed partial class HistoryBar : VBoxContainer
    {
        private static readonly AccessTools.FieldRef<NRunHistory, List<string>> names =
            AccessTools.FieldRefAccess<NRunHistory, List<string>>("_runNames");
        private static readonly Func<NRunHistory, int, Task> select =
            AccessTools.MethodDelegate<Func<NRunHistory, int, Task>>(AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun"));

        private const string FolderPreference = "export-folder.txt";
        private readonly LabeledTickbox shared = new() { Name = "SharedRuns", AccessibilityName = Comparison("View shared runs") };
        private readonly Label importedOnly = Text(Comparison("Shared runs"), 22, Neutral);
        private readonly NPauseMenuButton export = TransferButton("ExportRun", "Export run", 214, 164);
        private readonly ComparisonButton folder = new() { Name = "ExportTo", Visible = false, AccessibilityName = Comparison("Export to another folder") };
        private readonly NPauseMenuButton import = TransferButton("ImportRun", "Import file", 180, 118);
        private readonly Label status = Text("", 20, Neutral);
        private string? importWarning;
        private Tween? fade;
        private readonly Label empty = Text(Comparison("Choose Import file or drop a .seedline file here."), 24, Neutral);
        private NRunHistory Screen => GetParent<NRunHistory>();
        private int personalIndex, importedIndex;
        private bool hasPersonal;
        private SavedRun? selection;
        internal HistorySource Source { get; private set; }
        private string? destination;
        internal Func<string, Error> Reveal { get; set; } = path => OS.ShellShowInFileManager(path, false);

        private static NPauseMenuButton TransferButton(string name, string action, int width, int compactWidth)
        {
            var button = GD.Load<PackedScene>("res://scenes/pause_menu/pause_menu_button.tscn").Instantiate<NPauseMenuButton>();
            button.Name = name;
            button.FocusMode = FocusModeEnum.All;
            button.AccessibilityName = Comparison(action);
            var caption = ComparisonLabel(name, button.AccessibilityName);
            button.CustomMinimumSize = new(caption == button.AccessibilityName ? width : compactWidth, 64);
            button.GetNode<Control>("ButtonImage").PivotOffset = button.CustomMinimumSize / 2;
            var label = button.GetNode<MegaLabel>("Label");
            label.MinFontSize = 18;
            label.MaxFontSize = 22;
            label.AddThemeConstantOverride("outline_size", 10);
            label.OffsetLeft = 20;
            label.OffsetRight = -20;
            label.SetTextAutoSize(caption);
            return button;
        }

        internal void Attach(NRunHistory history)
        {
            history.AddChild(this);
            SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
            OffsetLeft = 24;
            OffsetRight = -24;
            OffsetBottom = -10;
            OffsetTop = -122;
            MouseFilter = MouseFilterEnum.Ignore;
            AddThemeConstantOverride("separation", 0);
            // Keep Import and the library switch stationary as export options and feedback change.
            var actions = Row(4);
            var details = Row(24);
            actions.Name = "Actions";
            details.Name = "Details";
            details.CustomMinimumSize = new(0, 48);
            actions.Alignment = details.Alignment = BoxContainer.AlignmentMode.End;
            actions.MouseFilter = details.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(actions);
            AddChild(details);
            actions.AddChild(export);
            actions.AddChild(import);
            details.AddChild(status);
            details.AddChild(shared);
            details.AddChild(importedOnly);
            status.Name = "TransferStatus";
            importedOnly.Name = "SharedOnly";
            status.VerticalAlignment = VerticalAlignment.Center;
            importedOnly.VerticalAlignment = VerticalAlignment.Center;
            AttachFolder();
            Screen.AddChild(empty);
            empty.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
            empty.Hide();
            shared.Toggled += box => Switch(box.IsTicked ? HistorySource.Imported : HistorySource.Personal);
            export.Released += _ =>
            {
                if (selection == null) return;
                if (destination == null) ChooseFile(selection);
                else TaskHelper.RunSafely(Export(selection, destination, remember: false));
            };
            import.Focused += _ =>
            {
                var tip = new HoverTip(TipTitle([import.AccessibilityName]),
                    Comparison("You can also drag a .seedline file onto Run History."));
                ShowTransferTip(import, tip);
            };
            import.Unfocused += _ => NHoverTipSet.Remove(import);
            import.Hidden += () => NHoverTipSet.Remove(import);
            import.Released += _ =>
            {
                NHoverTipSet.Remove(import);
                ChooseFile();
            };
        }

        private void ShowTransferTip(Control owner, HoverTip tip)
        {
            // Feedback and the library switch can extend left of both buttons.
            var action = export.Visible ? export : import;
            Control anchor = status.GlobalPosition.X < action.GlobalPosition.X ? status : action;
            NHoverTipSet.CreateAndShow(owner, tip)?.SetAlignment(anchor, HoverTipAlignment.Left);
        }

        private void AttachFolder()
        {
            // The entire area past the divider must open the picker, never export directly.
            export.AddChild(folder);
            folder.StyleDisclosure(8);
            folder.AddThemeStyleboxOverride("disabled", new StyleBoxEmpty());
            folder.SetAnchorsAndOffsetsPreset(LayoutPreset.RightWide);
            folder.OffsetLeft = -66;
            // Directional navigation otherwise skips the button nested inside Export.
            folder.FocusNeighborLeft = export.GetPath();
            folder.FocusNeighborRight = import.GetPath();
            folder.VisibilityChanged += () =>
                export.FocusNeighborRight = import.FocusNeighborLeft = folder.IsVisibleInTree() ? folder.GetPath() : new NodePath();
            folder.Icon = SvgIcon("<path d='M3 8Q3 6 5 6H13L16 10H27Q29 10 29 12V25H3ZM3 13H29'/>", ButtonText, 25);
            folder.IconAlignment = HorizontalAlignment.Center;
            folder.AddChild(new ColorRect
            {
                Color = new Color(ButtonText, .5f),
                MouseFilter = MouseFilterEnum.Ignore,
                Position = new(0, 20),
                Size = new(2, 24)
            });
            void ShowFolderTip()
            {
                if (folder.Disabled || destination == null) return;
                var current = new DirectoryInfo(destination).Name.EscapeBbcodeTags();
                var tip = new HoverTip(TipTitle([folder.AccessibilityName]),
                    Comparison("Current folder: {0}", current) + "\n" + Comparison("The new folder becomes your default."));
                ShowTransferTip(folder, tip);
            }
            folder.MouseEntered += ShowFolderTip;
            folder.FocusEntered += ShowFolderTip;
            folder.MouseExited += () => NHoverTipSet.Remove(folder);
            folder.FocusExited += () => NHoverTipSet.Remove(folder);
            folder.Hidden += () => NHoverTipSet.Remove(folder);
            folder.Pressed += () =>
            {
                NHoverTipSet.Remove(folder);
                if (selection != null) ChooseFile(selection);
            };
        }

        internal bool Open()
        {
            personalIndex = importedIndex = 0;
            hasPersonal = SaveManager.Instance.GetRunHistoryCount() > 0;
            SetDestination(ModStorage.For(ModEntry.Id).ReadText(FolderPreference));
            if (!hasPersonal)
            {
                Switch(HistorySource.Imported);
                return false;
            }
            ShowSources(RunBundle.Names().Any());
            SetSource(HistorySource.Personal);
            return true;
        }

        private void SetDestination(string? path)
        {
            destination = path != null && Path.IsPathFullyQualified(path) ? path : null;
            folder.Visible = destination != null;
            var label = export.GetNode<MegaLabel>("Label");
            label.OffsetRight = folder.Visible ? folder.OffsetLeft : -label.OffsetLeft;
        }

        private void ShowSources(bool hasImports)
        {
            shared.Visible = hasPersonal && hasImports;
            importedOnly.Visible = !hasPersonal && hasImports;
        }

        private void SetSource(HistorySource source)
        {
            Source = source;
            shared.IsTicked = source == HistorySource.Imported;
            shared.QueueAccessibilityUpdate();
            export.Visible = !shared.IsTicked;
            empty.Hide();
            Screen.GetNode<Control>("ScreenContents").Show();
        }

        internal void Selected(SavedRun? run, int index)
        {
            selection = Source == HistorySource.Personal ? run : null;
            if (Source == HistorySource.Personal) personalIndex = index;
            else importedIndex = index;
            SetTransfersEnabled(import.IsEnabled);
            importWarning = run == null ? null : RunBundle.Limit(run.History) switch
            {
                { HistoryOnly: true } => Comparison("Newer comparison format. View history only."),
                { HistoryOnly: false } => Comparison("Newer checkpoint format. Room replay unavailable."),
                null => null
            };
            if (import.IsEnabled) ShowStatus(importWarning ?? "");
        }

        private void SetTransfersEnabled(bool enabled)
        {
            import.SetEnabled(enabled);
            export.SetEnabled(enabled && selection != null);
            folder.Disabled = !export.IsEnabled;
        }

        private void Switch(HistorySource source, string? reveal = null)
        {
            var screen = Screen;
            var files = names(screen);
            SetSource(source);
            files.Clear();
            if (source == HistorySource.Personal)
            {
                files.AddRange(SaveManager.Instance.GetAllRunHistoryNames());
                files.Reverse();
            }
            else
            {
                files.AddRange(HistoryLibrary.Current.Files(source).Select(f => f.Name));
                ShowSources(files.Count > 0);
                if (files.Count == 0 && hasPersonal)
                {
                    Switch(HistorySource.Personal);
                    return;
                }
            }
            if (files.Count == 0)
            {
                empty.Show();
                foreach (var child in new[] { "ScreenContents", "LeftArrow", "RightArrow", "CompareSeedlineRuns", "ReplaySeedlineRun" })
                    screen.GetNode<Control>(child).Hide();
                Selected(null, 0);
                if (catalogs.TryGetValue(screen, out var catalog)) catalog.Selected = null;
                return;
            }
            var index = source == HistorySource.Personal ? personalIndex : reveal == null ? importedIndex : files.IndexOf(reveal);
            TaskHelper.RunSafely(select(screen, Math.Clamp(index, 0, files.Count - 1)));
        }

        internal void Drop(string path)
        {
            if (import.IsEnabled && !HasNode("RunFile")) Import(path);
        }

        private static string FileName(RunHistory history) => RunBundle.ExportName(history.Players[0].Character.Entry,
            history.Ascension, history.Seed, DateTimeOffset.FromUnixTimeSeconds(history.StartTime).LocalDateTime);

        private void ChooseFile(SavedRun? run = null, bool retry = false)
        {
            var title = run == null ? "Import file" : retry ? "Choose another default export folder" : "Choose default export folder";
            var dialog = new FileDialog
            {
                Name = "RunFile",
                UseNativeDialog = true,
                FileMode = run == null ? FileDialog.FileModeEnum.OpenFile : FileDialog.FileModeEnum.OpenDir,
                Title = Comparison(title),
                Access = FileDialog.AccessEnum.Filesystem
            };
            AddChild(dialog);
            var start = run != null && Directory.Exists(destination) ? destination : OS.GetSystemDir(OS.SystemDir.Downloads);
            if (Directory.Exists(start)) dialog.CurrentDir = start;
            dialog.Canceled += dialog.QueueFree;
            if (run == null)
            {
                dialog.Filters = ["*.seedline"];
                dialog.FileSelected += path =>
                {
                    dialog.QueueFree();
                    Import(path);
                };
            }
            else dialog.DirSelected += path =>
            {
                dialog.QueueFree();
                TaskHelper.RunSafely(Export(run, path, remember: true));
            };
            dialog.PopupCentered(new(700, 500));
        }

        private void ShowStatus(string message, bool temporary = false)
        {
            fade?.Kill();
            status.Modulate = Colors.White;
            status.Text = message;
            if (!temporary) return;
            fade = status.CreateTween();
            fade.TweenProperty(status, "modulate:a", 0f, .4).SetDelay(5);
            fade.Finished += () =>
            {
                status.Text = importWarning ?? "";
                if (importWarning != null) status.Modulate = Colors.White;
            };
        }

        private static string CheckpointSummary(int included, int total = 0)
        {
            var none = Comparison("No room replay in this file");
            if (included == 0 && total == 0) return none;
            var count = Comparison("Checkpoints: {0}", total == 0 ? included : $"{included}/{total}");
            return included == 0 ? count + " · " + none : count;
        }

        private void Import(string path)
        {
            ShowStatus(importWarning ?? "");
            NHoverTipSet.Remove(import);
            var saved = false;
            try
            {
                var (file, checkpoints, existing) = RunBundle.Import(path);
                saved = true;
                TaskHelper.RunSafely(LiveMapComparison.IncludeImport(file));
                // The visit may already have finished searching the old list.
                catalogs.Remove(Screen);
                Switch(HistorySource.Imported, file.Name);
                if (!catalogs.TryGetValue(Screen, out var catalog) || catalog.Selected?.HistoryId.File != file)
                    throw new InvalidOperationException("The imported run could not be selected.");
                var action = Comparison(existing ? "Opened existing import" : "Imported");
                ShowStatus(action + " · " + (importWarning ?? CheckpointSummary(checkpoints)), temporary: true);
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run import failed: {error}");
                FloorReplayMenu.Notice(Comparison("Import file"), Comparison(error switch
                {
                    _ when saved => "Run saved but could not be opened. Reopen Run History and try again.",
                    RunBundle.StorageException => "Could not save the run. Check free space and write permissions.",
                    NotSupportedException => "Incompatible run. Ask the sender to export it with matching game and Seedline versions.",
                    InvalidDataException or JsonException => "Invalid or damaged .seedline file. Ask the sender for a new copy.",
                    IOException or UnauthorizedAccessException => "Could not read the file. Check its location and permissions.",
                    _ => "Could not open this run. Choose a valid .seedline file."
                }));
            }
        }

        private async Task Export(SavedRun run, string directory, bool remember)
        {
            SetTransfersEnabled(false);
            ShowStatus(Comparison("Exporting…"));
            (string Path, int Included, int Total) result;
            try
            {
                result = await RunBundle.Export(run, Path.Combine(directory, FileName(run.History)));
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run export failed: {error}");
                if (!IsInstanceValid(this) || !IsInsideTree()) return;
                if (selection?.HistoryId != run.HistoryId)
                {
                    ShowStatus(Comparison("Export failed. Return to the previous run to retry."));
                    return;
                }
                ShowStatus(Comparison(error is UnauthorizedAccessException or DirectoryNotFoundException
                    ? "Can't write to this folder. Choose another folder."
                    : "Could not export this run."));
                if (!remember && error is (IOException or UnauthorizedAccessException) && ActiveHistory() == Screen)
                    ChooseFile(run, retry: true);
                return;
            }
            finally
            {
                if (IsInstanceValid(this)) SetTransfersEnabled(true);
            }

            var remembered = !remember || ModStorage.For(ModEntry.Id).WriteText(FolderPreference, directory);
            if (remember && remembered && IsInstanceValid(this)) SetDestination(directory);
            var saved = Comparison(remembered ? "Run exported" : "Run exported, but the folder could not be remembered.");
            var message = saved + " · " + CheckpointSummary(result.Included, result.Total);
            var revealed = Reveal(result.Path);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            ShowStatus(selection?.HistoryId == run.HistoryId ? message : Comparison("Previous run · {0}", message),
                temporary: remembered && revealed == Error.Ok);
            if (revealed != Error.Ok && ActiveHistory() == Screen)
                FloorReplayMenu.Notice(Comparison("Export run"), status.Text + "\n" + result.Path.EscapeBbcodeTags());
        }
    }
}
