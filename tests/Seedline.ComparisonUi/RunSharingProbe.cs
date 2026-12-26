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
        var transfer = bar.GetNode<Button>("TransferRun");
        var path = Path.Combine(root, "shared.seedline");
        // Exercise the buttons and selection callbacks without opening a system dialog on the private desktop.
        static void UseEmbeddedDialog(Node child)
        {
            if (child is FileDialog dialog) dialog.UseNativeDialog = false;
        }
        bar.ChildEnteredTree += UseEmbeddedDialog;
        async Task SelectFile(FileDialog.FileModeEnum mode)
        {
            Click(transfer.GetGlobalRect().GetCenter());
            await Delay(.25);
            var dialog = bar.GetChildren().OfType<FileDialog>().Single();
            Check(dialog.FileMode == mode && dialog.Filters.SequenceEqual(["*.seedline"]), $"run dialog for {mode}");
            dialog.Hide();
            dialog.EmitSignal(FileDialog.SignalName.FileSelected, path);
            Move(new(20, 20));
            await Delay(.6);
        }

        await Screenshot("sharing-personal");
        await SelectFile(FileDialog.FileModeEnum.SaveFile);
        await WaitForDraw("run export", () => NModalContainer.Instance?.OpenModal != null);
        Check(File.Exists(path) && !RunBundle.Names().Any(), "exporting does not import the run");
        await Screenshot("sharing-exported");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.5);
        Click(bar.GetNode<Button>("ImportedRuns").GetGlobalRect().GetCenter());
        await Screenshot("sharing-empty");
        Check(!history.GetNode<Control>("ScreenContents").Visible && !history.GetNode<Control>("ReplaySeedlineRun").Visible,
            "the empty library has no stale personal actions");
        var original = File.ReadAllBytes(path);
        File.WriteAllBytes(path, original[..^1]);
        await SelectFile(FileDialog.FileModeEnum.OpenFile);
        Check(NModalContainer.Instance?.OpenModal != null && !RunBundle.Names().Any(), "a truncated share is rejected without adding an import");
        await Screenshot("sharing-invalid");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.5);
        File.WriteAllBytes(path, original);
        await SelectFile(FileDialog.FileModeEnum.OpenFile);
        var source = HistoryLibrary.Current.Files(HistorySource.Imported).Single();
        Check(bar.Source == HistorySource.Imported && saves.GetAllRunHistoryNames().SequenceEqual(files) &&
            saves.Progress.GetTotalNumberOfRuns() == count, "the shared run opens without changing personal histories or statistics");
        await Screenshot("sharing-imported");
        history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
        var screen = history.GetNode<Control>("SeedlineComparison");
        await WaitForComparison(screen);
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
        Check(bar.Source == HistorySource.Personal && !transfer.Disabled, "the personal list supports export again");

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
        transfer = bar.GetNode<Button>("TransferRun");
        await SelectFile(FileDialog.FileModeEnum.OpenFile);
        await SelectFile(FileDialog.FileModeEnum.OpenFile);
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
