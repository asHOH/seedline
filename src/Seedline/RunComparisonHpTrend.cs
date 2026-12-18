using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rooms;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static readonly Color[] HpRunColors = [new("ffcd59"), new("6bd5ff")];
    private const int LowHp = 20;
    private static readonly Gradient SoloHpGradient = HpGradient("ff4545", "ffb045", "65ed89");
    private static readonly Gradient[] PairedHpGradients =
    [
        HpGradient("ff542d", "ffd54c", "fff69a"),
        HpGradient("4673fa", "6bd5ff", "57ffd2")
    ];

    private static Gradient HpGradient(string empty, string middle, string full) => new()
    {
        InterpolationColorSpace = Gradient.ColorSpace.Oklab,
        Offsets = [0, .5f, 1],
        Colors = [new(empty), new(middle), new(full)]
    };

    internal static Color HpColor(float hp, float maxHp, int? comparisonSide = null)
    {
        var gradient = comparisonSide is int side ? PairedHpGradients[side] : SoloHpGradient;
        // Reserve the first quarter for the same absolute danger range in every run.
        if (hp <= LowHp) return gradient.Sample(.25f * hp / LowHp);
        if (maxHp <= LowHp) return HpRunColors[comparisonSide ?? 0];
        return gradient.Sample(.25f + .75f * Mathf.InverseLerp(LowHp, maxHp, hp));
    }

    // Stretch maps the texture by distance along the line. Interpolate HP before
    // coloring so a steep drop crosses the same thresholds as a gradual one.
    private static ImageTexture HpStroke(List<Vector2> points, List<Vector2> health, int? comparisonSide)
    {
        var distances = new float[points.Count];
        for (var i = 1; i < points.Count; i++)
            distances[i] = distances[i - 1] + points[i - 1].DistanceTo(points[i]);
        var width = Mathf.CeilToInt(distances[^1]);
        using var image = Image.CreateEmpty(width, 1, false, Image.Format.Rgba8);
        var next = 1;
        for (var x = 0; x < width; x++)
        {
            var distance = (x + .5f) * distances[^1] / width;
            while (distance > distances[next]) next++;
            var t = Mathf.InverseLerp(distances[next - 1], distances[next], distance);
            var hp = health[next - 1].Lerp(health[next], t);
            image.SetPixel(x, 0, HpColor(hp.X, hp.Y, comparisonSide));
        }
        return ImageTexture.CreateFromImage(image);
    }

    // Replace the sprite hue rather than multiplying it by a competing run color.
    private static readonly ShaderMaterial HpRoomInk = new()
    {
        Shader = new Shader { Code = """
            shader_type canvas_item;
            uniform int detail_channel = -1;
            varying vec3 ink;
            void vertex() {
                ink = COLOR.rgb;
                COLOR.rgb = vec3(1.0);
            }
            void fragment() {
                float light = max(COLOR.r, max(COLOR.g, COLOR.b));
                float shade = smoothstep(0.02, 0.7, light);
                if (detail_channel >= 0) {
                    shade = mix(0.32, 1.0, smoothstep(0.10, 0.48, COLOR[detail_channel]));
                }
                COLOR.rgb = ink * shade;
            }
            """ }
    };
    // Red separates the shop emblem from the green bag. Green separates both the
    // flame from its red outline and the elite's pink eyes from its purple face.
    private static readonly ShaderMaterial ShopInk = DetailInk(0);
    private static readonly ShaderMaterial FlameAndEliteInk = DetailInk(1);

    private static ShaderMaterial DetailInk(int channel)
    {
        var material = new ShaderMaterial { Shader = HpRoomInk.Shader };
        material.SetShaderParameter("detail_channel", channel);
        return material;
    }

    private readonly List<Action<bool>> hpPreviews = [];
    private bool showingHp;

    private TextureButton ConfigureHpTrend(Control canvas)
    {
        var hpTrend = new TextureButton
        {
            Name = "HpTrend",
            AccessibilityName = Comparison("HP trend"),
            MouseDefaultCursorShape = Control.CursorShape.Help,
            FocusMode = Control.FocusModeEnum.None,
            Size = new(44, 44)
        };
        static Texture2D Heart(string fill, string outline) => SvgIcon(
            $"<path fill='#{fill}' stroke-width='3' d='M16 28C13 25 2 19 2 11C2 3 12 2 16 8C20 2 30 3 30 11C30 19 19 25 16 28Z'/>" +
            "<path stroke='#ffaaa1' stroke-width='2' d='M7 12Q7 8 11 9'/>", new Color(outline), 44);
        hpTrend.TextureNormal = Heart("cf3947", "dfbb72");
        hpTrend.TextureHover = Heart("ff5258", "fff0bb");
        hpTrend.TextureClickMask = new();
        hpTrend.TextureClickMask.CreateFromImageAlpha(hpTrend.TextureNormal.GetImage());
        canvas.AddChild(hpTrend);

        void Show(bool show)
        {
            if (showingHp == show) return;
            if (show) ClearRoomDetails();
            selectionFrame.Modulate = show ? Colors.Transparent : Colors.White;
            showingHp = show;
            foreach (var preview in hpPreviews) preview(show);
        }
        hpTrend.MouseEntered += () => Show(true);
        hpTrend.MouseExited += () => Show(false);
        hpTrend.Hidden += () => Show(false);
        return hpTrend;
    }

    private static int PeakHp(RoomRun run) => run.MapPointHistory.SelectMany(points => points)
        .Select(point => point.GetEntry(run.PlayerId).CurrentHp).DefaultIfEmpty().Max();

    private const int HpLabelSize = 17;
    internal readonly record struct HpChartLayout(int Height, int IconSize, float ZeroY, float FullRange, int Peak)
    {
        // Dividing first can round touching markers into an overlap.
        internal float Y(int hp) => ZeroY - FullRange * hp / Peak;
        internal bool Overlaps(int left, int right) => Math.Abs(Y(left) - Y(right)) < IconSize;
    }

    internal static HpChartLayout LayoutHpChart(RoomRun? solo, int act, bool singleRow, int peak)
    {
        const int rowHeight = 58;
        if (solo == null)
        {
            var height = singleRow ? rowHeight : 104;
            var size = singleRow ? 16 : 20;
            var inset = size / 2 + (singleRow ? 1 : HpLabelSize);
            return new(height, size, height - inset, height - 2 * inset, peak);
        }

        // Reserve the plotted range before hover. Trim unused space above and below
        // each act without changing the run-wide scale or the room icon size.
        const int icon = 30;
        const float fullRange = 105; // About one and a half room spacings from zero to peak HP.
        var values = solo.MapPointHistory[act].Select(p => p.GetEntry(solo.PlayerId).CurrentHp).DefaultIfEmpty().ToArray();
        var low = values.Min();
        var high = values.Max();
        var span = fullRange * (high - low) / peak;
        var row = Math.Max(rowHeight, Mathf.CeilToInt(icon + HpLabelSize + span));
        // Center the line in the remaining space below the labels, including flat acts.
        var topY = (row + HpLabelSize - span) / 2;
        return new(row, icon, topY + fullRange * high / peak, fullRange, peak);
    }

    private static Control BuildHpChart(SavedRun a, SavedRun? b, int act, RunComparisonData.RouteColumn[] columns,
        Dictionary<(int Side, int Slot), Texture2D> icons, float gap, HpChartLayout layout)
    {
        var layer = new Control { Name = $"HpChart{act}", MouseFilter = Control.MouseFilterEnum.Ignore };
        var size = layout.IconSize;
        var compactPair = b != null && layout.Height < 80;
        var offset = size / 2 + 9;
        var paths = new List<Vector2>[] { [], [] };
        var health = new List<Vector2>[] { [], [] };
        int? ComparisonSide(int side) => b == null ? null : side;
        int?[] previous = [null, null];
        var markers = new List<Control>();
        foreach (var column in columns)
        {
            var x = 27 + column.Index * gap;
            var leftPoint = column.A is int ai ? a.Room.MapPointHistory[act][ai] : null;
            var rightPoint = column.B is int bi ? b!.Room.MapPointHistory[act][bi] : null;
            var leftStats = leftPoint?.GetEntry(a.Room.PlayerId);
            var rightStats = rightPoint?.GetEntry(b!.Room.PlayerId);
            var leftHp = leftStats?.CurrentHp;
            var rightHp = rightStats?.CurrentHp;
            var sharedChange = leftHp == rightHp && leftHp != previous[0] && rightHp != previous[1];
            var close = leftHp is int l && rightHp is int r && layout.Overlaps(l, r);
            var merge = close && column.Shared;
            var stack = close && !column.Shared;
            var neutral = column.Shared && leftPoint?.MapPointType is MapPointType.Unknown or MapPointType.Treasure;

            void Plot(int side, int? other)
            {
                var stats = side == 0 ? leftStats : rightStats;
                if (stats == null) return;
                var value = stats.CurrentHp;
                var y = layout.Y(value);
                paths[side].Add(new(x, y));
                health[side].Add(new(value, stats.MaxHp));
                var above = other == null || value > other || value == other && side == 0;
                // Leave the lines at the recorded HP. Only move overlapping markers.
                var markerY = close && other is int partnerHp ? (y + layout.Y(partnerHp)) / 2 : y;
                if (stack) markerY += above ? -size / 2 : size / 2;
                if (!merge || side == 0)
                {
                    var texture = icons[(column.Shared ? 0 : side, column.Index)];
                    var icon = RoomIcon(texture, "", size);
                    icon.Name = $"HpRoom{side}_{act}_{column.Index}";
                    icon.MouseFilter = Control.MouseFilterEnum.Ignore;
                    if (b != null && (!column.Shared || neutral))
                    {
                        var point = side == 0 ? leftPoint : rightPoint;
                        icon.Material = neutral ? HpRoomInk : point!.Rooms[0].RoomType switch
                        {
                            RoomType.Elite or RoomType.RestSite => FlameAndEliteInk,
                            RoomType.Shop => ShopInk,
                            _ => HpRoomInk
                        };
                        icon.SelfModulate = neutral ? Colors.White : HpRunColors[side];
                    }
                    icon.Position = new Vector2(x, markerY) - Vector2.One * size / 2;
                    markers.Add(icon);
                }
                if (previous[side] == value) return;
                previous[side] = value;
                if (sharedChange && side == 1) return;
                var color = sharedChange ? Colors.White : HpColor(value, stats.MaxHp, ComparisonSide(side));
                var label = Text(value.ToString(), HpLabelSize, color, false);
                label.Name = $"HpValue{side}_{act}_{column.Index}";
                label.AddThemeConstantOverride("outline_size", 5);
                label.AddThemeColorOverride("font_outline_color", new Color("0b111b"));
                label.Size = label.GetCombinedMinimumSize();
                if (b == null)
                {
                    // Center in the room column even if font metrics change on entering the tree.
                    label.Size = new(gap, label.Size.Y);
                    label.HorizontalAlignment = HorizontalAlignment.Center;
                }
                if (compactPair || stack)
                {
                    // Keep labels beside stacked markers and compact shared routes.
                    if (stack && !sharedChange) y = markerY;
                    else if (!sharedChange && other is int partner && Math.Abs(y - layout.Y(partner)) < 20)
                    {
                        var middle = Math.Clamp((y + layout.Y(partner)) / 2, 19, layout.Height - 19);
                        y = middle + (above ? -10 : 10);
                    }
                    label.Position = new(x + size / 2 + 3, y - label.Size.Y / 2);
                }
                else label.Position = new Vector2(x, y + (above ? -offset : offset)) - label.Size / 2;
                markers.Add(label);
            }
            Plot(0, rightHp);
            Plot(1, leftHp);
        }
        for (var side = 0; side < paths.Length; side++)
        {
            if (paths[side].Count < 2) continue;
            var line = new Line2D
            {
                Name = $"HpLine{side}_{act}",
                DefaultColor = new Color(Colors.White, .8f),
                Texture = HpStroke(paths[side], health[side], ComparisonSide(side)),
                Width = 4,
                TextureMode = Line2D.LineTextureMode.Stretch,
                Material = CurveCoverage,
                Points = paths[side].ToArray()
            };
            layer.AddChild(line);
        }
        foreach (var marker in markers) layer.AddChild(marker);
        return layer;
    }
}
