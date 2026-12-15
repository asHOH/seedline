using Godot;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private enum HpView { Off, Changes, Chart }
    private readonly List<Action<HpView>> hpPreviews = [];
    private HpView hpView;

    private TextureButton ConfigureHpTrend(Control canvas)
    {
        var hpTrend = new TextureButton
        {
            Name = "HpTrend",
            AccessibilityName = Comparison("HP trend"),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            FocusMode = Control.FocusModeEnum.None,
            Size = new(44, 44)
        };
        static Texture2D Heart(string fill, string outline) => SvgIcon(
            $"<path fill='#{fill}' stroke-width='3' d='M16 28C13 25 2 19 2 11C2 3 12 2 16 8C20 2 30 3 30 11C30 19 19 25 16 28Z'/>" +
            "<path stroke='#ffaaa1' stroke-width='2' d='M7 12Q7 8 11 9'/>", new Color(outline), 44);
        hpTrend.TextureNormal = Heart("cf3947", "dfbb72");
        hpTrend.TextureHover = Heart("ff5258", "fff0bb");
        hpTrend.TexturePressed = Heart("a52439", "ffffff");
        hpTrend.TextureClickMask = new();
        hpTrend.TextureClickMask.CreateFromImageAlpha(hpTrend.TextureNormal.GetImage());
        canvas.AddChild(hpTrend);

        void Show(HpView view)
        {
            if (hpView == view) return;
            if (hpView == HpView.Off) ClearRoomDetails();
            hpView = view;
            foreach (var preview in hpPreviews) preview(view);
        }
        hpTrend.MouseEntered += () => Show(HpView.Changes);
        hpTrend.ButtonDown += () => Show(HpView.Chart);
        hpTrend.ButtonUp += () => Show(hpTrend.IsHovered() ? HpView.Changes : HpView.Off);
        hpTrend.MouseExited += () => Show(HpView.Off);
        hpTrend.Hidden += () => Show(HpView.Off);
        return hpTrend;
    }

    // Use the native heart's red channel for its shading, keeping the black shadow and alpha.
    private static readonly Shader HeartInk = new()
    {
        Code = """
            shader_type canvas_item;
            uniform vec4 ink : source_color;
            void fragment() {
                COLOR.rgb = ink.rgb * COLOR.r * 1.12;
            }
            """
    };

    private static ShaderMaterial HeartColor(Color color)
    {
        var material = new ShaderMaterial { Shader = HeartInk };
        material.SetShaderParameter("ink", color);
        return material;
    }

    private static readonly Color[] HpColors = [new("ffcd59"), new("6bd5ff")];
    private static readonly ShaderMaterial[] HpInks = HpColors.Select(HeartColor).ToArray();

    private void RegisterHpPreview(Action<HpView> show)
    {
        hpPreviews.Add(show);
        if (hpView != HpView.Off) show(hpView);
    }

    private void BindHpPreview(Control hover, Control node, Visit[] visits, bool singleRow)
    {
        Control? changes = null;
        var original = Colors.White;
        RegisterHpPreview(view =>
        {
            if (view == HpView.Changes) changes ??= BuildOverlay();
            if (changes != null) changes.Visible = view == HpView.Changes;
            node.Visible = view != HpView.Chart;
            if (view == HpView.Off) node.Modulate = original;
            else if (changes != null)
                node.Modulate = new Color(original, changes.GetChildCount() == 0 ? .32f : .10f);
        });

        Control BuildOverlay()
        {
            original = node.Modulate;
            var overlay = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
            hover.AddChild(overlay);
            foreach (var visit in visits)
            {
                var run = visit.Run.Room;
                var current = run.MapPointHistory[visit.Act][visit.Point].GetEntry(run.PlayerId);
                if (!HpChanged(visit, current.CurrentHp, current.MaxHp)) continue;
                var marker = RoomHeart(current.CurrentHp, current.MaxHp, HpInks[visit.Side]);
                marker.Name = $"TrendHp{visit.Side}_{visit.Act}_{visit.Point}";
                marker.AccessibilityName = $"{Comparison("HP")} {current.CurrentHp}/{current.MaxHp}";
                marker.MouseFilter = Control.MouseFilterEnum.Ignore;
                overlay.AddChild(marker);
                var offset = visits.Length == 1 ? 0 : (visit.Side == 0 ? -1 : 1) * (singleRow ? 16 : 22);
                marker.PivotOffset = marker.Size / 2;
                marker.Scale = Vector2.One * (right.Selected == SingleRun ? 1.55f : 1.2f);
                marker.Position = (hover.Size - marker.Size) / 2 + new Vector2(0, offset);
            }
            return overlay;
        }
    }

    private Action<float> BindHpChart(Control canvas, Node2D edges, SavedRun a, SavedRun? b,
        int act, RunComparisonData.RouteColumn[] columns)
    {
        Control? chart = null;
        float gap = 0;
        RegisterHpPreview(view =>
        {
            edges.Visible = view != HpView.Chart;
            if (view == HpView.Chart) chart ??= BuildChart();
            if (chart != null) chart.Visible = view == HpView.Chart;
        });
        return spacing =>
        {
            gap = spacing;
            if (chart == null) return;
            canvas.RemoveChild(chart);
            chart.QueueFree();
            chart = hpView == HpView.Chart ? BuildChart() : null;
        };

        Control BuildChart()
        {
            var layer = new Control { Name = $"HpChart{act}", MouseFilter = Control.MouseFilterEnum.Ignore };
            canvas.AddChild(layer);
            static int Peak(RoomRun run) => run.MapPointHistory.SelectMany(points => points)
                .Select(point => point.GetEntry(run.PlayerId).CurrentHp).DefaultIfEmpty(1).Max();
            var peak = Math.Max(1, Math.Max(Peak(a.Room), b == null ? 0 : Peak(b.Room)));
            var bottom = canvas.Size.Y - (b == null ? 4 : 20);
            float Y(int hp) => bottom - (bottom - 20) * hp / peak;
            var paths = new List<Vector2>[] { [], [] };
            int?[] previous = [null, null];
            var labels = new List<Label>();
            foreach (var column in columns)
            {
                var x = 27 + column.Index * gap;
                int? Current(RoomRun run, int? index) => index is int i
                    ? run.MapPointHistory[act][i].GetEntry(run.PlayerId).CurrentHp : null;
                var leftHp = Current(a.Room, column.A);
                var rightHp = b == null ? null : Current(b.Room, column.B);
                var sharedChange = leftHp == rightHp && leftHp != previous[0] && rightHp != previous[1];
                void Plot(int side, int? hp, int? other)
                {
                    if (hp is not int value) return;
                    var y = Y(value);
                    paths[side].Add(new(x, y));
                    if (previous[side] == value) return;
                    previous[side] = value;
                    if (sharedChange && side == 1) return;
                    var label = Text(value.ToString(), 17, sharedChange ? Colors.White : HpColors[side], false);
                    label.Name = $"HpValue{side}_{act}_{column.Index}";
                    label.AddThemeConstantOverride("outline_size", 5);
                    label.AddThemeColorOverride("font_outline_color", new Color("0b111b"));
                    label.Size = label.GetCombinedMinimumSize();
                    // Keep both labels outside the lines even as the runs cross.
                    var above = other == null || value > other || value == other && side == 0;
                    label.Position = new Vector2(x, y + (above ? -12 : 12)) - label.Size / 2;
                    labels.Add(label);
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
            foreach (var label in labels) layer.AddChild(label);
            return layer;
        }
    }

    private static bool HpChanged(Visit visit, int hp, int maxHp)
    {
        var run = visit.Run.Room;
        var acts = run.MapPointHistory;
        // Compare consecutive visits in this run, even across acts or gaps in the paired route.
        var previous = visit.Point > 0 ? acts[visit.Act][visit.Point - 1] :
            acts.Take(visit.Act).SelectMany(a => a).LastOrDefault();
        return previous?.GetEntry(run.PlayerId) is not { } prior ||
            (prior.CurrentHp, prior.MaxHp) != (hp, maxHp);
    }
}
