using Godot;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.ComparisonUi;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private ActMiniMap? shownActMap;

    private void BindActMap(Label title, SavedRun a, SavedRun? b, int act)
    {
        title.Name = $"ActTitle{act}";
        title.MouseFilter = Control.MouseFilterEnum.Pass;
        title.FocusMode = Control.FocusModeEnum.All;
        ActMiniMap? preview = null;
        void Place()
        {
            if (preview == null || !preview.Visible) return;
            var anchor = title.GetGlobalRect();
            var bounds = root.GetGlobalRect().Grow(-8);
            var scale = Math.Min(1.25f, Math.Min(bounds.Size.Y / preview.Size.Y, bounds.Size.X / preview.Size.X));
            preview.Scale = Vector2.One * scale;
            var size = preview.Size * scale;
            var x = anchor.End.X + 8;
            if (x + size.X > bounds.End.X) x = anchor.Position.X - 8 - size.X;
            preview.GlobalPosition = new Vector2(Math.Clamp(x, bounds.Position.X, Math.Max(bounds.Position.X, bounds.End.X - size.X)),
                Math.Clamp(anchor.GetCenter().Y - size.Y / 2, bounds.Position.Y, Math.Max(bounds.Position.Y, bounds.End.Y - size.Y)));
        }
        void Show()
        {
            if (menuBackdrop.Visible || roomDetails?.IsGrabbed == true) return;
            ClearRoomDetails();
            preview ??= ActMiniMap.Create(a, b, act);
            if (preview == null) return;
            if (shownActMap != preview) shownActMap?.Hide();
            shownActMap = preview;
            if (preview.GetParent() == null) root.AddChild(preview);
            preview.Show();
            preview.MoveToFront();
            Place();
        }
        void Hide()
        {
            if (preview?.GetParent() == null) return;
            preview.Hide();
            root.RemoveChild(preview);
            if (shownActMap == preview) shownActMap = null;
        }
        title.MouseEntered += Show;
        title.FocusEntered += Show;
        title.MouseExited += Hide;
        title.FocusExited += Hide;
        root.Resized += Place;
        title.TreeExiting += () =>
        {
            root.Resized -= Place;
            if (shownActMap == preview) shownActMap = null;
            preview?.QueueFree();
        };
    }

    private sealed partial class ActMiniMap : Control
    {
        private sealed record Visit(MapPointType Type, Texture2D? Icon);
        private sealed class Sheet(ActModel model)
        {
            internal readonly ActModel Model = model;
            internal readonly Dictionary<MapCoord, MapPointType> Nodes = [];
            internal readonly HashSet<(MapCoord From, MapCoord To)> Paths = [];
            internal readonly Dictionary<MapCoord, Visit> Visits = [];
            internal readonly HashSet<MapCoord> SpoilsChests = [];
            internal readonly HashSet<MapCoord> CoatFights = [];
            internal float DisplayWidth = Width;
            internal readonly Dictionary<(MapCoord From, MapCoord To), bool> Steps = [];
            internal (MapCoord From, MapCoord To)? ExtraBoss;
            internal readonly Dictionary<int, float> RowOffsets = [];

            internal float ArrangeRows(Sheet? partner)
            {
                if ((ExtraBoss ?? partner?.ExtraBoss) is { } boss)
                {
                    Nodes[boss.To] = MapPointType.Boss;
                    Paths.Add(boss);
                }
                foreach (var (at, visit) in Visits.Concat(partner?.Visits ?? [])) Nodes[at] = visit.Type;
                var last = Math.Max(1, Nodes.Keys.Max(c => c.row));
                var pitch = (BaseHeight - 2 * EndMargin) / last;
                // Key each gap by its upper row, so consecutive bosses share one 1.3x gap.
                var extra = new Dictionary<int, float>();
                void Widen(int gap, float weight) => extra[gap] = Math.Max(extra.GetValueOrDefault(gap), weight);
                foreach (var (at, type) in Nodes)
                {
                    var weight = type switch { MapPointType.Ancient => .1f, MapPointType.Boss => .3f, _ => 0f };
                    if (weight == 0) continue;
                    if (at.row > 0) Widen(at.row, weight);
                    if (at.row < last) Widen(at.row + 1, weight);
                }
                foreach (var row in Nodes.Keys.Select(c => c.row).Distinct())
                    RowOffsets[row] = pitch * (row + extra.Where(g => g.Key <= row).Sum(g => g.Value));
                return BaseHeight + pitch * extra.Values.Sum();
            }

            internal bool HasLayout;
            internal bool SameLayout(Sheet other) => HasLayout && other.HasLayout && Model.Id == other.Model.Id &&
                !(Visits.Keys.Any(v => v.col == Unlocated) && other.Visits.Keys.Any(v => v.col == Unlocated)) &&
                Nodes.Count == other.Nodes.Count && Nodes.All(n => other.Nodes.TryGetValue(n.Key, out var type) && n.Value == type) &&
                Paths.SetEquals(other.Paths);
        }

        private const float Width = 308, BaseHeight = 560, EndMargin = 23;
        private const int Unlocated = 8;
        private const float RouteWidth = 4;
        // Same relative luminance (~0.524) as the gold and blue route inks.
        private static readonly Color SharedInk = new("94ce90");
        private static readonly Shader RoundedParchment = new()
        {
            Code = """
                shader_type canvas_item;
                uniform vec2 preview_size;
                uniform float split_x;
                uniform vec4 frame_color : source_color;
                varying vec2 map_position;
                void vertex() { map_position = VERTEX; }
                void fragment() {
                    // Round each parchment separately, including the three-unit inset frame.
                    bool right = map_position.x >= split_x && split_x < preview_size.x;
                    vec2 origin = vec2(right ? split_x : 0.0, 0.0);
                    vec2 half_size = vec2(right ? preview_size.x - split_x : split_x, preview_size.y) * 0.5;
                    vec2 q = abs(map_position - origin - half_size) - half_size + 12.0;
                    float edge = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - 12.0;
                    float aa = max(fwidth(edge) * 0.5, 0.001);
                    COLOR.rgb = mix(COLOR.rgb, frame_color.rgb, smoothstep(-3.0 - aa, -3.0 + aa, edge));
                    COLOR.a *= 1.0 - smoothstep(-aa, aa, edge);
                }
                """
        };
        private readonly List<(Sheet Base, Sheet? Partner, bool Right)> sheets = [];
        private readonly Dictionary<MapPointType, Texture2D> icons = [];
        private static readonly Texture2D QuestMarker = GD.Load<Texture2D>("res://images/packed/map/icons/map_spoils_map_marker.png");
        private static readonly Texture2D GoldMarker = RecolorMarker(Gold, GoldRoomFill);
        private static readonly Texture2D BlueMarker = RecolorMarker(Blue, BlueRoomFill);
        private Texture2D coatMarker = QuestMarker;

        private static Texture2D RecolorMarker(Color ink, Color border)
        {
            using var image = QuestMarker.GetImage();
            if (image.IsCompressed()) image.Decompress();
            image.Convert(Image.Format.Rgba8);
            var red = new Color("b02b1c");
            var brown = new Color("a48e74");
            for (int y = 0; y < image.GetHeight(); y++)
                for (int x = 0; x < image.GetWidth(); x++)
                {
                    var pixel = image.GetPixel(x, y);
                    // Both red inks have the same green channel to within one byte, including the darker dashed tail.
                    var borderMix = Mathf.Clamp(Mathf.InverseLerp(red.G, brown.G, pixel.G), 0, 1);
                    var shadedInk = ink * (pixel.R / red.R);
                    image.SetPixel(x, y, new Color(shadedInk.Lerp(border, borderMix), pixel.A));
                }
            return ImageTexture.CreateFromImage(image);
        }

        public ActMiniMap() => Draw += DrawMaps;

        internal static ActMiniMap? Create(SavedRun a, SavedRun? b, int act)
        {
            var left = Read(a, act);
            var right = b == null ? null : Read(b, act);
            if (left == null && right == null) return null;
            var view = new ActMiniMap { Name = "ActMapPreview", MouseFilter = MouseFilterEnum.Ignore };
            var leftCoat = HadFurCoat(a);
            var rightCoat = b != null && HadFurCoat(b);
            if (leftCoat != rightCoat) view.coatMarker = leftCoat ? GoldMarker : BlueMarker;
            if (left != null && right != null && left.SameLayout(right))
                view.sheets.Add((left, right, false));
            else
            {
                if (left != null && right != null)
                {
                    var leftCompass = RunComparisonData.GoldenCompassAct(a.Json) == act;
                    var rightCompass = RunComparisonData.GoldenCompassAct(b!.Json) == act;
                    if (leftCompass != rightCompass) (leftCompass ? left : right).DisplayWidth = Width * .3f;
                }
                if (left != null) view.sheets.Add((left, null, false));
                if (right != null) view.sheets.Add((right, null, true));
            }
            var height = BaseHeight;
            foreach (var (sheet, partner, _) in view.sheets)
                height = Math.Max(height, sheet.ArrangeRows(partner));
            view.Size = new(view.sheets.Sum(s => s.Base.DisplayWidth), height);
            var parchment = new ShaderMaterial { Shader = RoundedParchment };
            parchment.SetShaderParameter("preview_size", view.Size);
            parchment.SetShaderParameter("split_x", view.sheets[0].Base.DisplayWidth);
            parchment.SetShaderParameter("frame_color", Ink);
            view.Material = parchment;
            return view;
        }

        private static bool HadFurCoat(SavedRun run)
        {
            var id = new ModelId("RELIC", "FUR_COAT");
            return run.History.Players[0].Relics.Any(r => r.Id == id) ||
                run.History.MapPointHistory.SelectMany(act => act).SelectMany(point => point.PlayerStats)
                    .Any(s => s.IsAffectedByFurCoat || s.RelicsRemoved.Contains(id) || s.RelicChoices.Any(c => c.wasPicked && c.choice == id));
        }

        private static Sheet? Read(SavedRun run, int act)
        {
            if (run.History.MapPointHistory.ElementAtOrDefault(act) is not { Count: > 0 } entries ||
                run.History.Acts.ElementAtOrDefault(act) is not { } id) return null;
            if (ModelDb.GetByIdOrNull<ActModel>(id) is not { } model) return null;
            var sheet = new Sheet(model);
            var map = Rebuild(run, act, model);
            var firstFloor = run.Room.Floor(act, 0);
            MapCoord? previous = null;
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.Rooms.FirstOrDefault() is not { } room) { previous = null; continue; }
                var type = entry.MapPointType;
                var at = RunComparisonData.RecordedCoordinate(run.Records, act, i);
                // Without recorded coordinates, keep the route in a separate lane rather than guessing branches.
                var coord = at is { } p ? new MapCoord(p.Column, p.Row) : new MapCoord(Unlocated, i);
                if (i == 0 && at != null && coord == map?.StartingMapPoint.coord)
                    map.StartingMapPoint.PointType = type;
                if (at != null && map?.GetPoint(coord)?.PointType != type) map = null;
                var path = type is MapPointType.Ancient or MapPointType.Boss && room.ModelId != null
                    ? ImageHelper.GetRoomIconPath(type, room.RoomType, room.ModelId) : null;
                sheet.Visits[coord] = new(type, path == null ? null : GD.Load<Texture2D>(path));
                if (entry.PlayerStats.Any(s => s.IsAffectedByFurCoat)) sheet.CoatFights.Add(coord);
                if (entry.PlayerStats.Any(s => s.CompletedQuests.Contains(new("CARD", "SPOILS_MAP")))) sheet.SpoilsChests.Add(coord);
                if (previous is { } from && from != coord && (from.col == Unlocated) == (coord.col == Unlocated))
                    sheet.Steps[(from, coord)] = RunComparisonData.UsedBootsOnFloor(run.Records, firstFloor + i);
                previous = coord;
            }
            if (sheet.Visits.Count == 0) return null;
            if (map != null)
            {
                sheet.HasLayout = true;
                var nodes = map.GetAllMapPoints().Append(map.StartingMapPoint).Append(map.BossMapPoint);
                // A10 appends one boss to the same map; compare the common layout before adding that tail.
                if (map.SecondBossMapPoint is { } second) sheet.ExtraBoss = (map.BossMapPoint.coord, second.coord);
                foreach (var node in nodes)
                {
                    sheet.Nodes[node.coord] = node.PointType;
                    if (map is SpoilsActMap && node.PointType == MapPointType.Treasure) sheet.SpoilsChests.Add(node.coord);
                    foreach (var child in node.Children)
                        if (child != map.SecondBossMapPoint) sheet.Paths.Add((node.coord, child.coord));
                }
            }
            foreach (var coat in run.History.Players[0].Relics.Where(r => r.Id == new ModelId("RELIC", "FUR_COAT")))
            {
                var props = coat.Props;
                if (props?.ints?.Any(p => p.name == "FurCoatActIndex" && p.value == act) != true ||
                    props.bools?.Any(p => p.name == "FurCoatCoordsSet" && p.value) != true) continue;
                var cols = props.intArrays?.Find(p => p.name == "FurCoatCoordCols").value;
                var rows = props.intArrays?.Find(p => p.name == "FurCoatCoordRows").value;
                if (cols == null || rows == null || rows.Length != cols.Length) continue;
                for (var i = 0; i < rows.Length; i++)
                {
                    var at = new MapCoord(cols[i], rows[i]);
                    var type = map?.GetPoint(at)?.PointType ?? sheet.Visits.GetValueOrDefault(at)?.Type;
                    if (type is MapPointType.Monster or MapPointType.Elite) sheet.CoatFights.Add(at);
                }
            }
            return sheet;
        }

        private static ActMap? Rebuild(SavedRun run, int act, ActModel model)
        {
            var h = run.History;
            if (string.IsNullOrEmpty(h.Seed) ||
                h.BuildId != ModEntry.GameBuild.Split('/')[0] || !h.Modifiers.All(RunModifiers.SupportsHistory) ||
                RunComparisonData.BuildFromRecords(run.Records).ConflictsWith(new(ModEntry.GameBuild, true, false))) return null;
            var layout = RunComparisonData.RecordedLayout(run.Json, act);
            if (layout == ActLayout.GoldenCompass) return new GoldenPathActMap(NullRunState.Instance);
            var spoils = layout == ActLayout.Spoils;
            if (spoils && !RunComparisonData.SupportsSpoilsHistoryLayout(run.Records)) return null;
            var hunterId = new ModelId("MODIFIER", "BIG_GAME_HUNTER");
            var hunter = h.Modifiers.Any(m => m.Id == hunterId);
            var seed = new RunRngSet(h.Seed).Seed;
            var rng = new Rng(seed, $"act_{act + 1}_map");
            var counts = new HistoryMapCounts(model.GetMapPointTypes(rng), h.Ascension);
            var second = act == h.Acts.Count - 1 && h.Ascension >= (int)AscensionLevel.DoubleBoss;
            RunState? state = null;
            if (spoils || hunter)
            {
                state = RunState.CreateForNewRun([HistoryPreviews.CreateOwner(h.Players[0].Character, h.Players[0].Id)], h.Acts.Select(id => SaveUtil.ActOrDeprecated(id).ToMutable()).ToList(),
                    [], h.GameMode, h.IsCustomGame, h.Ascension, h.Seed);
                state.CurrentActIndex = act;
                // Big Game Hunter only needs to know whether to include the second boss point.
                if (second) state.Act.SetSecondBossEncounter(model.BossDiscoveryOrder.First());
            }
            ActMap map = spoils ? new SpoilsActMap(state!, counts) : new StandardActMap(rng, model, false, false, second, counts);
            return hunter && ModelDb.GetByIdOrNull<ModifierModel>(hunterId) is { } bigGameHunter
                ? bigGameHunter.ModifyGeneratedMap(state!, map, act) : map;
        }

        private void DrawMaps()
        {
            for (var i = 0; i < sheets.Count; i++)
            {
                var (sheet, partner, right) = sheets[i];
                var offset = new Vector2(i == 0 ? 0 : sheets[0].Base.DisplayWidth, 0);
                var area = new Rect2(offset, new(sheet.DisplayWidth, Size.Y));
                DrawRect(area, Ink);
                // Use the painted center of the act's parchment, not its transparent widescreen margins.
                var paper = sheet.Model.MapMidBg;
                var source = paper.GetSize();
                DrawTextureRectRegion(paper, area.Grow(-3), new Rect2(source.X * .15f, 0, source.X * .7f, source.Y));
                var nodes = sheet.Nodes;
                var maxCol = Math.Max(6, nodes.Keys.Max(c => c.col));
                Vector2 Center(MapCoord c) => offset + new Vector2(24 + c.col * (sheet.DisplayWidth - 48) / maxCol,
                    Size.Y - EndMargin - sheet.RowOffsets[c.row]);
                foreach (var (from, to) in sheet.Paths)
                    DrawDashedLine(Center(from), Center(to), sheet.Model.MapUntraveledColor, 1.6f, 4, true, true);
                Color InkFor(bool first, bool second) => first && second ? SharedInk :
                    first ? (right ? Blue : Gold) : second ? Blue : Colors.White;
                var firstSteps = sheet.Steps;
                var secondSteps = partner?.Steps ?? [];
                foreach (var edge in firstSteps.Keys.Union(secondSteps.Keys))
                {
                    var first = firstSteps.TryGetValue(edge, out var firstJump);
                    var second = secondSteps.TryGetValue(edge, out var secondJump);
                    var color = InkFor(first, second);
                    var from = Center(edge.From);
                    var to = Center(edge.To);
                    if (firstJump || secondJump)
                    {
                        using var curve = MapRouteInk.JumpCurve(from, to);
                        var length = curve.GetBakedLength();
                        for (float t = 0; t < length; t += 9)
                            DrawLine(curve.SampleBaked(t), curve.SampleBaked(Math.Min(length, t + 5)), color, RouteWidth, true);
                    }
                    else DrawLine(from, to, color, RouteWidth, true);
                }
                foreach (var (coord, type) in nodes)
                {
                    var center = Center(coord);
                    var v = sheet.Visits.GetValueOrDefault(coord);
                    var p = partner?.Visits.GetValueOrDefault(coord);
                    var landmark = type is MapPointType.Ancient or MapPointType.Boss;
                    // Normal atlas sprites have transparent margins. Size the artwork separately from its disc.
                    var (iconSize, discRadius) = type switch
                    {
                        MapPointType.Ancient => (34, 19),
                        MapPointType.Boss => (40, 20),
                        _ => (32, 13)
                    };
                    var color = InkFor(v != null, p != null);
                    if (v != null || p != null) DrawCircle(center, discRadius, color, true, -1, true);
                    var icon = v?.Icon ?? p?.Icon;
                    if (icon == null && !landmark)
                    {
                        if (!icons.TryGetValue(type, out icon))
                            icons[type] = icon = GD.Load<Texture2D>(NNormalMapPoint.IconPath(NNormalMapPoint.IconName(type)));
                    }
                    if (icon == null) { DrawCircle(center, iconSize / 6f, Ink, true, -1, true); continue; }
                    var size = icon.GetSize() * ((float)iconSize / Math.Max(icon.GetWidth(), icon.GetHeight()));
                    DrawTextureRect(icon, new Rect2(center - size / 2, size), false);
                    var marker = new Rect2(center + new Vector2(1, -14), new Vector2(18, 18));
                    if (sheet.SpoilsChests.Contains(coord) || partner?.SpoilsChests.Contains(coord) == true)
                        DrawTextureRect(QuestMarker, marker, false);
                    else if (sheet.CoatFights.Contains(coord) || partner?.CoatFights.Contains(coord) == true)
                        DrawTextureRect(coatMarker, marker, false);
                }
            }
        }
    }
}

// Vanilla reads elite density from the active run. A history preview uses the saved Ascension.
internal sealed class HistoryMapCounts : MapPointTypeCounts
{
    internal HistoryMapCounts(MapPointTypeCounts rolled, int ascension) : base(rolled.NumOfUnknowns, rolled.NumOfRests) =>
        NumOfElites = ascension >= (int)AscensionLevel.SwarmingElites ? 8 : 5;
}
