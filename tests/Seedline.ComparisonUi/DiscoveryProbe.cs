using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using Seedline;

public static partial class Probe
{
    private static async Task CheckDiscovery(string scenario, int fileCount)
    {
        var small = scenario is "discovery-small" or "discovery-same-start";
        var interrupt = scenario == "discovery-interrupt";
        var late = interrupt || scenario == "discovery-late";
        var none = scenario == "discovery-none";
        Check(fileCount == (small ? 2 : 1000), "discovery profile size");
        var history = NGame.Instance!.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        AttachCaptureViewport(history);
        await Delay(.3);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        var firstRead = HistoryReads();
        var clock = new Stopwatch();
        double previous = 0, longest = 0;
        async Task Draw()
        {
            await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var now = clock.Elapsed.TotalMilliseconds;
            longest = Math.Max(longest, now - previous);
            previous = now;
            if (now > 60000) throw new TimeoutException("Discovery did not finish");
        }
        Control Open()
        {
            previous = longest = 0;
            clock.Restart();
            Click(inspect.GetGlobalRect().GetCenter());
            return history.GetNode<Control>("SeedlineComparison");
        }
        var screen = Open();
        var back = screen.GetNodeOrNull<NBackButton>("CloseComparison");
        await Draw();
        back ??= screen.GetNode<NBackButton>("CloseComparison");
        Check(back.IsVisibleInTree() && back.GetGlobalRect().Intersects(screen.GetViewportRect()) && back.IsEnabled &&
            HistoryReads() == firstRead, $"first frame has Back before other reads ({clock.Elapsed.TotalMilliseconds:F0} ms, bounds={back.GetGlobalRect()}, enabled={back.IsEnabled}, reads={HistoryReads()-firstRead})");
        if (interrupt)
        {
            // Interrupt a long stretch of non-Seedline files, then inspect a different history.
            for (var i = 0; i < 12; i++) await Draw();
            var pausedAt = HistoryReads();
            Check(pausedAt > firstRead && pausedAt < firstRead + 997, "Back is available during a partial scan");
            Click(back.GetGlobalRect().GetCenter());
            await Delay(.3);
            Check(!history.HasNode("SeedlineComparison") && HistoryReads() == pausedAt, "Back stops further file reads");
            history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
            await Delay(.35);
            screen = Open();
            for (var i = 0; i < 8; i++) await Draw();
            var primary = (RunPicker)screen.FindChild("LeftRun", true, false)!;
            Check(primary.Selected != 0, "reopened inspection belongs to the newly selected history");
            Click(screen.GetNode<NBackButton>("CloseComparison").GetGlobalRect().GetCenter());
            await Delay(.35);
            history.GetNode<NRunHistoryArrowButton>("RightArrow").ForceClick();
            await Delay(.35);
            screen = Open();
            var room = screen.FindChild("MapHover0_0_1", true, false) as Control;
            while (room == null)
            {
                await Draw();
                room = screen.FindChild("MapHover0_0_1", true, false) as Control;
            }
            await Draw();
            Click(room!.GetGlobalRect().GetCenter());
            var floor = screen.FindChild("InventoryFloor", true, false);
            var secondary = (RunPicker)screen.FindChild("RightRun", true, false)!;
            Click(secondary.GetGlobalRect().GetCenter());
            while (secondary.Rows.GetChildCount() < 4) await Draw();
            Check(secondary.Menu.Visible && secondary.Selected == -1 && floor != null &&
                screen.FindChild("InventoryFloor", true, false) == floor, "discovering the late compatible partner preserves the selected floor and open picker");
            Click(secondary.Rows.GetChild<Button>(0).GetGlobalRect().GetCenter());
            await Draw();
            Check(!secondary.Menu.Visible && secondary.Selected == -1, "explicit Single run closes the partial picker");
            Click(screen.GetNode<NBackButton>("CloseComparison").GetGlobalRect().GetCenter());
            await Delay(.35);
            screen = Open();
        }

        var search = (Label)screen.FindChild("HistorySearch", true, false)!;
        var partner = (RunPicker)screen.FindChild("RightRun", true, false)!;
        while (search.Visible) await Draw();
        Check((partner.Selected < 0) == none, none ? "no match leaves single-run inspection" : "newest eligible partner selected");
        if (late || none)
        {
            var reads = HistoryReads() - firstRead;
            Check(reads == fileCount - 1 + (interrupt ? 2 : 0), $"scan reads each file once plus native history browsing ({reads})");
        }
        Check(longest < 2000, $"worst frame {longest:F0} ms through settled view ({clock.Elapsed.TotalMilliseconds:F0} ms total)");
        Write("passed");
        Tree.Quit();
    }

    private static async Task CheckAppendedSelection(Control screen)
    {
        var picker = new RunPicker { Size = new(450, 40) };
        screen.AddChild(picker);
        screen.AddChild(picker.Menu);
        picker.Select(24);
        foreach (var scrollFirst in new[] { false, true })
        {
            for (var i = 0; i < 12; i++) picker.AddOption(i, $"Run {i}", false, Colors.White);
            picker.OpenMenu(160);
            await Delay(.1);
            if (scrollFirst) picker.Scroll.ScrollVertical = 60;
            for (var i = 12; i <= 24; i++) picker.AddOption(i, $"Run {i}", false, Colors.White);
            picker.OpenMenu(160);
            await Delay(.15);
            var active = picker.Rows.GetChild<Button>(24);
            var visible = picker.Scroll.GetGlobalRect().Intersects(active.GetGlobalRect());
            if (scrollFirst)
                Check(!visible && picker.Scroll.ScrollVertical == 60, "appending the selected row preserves the player's scroll position");
            else
                Check(visible, "late selected row revealed after layout");
            picker.Menu.Hide();
        }
        picker.Menu.QueueFree();
        picker.QueueFree();
    }
}
