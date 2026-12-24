using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Seedline;
using SavedRun = Seedline.RunComparisonScreen.SavedRun;

public static partial class Probe
{
    // The visible date omits seconds. Compare the accessible label as well.
    private static string RunEndLabel(SavedRun run) =>
        RunPickerRows.AccessibleName(RunComparisonScreen.FormatDate(run.History), run);

    private static bool ShowsRunEndPartner(RunPicker picker, SavedRun partner) =>
        picker.Text == RunComparisonScreen.FormatDate(partner.History) &&
        picker.AccessibilityName == RunEndLabel(partner);

    private static async Task CheckRunEnd(string scenario, bool manual)
    {
        var saves = SaveManager.Instance;
        saves.SetFtuesEnabled(false);
        // Replay the older history so choosing the newest match would be wrong.
        var originals = saves.GetAllRunHistoryNames().Order(StringComparer.Ordinal)
            .Select(name => new SavedRun(saves.LoadRunHistory(name).SaveData!, HistoryFile.Personal(name))).ToArray();
        var partner = originals[0];
        if (!manual && scenario is "run-end-victory" or "run-end-defeat")
        {
            Check(originals.All(run => RunComparisonScreen.CanCompare(run.History)) &&
                RunComparisonData.Problems(partner.Setup, originals[1].Setup).Length == 0,
                $"{scenario} needs a newer eligible match for the replay source");
            Check(RunEndLabel(partner) != RunEndLabel(originals[1]),
                $"{scenario} needs distinguishable partner labels");
        }
        saves.Progress.WongoPoints = 1968;
        await HistoryReplay.Start(partner);
        if (scenario == "run-end-disabled")
        {
            var (picker, _) = await OpenRouteSettings();
            CompareToggle(picker).ForceToggleTick();
        }
        NMapScreen.Instance!.Close(false);
        var manager = RunManager.Instance;
        var run = manager.DebugOnlyGetState()!;
        Check(run.Players[0].UnlockState.WongoPoints == 1968 && run.Players[0].ExtraFields.WongoPoints == 0,
            "Play Again carries the current profile's Wongo points and starts with zero earned");
        if (scenario != "run-end-floor-one")
            await manager.EnterMapCoord(run.Map.StartingMapPoint.Children.First().coord);
        if (scenario == "run-end-defeat") await CreatureCmd.Kill(run.Players[0].Creature);
        else await manager.WinRun();

        NGameOverScreen? result = null;
        for (int i = 0; i < 120; i++)
        {
            result = Descendants(Tree.Root).OfType<NGameOverScreen>().SingleOrDefault();
            if (result?.GetNode<NGameOverContinueButton>("%ContinueButton").IsEnabled == true) break;
            await Delay(.1);
        }
        Check(result != null && manager.History?.Win == (scenario != "run-end-defeat"), "expected native run result");
        Check(SaveManager.Instance.Progress.WongoPoints == 1968, "ending a replay without a purchase preserves the Wongo balance");
        result!.GetNode<NGameOverContinueButton>("%ContinueButton").ForceClick();
        var back = result.GetNode<NReturnToMainMenuButton>("%MainMenuButton");
        for (int i = 0; i < 160 && !back.Visible; i++) await Delay(.1);
        await Delay(.7);
        Check(back.IsVisibleInTree(), "result summary ready to leave");
        var entry = result.FindChild("CompareSeedlineRuns", true, false) as NGameOverContinueButton;
        if (scenario == "run-end-floor-one")
        {
            Check(manager.History!.MapPointHistory.Sum(act => act.Count) == 1 && entry == null,
                "ending the compared run on floor 1 offers no Compare button");
            await CheckFloorOneHistory(manager.History, originals, manual);
            return;
        }
        if (scenario == "run-end-disabled")
            Check(entry == null, "no result entry after turning Compare off");
        else
        {
            Check(entry?.IsVisibleInTree() == true && back.GetGlobalRect().End.X <= entry.GetGlobalRect().Position.X &&
                result.GetViewportRect().Encloses(entry.GetGlobalRect()), "Compare fits beside the native return button");
            var hud = NRun.Instance!.GlobalUi;
            Control[] runHud = [hud.TopBar, hud.RelicInventory, hud.DebugInfo];
            var resultVisibility = runHud.Select(control => control.Visible).ToArray();
            if (!manual) await Screenshot(scenario);
            if (manual) entry!.ForceClick();
            else Click(entry!.GetGlobalRect().GetCenter());
            var screen = result.GetNode<Control>("SeedlineComparison");
            await WaitForComparison(screen);
            var right = Descendants(screen).OfType<RunPicker>().Single(p => p.Name == "RightRun");
            Check(ShowsRunEndPartner(right, partner) && !right.Menu.Visible,
                "comparison opens on the live partner rather than the newest match");
            Check(runHud.All(control => !control.IsVisibleInTree()), "live HUD is hidden in the comparison");
            if (manual)
            {
                File.WriteAllText(Path.Combine(root, "inspection.ready"), "Run-end comparison with live HUD hidden.");
                return;
            }
            await Screenshot(scenario + "-comparison");
            if (scenario == "run-end-victory")
            {
                var discovered = SaveManager.Instance.Progress.DiscoveredCards.ToHashSet();
                var unseen = Descendants(screen).OfType<ComparisonCardRow>().First(c =>
                    c.Name.ToString().StartsWith("Card1_") && !discovered.Contains(c.CardId));
                ((ScrollContainer)screen.FindChild("ComparisonScroll", true, false)!).EnsureControlVisible(unseen);
                await Delay(.5);
                await Hover(unseen, "run-end-partner-card");
                CheckInventoryTip(unseen);
                Check(discovered.SetEquals(SaveManager.Instance.Progress.DiscoveredCards),
                    $"previewing {unseen.CardId} in the other run leaves the active profile's discoveries unchanged");
            }
            var oldBack = Descendants(screen).OfType<ComparisonCardRow>().First().GetChild<TextureRect>(0).Texture;
            var close = screen.GetNode<NBackButton>("CloseComparison");
            Click(close.GetGlobalRect().GetCenter());
            await Delay(.3);
            Check(!result.HasNode("SeedlineComparison") && entry.IsVisibleInTree() && back.IsEnabled,
                "Back returns to the same result summary");
            Check(runHud.Select(control => control.Visible).SequenceEqual(resultVisibility),
                "Back restores the result screen's HUD visibility");
            if (scenario == "run-end-victory")
            {
                var game = NGame.Instance!;
                await game.ReturnToMainMenuAfterRun();
                while (game.Transition.InTransition) await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Check(!GodotObject.IsInstanceValid(oldBack), "returning to the main menu evicts the used comparison card texture");
                var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
                await Delay(2);
                history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
                var reopened = history.GetNode<Control>("SeedlineComparison");
                await WaitForComparison(reopened);
                var backs = Descendants(reopened).OfType<ComparisonCardRow>().Select(c => c.GetChild<TextureRect>(0)).ToArray();
                Check(backs.Length > 0 && backs.All(b => GodotObject.IsInstanceValid(b.Texture) &&
                    GodotObject.IsInstanceValid(b.Material) && b.Texture.GetWidth() > 0),
                    "reopened comparison draws card faces with live textures and frame materials");
            }
        }
    }

