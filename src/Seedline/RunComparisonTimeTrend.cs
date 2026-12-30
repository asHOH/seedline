using Godot;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed record TimeChartData(double?[] Left, double?[] Right, double ReferenceSeconds)
{
    private readonly double?[] _longest = [Left.Max(), Right.Max()];

    internal bool IsLongest(int side, double seconds) => seconds == _longest[side];

    internal static TimeChartData? Create(RoomRun a, RoomRun? b)
    {
        static double?[] Seconds(RoomRun run) => run.MapPointHistory.SelectMany(act => act)
            .Select((point, i) => point.Rooms.Count == 0 ? null :
                run.Timing(i + 1, run.IsFinalBoss(i + 1, point)).TotalSeconds).ToArray();
        return FromSeconds(Seconds(a), b == null ? [] : Seconds(b));
    }

    internal static TimeChartData? FromSeconds(double?[] left, double?[] right)
    {
        var times = left.Concat(right).OfType<double>().OrderDescending().ToArray();
        if (times.Length == 0) return null;
        // Pool all acts and both runs. Below 20 observations the nearest-rank
        // 95th percentile is the maximum, so one pause could set the scale.
        var reference = times.Length < 20 ? 120 : Math.Max(90, times[times.Length / 20]);
        return new(left, right, reference);
    }
}

internal sealed partial class RunComparisonScreen
{
    private TextureButton ConfigureTimeTrend(Control canvas)
    {
        var timer = new TextureButton
        {
            Name = "TimeTrend",
            AccessibilityName = Comparison("Time per floor"),
            FocusMode = Control.FocusModeEnum.None,
            Size = new(44, 44),
            TextureNormal = GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/timer_icon.tres"),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
            SelfModulate = Muted
        };
        timer.MouseEntered += () => timer.SelfModulate = Colors.White;
        timer.MouseExited += () => timer.SelfModulate = Muted;
        BindTrend(canvas, timer, RoutePreview.Time);
        return timer;
    }

    private const int TimeRoomSize = 19;
    private const int TimeLabelHeight = 20;

    // The gold and blue peaks have the same relative luminance.
    private static readonly Gradient[] TimeGradients = [TimeGradient("f1c255"), TimeGradient("6bd5ff")];

    private static Gradient TimeGradient(string peak) => new()
    {
        InterpolationColorSpace = Gradient.ColorSpace.Oklab,
        Offsets = [0, 1],
        Colors = [Background, new(peak)]
    };

    private static (Color Prefix, Color Digits) SubminuteInk(double seconds, Color linearTile, Color ink)
    {
        var full = ink.SrgbToLinear();
        var contrast = (full.Luminance + .05f) / (linearTile.Luminance + .05f);
        var scale = .3f + .7f * Math.Min(1, (float)seconds / 10);
        // In linear RGB the contrast ratio interpolates from 1 (tile) to full contrast.
        Color Scaled(float ratio) => linearTile.Lerp(full, (ratio * scale - 1) / (contrast - 1)).LinearToSrgb();
        return (Scaled(4.65f), seconds < 10 ? Scaled(contrast) : ink);
    }

    private static Control TimeValue(double? seconds, Color background, Color ink)
    {
        const int minutesSize = 17;
        const int zeroSize = 11;
        const int secondsSize = 13;
        var value = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        var text = RunFormat.FloorDuration(seconds);
        float width = 0;
        void AddPart(string part, int size, Color color, string field,
            HorizontalAlignment alignment = HorizontalAlignment.Left, int? fieldSize = null)
        {
            var label = Text(part, size, color, false);
            label.HorizontalAlignment = alignment;
            var font = label.GetThemeFont("font");
            var baseline = (TimeLabelHeight - font.GetHeight(minutesSize)) / 2 + font.GetAscent(minutesSize);
            label.Position = new(width, baseline - font.GetAscent(size));
            // Measure the final font before entering the tree. Label keeps the last glyph's spacing.
            var bounds = font.GetStringSize(field, fontSize: fieldSize ?? size);
            label.Size = new(bounds.X + font.GetSpacing(TextServer.SpacingType.Glyph), bounds.Y);
            value.AddChild(label);
            width += label.Size.X;
        }
        var colon = text.IndexOf(':');
        if (colon < 0) AddPart(text, 16, ink, text, HorizontalAlignment.Center);
        else
        {
            var fraction = text[0] == '<';
            var minutes = text[(fraction ? 1 : 0)..colon];
            var zero = minutes == "0";
            var (prefix, digits) = zero ? SubminuteInk(seconds!.Value, background.SrgbToLinear(), ink) : (ink, ink);
            if (fraction) AddPart("<", secondsSize, digits, "<", HorizontalAlignment.Right);
            // Reserve a full minute digit even for a smaller zero so the seconds stay aligned.
            AddPart(minutes, zero ? zeroSize : minutesSize, prefix, new string('0', minutes.Length),
                HorizontalAlignment.Right, fraction ? zeroSize : minutesSize);
            AddPart(":", secondsSize, prefix, ":");
            AddPart(text[(colon + 1)..], secondsSize, digits, "00");
        }
        value.Size = new(width, TimeLabelHeight);
        return value;
    }

