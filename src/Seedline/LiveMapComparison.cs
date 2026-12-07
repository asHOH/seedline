using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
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
    private readonly Dictionary<Control, int> visits = [];
    private RunState run = null!;
    private NMapScreen map = null!;
    private SavedRun? partner;
    private SavedRun? current;
    private RoomDetailsBox? tip;
    private Control? owner;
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
        map.Resized += () => Callable.From(() =>
        {
            if (IsInsideTree() && map.IsOpen && partner != null) Refresh();
        }).CallDeferred();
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
        var liveGolden = run.Map is GoldenPathActMap || run.Map is SavedActMap && RunComparisonData.GoldenCompassAct(current.Json) == act;
        var liveSpoils = run.Map is SpoilsActMap || run.Map is SavedActMap && RunComparisonData.UsesSpoilsMap(current.Json, act);
        var sameLayout = golden == liveGolden && (golden ||
            RunComparisonData.UsesSpoilsMap(partner.Json, act) == liveSpoils);
        var firstFloor = partner.History.MapPointHistory.Take(act).Sum(a => a.Count) + 1;
        var paths = map.GetNode<Control>("TheMap/Paths");
        ink = new() { Name = "PartnerRoute" };
        paths.AddSibling(ink);
        paths.GetParent().MoveChild(ink, paths.GetIndex());
        var heights = nodes.Values.GroupBy(n => n.Point.coord.row)
            .ToDictionary(g => g.Key, g => g.Average(n => ink.Center(MapRouteInk.Artwork(n)).Y));
        var boss = run.Map.BossMapPoint.coord;
        var currentRow = run.CurrentMapCoord?.row ?? 0;
        var paper = map.GetNode<TextureRect>("%MapBg/MapMid");
        // MapMid spans the viewport, but the painted Hive scroll occupies only its center.
        // Half a tile height from center leaves room for the disc inside the ragged edge.
        var columnX = ink.ToLocal(paper.GetGlobalTransform() * new Vector2(paper.Size.X / 2 + paper.Size.Y * .49f, 0)).X;
        bool detached = false;
        NMapPoint? previous = null;
        for (int i = 0; i < partnerPoints.Count; i++)
        {
            var entry = partnerPoints[i];
            var type = entry.MapPointType;
            var xy = RunComparisonData.Coordinate(partner.Json, act, i);
            var row = xy?.Row ?? i;
            var liveRow = LiveActRows.OnLiveMap(row, boss.row, golden, liveGolden);
            if (!ahead.ButtonPressed && liveRow >= currentRow) break;
            var jump = RunComparisonData.UsedBootsOnFloor(partner.Records, firstFloor + i);
            NMapPoint? node = null;
            if (!detached && entry.Rooms.Count != 0)
            {
                MapCoord? coord = xy is { } pos ? new(pos.Column, pos.Row) : null;
                if (i == 0 && type == MapPointType.Ancient) coord = run.Map.StartingMapPoint.coord;
                else if (sameLayout && type == MapPointType.Boss)
                    coord = i > 0 && partnerPoints[i - 1].MapPointType == MapPointType.Boss ? run.Map.SecondBossMapPoint?.coord : boss;
                else if (golden != liveGolden && i == 1 && type == MapPointType.Monster)
                {
                    // Different layouts agree on the opening fight, not its column.
                    var visited = run.VisitedMapCoords.Where(c => c.row == 1).ToArray();
                    var starts = run.Map.StartingMapPoint.Children.Where(p => p.PointType == MapPointType.Monster).ToArray();
                    if (visited.Length == 1) coord = visited[0];
                    else if (starts.Length == 1) coord = starts[0].coord;
                    else coord = null; // Don't associate an unchosen fight with an arbitrary branch.
                }
                if (coord is { } at && nodes.TryGetValue(at, out var found) && found.Point.PointType == type) node = found;
            }
            if (!sameLayout)
            {
                var limit = golden != liveGolden ? 2 : 5;
                detached |= i >= limit || node == null || i > 0 && previous?.Point.Children.Contains(node.Point) != true;
                if (detached) node = null;
            }
            if (entry.Rooms.Count == 0) { previous = null; continue; }
            Control target, art;
            float radius;
            if (node != null)
            {
                target = node;
                art = MapRouteInk.Artwork(node);
                radius = Math.Clamp(Math.Min(node.Size.X, node.Size.Y) * .80f, 43, 85);
            }
            else if (detached)
            {
                var lo = (int)MathF.Floor(liveRow);
                if (!heights.TryGetValue(lo, out var y)) continue;
                if (heights.TryGetValue(lo + 1, out var nextY)) y = Mathf.Lerp(y, nextY, liveRow - lo);
                var room = entry.Rooms[0];
                var path = ImageHelper.GetRoomIconPath(type, room.RoomType, type is MapPointType.Ancient or MapPointType.Boss ? room.ModelId : null);
                var compact = golden && !liveGolden && liveRow >= boss.row - 2 && liveRow <= boss.row - 1;
                radius = compact ? Math.Min(28, Math.Abs(heights[boss.row - 1] - heights[boss.row - 2]) / 7f) : 33;
                var size = Vector2.One * (radius * 1.65f);
                var icon = new TextureRect { Name = $"PartnerFloor{i + 1}", Texture = path == null ? null : GD.Load<Texture2D>(path),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    Size = size, Position = new Vector2(columnX, y) - size / 2, MouseFilter = MouseFilterEnum.Pass };
                ink.AddChild(icon);
                icon.MouseEntered += () => BeginHover(icon);
                target = art = icon;
            }
            else { previous = null; continue; }
            visits.Add(target, i);
            var connect = ink.Marks.LastOrDefault()?.Index == i - 1 &&
                (detached || jump || node != null && previous?.Point.Children.Contains(node.Point) == true);
            ink.Marks.Add(new(i, target, art, radius, jump, connect));
            previous = node;
        }
    }

    private void BeginHover(Control target)
    {
        if (!map.IsOpen || map.IsTraveling || map.Drawings.GetLocalDrawingMode() != DrawingMode.None) return;
        ClearTip();
        owner = target;
        delay.Start();
        hoverCheck.Start();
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
                view.BeginHover(__instance);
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
        var location = (owner as NMapPoint)?.Point.coord;
        var liveEntry = location is { } coord && coord != run.CurrentMapCoord && run.VisitedMapCoords.Contains(coord)
            ? run.GetHistoryEntryFor(new MapLocation(coord, act)) : null;
        var liveIndex = liveEntry == null ? -1 : current.History.MapPointHistory[act].IndexOf(liveEntry);
        tip = new() { Name = "LiveMapRoomDetails" };
        NGame.Instance!.HoverTipsContainer!.AddChild(tip);
        var height = GetViewportRect().Size.Y * .66f;
        if (liveIndex >= 0) tip.AddPanel(RunComparisonScreen.RoomPanel(current, 0, act, liveIndex, height, sideTitle: Comparison("Current")));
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
