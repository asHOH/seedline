using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static async Task CheckActTwoMap(bool manual)
    {
        var golden = SaveManager.Instance.LoadRunHistory(CompassRoute).SaveData!;
        var normal = SaveManager.Instance.LoadRunHistory(NormalRoute).SaveData!;
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(normal.Players[0].Character), UnlockState.all, 1);
        HistoryReplay.MarkSeeded(player);
        var run = await NGame.Instance!.StartNewSingleplayerRun(player, false, normal.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], normal.Seed, normal.GameMode, false, normal.Ascension);
        await RunManager.Instance.SetActInternal(1);
        var map = NMapScreen.Instance!;
        var records = new SavedRun(normal).Records;
        for (var i = 0; i < 12; i++)
        {
            var (x, y) = RunComparisonData.RecordedCoordinate(records, 1, i)!.Value;
            run.AddVisitedMapCoord(new(x, y));
            run.ActFloor = y + 1;
            var e = normal.MapPointHistory[1][i];
            run.AppendToMapPointHistory(e.MapPointType, e.Rooms[0].RoomType, e.Rooms[0].ModelId);
        }
        map.SetMap(run.Map, run.Rng.Seed, true);
        map.Open(true);
        await Delay(.5);
        if (!manual) AttachCaptureViewport(map);
        async Task Select(RunHistory h)
        {
            var (picker, _) = await OpenRouteSettings();
            if (!CompareToggle(picker).IsTicked) CompareToggle(picker).ForceToggleTick();
            picker.EmitSignal(Button.SignalName.Pressed);
            var stamp = DateTimeOffset.FromUnixTimeSeconds(h.StartTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            picker.Rows.GetChildren().Cast<Button>().First(row => row.AccessibilityName.StartsWith(stamp, StringComparison.Ordinal))
                .EmitSignal(Button.SignalName.Pressed);
        }
        MapRouteInk Ink() => Descendants(map).OfType<MapRouteInk>().Single(n => !n.IsQueuedForDeletion());
        void Split(int shared, int count)
        {
            var marks = Ink().Marks;
            Check(marks.Count == count && marks.Take(shared).All(m => m.Target is NMapPoint) &&
                marks.Skip(shared).All(m => m.Target is TextureRect), $"first {shared} visits on live nodes, remaining visits in column ({count} total)");
        }
        void VisitOnlyAncient()
        {
            run.ClearVisitedMapCoordsDebug();
            run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
            run.ActFloor = 1;
        }
        await Select(golden);
        await Delay(.2);
        Split(2, 11);
        var (_, ahead) = await OpenRouteSettings();
        ahead.ForceToggleTick();
        await Delay(.2);
        Split(2, 18);
        var ink = Ink();
        var boss = Descendants(map).OfType<NBossMapPoint>().First(n => n.Point == run.Map.BossMapPoint);
        var bossY = ink.Center(MapRouteInk.Artwork(boss)).Y;
        var lane = ink.Marks.Skip(2).Select(m => ink.Center(m.Art)).ToArray();
        var rail = ink.Marks[^1].Target.GetGlobalRect();
        float RowY(int row) => Descendants(map).OfType<NMapPoint>().Where(n => n.Point.coord.row == row)
            .Average(n => ink.Center(MapRouteInk.Artwork(n)).Y);
        var firstY = RowY(boss.Point.coord.row - 3);
        var lastY = RowY(boss.Point.coord.row - 1);
        Check(Enumerable.Range(0, 5).All(i => Math.Abs(lane[^(6 - i)].Y - Mathf.Lerp(firstY, lastY, i / 4f)) < .1f),
            "five Compass room centers evenly span the last three live floors before the boss");
        var lastLiveColumn = Descendants(map).OfType<NNormalMapPoint>().Max(n => n.GetGlobalRect().End.X);
        var legend = map.GetNode<Control>("%MapLegend").GetGlobalRect();
        Check(rail.Position.X > lastLiveColumn && rail.End.X < legend.Position.X, $"column {rail} in the parchment margin between outer nodes ({lastLiveColumn}) and legend ({legend.Position.X})");
        Check(lane.All(p => Mathf.IsEqualApprox(p.X, lane[0].X)) &&
            Mathf.IsEqualApprox(lane[^1].Y, bossY) && lane.Zip(lane.Skip(1)).All(p => p.First.Y > p.Second.Y),
            "Compass column stays vertical and in order through two extra floors, ending level with live boss");
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 14).AsSingle()));
        await Delay(.7);
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Live Act 2 map with Golden Compass partner.");
            return;
        }
        await Screenshot("live-compass-column");
        var icon = ink.Marks[14].Target;
        Move(icon.GetGlobalRect().GetCenter()); await Delay(.6);
        Check(NGame.Instance.HoverTipsContainer!.GetNodeOrNull<RoomDetailsBox>("LiveMapRoomDetails")?.GetChildCount() == 1,
            $"detached floor opens just its partner room at {icon.GetGlobalRect()}; hovered {PointerViewport.GuiGetHoveredControl()?.Name}");
        Move(new(30, 50));
        // With multiple unvisited opening fights, the Compass partner must not pick a branch for us.
        var visited = run.VisitedMapCoords.ToArray();
        var floor = run.ActFloor;
        VisitOnlyAncient();
        map.Close(false);
        map.Open(true);
        await Delay(.2);
        Split(1, 18);
        run.ClearVisitedMapCoordsDebug();
        foreach (var coord in visited) run.AddVisitedMapCoord(coord);
        run.ActFloor = floor;
        // A partner who stopped in Act 1 can still have seen an Act 2 reward.
        golden.MapPointHistory.RemoveRange(1, golden.MapPointHistory.Count - 1);
        var earlier = new SavedRun(golden);
        var cards = RunComparisonOffer.AtPoint(earlier.Records, 0, 1)
            .Single(o => (string?)o["source"] == "CardReward.OnSelect").DeepClone();
        cards["at"]![0] = 1;
        RunCheckpoints.Require(run).Comparison.Records["offers"]!.AsArray().Add(cards);
        var firstAct = (List<MapPointHistoryEntry>)run.MapPointHistory[0];
        firstAct.Clear();
        firstAct.AddRange(normal.MapPointHistory[0]);
        LiveMapComparison.SelectReplay(run, earlier);
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 1).AsSingle()));
        await Delay(.8);
        var fight = RunComparisonData.RecordedCoordinate(records, 1, 1)!.Value;
        Move(Descendants(map).OfType<NMapPoint>().Single(n => n.Point.coord == new MapCoord(fight.Column, fight.Row))
            .GetGlobalRect().GetCenter());
        await Delay(.6);
        await InspectLiveCards(0, "live-earlier-act", (19, 2));
        Move(new(30, 50));
        await Select(normal);
        run.Map = new GoldenPathActMap(run);
        // The Compass map has a single opening fight, even before we visit it.
        VisitOnlyAncient();
        map.SetMap(run.Map, run.Rng.Seed, true);
        await Delay(.3);
        Split(2, 16);
        ink = Ink();
        boss = Descendants(map).OfType<NBossMapPoint>().First(n => n.Point == run.Map.BossMapPoint);
        Check(Mathf.IsEqualApprox(ink.Center(ink.Marks[^1].Art).Y, ink.Center(MapRouteInk.Artwork(boss)).Y), "normal partner boss is level on a live Compass map");
        run.Map = new SpoilsActMap(run);
        map.SetMap(run.Map, run.Rng.Seed, true);
        await Delay(.2);
        var prefix = 0;
        MapPoint? prior = null;
        for (; prefix < 5; prefix++)
        {
            var xy = RunComparisonData.RecordedCoordinate(records, 1, prefix)!.Value;
            var p = prefix == 0 ? run.Map.StartingMapPoint : run.Map.GetPoint(new(xy.Column, xy.Row));
            if (p == null || p.PointType != normal.MapPointHistory[1][prefix].MapPointType || prior != null && !prior.Children.Contains(p)) break;
            prior = p;
        }
        Split(prefix, 16);
        if (prefix > 1)
        {
            var xy = RunComparisonData.RecordedCoordinate(records, 1, 1)!.Value;
            run.Map.GetPoint(new(xy.Column, xy.Row))!.PointType = MapPointType.Shop;
            map.Close(false);
            map.Open(true);
            await Delay(.2);
            Split(1, 16);
        }
    }
}
