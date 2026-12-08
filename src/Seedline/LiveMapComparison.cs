using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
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

internal sealed partial class LiveMapComparison : Control
{
    private const string ControlName = "LiveMapComparison";
    private readonly List<(SavedRun Run, string Warning)> partners = [];
    private bool showAhead;
    private bool comparisonEnabled;
    private readonly Dictionary<Control, (int Current, int Partner)> visits = [];
    private RunState run = null!;
    private NMapScreen map = null!;
    private SavedRun? partner;
    internal static SavedRun? ActivePartner => NMapScreen.Instance?.GetNodeOrNull<LiveMapComparison>(ControlName)
        is { comparisonEnabled: true } view ? view.partner : null;
    private SavedRun? current;
    private RoomDetailsBox? tip;
    private Control? owner;
    private readonly Godot.Timer delay = new() { OneShot = true, WaitTime = .10 };
    private readonly Godot.Timer hoverCheck = new() { WaitTime = .10 };
    private MapRouteInk? ink;
    internal const int RecentHistoryLimit = 10;
    private Task? search;
    private LiveHistoryId? replaySource;

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Initialize))]
    private static class RestorePartner
    {
        private static void Postfix(NMapScreen __instance, RunState runState)
        {
            if (!RunManager.Instance.ShouldSave || RunCheckpoints.Find(runState) is not { ExplicitSeed: true } live ||
                LiveMapPreference.Read(live.RunId) is not { } preference) return;
            var view = ForMap(runState, __instance);
            var setup = view.CurrentSetup();
            SavedRun? Load(LiveHistoryId? id) => id == null ? null : view.LoadPartner(id.FileName, setup, id);
            var source = Load(preference.ReplaySource);
            view.replaySource = source?.HistoryId;
            view.partner = preference.Partner == preference.ReplaySource ? source : Load(preference.Partner);
            view.comparisonEnabled = preference.Enabled && view.partner != null;
            view.showAhead = preference.ShowAhead;
        }
    }

    // TheMap can be reparented (e.g. by map zoom mods); use the screen's own reference.
    private static readonly AccessTools.FieldRef<NMapScreen, Control> mapContainer =
        AccessTools.FieldRefAccess<NMapScreen, Control>("_mapContainer");

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
    private static class OpenMap
    {
        private static void Postfix(NMapScreen __instance, RunState ____runState)
        {
            if (____runState.Players.Count != 1 || RunCheckpoints.Find(____runState)?.ExplicitSeed != true) return;
            var view = ForMap(____runState, __instance);
            view.Refresh();
            view.search ??= TaskHelper.RunSafely(view.ShowSettingsIfEligible());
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

    private static LiveMapComparison ForMap(RunState state, NMapScreen screen)
    {
        if (screen.GetNodeOrNull<LiveMapComparison>(ControlName) is { } existing) return existing;
        var view = new LiveMapComparison { Name = ControlName, run = state, map = screen, MouseFilter = MouseFilterEnum.Ignore };
        screen.AddChild(view);
        view.InitializeHover();
        return view;
    }

    internal static void SelectReplay(RunState state, RunHistory history, string? file)
    {
        var view = ForMap(state, NMapScreen.Instance!);
        var source = new SavedRun(history, file: file);
        view.replaySource = source.HistoryId;
        view.partner = view.AddPartner(source, view.CurrentSetup());
        view.comparisonEnabled = view.partner != null;
        view.Remember();
        if (view.map.IsOpen) view.Refresh();
    }

    private async Task ShowSettingsIfEligible()
    {
        await LoadPartners();
        if (partners.Count > 0 && IsInstanceValid(this) && IsInsideTree())
            AddSettings();
    }

    private void AddSettings()
    {
        var legend = map.GetNode<Control>("%MapLegend");
        var settings = new VBoxContainer
        {
            Name = "RouteSettings",
            AnchorTop = 1,
            AnchorBottom = 1,
            AnchorRight = 1,
            // Align with the parchment body rather than the transparent edges of the legend texture.
            OffsetLeft = 32,
            OffsetRight = -32,
            OffsetTop = 8,
            OffsetBottom = 8
        };
        legend.AddChild(settings);
        var row = RunComparisonScreen.Row(4);
        row.Name = "PartnerRow";
        settings.AddChild(row);
        var compare = new RouteTickbox { Name = "Compare", AccessibilityName = Comparison("Compare") };
        row.AddChild(compare);
        compare.IsTicked = comparisonEnabled;
        var ahead = new RouteTickbox { Name = "ShowAhead", AccessibilityName = Comparison("Full route") };
        row.AddChild(ahead);
        ahead.IsTicked = showAhead;
        var picker = new RunPicker { Name = "PartnerPicker" };
        settings.AddChild(picker);
        var lastItem = legend.GetNode("LegendItems").GetChildren().OfType<NMapLegendItem>().Last();
        lastItem.FocusNeighborBottom = compare.GetPath();
        compare.FocusNeighborTop = ahead.FocusNeighborTop = compare.FocusNeighborLeft = lastItem.GetPath();
        ahead.FocusNeighborLeft = picker.FocusNeighborTop = compare.GetPath();
        ahead.FocusNeighborBottom = picker.GetPath();
        var accent = new Color("82cbd8");
        RunComparisonScreen.StylePicker(picker, accent);
        var details = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new(10, 4) };
        picker.AddChild(details);
        var dateRow = RunComparisonScreen.Row(4);
        dateRow.MouseFilter = MouseFilterEnum.Ignore;
        details.AddChild(dateRow);
        var portrait = new TextureRect
        {
            CustomMinimumSize = new(28, 28),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };
        dateRow.AddChild(portrait);
        var date = RunComparisonScreen.Text("", 22, Colors.White);
        date.Name = "SelectedDate";
        dateRow.AddChild(date);
        var summary = RunComparisonScreen.Row(8);
        summary.MouseFilter = MouseFilterEnum.Ignore;
        details.AddChild(summary);
        UpdateControls();
        var backdrop = new Control { Visible = false, MouseForcePassScrollEvents = false };
        map.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        map.AddChild(picker.Menu);
        picker.Menu.MouseForcePassScrollEvents = false;
        BindControllerSelect(picker);
        backdrop.GuiInput += input => picker.DismissOnBackdropClick(backdrop, input);
        picker.Pressed += () =>
        {
            if (picker.Menu.Visible) { picker.Menu.Hide(); return; }
            var rows = new RunPickerRows();
            foreach (var ((saved, warning), index) in partners.Select((p, i) => (p, i)))
            {
                var note = warning.Length == 0 ? null : RunComparisonScreen.Text(warning, 16, new Color("dfbb72"));
                rows.Add(picker, saved, index, false, accent, note);
            }
            rows.Align();
            foreach (var option in picker.Rows.GetChildren().Cast<Button>()) BindControllerSelect(option);
            backdrop.MoveToFront();
            backdrop.Show();
            picker.OpenMenu(Math.Min(map.Size.Y / 2, map.GetGlobalRect().End.Y - picker.GetGlobalRect().End.Y - 8), fitRows: true);
            picker.FocusNeighborBottom = picker.Rows.GetChild<Button>(0).GetPath();
        };
        picker.Menu.Hidden += () =>
        {
            backdrop.Hide();
            picker.FocusNeighborBottom = picker.GetPath();
            if (map.IsOpen && picker.IsVisibleInTree() && NControllerManager.Instance?.IsUsingDirectionalNavigation == true)
                picker.GrabFocus();
        };
        map.Closed += picker.Menu.Hide;
        legend.Hidden += picker.Menu.Hide;
        compare.Toggled += tickbox =>
        {
            comparisonEnabled = tickbox.IsTicked;
            if (comparisonEnabled) partner ??= partners[0].Run;
            UpdateControls();
            Remember();
            if (map.IsOpen) Refresh();
        };
        picker.ChoiceMade += () =>
        {
            partner = partners[picker.Selected].Run;
            UpdateControls();
            Remember();
            if (map.IsOpen) Refresh();
        };
        ahead.Toggled += tickbox =>
        {
            showAhead = tickbox.IsTicked;
            Remember();
            if (map.IsOpen) Refresh();
        };

        void UpdateControls()
        {
            picker.Visible = ahead.Visible = comparisonEnabled;
            compare.FocusNeighborRight = comparisonEnabled ? ahead.GetPath() : compare.GetPath();
            compare.FocusNeighborBottom = comparisonEnabled ? picker.GetPath() : compare.GetPath();
            picker.FocusNeighborBottom = picker.GetPath();
            if (!comparisonEnabled)
            {
                picker.Menu.Hide();
                return;
            }
            picker.Select(partners.FindIndex(p => p.Run == partner));
            foreach (var child in summary.GetChildren()) { summary.RemoveChild(child); child.QueueFree(); }
            var history = partner!.History;
            portrait.Texture = RunComparisonScreen.CharacterIcon(history);
            date.Text = RunComparisonScreen.FormatDate(history);
            picker.AccessibilityName = date.Text;
            summary.AddChild(RunComparisonScreen.AscensionBadge(history.Ascension.ToString()));
            summary.AddChild(RunComparisonScreen.ResultLabel(history));
            picker.AccessibilityName += $" · {Comparison("Ascension")} {history.Ascension} · {RunComparisonScreen.Result(history)}";
            if (RunPickerRows.ModeLabel(history.GameMode) is { } dread)
            {
                summary.AddChild(RunComparisonScreen.Text(dread, 22, accent));
                picker.AccessibilityName += $" · {dread}";
            }
            picker.CustomMinimumSize = new(0, details.GetCombinedMinimumSize().Y + 8);
        }
    }

    private static void BindControllerSelect(Button button)
    {
        button.GuiInput += input =>
        {
            if (input.IsActionReleased(MegaInput.select) && !input.IsAction("ui_accept"))
            {
                button.AcceptEvent();
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }
        };
    }

    private void InitializeHover()
    {
        AddChild(delay);
        AddChild(hoverCheck);
        hoverCheck.Timeout += CheckPointer;
        delay.Timeout += ShowRoom;
        map.Closed += ClearTip;
        map.Resized += () => Callable.From(() =>
        {
            if (IsInsideTree() && map.IsOpen && comparisonEnabled) Refresh();
        }).CallDeferred();
        TreeExiting += ClearTip;
    }

    private void Remember()
    {
        if (RunManager.Instance.ShouldSave)
            new LiveMapPreference(RunCheckpoints.Require(run).RunId, partner?.HistoryId, replaySource, showAhead, comparisonEnabled).Write();
    }

    private RunComparisonData.Setup CurrentSetup()
    {
        var live = RunCheckpoints.Require(run);
        var records = live.Comparison.Records;
        var mods = run.Modifiers.Select(m => m.ToSerializable()).ToList();
        return new RunComparisonData.Setup(true, 1, run.Players[0].Character.Id.ToString(), run.Rng.StringSeed, true,
            run.AscensionLevel, RunComparisonData.BuildFromRecords(records),
            JsonSerializer.SerializeToNode(mods, JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray());
    }

    private SavedRun? AddPartner(SavedRun saved, RunComparisonData.Setup setup)
    {
        var live = RunCheckpoints.Require(run);
        if (saved.History.Seed != setup.Seed || (string?)saved.Records?["run_id"] == live.RunId.ToString()) return null;
        var candidate = saved.Setup;
        if (RunComparisonData.Problems(setup, candidate).Length != 0) return null;
        var warnings = new List<string>();
        if (!setup.Build.Complete || !candidate.Build.Complete) warnings.Add(Comparison("Game build unverified"));
        var versions = RunComparisonData.MismatchedRecordVersions(live.Comparison.Records, saved.Records);
        if (versions != null) warnings.Add(Comparison("Seedline version mismatch ({0})", versions));
        partners.Add((saved, string.Join(" · ", warnings)));
        return saved;
    }

    private SavedRun? LoadPartner(string file, RunComparisonData.Setup setup, LiveHistoryId? expected = null)
    {
        try
        {
            // Only trust an imported filename from the preference if the history directory lists it.
            if (expected?.Alias != null && !SaveManager.Instance.GetAllRunHistoryNames().Contains(file)) return null;
            var saved = RunComparisonScreen.LoadInspectable(file);
            return saved != null && (expected == null || saved.History.StartTime == expected.StartTime) ? AddPartner(saved, setup) : null;
        }
        catch (Exception error)
        {
            MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: could not load comparison history {file}: {error.Message}");
            return null;
        }
    }

    private async Task LoadPartners()
    {
        var setup = CurrentSetup();
        var pinned = partners.Select(p => p.Run.HistoryId.FileName).ToHashSet(StringComparer.Ordinal);
        var tree = GetTree();
        foreach (var file in SaveManager.Instance.GetAllRunHistoryNames().OrderDescending(StringComparer.Ordinal).Take(RecentHistoryLimit))
        {
            if (pinned.Contains(file)) continue;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            LoadPartner(file, setup);
        }
    }

    // Read only visited rooms and the recorder. Never take a checkpoint or create a history file.
    private SavedRun RoomSnapshot()
    {
        var player = run.Players[0];
        var history = new RunHistory
        {
            Ascension = run.AscensionLevel,
            GameMode = run.GameMode,
            Players = [new() { Id = player.NetId, Character = player.Character.Id,
                Deck = player.Deck.Cards.Select(c => c.ToSerializable()).ToList(),
                Relics = player.Relics.Select(r => r.ToSerializable()).ToList() }],
            MapPointHistory = run.MapPointHistory.Select(act => act.ToList()).ToList()
        };
        // Room panels and the matcher only read the live recorder on the game thread.
        return new(history, liveRecords: RunCheckpoints.Require(run).Comparison.Records);
    }

    private void Refresh()
    {
        ClearTip();
        visits.Clear();
        if (GodotObject.IsInstanceValid(ink)) { ink!.Hide(); ink.QueueFree(); }
        ink = null;
        current = null;
        var act = run.CurrentActIndex;
        if (!comparisonEnabled || partner == null) return;
        current = RoomSnapshot();
        var theMap = mapContainer(map);
        var points = theMap.GetNode<Control>("Points");
        var nodes = points.GetChildren().OfType<NMapPoint>().Where(p => !p.IsQueuedForDeletion()).ToDictionary(p => p.Point.coord);
        foreach (var coord in run.VisitedMapCoords)
        {
            if (coord != run.CurrentMapCoord && nodes.TryGetValue(coord, out var node) &&
                run.GetHistoryEntryFor(new MapLocation(coord, act)) is { } entry)
                visits[node] = (current.History.MapPointHistory[act].IndexOf(entry), -1);
        }
        if (partner.History.Acts.ElementAtOrDefault(act) != run.Act.Id || act >= partner.History.MapPointHistory.Count) return;
        var partnerPoints = partner.History.MapPointHistory[act];
        var currentRooms = new LiveRoomMatch(current.Json, current.Records, act);
        var partnerRooms = new LiveRoomMatch(partner.Json, partner.Records, act);
        var golden = RunComparisonData.GoldenCompassAct(partner.Json) == act;
        var liveGolden = run.Map is GoldenPathActMap || run.Map is SavedActMap && RunComparisonData.GoldenCompassAct(current.Json) == act;
        var liveSpoils = run.Map is SpoilsActMap || run.Map is SavedActMap && RunComparisonData.UsesSpoilsMap(current.Json, act);
        var sameLayout = golden == liveGolden && (golden ||
            RunComparisonData.UsesSpoilsMap(partner.Json, act) == liveSpoils);
        var firstFloor = partner.History.MapPointHistory.Take(act).Sum(a => a.Count) + 1;
        var paths = theMap.GetNode<Control>("Paths");
        ink = MapRouteInk.ForAct(run.Act);
        ink.Name = "PartnerRoute";
        paths.AddSibling(ink);
        paths.GetParent().MoveChild(ink, paths.GetIndex());
        var heights = nodes.Values.GroupBy(n => n.Point.coord.row)
            .ToDictionary(g => g.Key, g => g.Average(n => ink.Center(MapRouteInk.Artwork(n)).Y));
        var boss = run.Map.BossMapPoint.coord;
        var currentRow = run.CurrentMapCoord?.row ?? 0;
        var paper = theMap.GetNode<TextureRect>("MapBg/MapMid");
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
            if (!showAhead && liveRow >= currentRow) break;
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
                radius = node switch
                {
                    NBossMapPoint => Math.Max(node.Size.X, node.Size.Y) * .51f * node.Scale.X,
                    NAncientMapPoint => 104,
                    _ => Math.Clamp(Math.Min(node.Size.X, node.Size.Y) * .80f, 43, 85)
                };
            }
            else if (detached)
            {
                var lo = (int)MathF.Floor(liveRow);
                if (!heights.TryGetValue(lo, out var y)) continue;
                if (heights.TryGetValue(lo + 1, out var nextY)) y = Mathf.Lerp(y, nextY, liveRow - lo);
                var room = entry.Rooms[0];
                var path = ImageHelper.GetRoomIconPath(type, room.RoomType, type is MapPointType.Ancient or MapPointType.Boss ? room.ModelId : null);
                radius = 33;
                if (golden && !liveGolden && liveRow >= boss.row - 3 && liveRow <= boss.row - 1)
                {
                    // Interpolate the actual endpoints, not each jittered intermediate row.
                    var firstY = heights[boss.row - 3];
                    var lastY = heights[boss.row - 1];
                    y = Mathf.Lerp(firstY, lastY, (liveRow - (boss.row - 3)) / 2f);
                    radius = Math.Min(radius, Math.Abs(lastY - firstY) / 9f);
                }
                var size = Vector2.One * (radius * 1.65f);
                var icon = new TextureRect
                {
                    Name = $"PartnerFloor{i + 1}",
                    Texture = path == null ? null : GD.Load<Texture2D>(path),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    Size = size,
                    Position = new Vector2(columnX, y) - size / 2,
                    MouseFilter = MouseFilterEnum.Pass
                };
                ink.AddChild(icon);
                icon.MouseEntered += () => BeginHover(icon);
                target = art = icon;
            }
            else { previous = null; continue; }
            var liveIndex = visits.TryGetValue(target, out var visit) ? visit.Current : -1;
            visits[target] = (liveIndex, i);
            var connect = ink.Marks.LastOrDefault()?.Index == i - 1 &&
                (detached || jump || node != null && previous?.Point.Children.Contains(node.Point) == true);
            var match = liveIndex >= 0 && currentRooms.Matches(liveIndex, partnerRooms, i);
            ink.Marks.Add(new(i, target, art, radius, jump, connect, match));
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
        tip = new() { Name = "LiveMapRoomDetails" };
        NGame.Instance!.HoverTipsContainer!.AddChild(tip);
        var height = GetViewportRect().Size.Y * RunComparisonScreen.RoomHeightFraction;
        if (index.Current >= 0) tip.AddPanel(RunComparisonScreen.RoomPanel(current, 0, act, index.Current, height, sideTitle: Comparison("Current")));
        if (index.Partner >= 0) tip.AddPanel(RunComparisonScreen.RoomPanel(partner, 1, act, index.Partner, height, sideTitle: Comparison("Partner")));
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
