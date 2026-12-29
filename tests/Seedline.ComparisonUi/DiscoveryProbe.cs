using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using Seedline;

public static partial class Probe
{
    private static async Task CheckInventoryOverflow()
    {
        var history = NGame.Instance!.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        AttachCaptureViewport(history);
        await Delay(.3);
        Click(history.GetNode<NConfirmButton>("CompareSeedlineRuns").GetGlobalRect().GetCenter());
        var screen = history.GetNode<Control>("SeedlineComparison");
        var work = screen.GetNode<RunComparisonScreen.ViewWork>("ComparisonWork");
        var clock = Stopwatch.StartNew();
        GridContainer? slots;
        while ((slots = screen.FindChild("RelicSlots1", true, false) as GridContainer) == null || slots.GetChildCount() == 0)
        {
            if (clock.Elapsed.TotalSeconds > 60) throw new TimeoutException("Oversized inventory did not start");
            await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        Check(work.Building && slots.GetChildCount() < 500, "the oversized relic grid yields before all slots enter the tree");
        var entry = (Control)screen.FindChild("SharedMap_0_0", true, false)!;
        Click(entry.GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        Check(screen.FindChild("InventoryFloor", true, false) is Button { Text: "1" } &&
            screen.FindChild("RelicSlots1", true, false) is GridContainer floor && floor.GetChildCount() < 500,
            "a floor click replaces the unfinished final grid without publishing stale slots");
        Click(entry.GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        Check(screen.FindChild("RelicSlots1", true, false) is GridContainer full && full.GetChildCount() >= 500,
            "the large final inventory finishes after cancellation");
        clock.Restart();
        Click(entry.GetGlobalRect().GetCenter());
        var input = clock.Elapsed.TotalMilliseconds;
        double previous = 0, worst = 0;
        do
        {
            await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var now = clock.Elapsed.TotalMilliseconds;
            worst = Math.Max(worst, now - previous);
            previous = now;
            if (now > 60000) throw new TimeoutException("Replacing the complete oversized grid");
        } while (ComparisonPending(screen));
        Check(screen.FindChild("InventoryFloor", true, false) is Button { Text: "1" },
            $"replacing a complete oversized grid: input {input:F2} ms, complete draw {previous:F2} ms, worst frame {worst:F2} ms");
        await Finish(history);
    }

    // A single click waits for a possible double-click before it schedules inventory work.
    private static bool ComparisonPending(Control screen)
    {
        var work = screen.GetNode<RunComparisonScreen.ViewWork>("ComparisonWork");
        return work.Building || !work.IsStopped() || !screen.GetNode<Godot.Timer>("RoomClick").IsStopped();
    }

    private static async Task WaitForComparison(Control screen, Action? afterFrame = null)
    {
        var elapsed = Stopwatch.StartNew();
        SignalAwaiter NextFrame() => ManualInspection ? Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame)
            : Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        do
        {
            await NextFrame();
            afterFrame?.Invoke();
            if (elapsed.Elapsed.TotalSeconds > 60) throw new TimeoutException("Comparison did not settle");
        } while (ComparisonPending(screen) || ((Label)screen.FindChild("HistorySearch", true, false)!).Visible);
        await NextFrame();
        afterFrame?.Invoke();
    }

    private static async Task CheckDiscovery(string scenario, int fileCount)
    {
        var small = scenario is "discovery-small" or "discovery-same-start" or "discovery-backup";
        var legacy = scenario == "discovery-legacy";
        var fallback = scenario == "discovery-picker-fallback";
        var dense = scenario == "discovery-dense";
        var interrupt = scenario == "discovery-interrupt";
        var none = scenario == "discovery-none";
        Check(fileCount == (small ? 2 : legacy ? 3 : fallback ? 4 : dense ? 24 : 1000), "discovery profile size");
        var history = NGame.Instance!.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        AttachCaptureViewport(history);
        await Delay(.3);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        var firstRead = HistoryReads();
        var clock = new Stopwatch();
        double previous = 0, longest = 0, worstAcrossOpens = 0;
        async Task Draw()
        {
            await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var now = clock.Elapsed.TotalMilliseconds;
            longest = Math.Max(longest, now - previous);
            worstAcrossOpens = Math.Max(worstAcrossOpens, longest);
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
            HistoryReads() == firstRead, $"first frame has Back before other reads ({clock.Elapsed.TotalMilliseconds:F0} ms, bounds={back.GetGlobalRect()}, enabled={back.IsEnabled}, reads={HistoryReads() - firstRead})");
        if (scenario == "discovery-small" || dense)
        {
            var newest = dense ? "1796503054.run" : "1796503033.run";
            var path = Directory.GetFiles(root, newest, SearchOption.AllDirectories).Single();
            using (File.Open(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
                await WaitForComparison(screen);
            var fallbackId = ((RunPicker)screen.FindChild("RightRun", true, false)!).Selected;
            Check((dense ? fallbackId >= 0 : fallbackId == -1) && HistoryReads(newest) == 0,
                "an unreadable match leaves an older partner or single-run inspection");
            Click(back.GetGlobalRect().GetCenter());
            await Delay(.3);
            var reads = HistoryReads();
            screen = Open();
            await Measure("recovered open");
            var recovered = ((RunPicker)screen.FindChild("RightRun", true, false)!).Selected;
            Check(recovered >= 0 && recovered != fallbackId && HistoryReads(newest) == 1 && HistoryReads() == reads + 1,
                "reopening retries only the unreadable history and prefers it over the previous result");
        }
        if (interrupt)
        {
            // Interrupt after the failed read, before the distant partner. A resumed cursor would skip the retry.
            const string neighbor = "1796503235.run";
            var path = Directory.GetFiles(root, neighbor, SearchOption.AllDirectories).Single();
            using (File.Open(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
            {
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    if (attempt == 2) screen = Open();
                    while (screen.FindChild("CardSlots0", true, false) is not GridContainer cards ||
                        cards.GetChildCount() == 0) await Draw();
                    Check(!screen.GetNode<Godot.Timer>("ComparisonWork").IsStopped() && HistoryReads() == firstRead &&
                        HistoryReads(neighbor, failed: true) == attempt, "each interrupted scan tries the unreadable neighbor before Back");
                    Click(screen.GetNode<NBackButton>("CloseComparison").GetGlobalRect().GetCenter());
                    await Delay(.3);
                    Check(!history.HasNode("SeedlineComparison") && HistoryReads() == firstRead, "Back stops further history loads");
                }
            }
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
            // The picker takes navigation away from the pending single click.
            while (!screen.GetNode<Godot.Timer>("RoomClick").IsStopped()) await Draw();
            var secondary = (RunPicker)screen.FindChild("RightRun", true, false)!;
            Click(secondary.GetGlobalRect().GetCenter());
            do { await Draw(); } while (!screen.GetNode<Godot.Timer>("ComparisonWork").IsStopped());
            Check(secondary.Menu.Visible && secondary.Selected == -1 && secondary.Rows.GetChildCount() == 2,
                "the open picker stays on Single run and lists only the late compatible partner");
            Click(secondary.Rows.GetChild<Button>(0).GetGlobalRect().GetCenter());
            await Draw();
            Check(!secondary.Menu.Visible && secondary.Selected == -1, "explicit Single run closes the partial picker");
            while (ComparisonPending(screen)) await Draw();
            Check(screen.FindChild("InventoryFloor", true, false) is Button { Text: "2" } &&
                screen.FindChild("CardSlots0", true, false) is GridContainer entry && entry.GetChildCount() == 0 &&
                Descendants(screen).OfType<Label>().Any(l => l.Text == NoticeText.Comparison("Entry not recorded")),
                "the selected floor finishes with its missing-entry note and no stale final cards");
            Click(screen.GetNode<NBackButton>("CloseComparison").GetGlobalRect().GetCenter());
            await Delay(.35);
            screen = Open();
        }

        async Task Measure(string visit)
        {
            var search = (Label)screen.FindChild("HistorySearch", true, false)!;
            var partner = (RunPicker)screen.FindChild("RightRun", true, false)!;
            var work = screen.GetNode<RunComparisonScreen.ViewWork>("ComparisonWork");
            var routes = (Control)screen.FindChild("FrozenRoutes", true, false)!;
            double? firstRoute = null, inventoryReady = null;
            double? firstNotice = null, partnerAt = null;
            do
            {
                await Draw();
                if (search.Visible) firstNotice ??= previous;
                if (partner.Selected >= 0) partnerAt ??= previous;
                if (firstRoute == null && routes.FindChild("RouteAct0", true, false) != null)
                    firstRoute = previous;
                if (work.Building) inventoryReady = null;
                else if (firstRoute != null) inventoryReady ??= previous;
            } while (search.Visible || !work.IsStopped());
            await Draw();
            await Draw();
            Check(firstNotice == null || firstNotice >= 1000, $"{visit}: no search notice in the first second");
            if (scenario == "discovery-late" && visit == "open" && partnerAt - firstRoute > 1100)
                Check(firstNotice != null && !search.Visible, "a long search shows the notice and clears it on completion");
            Check((partner.Selected < 0) == none, none ? "no match leaves single-run inspection" : "newest eligible partner selected");
            Check(firstRoute != null && inventoryReady != null && screen.FindChild("CardSlots0", true, false) is GridContainer deck && deck.GetChildCount() > 0,
                $"{visit}: partner {(partnerAt is { } time ? $"{time:F0} ms" : "none")}, first route {firstRoute:F0} ms, inventory {inventoryReady:F0} ms, settled {previous:F0} ms, worst frame {longest:F0} ms");
        }
        if (scenario != "discovery-small" && !dense) await Measure("open");
        var cachedReads = HistoryReads();
        if (scenario is "discovery-late" or "discovery-none" or "discovery-legacy" or "discovery-dense")
        {
            var loads = cachedReads - firstRead;
            Check(loads == (none ? 0 : dense ? 3 : legacy ? 2 : 1), $"only plausible partners and legacy files need native loading ({loads})");
        }
        Click(screen.GetNode<NBackButton>("CloseComparison").GetGlobalRect().GetCenter());
        await Delay(.3);
        screen = Open();
        Check(!((Label)screen.FindChild("HistorySearch", true, false)!).Visible,
            "cached reopen does not announce a history search");
        await Measure("cached reopen");
        Check(HistoryReads() == cachedReads, "cached reopen needs no native history loads");
        // Leave headroom for host variance, but reject the old synchronous build on these fixtures.
        var ceiling = small || scenario == "discovery-early" ? 180 : 2000;
        Check(worstAcrossOpens < ceiling, $"worst frame across opens {worstAcrossOpens:F0} ms (limit {ceiling} ms)");
        if (scenario is "discovery-sparse" or "discovery-early" || dense || fallback)
        {
            var partner = (RunPicker)screen.FindChild("RightRun", true, false)!;
            var timer = Stopwatch.StartNew();
            Click(partner.GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            Check(partner.Menu.Visible && partner.Rows.GetChildCount() == (dense ? 22 : fallback ? 3 : 2) &&
                partner.Rows.GetChild<Button>(0).AccessibilityName == NoticeText.Comparison("Single run") &&
                partner.Rows.GetChild<Button>(1).FindChild("SelectionDot", true, false) is TextureRect { Texture: not null },
                $"right menu lists eligible runs with the newest selected in {timer.ElapsedMilliseconds} ms");
            var loads = HistoryReads() - cachedReads;
            if (scenario == "discovery-early")
                Check(loads == 0, $"right picker skips all 998 unmarked histories ({loads} native loads)");
            else if (fallback)
                Check(loads == 2, $"right picker recovers the matching backup and checks the older schema natively ({loads} loads)");
            else if (dense)
            {
                Check(loads == 19, $"right picker loads only unseen matching seeds ({loads} native loads)");
                partner.Menu.Hide();
                var primary = (RunPicker)screen.FindChild("LeftRun", true, false)!;
                Click(primary.GetGlobalRect().GetCenter());
                await WaitForComparison(screen);
                primary.Rows.GetNode<Button>("ShowMore").EmitSignal(Button.SignalName.Pressed);
                await WaitForComparison(screen);
                Check(primary.Rows.GetChildCount() == 24 && HistoryReads() == cachedReads + loads + 1,
                    "the left picker loads the skipped seed on its second page");
                primary.Rows.GetChild<Button>(22).EmitSignal(Button.SignalName.Pressed);
                await WaitForComparison(screen);
                Check(partner.Selected < 0 && Descendants(screen).OfType<Label>().Any(l => l.Text == "OTHERHISTORY"),
                    "the skipped run remains selectable for single-run inspection");
            }
            else CheckPickerRows(partner, 1);
        }
        if (scenario == "discovery-late")
        {
            var primary = (RunPicker)screen.FindChild("LeftRun", true, false)!;
            var timer = Stopwatch.StartNew();
            Click(primary.GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            var more = primary.Rows.GetNode<Button>("ShowMore");
            var first = primary.Rows.GetChild<Button>(0);
            Check(primary.Rows.GetChildCount() == 21 && more.GetIndex() == 20 && more.Text == NoticeText.Comparison("Show more"),
                $"left menu shows 20 inspectable runs followed by Show more in {timer.ElapsedMilliseconds} ms");
            primary.Scroll.EnsureControlVisible(more);
            await Draw();
            await Screenshot("primary-picker-page");
            int scroll = primary.Scroll.ScrollVertical;
            Click(more.GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            Check(scroll > 0 && primary.Scroll.ScrollVertical == scroll && more.GetIndex() == 40,
                "Show more appends the next 20 without moving the viewport");
            var loaded = primary.Rows.GetChildren().ToArray();
            var loadedNeedsYear = loaded.OfType<Button>().Where(row => row != more).Any(row =>
                RunFormat.NeedsYear(DateTime.ParseExact(row.AccessibilityName[..10], "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture), DateTime.Today));
            Check(first.GetChild(0).GetNode<Label>("RunDate/Year").Visible == loadedNeedsYear,
                "only loaded runs determine year visibility");
            var reads = HistoryReads();
            primary.Menu.Hide();
            Click(((Button)screen.FindChild("SwapRuns", true, false)!).GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            Click(primary.GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            Check(primary.Rows.GetChildren().SequenceEqual(loaded) && primary.Scroll.ScrollVertical == scroll && HistoryReads() == reads,
                "reopening reuses the same rows and scroll position without reading or loading another page");
            Check(first.Disabled && primary.Rows.GetChildren().SelectMany(Descendants).OfType<TextureRect>()
                    .Where(t => t.Name == "SelectionDot").All(t => t.Texture == null),
                "swapping to a primary outside the loaded pages updates the opposite row without loading its page");
            more.EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(screen);
            Check(primary.Rows.GetChildCount() == 42 && !primary.Rows.HasNode("ShowMore") &&
                first.GetChild(0).GetNode<Label>("RunDate/Year").Visible,
                "the last page adds the old run, reveals years, and removes Show more");
        }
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
