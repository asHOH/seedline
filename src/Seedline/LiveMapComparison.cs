using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunFormat;
using static Seedline.RunSummary;

namespace Seedline;

internal sealed partial class LiveMapComparison : Control
{
    private const string ControlName = "LiveMapComparison";
    private static readonly Texture2D WarningIcon = SvgIcon(
        "<path stroke-width='3' d='M16 3L30 28H2Z M16 12V19 M16 23V24'/>");
    private readonly List<(SavedRun Run, string Warning)> partners = [];
    private bool showAhead;
    private bool comparisonEnabled;
    private readonly Dictionary<Control, (int Current, int Partner)> visits = [];
    private RewardFloorLinks? rewardFloors;
    private RunState run = null!;
    private NMapScreen map = null!;
    private SavedRun? partner;
    internal static SavedRun? ActivePartner => NMapScreen.Instance?.GetNodeOrNull<LiveMapComparison>(ControlName)
        is { comparisonEnabled: true } view ? view.partner : null;
    private Player? displayOwner;
    private RoomDetailsBox? tip;
    private Control? owner;
    private readonly Godot.Timer delay = new() { OneShot = true, WaitTime = .10 };
    private readonly Godot.Timer hoverCheck = new() { WaitTime = .10 };
    private MapRouteInk? ink;
    internal const int RecentHistoryLimit = 10;
    private Task? search;
    private HistoryId? replaySource;

