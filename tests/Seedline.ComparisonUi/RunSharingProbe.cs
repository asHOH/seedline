using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static async Task CheckRunSharing()
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var files = saves.GetAllRunHistoryNames();
        var count = saves.Progress.GetTotalNumberOfRuns();
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var bar = history.GetNode<RunComparisonScreen.HistoryBar>("RunLibrary");
        var export = bar.GetNode<Button>("ExportRun");
        var import = bar.GetNode<Button>("ImportRun");
        var status = bar.GetNode<Label>("TransferStatus");
        var path = "";
        bar.Downloads = root;
        bar.Reveal = file =>
        {
            path = file;
            return Error.Ok;
        };
        void Drop(string file) => game.GetWindow().EmitSignal(Window.SignalName.FilesDropped, new[] { file });
        // Exercise the buttons and selection callbacks without opening a system dialog on the private desktop.
        static void UseEmbeddedDialog(Node child)
        {
            if (child is FileDialog dialog) dialog.UseNativeDialog = false;
        }
        bar.ChildEnteredTree += UseEmbeddedDialog;
        async Task SelectFile(Button button, FileDialog.FileModeEnum mode, string file)
        {
            Click(button.GetGlobalRect().GetCenter());
            await Delay(.25);
            var dialog = bar.GetChildren().OfType<FileDialog>().Single();
            Check(dialog.Visible && dialog.FileMode == mode && dialog.Filters.SequenceEqual(["*.seedline"]), $"run dialog for {mode}");
            dialog.Hide();
            dialog.EmitSignal(FileDialog.SignalName.FileSelected, file);
            Move(new(20, 20));
            await Delay(.6);
        }

        await Screenshot("sharing-personal");
        Click(export.GetGlobalRect().GetCenter());
        await WaitForDraw("run export", () => path.Length > 0);
        Check(Path.GetDirectoryName(path) == Path.Combine(root, "Seedline") && File.Exists(path) &&
            !RunBundle.Names().Any(), "one click reveals the exported file without importing it");
        Check(status.Text.Contains("Seedline") && status.Text.Contains(NoticeText.Comparison("Checkpoints: {0}", 0)),
            "the export shows its location and lack of checkpoints");
        await Screenshot("sharing-exported");
        var first = path;
        File.WriteAllBytes(first, [42]);
        Click(export.GetGlobalRect().GetCenter());
        await WaitForDraw("repeat export", () => path != first);
        Check(File.ReadAllBytes(first).SequenceEqual(new byte[] { 42 }) && File.Exists(path), "repeat exports preserve the first file");
        bar.Downloads = first;
        var fallback = Path.Combine(root, "shared.seedline");
        bar.Reveal = file =>
        {
            path = file;
            return Error.Failed;
        };
        await SelectFile(export, FileDialog.FileModeEnum.SaveFile, fallback);
        Check(path == fallback && File.Exists(fallback), "a blocked Downloads folder offers Save As");
        Check(NModalContainer.Instance?.OpenModal != null && status.Text.Contains(NoticeText.Comparison("Run exported")),
            "file manager failure preserves export success and displays a notice");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.5);
        bar.Downloads = root;
        var original = File.ReadAllBytes(path);
        File.WriteAllBytes(path, original[..^1]);
        await SelectFile(import, FileDialog.FileModeEnum.OpenFile, path);
        Check(NModalContainer.Instance?.OpenModal != null && !RunBundle.Names().Any(), "a truncated share is rejected on My runs");
        Check(status.Text.Length == 0, "a failed import clears the previous success message");
        await Screenshot("sharing-invalid");
        File.WriteAllBytes(path, original);
        Drop(path);
        Check(!RunBundle.Names().Any(), "a modal blocks drops");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.5);
        var actions = (export.GetGlobalRect(), import.GetGlobalRect());
        Click(bar.GetNode<Button>("ImportedRuns").GetGlobalRect().GetCenter());
        await Screenshot("sharing-empty");
        Check(actions == (export.GetGlobalRect(), import.GetGlobalRect()), "hovering the other tab keeps both actions in place");
        Check(export.Disabled && !import.Disabled && !history.GetNode<Control>("ScreenContents").Visible && !history.GetNode<Control>("ReplaySeedlineRun").Visible,
            "the empty library has no stale personal actions");
        Click(bar.GetNode<Button>("PersonalRuns").GetGlobalRect().GetCenter());
        await Delay(.5);
        Check(bar.Source == HistorySource.Personal, "My runs is active before the drop");
        Drop(path);
        await Delay(.6);
        var source = HistoryLibrary.Current.Files(HistorySource.Imported).Single();
        Check(status.Text.Contains(NoticeText.Comparison("Checkpoints: {0}", 0)), "the import reports its checkpoint count");
        Check(bar.Source == HistorySource.Imported && saves.GetAllRunHistoryNames().SequenceEqual(files) &&
            saves.Progress.GetTotalNumberOfRuns() == count, "the shared run opens without changing personal histories or statistics");
        await Screenshot("sharing-imported");
        history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
        var screen = history.GetNode<Control>("SeedlineComparison");
        await WaitForComparison(screen);
        Drop(Path.Combine(root, "missing.seedline"));
        Check(NModalContainer.Instance?.OpenModal == null, "comparison blocks drops on the underlying history");
        var left = (RunPicker)screen.FindChild("LeftRun", true, false)!;
        var right = (RunPicker)screen.FindChild("RightRun", true, false)!;
        static bool Imported(RunPicker picker) => picker.FindChild("ImportedBadge", true, false) != null &&
            picker.AccessibilityName.Contains(NoticeText.Comparison("Imported"), StringComparison.Ordinal);
        Check(Imported(left) && !Imported(right) && right.Selected >= 0, "the imported run can pair with its personal original");
        await Screenshot("sharing-comparison");
        Click(((Button)screen.FindChild("SwapRuns", true, false)!).GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        Check(!Imported(left) && Imported(right), "the import badge follows a swap");
        await Screenshot("sharing-swapped");
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.4);
        Click(bar.GetNode<Button>("PersonalRuns").GetGlobalRect().GetCenter());
        await Delay(.5);
        Check(bar.Source == HistorySource.Personal && !export.Disabled, "the personal list supports export again");
        await SelectFile(import, FileDialog.FileModeEnum.OpenFile, path);
        Check(bar.Source == HistorySource.Imported && export.Disabled && RunBundle.Names().Count() == 1,
            "Import run on My runs opens the existing copy and disables export");

        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        saves.SwitchProfileId(2);
        saves.InitPrefsData();
        saves.InitProgressData();
        game.ReloadMainMenu();
        await Delay(2.2);
        var sample = RunBundle.Read(source.Name)!;
        // Compendium requires a completed run, even when there are no history files.
        saves.Progress.GetOrCreateCharacterStats(sample.Players[0].Character).GetStatsForMode(sample.GameMode, true).TotalWins = 1;
        game.MainMenu!.RefreshButtons();
        var compendium = game.MainMenu.GetNode<NButton>("MainMenuTextButtons/CompendiumButton");
        Check(compendium.IsVisibleInTree() && saves.GetRunHistoryCount() == 0, "Compendium is available with no personal history");
        compendium.ForceClick();
        await Delay(.8);
        var open = game.MainMenu.SubmenuStack.GetSubmenuType<NCompendiumSubmenu>().GetNode<NButton>("%RunHistoryButton");
        Check(open.IsVisibleInTree(), "Compendium offers Run History for imports");
        open.ForceClick();
        await Delay(2);
        history = game.MainMenu.SubmenuStack.GetSubmenuType<NRunHistory>();
        Check(history.IsVisibleInTree() && history.GetNode<RunComparisonScreen.HistoryBar>("RunLibrary").Source == HistorySource.Imported,
            "Run History opens on imports when there are no personal runs");
        history.GetNode<NConfirmButton>("ReplaySeedlineRun").ForceClick();
        await Delay(.6);
        ReplayChooser().GetNode<Button>("Disposable").EmitSignal(Button.SignalName.Pressed);
        await Delay(.25);
        ReplayChooser().YesButton.ForceClick();
        await WaitForReplay(2, disposable: true);
        var (partner, ahead) = await OpenRouteSettings();
        if (!ahead.IsTicked) ahead.ForceToggleTick();
        await Screenshot("sharing-map", 4);
        Check(Imported(partner) && LiveMapComparison.ActivePartner?.HistoryId.File == source && saves.GetRunHistoryCount() == 0,
            "Play again pins the imported live route and keeps personal history empty");

        await game.ReturnToMainMenu();
        // Use a fresh seed so the map's first search finishes with no eligible routes.
        const string seed = "LATEIMPORT";
        var json = JsonNode.Parse(RunHistoryLabels.SerializeHistory(sample))!;
        json["seed"] = seed;
        File.WriteAllBytes(path, RunBundle.Create(json.ToJsonString(), null).File);
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(sample.Players[0].Character), UnlockState.all, 1);
        HistoryReplay.MarkSeeded(player);
        await game.StartNewSingleplayerRun(player, false, sample.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], seed, sample.GameMode, false, sample.Ascension);
        var map = NMapScreen.Instance!;
        map.Open(true);
        await Delay(1);
        Check(!map.HasNode("%MapLegend/RouteSettings/PartnerRow"), "no matching partner before the in-run import");
        map.Close(false);
        var menu = NRun.Instance!.GlobalUi.SubmenuStack;
        menu.ShowScreen(CapstoneSubmenuType.Compendium).GetNode<NButton>("%RunHistoryButton").ForceClick();
        await Delay(2);
        bar = menu.Stack.GetSubmenuType<NRunHistory>().GetNode<RunComparisonScreen.HistoryBar>("RunLibrary");
        bar.ChildEnteredTree += UseEmbeddedDialog;
        Drop(path);
        await Delay(.6);
        Check(RunBundle.Names().Count() == 2, "a drop opens a new run from the in-run Compendium");
        await SelectFile(bar.GetNode<Button>("ImportRun"), FileDialog.FileModeEnum.OpenFile, path);
        menu.Stack.Pop();
        menu.Stack.Pop();
        await Delay(.5);
        (partner, _) = await OpenRouteSettings();
        CompareToggle(partner).ForceToggleTick();
        partner.EmitSignal(Button.SignalName.Pressed);
        Check(Imported(partner) && partner.Rows.GetChildCount() == 1 && LiveMapComparison.ActivePartner?.History.Seed == seed,
            "a late import enables Compare without a reload and reimporting does not duplicate it");
    }
}
