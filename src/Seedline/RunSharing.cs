using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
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

        private readonly Button personal = Button(Comparison("My runs"), "PersonalRuns");
        private readonly Button imported = Button(Comparison("Imported runs"), "ImportedRuns");
        private readonly Button export = Button(Comparison("Export run"), "ExportRun", framed: true);
        private readonly Button import = Button(Comparison("Import run…"), "ImportRun", framed: true);
        private readonly Label status = Text("", 20, Neutral);
        private readonly Label empty = Text(Comparison("Choose Import run or drop a .seedline file here."), 24, Neutral);
        private NRunHistory Screen => GetParent<NRunHistory>();
        private int personalIndex, importedIndex;
        private SavedRun? selection;
        internal HistorySource Source { get; private set; }
        internal string Downloads { get; set; } = OS.GetSystemDir(OS.SystemDir.Downloads);
        internal Func<string, Error> Reveal { get; set; } = path => OS.ShellShowInFileManager(path, false);

        internal void Attach(NRunHistory history)
        {
            history.AddChild(this);
            AddThemeConstantOverride("separation", 12);
            AddChild(personal);
            AddChild(imported);
            AddChild(export);
            AddChild(import);
            AddChild(status);
            status.Name = "TransferStatus";
            status.VerticalAlignment = VerticalAlignment.Center;
            export.AddThemeStyleboxOverride("disabled", export.GetThemeStylebox("normal"));
            export.AddThemeColorOverride("font_disabled_color", Muted);
            ComparisonButton.ReleaseFocusOnClick(personal);
            ComparisonButton.ReleaseFocusOnClick(imported);
            SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
            OffsetLeft = 32;
            OffsetBottom = -20;
            OffsetTop = -64;
            Screen.AddChild(empty);
            empty.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
            empty.Hide();
            personal.Pressed += () => Switch(HistorySource.Personal);
            imported.Pressed += () => Switch(HistorySource.Imported);
            export.Pressed += () =>
            {
                if (selection != null) TaskHelper.RunSafely(Export(selection));
            };
            import.Pressed += () => ChooseFile();
        }

        internal bool Open()
        {
            personalIndex = importedIndex = 0;
            personal.Disabled = SaveManager.Instance.GetRunHistoryCount() == 0;
            if (personal.Disabled)
            {
                Switch(HistorySource.Imported);
                return false;
            }
            SetSource(HistorySource.Personal);
            return true;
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
                tab.Modulate = new Color(Colors.White, active ? 1f : tab.Disabled ? .5f : .8f);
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
            export.Disabled = import.Disabled || selection == null;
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
            else files.AddRange(HistoryLibrary.Current.Files(source).Select(f => f.Name));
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

        private void ChooseFile(SavedRun? run = null)
        {
            var dialog = new FileDialog
            {
                Name = "RunFile",
                UseNativeDialog = true,
                FileMode = run == null ? FileDialog.FileModeEnum.OpenFile : FileDialog.FileModeEnum.SaveFile,
                Title = Comparison(run == null ? "Import run" : "Could not save to Downloads. Choose another folder."),
                Access = FileDialog.AccessEnum.Filesystem,
                Filters = ["*.seedline"]
            };
            AddChild(dialog);
            if (run != null) dialog.CurrentFile = FileName(run.History);
            else if (Directory.Exists(Downloads)) dialog.CurrentDir = Downloads;
            dialog.Canceled += dialog.QueueFree;
            dialog.FileSelected += path =>
            {
                dialog.QueueFree();
                if (run == null) Import(path);
                else TaskHelper.RunSafely(Export(run, path));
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

        private string DefaultPath(RunHistory history)
        {
            if (!Path.IsPathFullyQualified(Downloads)) throw new IOException("Downloads folder unavailable.");
            var folder = Directory.CreateDirectory(Path.Combine(Downloads, "Seedline"));
            return Path.Combine(folder.FullName, FileName(history));
        }

        private async Task Export(SavedRun run, string? chosenPath = null)
        {
            export.Disabled = import.Disabled = true;
            status.Text = Comparison("Exporting…");
            (string Path, int Included, int Total) result;
            try
            {
                result = await RunBundle.Export(run, chosenPath ?? DefaultPath(run.History));
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run export failed: {error}");
                if (!IsInstanceValid(this) || !IsInsideTree()) return;
                status.Text = Comparison("Could not export this run.");
                if (chosenPath == null && error is (IOException or UnauthorizedAccessException) && ActiveHistory() == Screen)
                    ChooseFile(run);
                return;
            }
            finally
            {
                if (IsInstanceValid(this))
                {
                    import.Disabled = false;
                    export.Disabled = selection == null;
                }
            }

            var saved = chosenPath == null ? Comparison("Saved to Downloads/Seedline") : Comparison("Run exported");
            var checkpoints = result.Total == 0 ? "0" : $"{result.Included}/{result.Total}";
            var message = saved + " · " + Comparison("Checkpoints: {0}", checkpoints);
            var revealed = Reveal(result.Path);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            status.Text = message;
            if (revealed != Error.Ok && ActiveHistory() == Screen)
                FloorReplayMenu.Notice(Comparison("Export run"), message + "\n" + result.Path.EscapeBbcodeTags());
        }
    }
}
