using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private static async Task CheckRunEnd(string scenario, bool manual)
    {
        SaveManager.Instance.SetFtuesEnabled(false);
        // Older than the other matching history, so normal history auto-pairing would choose wrong.
        var partner = SaveManager.Instance.LoadRunHistory("1796503033.run").SaveData!;
        await HistoryReplay.Start(partner);
        if (scenario == "run-end-disabled")
        {
            var (picker, _) = await OpenRouteSettings();
            CompareToggle(picker).ForceToggleTick();
        }
        NMapScreen.Instance!.Close(false);
        var manager = RunManager.Instance;
        var run = manager.DebugOnlyGetState()!;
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
        result!.GetNode<NGameOverContinueButton>("%ContinueButton").ForceClick();
        var back = result.GetNode<NReturnToMainMenuButton>("%MainMenuButton");
        for (int i = 0; i < 160 && !back.Visible; i++) await Delay(.1);
        await Delay(.7);
        Check(back.IsVisibleInTree(), "result summary ready to leave");
        var entry = result.FindChild("CompareSeedlineRuns", true, false) as NGameOverContinueButton;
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
            Check(right.Text == RunComparisonScreen.FormatDate(partner) && !right.Menu.Visible,
                "comparison opens on the live partner rather than the newest match");
            Check(runHud.All(control => !control.IsVisibleInTree()), "live HUD is hidden in the comparison");
            if (manual)
            {
                File.WriteAllText(Path.Combine(root, "inspection.ready"), "Run-end comparison with live HUD hidden.");
                return;
            }
            await Screenshot(scenario + "-comparison");
            var close = screen.GetNode<NBackButton>("CloseComparison");
            Click(close.GetGlobalRect().GetCenter());
            await Delay(.3);
            Check(!result.HasNode("SeedlineComparison") && entry.IsVisibleInTree() && back.IsEnabled,
                "Back returns to the same result summary");
            Check(runHud.Select(control => control.Visible).SequenceEqual(resultVisibility),
                "Back restores the result screen's HUD visibility");
        }
        Write("passed");
        Tree.Quit();
    }
}
