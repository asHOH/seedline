using System.Diagnostics;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using Seedline;

public static partial class Probe
{
    private static long comparisonCallbackTicks;
    private static long inventorySetupTicks, inventoryTicks;
    private static long projectionTicks;
    private static void BeforeDiscover(out long __state) => __state = Stopwatch.GetTimestamp();
    private static void AfterDiscover(long __state) => comparisonCallbackTicks += Stopwatch.GetTimestamp() - __state;
    private static void AfterProjection(long __state) => projectionTicks += Stopwatch.GetTimestamp() - __state;

    private static void TimeInventory(RunComparisonScreen.SavedRun? b, ref System.Collections.IEnumerator __result)
    {
        // BuildInventory yields after its view, then after each side's relic and card setup.
        __result = TimeInventorySteps(__result, b == null ? 3 : 5);
    }

    private static System.Collections.IEnumerator TimeInventorySteps(System.Collections.IEnumerator work, int setupSteps)
    {
        for (int step = 0; ; step++)
        {
            var start = Stopwatch.GetTimestamp();
            var more = work.MoveNext();
            long elapsed = Stopwatch.GetTimestamp() - start;
            inventoryTicks += elapsed;
            if (step < setupSteps) inventorySetupTicks += elapsed;
            if (!more) yield break;
            yield return work.Current;
        }
    }

    private static async Task CheckComparisonTiming(string[] files, bool entries)
    {
        var runs = files.Order(StringComparer.Ordinal).Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        var history = NGame.Instance!.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        AttachCaptureViewport(history);
        await Delay(.3);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        Control Screen() => history.GetNode<Control>("SeedlineComparison");
        Control Named(string name) => (Control)Screen().FindChild(name, true, false)!;
        void Press(Control node) => Click(node.GetGlobalRect().GetCenter());
        var patch = new Harmony("Seedline.Checks.ComparisonTiming");
        var discover = AccessTools.Method(typeof(RunComparisonScreen), "Discover");
        var build = AccessTools.Method(typeof(RunComparisonScreen), "BuildInventory");
        patch.Patch(discover, new HarmonyMethod(typeof(Probe), nameof(BeforeDiscover)), new HarmonyMethod(typeof(Probe), nameof(AfterDiscover)));
        patch.Patch(build, postfix: new HarmonyMethod(typeof(Probe), nameof(TimeInventory)));
        patch.Patch(AccessTools.Method(typeof(RunComparisonScreen.SavedRun), "DisplayHistory"),
            new HarmonyMethod(typeof(Probe), nameof(BeforeDiscover)), new HarmonyMethod(typeof(Probe), nameof(AfterProjection)));
        try
        {
            async Task Measure(string name, Action action)
            {
                // Start on the same frame boundary for every action. Stop on the first
                // completed draw, not WaitForComparison's extra settling frame.
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                comparisonCallbackTicks = inventoryTicks = inventorySetupTicks = projectionTicks = 0;
                long start = Stopwatch.GetTimestamp(), last = start, worst = 0;
                action();
                var inputTicks = Stopwatch.GetTimestamp() - start;
                var work = Screen().GetNode<RunComparisonScreen.ViewWork>("ComparisonWork");
                int frames = 0;
                do
                {
                    await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    frames++;
                    var now = Stopwatch.GetTimestamp();
                    worst = Math.Max(worst, now - last);
                    last = now;
                    if (Stopwatch.GetElapsedTime(start, now).TotalSeconds > 60) throw new TimeoutException(name);
                } while (work.Building || !work.IsStopped());
                static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;
                Check(Named("CardSlots0").GetChildCount() > 0 && Named("CardSlots1").GetChildCount() > 0,
                    $"{name}: input {Ms(inputTicks):F2} ms, scheduled callbacks {Ms(comparisonCallbackTicks):F2} ms, history projection {Ms(projectionTicks):F2} ms, inventory data + setup {Ms(inventorySetupTicks):F2} ms, all inventory {Ms(inventoryTicks):F2} ms, first complete draw {Ms(last - start):F2} ms ({frames} frames), worst frame {Ms(worst):F2} ms");
            }
            await Measure("first open", () => Press(inspect));
            Press(Named("CloseComparison"));
            await Delay(.3);
            await Measure("cached reopen", () => Press(inspect));
            var before = ((RunPicker)Named("LeftRun")).Selected;
            var swap = Named("SwapRuns");
            await Measure("run swap", () => Press(swap));
            Check(((RunPicker)Named("RightRun")).Selected == before, "timed swap exchanges the displayed runs");
            if (entries)
            {
                // After swapping, the earlier run is on the left. Use a developed deck, not the starting room.
                const int act = 2, floor = 45;
                var expected = runs.Select(r => CheckpointInventories.ReadHistory(r["seedline_comparison"]!.AsObject())
                    .Last(row => row.Kind == "entry" && row.Floor == floor)).Select(row => (row.Deck.Length, row.Relics.Length)).ToArray();
                var index = floor - 1 - runs[0]["map_point_history"]!.AsArray().Take(act).Sum(a => a!.AsArray().Count);
                var col = RunComparisonData.RouteColumns(runs[0], runs[1], act).Single(c => c.A == index && c.B == index);
                var room = Named(col.Shared ? $"SharedMap_{act}_{col.Index}" : $"MapHover0_{act}_{index}");
                foreach (var visit in new[] { "first floor visit", "floor revisit" })
                {
                    await Measure(visit, () => Press(room));
                    var actual = new[] { 0, 1 }.Select(side => (int.Parse(((Label)Named($"DeckCount{side}")).Text),
                        int.Parse(((Label)Named($"RelicsCount{side}")).Text))).ToArray();
                    Check(((Button)Named("InventoryFloor")).Text == floor.ToString() && actual.SequenceEqual(expected) &&
                        actual.All(p => p.Item1 > 0 && p.Item2 > 0), $"{visit} draws both populated checkpoint inventories");
                    Press(Named("InventoryFloor"));
                    await WaitForComparison(Screen());
                }
            }
        }
        finally { patch.UnpatchAll(patch.Id); }
        await Finish(history);
    }
}
