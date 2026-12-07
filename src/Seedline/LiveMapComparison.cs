using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static Seedline.NoticeText;
using SavedRun = Seedline.RunComparisonScreen.SavedRun;

namespace Seedline;

internal sealed partial class LiveMapComparison : VBoxContainer
{
    private const string ControlName = "LiveMapComparison";
    private readonly MenuButton picker = new() { Name = "PartnerPicker", Flat = false };
    private readonly CheckButton ahead = new() { Name = "ShowAhead", Text = Comparison("Show ahead"), Visible = false };
    private readonly List<SavedRun> partners = [];
    private readonly Dictionary<NMapPoint, int> visits = [];
    private RunState run = null!;
    private NMapScreen map = null!;
    private SavedRun? partner;
    private SavedRun? current;
    private RoomDetailsBox? tip;
    private NMapPoint? owner;
    private readonly Godot.Timer delay = new() { OneShot = true, WaitTime = .10 };
    private readonly Godot.Timer hoverCheck = new() { WaitTime = .10 };
    private MapRouteInk? ink;
    private bool loaded;

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
    private static class OpenMap
    {
        private static void Postfix(NMapScreen __instance)
        {
            var state = RunManager.Instance.DebugOnlyGetState();
            if (state == null || state.Players.Count != 1 || RunCheckpoints.Find(state) == null) return;
            var view = __instance.GetNodeOrNull<LiveMapComparison>(ControlName);
            if (view == null)
            {
                view = new() { Name = ControlName, run = state, map = __instance, Position = new(32, 245) };
                __instance.AddChild(view);
                view.InitializeControls();
            }
            view.Refresh();
        }
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
    private static class RebuiltMap
    {
        private static void Postfix(NMapScreen __instance)
        {
            if (__instance.IsOpen) __instance.GetNodeOrNull<LiveMapComparison>(ControlName)?.Refresh();
        }
    }

    private void InitializeControls()
    {
        AddChild(picker);
        AddChild(ahead);
        AddChild(delay);
        AddChild(hoverCheck);
        hoverCheck.Timeout += CheckPointer;
        RunComparisonScreen.SetComparisonFont(picker);
        RunComparisonScreen.SetComparisonFont(ahead);
        picker.Text = Comparison("Compare route");
        picker.AboutToPopup += FillPicker;
        picker.GetPopup().IdPressed += id =>
        {
            partner = id == 0 ? null : partners[(int)id - 1];
            picker.Text = partner == null ? Comparison("Compare route") : PartnerLabel(partner);
            ahead.Visible = partner != null;
            Refresh();
        };
        ahead.Toggled += _ => Refresh();
        delay.Timeout += ShowRoom;
        map.Closed += ClearTip;
        TreeExiting += ClearTip;
    }

    private static string PartnerLabel(SavedRun saved) =>
        $"{DateTimeOffset.FromUnixTimeSeconds(saved.History.StartTime).ToLocalTime():G} · A{saved.History.Ascension} · {Comparison(saved.History.GameMode.ToString())}";

