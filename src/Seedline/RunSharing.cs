using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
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

    internal sealed partial class HistoryBar : HBoxContainer
    {
        private static readonly AccessTools.FieldRef<NRunHistory, List<string>> names =
            AccessTools.FieldRefAccess<NRunHistory, List<string>>("_runNames");
        private static readonly Func<NRunHistory, int, Task> select =
            AccessTools.MethodDelegate<Func<NRunHistory, int, Task>>(AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun"));

        private const string FolderPreference = "export-folder.txt";
        private readonly Button personal = Button(Comparison("My runs"), "PersonalRuns");
        private readonly Button imported = Button(Comparison("Imported runs"), "ImportedRuns");
        private readonly Label importedOnly = Text(Comparison("Imported runs"), 22, Neutral);
        private readonly Button export = Button(Comparison("Export run"), "ExportRun", framed: true);
        private readonly Button folder = Button("", "ExportTo", framed: true);
        private readonly Button import = Button(Comparison("Import run"), "ImportRun", framed: true);
        private readonly Label status = Text("", 20, Neutral);
        private readonly Label empty = Text(Comparison("Choose Import run or drop a .seedline file here."), 24, Neutral);
        private NRunHistory Screen => GetParent<NRunHistory>();
        private int personalIndex, importedIndex;
        private bool hasPersonal;
        private SavedRun? selection;
        internal HistorySource Source { get; private set; }
        private string? destination;
        internal Func<string, Error> Reveal { get; set; } = path => OS.ShellShowInFileManager(path, false);

        internal void Attach(NRunHistory history)
        {
            history.AddChild(this);
            // Keep both actions under Play again as the library and transfer status change.
            SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
            OffsetLeft = 24;
            OffsetRight = -24;
            OffsetBottom = -44;
            OffsetTop = -88;
            Alignment = AlignmentMode.End;
            MouseFilter = MouseFilterEnum.Ignore;
            AddThemeConstantOverride("separation", 12);
            AddChild(status);
            AddChild(personal);
            AddChild(imported);
            AddChild(importedOnly);
            AddChild(folder);
            AddChild(export);
            AddChild(import);
            status.Name = "TransferStatus";
            status.VerticalAlignment = VerticalAlignment.Center;
            importedOnly.VerticalAlignment = VerticalAlignment.Center;
            folder.CustomMinimumSize = new(48, 38);
            folder.Icon = SvgIcon("<path d='M3 8Q3 6 5 6H13L16 10H27Q29 10 29 12V25H3ZM3 13H29'/>", ButtonText, 25);
            folder.IconAlignment = HorizontalAlignment.Center;
            folder.AccessibilityName = Comparison("Export to another folder");
            folder.MouseEntered += () =>
            {
                if (folder.Disabled || destination == null) return;
                var current = new DirectoryInfo(destination).Name.EscapeBbcodeTags();
                var tip = new HoverTip(TipTitle([folder.AccessibilityName]),
                    Comparison("Current folder: {0}", current) + "\n" + Comparison("The new folder becomes your default."));
                NHoverTipSet.CreateAndShow(folder, tip, HoverTipAlignment.Left)?.SetFollowOwner();
            };
            folder.MouseExited += () => NHoverTipSet.Remove(folder);
            folder.Hidden += () => NHoverTipSet.Remove(folder);
            foreach (var action in new[] { export, folder })
            {
                action.AddThemeStyleboxOverride("disabled", action.GetThemeStylebox("normal"));
                action.AddThemeColorOverride("font_disabled_color", Muted);
            }
            foreach (var button in new[] { personal, imported, folder, export, import })
                ComparisonButton.ReleaseFocusOnClick(button);
            Screen.AddChild(empty);
            empty.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
            empty.Hide();
            personal.Pressed += () => Switch(HistorySource.Personal);
            imported.Pressed += () => Switch(HistorySource.Imported);
            export.Pressed += () =>
            {
                if (selection == null) return;
                if (destination == null) ChooseFile(selection);
                else TaskHelper.RunSafely(Export(selection, destination, remember: false));
            };
            folder.Pressed += () =>
            {
                NHoverTipSet.Remove(folder);
                if (selection != null) ChooseFile(selection);
            };
            import.Pressed += () => ChooseFile();
        }

        internal bool Open()
        {
            personalIndex = importedIndex = 0;
            export.Visible = hasPersonal = SaveManager.Instance.GetRunHistoryCount() > 0;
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
            folder.Visible = hasPersonal && destination != null;
        }

        private void ShowSources(bool hasImports)
        {
            personal.Visible = imported.Visible = hasPersonal && hasImports;
            importedOnly.Visible = !hasPersonal && hasImports;
        }

        private void SetSource(HistorySource source)
        {
            Source = source;
            var imports = source == HistorySource.Imported;
            static void Mark(Button tab, bool active)
            {
                var style = ItemStyle();
                style.BorderWidthBottom = active ? 3 : 0;
                style.BorderColor = Neutral;
                tab.Modulate = new Color(Colors.White, active ? 1f : .8f);
                tab.AddThemeStyleboxOverride("normal", style);
                var hover = Panel(new Color("29394a"), Neutral, 2);
                style.ContentMarginLeft = style.ContentMarginRight = hover.ContentMarginLeft = hover.ContentMarginRight = 4;
                if (active) hover.BorderWidthBottom = 4;
                tab.AddThemeStyleboxOverride("hover", hover);
            }
            Mark(personal, !imports);
            Mark(imported, imports);
            empty.Hide();
            Screen.GetNode<Control>("ScreenContents").Show();
        }

        internal void Selected(SavedRun? run, int index)
        {
            selection = Source == HistorySource.Personal ? run : null;
            if (Source == HistorySource.Personal) personalIndex = index;
            else importedIndex = index;
            folder.Disabled = export.Disabled = import.Disabled || selection == null;
            if (!import.Disabled) status.Text = "";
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
            if (!import.Disabled && !HasNode("RunFile")) Import(path);
        }

        private static string FileName(RunHistory history) => RunBundle.ExportName(history.Players[0].Character.Entry,
            history.Ascension, history.Seed, DateTimeOffset.FromUnixTimeSeconds(history.StartTime).LocalDateTime);

        private void ChooseFile(SavedRun? run = null, bool retry = false)
        {
            var title = run == null ? "Import run" : retry ? "Choose another default export folder" : "Choose default export folder";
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

        private void Import(string path)
        {
            status.Text = "";
            try
            {
                var (file, checkpoints) = RunBundle.Import(path);
                TaskHelper.RunSafely(LiveMapComparison.IncludeImport(file));
                // The visit may already have finished searching the old list.
                catalogs.Remove(Screen);
                Switch(HistorySource.Imported, file.Name);
                status.Text = Comparison("Imported") + " · " + Comparison("Checkpoints: {0}", checkpoints);
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run import failed: {error}");
                FloorReplayMenu.Notice(Comparison("Import run"), Comparison("Could not open this run. Choose a valid .seedline file."));
            }
        }

        private async Task Export(SavedRun run, string directory, bool remember)
        {
            folder.Disabled = export.Disabled = import.Disabled = true;
            status.Text = Comparison("Exporting…");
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
                    status.Text = Comparison("Export failed. Return to the previous run to retry.");
                    return;
                }
                status.Text = Comparison(error is UnauthorizedAccessException or DirectoryNotFoundException
                    ? "Can't write to this folder. Choose another folder."
                    : "Could not export this run.");
                if (!remember && error is (IOException or UnauthorizedAccessException) && ActiveHistory() == Screen)
                    ChooseFile(run, retry: true);
                return;
            }
            finally
            {
                if (IsInstanceValid(this))
                {
                    import.Disabled = false;
                    folder.Disabled = export.Disabled = selection == null;
                }
            }

            var saved = Comparison("Run exported");
            if (remember)
            {
                if (ModStorage.For(ModEntry.Id).WriteText(FolderPreference, directory))
                {
                    if (IsInstanceValid(this)) SetDestination(directory);
                }
                else saved = Comparison("Run exported, but the folder could not be remembered.");
            }
            var checkpoints = result.Total == 0 ? "0" : $"{result.Included}/{result.Total}";
            var message = saved + " · " + Comparison("Checkpoints: {0}", checkpoints);
            var revealed = Reveal(result.Path);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            status.Text = selection?.HistoryId == run.HistoryId ? message : Comparison("Previous run · {0}", message);
            if (revealed != Error.Ok && ActiveHistory() == Screen)
                FloorReplayMenu.Notice(Comparison("Export run"), status.Text + "\n" + result.Path.EscapeBbcodeTags());
        }
    }
}
