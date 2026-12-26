using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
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

    internal sealed partial class HistoryBar : HBoxContainer
    {
        private static readonly AccessTools.FieldRef<NRunHistory, List<string>> names =
            AccessTools.FieldRefAccess<NRunHistory, List<string>>("_runNames");
        private static readonly Func<NRunHistory, int, Task> select =
            AccessTools.MethodDelegate<Func<NRunHistory, int, Task>>(AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun"));

        private readonly Button personal = Button(Comparison("My runs"), "PersonalRuns");
        private readonly Button imported = Button(Comparison("Imported runs"), "ImportedRuns");
        private readonly Button transfer = Button("", "TransferRun", framed: true);
        private readonly Label empty = Text(Comparison("Choose Import run to open a shared .seedline file."), 24, Neutral);
        private NRunHistory Screen => GetParent<NRunHistory>();
        private int personalIndex, importedIndex;
        private bool exporting;
        private SavedRun? selection;
        internal HistorySource Source { get; private set; }

        internal void Attach(NRunHistory history)
        {
            history.AddChild(this);
            AddThemeConstantOverride("separation", 12);
            AddChild(personal);
            AddChild(imported);
            AddChild(transfer);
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
            transfer.Pressed += ChooseFile;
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
                if (active) hover.BorderWidthBottom = 4;
                tab.AddThemeStyleboxOverride("hover", hover);
            }
            Mark(personal, !imports);
            Mark(imported, imports);
            transfer.Text = Comparison(imports ? "Import run…" : "Export run…");
            empty.Hide();
            Screen.GetNode<Control>("ScreenContents").Show();
        }

        internal void Selected(SavedRun? run, int index)
        {
            selection = run;
            if (Source == HistorySource.Personal) personalIndex = index;
            else importedIndex = index;
            transfer.Disabled = Source == HistorySource.Personal && (exporting || run == null);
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
                foreach (var child in new[] { "ScreenContents", "LeftArrow", "RightArrow", "CompareSeedlineRuns", "ReplaySeedlineRun", "ReplayRoomHint" })
                    screen.GetNode<Control>(child).Hide();
                Selected(null, 0);
                if (catalogs.TryGetValue(screen, out var catalog)) catalog.Selected = null;
                return;
            }
            var index = source == HistorySource.Personal ? personalIndex : reveal == null ? importedIndex : files.IndexOf(reveal);
            TaskHelper.RunSafely(select(screen, Math.Clamp(index, 0, files.Count - 1)));
        }

        private void ChooseFile()
        {
            var run = Source == HistorySource.Personal ? selection : null;
            var dialog = new FileDialog
            {
                UseNativeDialog = true,
                Title = Comparison(run == null ? "Import run" : "Export run"),
                FileMode = run == null ? FileDialog.FileModeEnum.OpenFile : FileDialog.FileModeEnum.SaveFile,
                Access = FileDialog.AccessEnum.Filesystem,
                Filters = ["*.seedline"]
            };
            AddChild(dialog);
            if (run != null) dialog.CurrentFile = $"Seedline-{run.History.StartTime}.seedline";
            dialog.Canceled += dialog.QueueFree;
            dialog.FileSelected += path =>
            {
                dialog.QueueFree();
                if (run == null) Import(path);
                else TaskHelper.RunSafely(Export(run, path));
            };
            dialog.Show();
        }

        private void Import(string path)
        {
            try
            {
                var file = RunBundle.Import(path);
                TaskHelper.RunSafely(LiveMapComparison.IncludeImport(file));
                // The visit may already have finished searching the old list.
                catalogs.Remove(Screen);
                Switch(HistorySource.Imported, file.Name);
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run import failed: {error}");
                FloorReplayMenu.Notice(Comparison("Import run"), Comparison("Could not open this run. Choose a valid .seedline file."));
            }
        }

        private async Task Export(SavedRun run, string path)
        {
            exporting = transfer.Disabled = true;
            string message;
            try
            {
                var (included, total) = await RunBundle.Export(run, path);
                message = total == 0 ? Comparison("Run exported without checkpoints.") :
                    Comparison("Run exported with {0} of {1} checkpoints.", included, total);
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: run export failed: {error}");
                message = Comparison("Could not export this run. Choose a new file in a writable folder.");
            }
            exporting = false;
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            transfer.Disabled = Source == HistorySource.Personal && selection == null;
            if (IsVisibleInTree()) FloorReplayMenu.Notice(Comparison("Export run"), message);
        }
    }
}