    private void FillPicker()
    {
        ClearTip();
        if (loaded) return;
        loaded = true;
        var live = RunCheckpoints.Require(run);
        var records = live.Comparison.ToJson();
        var liveEvidence = new JsonObject { ["seedline_comparison"] = records };
        var mods = run.Modifiers.Select(m => m.ToSerializable()).ToList();
        var setup = new RunComparisonData.Setup(true, 1, run.Players[0].Character.Id.ToString(), run.Rng.StringSeed, true,
            run.AscensionLevel, RunComparisonData.BuildFromRecords(records),
            JsonSerializer.SerializeToNode(mods, JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray());
        var menu = picker.GetPopup();
        menu.AddItem(Comparison("Off"), 0);
        foreach (var saved in RunComparisonScreen.LocalHistories())
        {
            if ((string?)saved.Records?["run_id"] == live.RunId.ToString() || RunComparisonData.Problems(setup, saved.Setup).Length != 0) continue;
            partners.Add(saved);
            var label = PartnerLabel(saved);
            if (!setup.Build.Complete || !saved.Setup.Build.Complete) label += " · " + Comparison("Game build unverified");
            var versions = RunComparisonData.MismatchedVersions(liveEvidence, saved.Json);
            if (versions != null) label += " · " + Comparison("Seedline version mismatch ({0})", versions);
            menu.AddItem(label, partners.Count);
        }
        if (partners.Count == 0)
        {
            menu.AddItem(Comparison("No matching history"));
            menu.SetItemDisabled(1, true);
        }
    }

    // Read only visited rooms and the recorder. Never take a checkpoint or create a history file.
    private SavedRun RoomSnapshot()
    {
        var player = run.Players[0];
        var history = new RunHistory
        {
            Ascension = run.AscensionLevel, GameMode = run.GameMode,
            Players = [new() { Id = player.NetId, Character = player.Character.Id,
                Deck = player.Deck.Cards.Select(c => c.ToSerializable()).ToList(),
                Relics = player.Relics.Select(r => r.ToSerializable()).ToList() }],
            MapPointHistory = run.MapPointHistory.Select(act => act.ToList()).ToList()
        };
        var json = JsonSerializer.SerializeToNode(history, JsonSerializationUtility.GetTypeInfo<RunHistory>())!.AsObject();
        json["seedline_comparison"] = RunCheckpoints.Require(run).Comparison.ToJson();
        return new(history, json);
    }

    private void Refresh()
    {
        ClearTip();
        visits.Clear();
        if (GodotObject.IsInstanceValid(ink)) { ink!.Hide(); ink.QueueFree(); }
        ink = null;
        current = null;
        var act = run.CurrentActIndex;
        if (partner == null || partner.History.Acts.ElementAtOrDefault(act) != run.Act.Id ||
            act >= partner.History.MapPointHistory.Count) return;
        current = RoomSnapshot();
        var points = map.GetNode<Control>("TheMap/Points");
        var nodes = points.GetChildren().OfType<NMapPoint>().Where(p => !p.IsQueuedForDeletion()).ToDictionary(p => p.Point.coord);
        var partnerPoints = partner.History.MapPointHistory[act];
        var golden = RunComparisonData.GoldenCompassAct(partner.Json) == act;
        var liveGolden = RunComparisonData.GoldenCompassAct(current.Json) == act;
        var sameLayout = golden == liveGolden && (golden ||
            RunComparisonData.UsesSpoilsMap(partner.Json, act) == RunComparisonData.UsesSpoilsMap(current.Json, act));
        var firstFloor = partner.History.MapPointHistory.Take(act).Sum(a => a.Count) + 1;
        var edges = new List<(NMapPoint A, NMapPoint B, bool Jump)>();
        NMapPoint? previous = null;
        for (var i = 0; i < partnerPoints.Count; i++)
        {
            var entry = partnerPoints[i];
            NMapPoint? node = null;
            if (entry.Rooms.Count > 0)
            {
                var type = entry.MapPointType;
                MapCoord? coord = null;
                if (i == 0 && type == MapPointType.Ancient) coord = run.Map.StartingMapPoint.coord;
                else if (type == MapPointType.Boss)
                    coord = i > 0 && partnerPoints[i - 1].MapPointType == MapPointType.Boss ? run.Map.SecondBossMapPoint?.coord : run.Map.BossMapPoint.coord;
                else if (!sameLayout && type == MapPointType.RestSite && partnerPoints.ElementAtOrDefault(i + 1)?.MapPointType == MapPointType.Boss)
                {
                    var rests = nodes.Values.Where(n => n.Point.PointType == type && n.Point.Children.Contains(run.Map.BossMapPoint)).ToArray();
                    if (rests.Length == 1) coord = rests[0].Point.coord;
                }
                else if (sameLayout && RunComparisonData.Coordinate(partner.Json, act, i) is { } xy) coord = new(xy.Column, xy.Row);
                if (coord is { } at && (ahead.ButtonPressed || at.row < (run.CurrentMapCoord?.row ?? 0)) &&
                    nodes.TryGetValue(at, out var found) && found.Point.PointType == type) node = found;
            }
            if (node != null)
            {
                visits[node] = i;
                var jump = RunComparisonData.UsedBootsOnFloor(partner.Records, firstFloor + i);
                if (previous != null && (previous.Point.Children.Contains(node.Point) || jump && sameLayout))
                    edges.Add((previous, node, jump));
            }
            previous = node;
        }
        ink = new() { Name = "PartnerRoute", Nodes = visits.Keys.ToArray(), Edges = edges };
        points.AddChild(ink);
        points.MoveChild(ink, 0);
    }

    [HarmonyPatch(typeof(NMapPoint), "OnFocus")]
    private static class Focus
    {
        private static bool Prefix(NMapPoint __instance, NMapScreen ____screen)
        {
            if (____screen.IsOpen && ____screen.GetNodeOrNull<LiveMapComparison>(ControlName) is { } view &&
                !____screen.IsTraveling && NControllerManager.Instance?.IsUsingDirectionalNavigation != true && ____screen.Drawings.GetLocalDrawingMode() == DrawingMode.None &&
                view.visits.ContainsKey(__instance))
            {
                view.ClearTip();
                view.owner = __instance;
                view.delay.Start();
                view.hoverCheck.Start();
                // Vanilla defers tooltip alignment. Don't create a native tip we would immediately free.
                return false;
            }
            return true;
        }
    }

    private void ShowRoom()
    {
        if (owner == null || partner == null || current == null || !visits.TryGetValue(owner, out var index)) return;
        var act = run.CurrentActIndex;
        var coord = owner.Point.coord;
        var liveEntry = coord != run.CurrentMapCoord && run.VisitedMapCoords.Contains(coord) ? run.GetHistoryEntryFor(new MapLocation(coord, act)) : null;
        var liveIndex = liveEntry == null ? -1 : current.History.MapPointHistory[act].IndexOf(liveEntry);
        tip = new() { Name = "LiveMapRoomDetails" };
        NGame.Instance!.HoverTipsContainer!.AddChild(tip);
        var height = GetViewportRect().Size.Y * .66f;
        if (liveIndex >= 0) tip.AddPanel(RunComparisonScreen.RoomPanel(current, 0, act, liveIndex, height, sideTitle: Comparison("Current run")));
        tip.AddPanel(RunComparisonScreen.RoomPanel(partner, 1, act, index, height, sideTitle: Comparison("Partner")));
        var box = tip;
        var node = owner;
        void Place() => box.Place(node.GetGlobalRect(), true);
        box.Resized += Place;
        Place();
    }

    private void CheckPointer()
    {
        if (owner == null) return;
        if (!GodotObject.IsInstanceValid(owner) || !map.IsOpen || !owner.IsVisibleInTree() ||
            map.Drawings.GetLocalDrawingMode() != DrawingMode.None) { ClearTip(); return; }
        var mouse = GetGlobalMousePosition();
        if (tip?.IsGrabbed != true && !owner.GetGlobalRect().Grow(3).HasPoint(mouse) &&
            tip?.GetGlobalRect().Grow(3).HasPoint(mouse) != true) ClearTip();
    }

    private void ClearTip()
    {
        delay.Stop();
        hoverCheck.Stop();
        tip?.QueueFree();
        tip = null;
        owner = null;
    }
}

internal sealed partial class MapRouteInk : Node2D
{
    internal IReadOnlyList<NMapPoint> Nodes = [];
    internal IReadOnlyList<(NMapPoint A, NMapPoint B, bool Jump)> Edges = [];
    private static readonly Color Route = new("64d8ed"), Outline = new("184451");
    public MapRouteInk() => Draw += DrawRoute;

    private void DrawRoute()
    {
        static Vector2 Center(NMapPoint p) => p.Position + p.PivotOffset;
        static float Radius(NMapPoint p) => Math.Clamp(Math.Min(p.Size.X, p.Size.Y) * .50f, 24, 62);
        foreach (var (a, b, jump) in Edges)
        {
            var direction = Center(a).DirectionTo(Center(b));
            var offset = direction.Orthogonal() * 9;
            var start = Center(a) + direction * Radius(a) + offset;
            var end = Center(b) - direction * Radius(b) + offset;
            if (jump) DrawDashedLine(start, end, Route, 4, 10, true, true);
            else { DrawLine(start, end, Outline, 6, true); DrawLine(start, end, Route, 3, true); }
        }
        foreach (var node in Nodes)
        {
            DrawArc(Center(node), Radius(node), 0, Mathf.Tau, 48, Outline, 6, true);
            DrawArc(Center(node), Radius(node), 0, Mathf.Tau, 48, Route, 3, true);
        }
    }
}
