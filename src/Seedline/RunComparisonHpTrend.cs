using Godot;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static readonly Color[] HpColors = [new("ffcd59"), new("6bd5ff")];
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
            showingHp = show;
            foreach (var preview in hpPreviews) preview(show);
        }
        hpTrend.MouseEntered += () => Show(true);
        hpTrend.MouseExited += () => Show(false);
        hpTrend.Hidden += () => Show(false);
        return hpTrend;
    }

    private static Control BuildHpChart(SavedRun a, SavedRun? b, int act, RunComparisonData.RouteColumn[] columns,
        Dictionary<(int Side, int Slot), Texture2D> icons, float gap, float height)
    {
        var layer = new Control { Name = $"HpChart{act}", MouseFilter = Control.MouseFilterEnum.Ignore };
        static int Peak(RoomRun run) => run.MapPointHistory.SelectMany(points => points)
            .Select(point => point.GetEntry(run.PlayerId).CurrentHp).DefaultIfEmpty(1).Max();
        var peak = Math.Max(1, Math.Max(Peak(a.Room), b == null ? 0 : Peak(b.Room)));
        var compact = height < 80 && b != null;
        var size = height < 80 ? 14 : 18;
        var offset = size / 2 + 9;
        var top = compact ? 9 : offset + 8;
        var bottom = height - (b == null ? size / 2 : top);
        float Y(int hp) => bottom - (bottom - top) * hp / peak;
        var paths = new List<Vector2>[] { [], [] };
        int?[] previous = [null, null];
        var markers = new List<Control>();
        foreach (var column in columns)
        {
            var x = 27 + column.Index * gap;
            int? Current(RoomRun run, int? index) => index is int i
                ? run.MapPointHistory[act][i].GetEntry(run.PlayerId).CurrentHp : null;
            var leftHp = Current(a.Room, column.A);
            var rightHp = b == null ? null : Current(b.Room, column.B);
            var sharedChange = leftHp == rightHp && leftHp != previous[0] && rightHp != previous[1];
            var close = leftHp is int l && rightHp is int r && Math.Abs(Y(l) - Y(r)) < size;
            var merge = close && (column.Shared || icons[(0, column.Index)] == icons[(1, column.Index)]);

            void Plot(int side, int? hp, int? other)
            {
                if (hp is not int value) return;
                var y = Y(value);
                paths[side].Add(new(x, y));
                // Nearby rooms share one marker when identical, otherwise sit side by side.
                if (!merge || side == 0)
                {
                    var texture = icons[(column.Shared ? 0 : side, column.Index)];
                    var icon = RoomIcon(texture, "", size);
                    icon.Name = $"HpRoom{side}_{act}_{column.Index}";
                    icon.MouseFilter = Control.MouseFilterEnum.Ignore;
                    var dx = close && !merge ? (side == 0 ? -size : size) / 2 : 0;
                    var cy = merge ? (Y(other!.Value) + y) / 2 : y;
                    icon.Position = new Vector2(x + dx, cy) - Vector2.One * size / 2;
                    markers.Add(icon);
                }
                if (previous[side] == value) return;
                previous[side] = value;
                if (sharedChange && side == 1) return;
                var label = Text(value.ToString(), 17, sharedChange ? Colors.White : HpColors[side], false);
                label.Name = $"HpValue{side}_{act}_{column.Index}";
                label.AddThemeConstantOverride("outline_size", 5);
                label.AddThemeColorOverride("font_outline_color", new Color("0b111b"));
                label.Size = label.GetCombinedMinimumSize();
                var above = other == null || value > other || value == other && side == 0;
                if (compact)
                {
                    // On a single shared row put numbers beside the icon to preserve the HP range.
                    if (!sharedChange && other is int partner && Math.Abs(y - Y(partner)) < 20)
                    {
                        var middle = Math.Clamp((y + Y(partner)) / 2, 19, height - 19);
                        y = middle + (above ? -10 : 10);
                    }
                    label.Position = new(x + size / 2 + 3, y - label.Size.Y / 2);
                }
                else label.Position = new Vector2(x, y + (above ? -offset : offset)) - label.Size / 2;
                markers.Add(label);
            }
            Plot(0, leftHp, rightHp);
            Plot(1, rightHp, leftHp);
        }
        for (var side = 0; side < paths.Length; side++)
        {
            if (paths[side].Count < 2) continue;
            layer.AddChild(new Line2D
            {
                Name = $"HpLine{side}_{act}",
                DefaultColor = new Color(HpColors[side], .8f),
                Width = 2,
                Antialiased = true,
                Points = paths[side].ToArray()
            });
        }
        foreach (var marker in markers) layer.AddChild(marker);
        return layer;
    }
}