    private static (Color Tile, Color Ink) TimeColors(double? seconds, int side, TimeChartData times)
    {
        if (seconds is not { } duration) return (Background, Muted);

        // Heat rises linearly until a displayed 1:30, then approaches the peak without clipping.
        const double pivot = 89.5;
        const double pivotHeat = .59;
        var extra = duration - pivot;
        var heat = (float)(extra < 0
            ? pivotHeat * duration / pivot
            : pivotHeat + (1 - pivotHeat) * extra / (extra + times.ReferenceSeconds / 2));
        var tile = TimeGradients[side].Sample(heat);
        if (times.IsLongest(side, duration))
        {
            var shade = tile.SrgbToLinear().Luminance + .05f;
            var blackContrast = shade / .05f;
            var whiteContrast = 1.05f / shade;
            if (blackContrast >= whiteContrast) return (tile, Colors.Black);
        }
        var ink = ChartRunColors[side].Lerp(Colors.White, Math.Min(1, (float)(1.1 * duration / pivot)));
        return (tile, ink);
    }

    internal static Control TimeTile(string name, TimeChartData times, int side, int floor, float width)
    {
        var seconds = (side == 0 ? times.Left : times.Right)[floor - 1];
        var (background, ink) = TimeColors(seconds, side, times);
        var tile = new Panel
        {
            Name = $"TimeTile{name}",
            Size = new(width, 24),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var style = new StyleBoxFlat { BgColor = background };
        style.SetCornerRadiusAll(4);
        tile.AddThemeStyleboxOverride("panel", style);

        var label = TimeValue(seconds, background, ink);
        label.Name = $"TimeValue{name}";
        label.Scale = Vector2.One * Math.Min(1, (width - 3) / label.Size.X);
        label.Position = (tile.Size - label.Size * label.Scale) / 2;
        tile.AddChild(label);
        return tile;
    }

    private static Control BuildTimeChart(HistorySelection selection, int act,
        Dictionary<(int Side, int Slot), Texture2D> icons, float gap, int height, TimeChartData times)
    {
        var layer = new Control { Name = $"TimeChart{act}", MouseFilter = Control.MouseFilterEnum.Ignore };
        var solo = selection.Right == null;
        var middle = height / 2f;
        foreach (var column in selection.Columns[act])
        {
            var x = 27 + column.Index * gap;
            void Plot(int side, RoomRun run, int index)
            {
                var name = $"{side}_{act}_{column.Index}";
                var direction = side == 0 ? -1 : 1;
                if (!column.Shared || side == 0)
                {
                    var point = run.MapPointHistory[act][index];
                    var icon = ChartRoom(icons[(side, column.Index)], TimeRoomSize, solo ? null : side, point, column.Shared);
                    var offset = solo ? 17 : column.Shared ? 0 : direction * 10;
                    icon.Name = $"TimeRoom{name}";
                    icon.Position = new Vector2(x, middle + offset) - Vector2.One * TimeRoomSize / 2;
                    layer.AddChild(icon);
                }
                var tile = TimeTile(name, times, side, run.Floor(act, index), Math.Min(52, gap - 4));
                var y = middle + (solo ? -11 : direction * 36);
                tile.Position = new Vector2(x, y) - tile.Size / 2;
                layer.AddChild(tile);
            }
            if (column.A is int left) Plot(0, selection.Left.Room, left);
            if (column.B is int right) Plot(1, selection.Right!.Room, right);
        }
        return layer;
    }
}