    [OptionalPatch(ControlName)]
    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Initialize))]
    private static class RestorePartner
    {
        private static void Postfix(NMapScreen __instance, RunState runState)
        {
            if (RunCheckpoints.Find(runState) is not { ExplicitSeed: true } live) return;
            var preference = RunManager.Instance.ShouldSave ? LiveMapPreference.Read(live.RunId) : null;
            var link = live.Comparison.Records["replay_source"];
            if (preference == null && link == null) return;
            var view = ForMap(runState, __instance);
            var setup = view.CurrentSetup();
            SavedRun? Load(HistoryId? id) => id == null ? null : view.LoadPartner(id.File, setup, id.StartTime);
            var source = link == null ? Load(preference!.ReplaySource) :
                FloorReplay.Parent(link, 0) is { } parent ? view.AddPartner(parent, setup) : null;
            view.replaySource = source?.HistoryId;
            view.partner = preference == null || preference.Partner == preference.ReplaySource ? source : Load(preference.Partner);
            view.comparisonEnabled = view.partner != null ? preference?.Enabled != false :
                link != null && preference is { Enabled: true, Partner: null };
            view.showAhead = preference?.ShowAhead == true;
        }
    }

    [OptionalPatch(ControlName)]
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

    [OptionalPatch(ControlName)]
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

    internal static void SelectReplay(RunState state, SavedRun source)
    {
        if (!ModEntry.IsOptionalActive(ControlName) || NMapScreen.Instance == null) return;
        var view = ForMap(state, NMapScreen.Instance);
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

    // Run History is also reachable from Pause. The first map search may have
    // already taken its snapshot, or still be reading this very file.
    internal static async Task IncludeImport(HistoryFile file)
    {
        if (NMapScreen.Instance?.GetNodeOrNull<LiveMapComparison>(ControlName) is not { search: { } search } view) return;
        await search;
        if (!IsInstanceValid(view) || !view.IsInsideTree() || view.partners.Any(p => p.Run.HistoryId.File == file)) return;
        if (view.LoadPartner(file, view.CurrentSetup()) == null) return;
        if (view.partners.Count == 1) view.AddSettings();
    }

    private void AddSettings()
    {
        var legend = map.GetNode<Control>("%MapLegend");
        var settings = LiveMapControls.Below(legend);
        var row = Row(4);
        row.Name = "PartnerRow";
        settings.AddChild(row);
        var compare = new LabeledTickbox { Name = "Compare", AccessibilityName = Comparison("Compare") };
        row.AddChild(compare);
        compare.IsTicked = comparisonEnabled;
        var ahead = new LabeledTickbox { Name = "ShowAhead", AccessibilityName = Comparison("Full route") };
        row.AddChild(ahead);
        ahead.IsTicked = showAhead;
        var picker = new RunPicker { Name = "PartnerPicker" };
        picker.Scroll.FollowFocus = true;
        settings.AddChild(picker);
        settings.LinkFocus();
        ahead.FocusNeighborLeft = picker.FocusNeighborTop = compare.GetPath();
        ahead.FocusNeighborBottom = picker.GetPath();
        var accent = Blue;
        picker.ApplyStyle(accent);
        var details = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new(10, 4) };
        picker.AddChild(details);
        var dateRow = Row(4);
        dateRow.MouseFilter = MouseFilterEnum.Ignore;
        details.AddChild(dateRow);
        var summary = Row(4);
        summary.MouseFilter = MouseFilterEnum.Ignore;
        details.AddChild(summary);
        UpdateControls();
        var backdrop = new Control { Visible = false, MouseForcePassScrollEvents = false };
        map.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        map.AddChild(picker.Menu);
        picker.Menu.MouseForcePassScrollEvents = false;
        backdrop.GuiInput += input => picker.DismissOnBackdropClick(backdrop, input);
        picker.Pressed += () =>
        {
            if (picker.Menu.Visible) { picker.Menu.Hide(); return; }
            picker.Select(partners.FindIndex(p => p.Run == partner));
            var rows = new RunPickerRows();
            foreach (var ((saved, warning), index) in partners.Select((p, i) => (p, i)))
            {
                var note = warning.Length == 0 ? null : Text(warning, 16, Gold);
                rows.Add(picker, saved, index, false, accent, note);
            }
            rows.Align();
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
            if (comparisonEnabled && RunCheckpoints.Require(run).Comparison.Records["replay_source"] == null)
                partner ??= partners.FirstOrDefault(p => p.Run.HistoryId == replaySource).Run ?? partners[0].Run;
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
            ClearChildren(dateRow);
            ClearChildren(summary);
            if (partner == null)
            {
                picker.AccessibilityName = picker.Text = Comparison("Single run");
                return;
            }
            picker.Text = "";
            var history = partner.History;
            if (CharacterIcon(history) is { } texture)
            {
                var portrait = Icon(texture, "");
                portrait.MouseFilter = MouseFilterEnum.Ignore;
                dateRow.AddChild(portrait);
            }
            // Leave room for the source and disclosure icons even with a four-digit year.
            var showYear = NeedsYear(LocalStart(history), DateTime.Today);
            var compact = showYear && SourceLabel(partner) != null;
            var date = Text(FormatDate(history, showYear), compact ? 18 : 22, Colors.White);
            date.Name = "SelectedDate";
            dateRow.AddChild(date);
            AddSourceBadge(dateRow, partner);
            summary.AddChild(AscensionBadge(history.Ascension.ToString()));
            summary.AddChild(ResultLabel(history));
            picker.AccessibilityName = RunFormat.AccessibleName(date.Text, partner,
                $"{Comparison("Ascension")} {history.Ascension} · {Result(history)}");
            if (ModeLabel(history.GameMode) is { } dread)
                summary.AddChild(Text(dread, 20, accent));
            if (partners[picker.Selected].Warning is { Length: > 0 } warning)
            {
                var icon = Icon(WarningIcon, warning, 20);
                icon.Name = "PartnerWarning";
                icon.MouseFilter = MouseFilterEnum.Ignore;
                summary.AddChild(icon);
                picker.AccessibilityName += " · " + warning;
            }
            picker.CustomMinimumSize = new(0, details.GetCombinedMinimumSize().Y + 8);
        }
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
            if (IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() && map.IsOpen && comparisonEnabled) Refresh();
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
        var mods = RunModifiers.Settings(run.Modifiers.Select(m => m.ToSerializable()).ToList());
        return new RunComparisonData.Setup(true, 1, run.Players[0].Character.Id.ToString(), run.Rng.StringSeed, true,
            run.AscensionLevel, RunComparisonData.BuildFromRecords(records),
            JsonSerializer.SerializeToNode(mods, JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray());
    }

    private SavedRun? AddPartner(SavedRun saved, RunComparisonData.Setup setup)
    {
        var live = RunCheckpoints.Require(run);
        if (saved.History.Seed != setup.Seed || (string?)saved.Records?["run_id"] == live.RunId.ToString()) return null;
        if (RunComparisonData.Problems(setup, saved.Setup).Length != 0) return null;
        var (build, version) = CompatibilityWarnings(setup, live.Comparison.Records, saved);
        // Discovery already runs newest first, except for restored partners and late imports.
        var index = partners.FindLastIndex(p => HistoryFile.NewestFirst.Compare(p.Run.HistoryId.File, saved.HistoryId.File) <= 0);
        partners.Insert(index + 1, (saved, string.Join(" · ", new[] { build, version }.OfType<string>())));
        return saved;
    }

    private SavedRun? LoadPartner(HistoryFile file, RunComparisonData.Setup setup, long? expectedStart = null)
    {
        try
        {
            var saved = HistoryLibrary.Current.LoadInspectable(file, expectedStart);
            return saved == null ? null : AddPartner(saved, setup);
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
        var pinned = partners.Select(p => p.Run.HistoryId.File).ToHashSet();
        var readHint = HistoryLibrary.PersonalHints();
        var tree = GetTree();
        foreach (var file in HistoryLibrary.Current.Files(personalLimit: RecentHistoryLimit))
        {
            if (pinned.Contains(file)) continue;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            if (readHint?.Invoke(file) is { } hint && (!hint.Marked || hint.Seed != setup.Seed)) continue;
            LoadPartner(file, setup);
        }
    }

    private static RoomComparison LiveRooms(RoomRun run, int act)
    {
        var previous = run.MapPointHistory.Take(act).LastOrDefault(a => a.Count > 0)?.Last();
        var actPoints = act >= 0 && act < run.MapPointHistory.Count ? run.MapPointHistory[act].ToList() : [];
        var points = JsonSerializer.SerializeToNode(actPoints, JsonSerializationUtility.GetTypeInfo<List<MapPointHistoryEntry>>())!.AsArray();
        var previousNode = previous == null ? null : JsonSerializer.SerializeToNode(previous, JsonSerializationUtility.GetTypeInfo<MapPointHistoryEntry>());
        return new(act, run.Ascension, run.Floor(act, 0), previousNode, points, run.Records);
    }

    private static ActLayout LiveLayout(RunState run, int act)
    {
        var golden = run.Map is GoldenPathActMap || run.Map is SavedActMap &&
            run.Players[0].Relics.Any(r => r.Id.Entry == "GOLDEN_COMPASS" && GameModels.Property<int>(r, "GoldenPathAct") == act);
        var spoils = run.Map is SpoilsActMap || run.Map is SavedActMap && LiveUsesSpoilsMap(run, act);
        return RunComparisonData.EffectiveLayout(golden, spoils);
    }

    private static bool LiveUsesSpoilsMap(RunState run, int act)
    {
        if (act != 1) return false;
        var id = new ModelId("CARD", "SPOILS_MAP");
        var priorStats = run.MapPointHistory.Take(act).SelectMany(a => a).SelectMany(p => p.PlayerStats).ToArray();
        var gained = priorStats.Sum(s => s.CardsGained.Count(c => c.Id == id));
        var removed = priorStats.Sum(s => s.CardsRemoved.Count(c => c.Id == id));
        var inDeck = run.Players[0].Deck.Cards.Any(c => c.Id == id);
        var completed = act < run.MapPointHistory.Count &&
            run.MapPointHistory[act].SelectMany(p => p.PlayerStats).Any(s => s.CompletedQuests.Contains(id));
        return RunComparisonData.UsesSpoilsMap(act, gained, removed, inDeck, completed);
    }

    private void Refresh()
    {
        ClearTip();
        visits.Clear();
        rewardFloors = null;
        if (GodotObject.IsInstanceValid(ink)) { ink!.Hide(); ink.QueueFree(); }
        ink = null;
        var act = run.CurrentActIndex;
        if (!comparisonEnabled || partner == null) return;
        var points = map.GetNode<Control>("TheMap/Points");
        var nodes = points.GetChildren().OfType<NMapPoint>().Where(p => !p.IsQueuedForDeletion()).ToDictionary(p => p.Point.coord);
        var pointCount = run.MapPointHistory.ElementAtOrDefault(act)?.Count ?? 0;
        foreach (var coord in run.VisitedMapCoords)
        {
            if (coord != run.CurrentMapCoord && coord.row >= 0 && coord.row < pointCount && nodes.TryGetValue(coord, out var node))
                visits[node] = (coord.row, -1);
        }
        var current = RoomRun.FromLive(run, RunCheckpoints.Require(run).Comparison.Records);
        var pair = new RunComparisonPair(current.Records, partner.Room.Records);
        // Current-act visibility follows the mapped visits, including detached partner nodes.
        bool VisibleVisit(int side, int otherAct, int point) => otherAct < act || otherAct == act &&
            visits.Values.Any(v => (side == 0 ? v.Current : v.Partner) == point);
        rewardFloors = new(pair, current, partner.Room, VisibleVisit);
        if (partner.History.Acts.ElementAtOrDefault(act) != run.Act.Id || act >= partner.History.MapPointHistory.Count) return;
        var partnerPoints = partner.History.MapPointHistory[act];
        var layout = RunComparisonData.RecordedLayout(partner.Json, act);
        var liveLayout = LiveLayout(run, act);
        var sameLayout = layout == liveLayout;
        var golden = layout == ActLayout.GoldenCompass;
        var liveGolden = liveLayout == ActLayout.GoldenCompass;
        var firstFloor = partner.Room.Floor(act, 0);
        var paths = map.GetNode<Control>("TheMap/Paths");
        ink = MapRouteInk.ForAct(run.Act);
        ink.Name = "PartnerRoute";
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
        RoomComparison? currentRooms = null, partnerRooms = null;
        for (int i = 0; i < partnerPoints.Count; i++)
        {
            var entry = partnerPoints[i];
            var type = entry.MapPointType;
            var xy = RunComparisonData.RecordedCoordinate(partner.Records, act, i);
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
            var match = false;
            if (liveIndex >= 0)
            {
                currentRooms ??= LiveRooms(current, act);
                partnerRooms ??= RoomComparison.FromHistory(partner.Json, pair.RightRecords, act);
                match = currentRooms.Compare(liveIndex, partnerRooms, i) == VisitAgreement.Match;
            }
            ink.Marks.Add(new(i, target, art, radius, jump, connect, match));
            previous = node;
        }
    }

    private void BeginHover(Control target)
    {
        if (!map.IsOpen || map.IsTraveling || map.Drawings.GetLocalDrawingMode() != DrawingMode.None) return;
        ClearTip();
        owner = target;
        target.TreeExiting += ClearTip;
        delay.Start();
        hoverCheck.Start();
    }

    [OptionalPatch(ControlName)]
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

    private Player DisplayOwner() => displayOwner ??= HistoryPreviews.CreateOwner(run.Players[0].Character.Id);

    private void ShowRoom()
    {
        if (owner == null || partner == null || !visits.TryGetValue(owner, out var index)) return;
        var act = run.CurrentActIndex;
        tip = new() { Name = "LiveMapRoomDetails" };
        NGame.Instance!.HoverTipsContainer!.AddChild(tip);
        var height = GetViewportRect().Size.Y * RunComparisonScreen.RoomHeightFraction;
        if (index.Current >= 0)
            tip.AddPanel(RunComparisonScreen.RoomPanel(rewardFloors!.Left,
                DisplayOwner(), 0, act, index.Current, height, sideTitle: Comparison("Current"), rewardFloors: rewardFloors));
        if (index.Partner >= 0)
            tip.AddPanel(RunComparisonScreen.RoomPanel(partner, 1, act, index.Partner, height, sideTitle: Comparison("Partner"), rewardFloors: rewardFloors));
        var box = tip;
        void Place()
        {
            if (tip == box) box.Place(owner!.GetGlobalRect(), true);
        }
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
        if (owner != null) owner.TreeExiting -= ClearTip;
        delay.Stop();
        hoverCheck.Stop();
        tip?.QueueFree();
        tip = null;
        owner = null;
    }
}
