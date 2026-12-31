using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.RichTextTags;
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

    // Without a run there is no map point for native directional navigation to focus.
    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NRunHistory), "InitialFocusedControl", MethodType.Getter)]
    private static class EmptyLibraryFocus
    {
        private static void Postfix(NRunHistory __instance, ref Control? __result) =>
            __result ??= __instance.GetNodeOrNull<HistoryBar>("RunLibrary")?.EmptyFocus;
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
        private readonly RichTextLabel pickerDots = new()
        {
            Name = "PickerDots",
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new(72, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ScrollActive = false,
            BbcodeEnabled = true
        };
        private readonly Label status = Text("", 20, Neutral);
        private string? importWarning;
        private Tween? fade;
        private readonly Label empty = Text(Comparison("Choose Import file or drop a .seedline file here."), 24, Neutral);
        internal Control? EmptyFocus => empty.Visible && import.IsEnabled ? import : null;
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
            // Keep the game's animated dots on one line regardless of the locale's punctuation spacing.
            pickerDots.AddThemeFontOverride("normal_font", GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
            pickerDots.AddThemeFontSizeOverride("normal_font_size", 36);
            pickerDots.AddThemeConstantOverride("outline_size", 6);
            pickerDots.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginBottom = 16 });
            pickerDots.InstallEffect(new RichTextThinkyDots());
            pickerDots.Text = "[thinky_dots]. . .[/thinky_dots]";
            actions.AddChild(pickerDots);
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
                if (selection != null) TaskHelper.RunSafely(Transfer(selection, destination));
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
                TaskHelper.RunSafely(Transfer());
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
                if (selection != null) TaskHelper.RunSafely(Transfer(selection));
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
            // Only an export in progress owns the status across selection changes.
            if (import.IsEnabled || pickerDots.Visible) ShowStatus(importWarning ?? "");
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
            if (import.IsEnabled) Import(path);
        }

        private static string FileName(RunHistory history)
        {
            static string? Localized(LocString? title) => title?.Exists() == true ? title.GetFormattedText() : null;
            var id = history.Players[0].Character;
            var character = ModelDb.GetByIdOrNull<CharacterModel>(id);
            var name = Localized(character?.ShortTitle) ?? Localized(character?.Title) ?? id.Entry;
            return RunBundle.ExportName(RunFormat.LocalStart(history), name, history.Seed);
        }

        private async Task Transfer(SavedRun? run = null, string? directory = null)
        {
            if (!import.IsEnabled) return;
            var focus = GetViewport().GuiGetFocusOwner();
            SetTransfersEnabled(false);
            string? path;
            try
            {
                path = directory ?? await ChooseFile(run);
                if (path != null && run != null) await Export(run, path, remember: directory == null);
            }
            finally
            {
                if (IsInstanceValid(this))
                {
                    SetTransfersEnabled(true);
                    if (IsInstanceValid(focus) && focus.IsVisibleInTree() && IsAncestorOf(focus) &&
                        GetViewport().GuiGetFocusOwner() == null && ActiveHistory() == Screen)
                        focus.TryGrabFocus();
                }
            }
            // Import switches libraries and places feedback after the controls regain focus.
            if (run == null && path != null) Import(path);
        }

        private async Task<string?> ChooseFile(SavedRun? run, bool retry = false)
        {
            bool Current() => IsInstanceValid(this) && IsInsideTree() && ActiveHistory() == Screen &&
                (run == null || selection?.HistoryId == run.HistoryId);
            pickerDots.Show();
            FileDialog? dialog = null;
            try
            {
                // Draw feedback before directory access or native dialog setup can block.
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!Current()) return null;

                var title = Comparison(run == null ? "Import file" :
                    retry ? "Choose another default export folder" : "Choose default export folder");
                var downloads = OS.GetSystemDir(OS.SystemDir.Downloads);
                // Controller Back is handled in-game and cannot dismiss a Windows dialog.
                if (OperatingSystem.IsWindows() && NControllerManager.Instance?.InputType != InputType.Controller)
                {
                    try
                    {
                        var path = await WindowsRunPicker.Choose(GetWindow(), title, destination, downloads, run != null);
                        return Current() ? path : null;
                    }
                    catch (Exception error)
                    {
                        Log.Warn($"Seedline: falling back to the in-game picker: {error}");
                        if (!Current()) return null;
                    }
                }

                dialog = new FileDialog
                {
                    Name = "RunFile",
                    UseNativeDialog = !OperatingSystem.IsWindows(),
                    FileMode = run == null ? FileDialog.FileModeEnum.OpenFile : FileDialog.FileModeEnum.OpenDir,
                    DisplayMode = FileDialog.DisplayModeEnum.List,
                    Title = title,
                    Access = FileDialog.AccessEnum.Filesystem
                };
                AddChild(dialog);
                var start = run != null && Directory.Exists(destination) ? destination : downloads;
                if (Directory.Exists(start)) dialog.CurrentDir = start;
                var choice = new TaskCompletionSource<string?>();
                dialog.Canceled += () => choice.TrySetResult(null);
                // StS2 translates Back into ui_cancel outside the embedded picker.
                if (!dialog.UseNativeDialog)
                    dialog.WindowInput += input =>
                    {
                        if (input is InputEventKey { Keycode: Key.Escape, Pressed: true } || input.IsActionPressed(Controller.faceButtonEast))
                            choice.TrySetResult(null);
                    };
                if (run == null)
                {
                    dialog.Filters = ["*.seedline"];
                    dialog.FileSelected += path => choice.TrySetResult(path);
                }
                else dialog.DirSelected += path => choice.TrySetResult(path);
                dialog.PopupCentered(new(700, 500));
                return await choice.Task;
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: could not open file picker: {error}");
                if (IsInstanceValid(this)) ShowStatus(Comparison("Could not open the file picker."));
                return null;
            }
            finally
            {
                if (IsInstanceValid(dialog)) dialog.QueueFree();
                if (IsInstanceValid(this)) pickerDots.Hide();
            }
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
                var (file, checkpoints, outcome) = RunBundle.Import(path);
                saved = true;
                TaskHelper.RunSafely(LiveMapComparison.IncludeImport(file));
                // The visit may already have finished searching the old list.
                catalogs.Remove(Screen);
                Switch(HistorySource.Imported, file.Name);
                if (!catalogs.TryGetValue(Screen, out var catalog) || catalog.Selected?.HistoryId.File != file)
                    throw new InvalidOperationException("The imported run could not be selected.");
                var action = Comparison(outcome switch
                {
                    ImportOutcome.Existing => "Opened existing import",
                    ImportOutcome.Restored => "Restored import",
                    _ => "Imported"
                });
                ShowStatus(action + " · " + (importWarning ?? CheckpointSummary(checkpoints)), temporary: true);
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run import failed: {error}");
                FloorReplayMenu.Notice(Comparison("Import file"), Comparison(error switch
                {
                    _ when saved => "Run saved but could not be opened. Reopen Run History and try again.",
                    RunBundle.StoredImportReadException => "Could not read the existing import. Try again later.",
                    RunBundle.StoredImportMismatchException => "The existing import differs from this file and was not replaced.",
                    RunBundle.ImportWriteException => "Could not save the run. Check free space and write permissions.",
                    NotSupportedException => "Incompatible run. Ask the sender to export it with matching game and Seedline versions.",
                    InvalidDataException or JsonException => "Invalid or damaged .seedline file. Ask the sender for a new copy.",
                    IOException or UnauthorizedAccessException => "Could not read the file. Check its location and permissions.",
                    _ => "Could not open this run. Choose a valid .seedline file."
                }));
            }
        }

        private async Task Export(SavedRun run, string directory, bool remember)
        {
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
                if (!remember && error is (IOException or UnauthorizedAccessException) && ActiveHistory() == Screen &&
                    await ChooseFile(run, retry: true) is { } replacement)
                    await Export(run, replacement, remember: true);
                return;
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