    private static async Task CheckFloorOneHistory(RunHistory source, SavedRun[] originals, bool manual)
    {
        var game = NGame.Instance!;
        await game.ReturnToMainMenuAfterRun();
        while (game.Transition.InTransition) await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        Check(!inspect.IsVisibleInTree() && !inspect.IsEnabled && replay.IsVisibleInTree() && replay.IsEnabled,
            "floor-1 history keeps Play again without Inspect / compare");
        if (!manual)
        {
            await Screenshot("floor-one-history");
            await CheckFloorOneHistoryPickers(history, inspect, source, originals[0]);
            Click(replay.GetGlobalRect().GetCenter());
        }
        else replay.ForceClick();
        await Delay(.4);
        ReplayChooser().YesButton.ForceClick();

        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while ((NMapScreen.Instance == null || RunManager.Instance.DebugOnlyGetState()?.CurrentRoom == null ||
            game.Transition.InTransition) && timeout.Elapsed.TotalSeconds < 45)
            await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        var run = RunManager.Instance.DebugOnlyGetState()!;
        Check(run.IsCustomGame && RunCheckpoints.Require(run).ExplicitSeed && run.Rng.StringSeed == source.Seed,
            "Play again starts the original seed under seeded-run progression rules");
        var (picker, _) = await OpenRouteSettings();
        var runId = RunCheckpoints.Require(run).RunId;
        Check(LiveMapComparison.ActivePartner == null && !CompareToggle(picker).IsTicked && !picker.Visible &&
            LiveMapPreference.Read(runId) == null, "floor-1 replay starts without a partner or a pinned source");
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Replayed floor-1 seed with Compare off.");
            return;
        }
        await Screenshot("floor-one-replay");

        // Older versions could save the floor-1 record as both the selected partner and replay source.
        await game.ReturnToMainMenu();
        var stale = HistoryId.From(source.StartTime);
        new LiveMapPreference(runId, stale, stale, false).Write();
        await ContinueSavedRun();
        (picker, _) = await OpenRouteSettings();
        Check(LiveMapComparison.ActivePartner == null && !CompareToggle(picker).IsTicked,
            "Continue does not restore an ineligible partner");
        CompareToggle(picker).ForceToggleTick();
        picker.EmitSignal(Button.SignalName.Pressed);
        Check(picker.Rows.GetChildCount() == 2 && LiveMapPreference.Read(runId)?.ReplaySource == null,
            "enabling Compare offers both eligible partners without re-pinning the floor-1 source");
        var eligible = originals.Select(run => run.HistoryId).ToHashSet();
        foreach (var i in new[] { 0, 1 })
        {
            picker.Choose(i);
            Check(LiveMapComparison.ActivePartner?.HistoryId is { } id && eligible.Remove(id),
                "both original histories can be selected as distinct live partners");
        }
    }

    private static async Task CheckFloorOneHistoryPickers(NRunHistory history, NConfirmButton inspect, RunHistory source, SavedRun older)
    {
        history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
        await Delay(.5);
        inspect.ForceClick();
        var screen = history.GetNode<Control>("SeedlineComparison");
        await WaitForComparison(screen);
        var right = (RunPicker)screen.FindChild("RightRun", true, false)!;
        Check(ShowsRunEndPartner(right, older), "auto-pair skips the newest floor-1 match");
        var excluded = $"{RunComparisonScreen.FormatDate(source, showYear: true)}:{RunComparisonScreen.LocalStart(source):ss}";
        foreach (var picker in Descendants(screen).OfType<RunPicker>())
        {
            picker.EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(screen);
            Check(picker.Rows.GetChildCount() == 2 && !picker.Rows.GetChildren().Cast<Button>().Any(row =>
                row.AccessibilityName.StartsWith(excluded, StringComparison.Ordinal)),
                $"{picker.Name} excludes the floor-1 record");
            picker.Menu.Hide();
        }
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.3);
        history.GetNode<NRunHistoryArrowButton>("RightArrow").ForceClick();
        await Delay(.5);
    }
}
