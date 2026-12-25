using Godot;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using static Seedline.ComparisonUi;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private const string TipNameSeparator = " / ";
    private const int TipSeparatorSize = 15;
    private readonly record struct TipName(string Title, bool Acquired)
    {
        internal Color Tint => Acquired ? Gain : Colors.White;
    }

    private static Control WithRoomTip(Control owner, Func<HoverTip> tip, bool acquired = false) =>
        WithRoomTip(owner, () =>
        {
            var single = tip();
            return (single, [new TipName(single.Title!, acquired)]);
        });

    private static Control WithRoomTip(Control owner, Func<(HoverTip Tip, TipName[] Names)> content)
    {
        // Room contents are fixed for this owner. Recompute placement on each hover.
        (HoverTip Tip, TipName[] Names)? cached = null;
        owner.MouseFilter = Control.MouseFilterEnum.Pass;
        owner.MouseEntered += () =>
        {
            var (tip, names) = cached ??= content();
            if (NHoverTipSet.CreateAndShow(owner, tip) is not { } set) return;
            // Keep the tip outside both panels where possible, even when the pair has been dragged.
            var rect = owner.GetGlobalRect();
            var rooms = owner.GetAncestorOfType<RoomDetailsBox>()!.GetGlobalRect();
            // Native alignment assumes a 360-unit flow, even when several names widen the tip.
            var flow = set.GetNode<VFlowContainer>("textHoverTipContainer");
            var panel = flow.GetChild<Control>(0);
            var rightSpace = owner.GetViewportRect().Size.X - rooms.End.X;
            var available = Math.Max(NHoverTipSet.hoverTipWidth, Math.Max(rooms.Position.X, rightSpace));
            if (names.Length > 1) LayoutTipNames(panel, available, names);
            else panel.GetNode<Label>("%Title").AddThemeColorOverride("font_color", names[0].Tint);
            if (panel.Size.X > available)
            {
                panel.GetNode<Label>("%Title").AutowrapMode = TextServer.AutowrapMode.WordSmart;
                panel.GetNode<RichTextLabel>("%Description").AutowrapMode = TextServer.AutowrapMode.WordSmart;
                panel.ResetSize();
            }
            var width = Math.Max(NHoverTipSet.hoverTipWidth, panel.Size.X);
            flow.Size = new(width, panel.Size.Y + 5);
            var fitsLeft = rooms.Position.X >= width;
            var fitsRight = rightSpace >= width;
            if (fitsLeft || fitsRight)
            {
                var left = fitsLeft && (!fitsRight || rect.GetCenter().X < rooms.GetCenter().X);
                var row = new Rect2(rooms.Position.X, rect.Position.Y, rooms.Size.X, rect.Size.Y);
                set.SetAlignment(row, left ? HoverTipAlignment.Left : HoverTipAlignment.Right);
            }
            else set.SetAlignment(owner, HoverTip.GetHoverTipAlignment(owner));
            set.SetFollowOwner();
        };
        owner.MouseExited += () => NHoverTipSet.Remove(owner);
        return owner;
    }

    // Keep the native plain-text title intact and style each name separately.
    private static void LayoutTipNames(Control panel, float available, TipName[] names)
    {
        var title = panel.GetNode<Label>("%Title");
        var heading = title.GetParent<HBoxContainer>();
        var body = heading.GetParent<Control>();
        var remaining = available - (panel.GetCombinedMinimumSize().X - body.GetCombinedMinimumSize().X);
        title.Hide();
        heading.AddThemeConstantOverride("separation", 0);
        var size = title.GetThemeFontSize("font_size");
        var labels = new List<Label>();
        foreach (var item in names)
        {
            if (labels.Count > 0)
            {
                var slash = Text(TipNameSeparator, TipSeparatorSize, Muted);
                heading.AddChild(slash);
                remaining -= slash.GetCombinedMinimumSize().X;
            }
            var name = Text(item.Title, size, item.Tint);
            name.AddThemeFontOverride("font", title.GetThemeFont("font"));
            heading.AddChild(name);
            labels.Add(name);
        }

        // Try a smaller heading before wrapping long names. Short names keep their natural width.
        static float Width(Label label) => label.GetCombinedMinimumSize().X;
        while (size > 17 && labels.Sum(Width) > remaining)
        {
            size--;
            foreach (var label in labels) label.AddThemeFontSizeOverride("font_size", size);
        }
        var count = labels.Count;
        foreach (var label in labels.OrderBy(Width))
        {
            var width = MathF.Floor(remaining / count--);
            if (Width(label) > width)
            {
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                label.CustomMinimumSize = new(width, 0);
            }
            remaining -= Width(label);
        }
        panel.ResetSize();
    }

    private static string TipText(string text, Color color) => $"[color=#{color.ToHtml(false)}]{text}[/color]";

    private static string Number(long index) => TipText(((ulong)index + 1).ToString(), Colors.White);

    // Native HoverTip takes a LocString title. Keep the template constant and the names per tip.
    private static LocString TipTitle(IEnumerable<string> names)
    {
        const string key = "SEEDLINE_ROOM_CARDS.title";
        var table = LocManager.Instance.GetTable("static_hover_tips");
        if (!table.HasEntry(key)) table.MergeWith(new() { [key] = "{CardNames}" });
        var title = table.GetLocString(key);
        title.Add("CardNames", string.Join(TipNameSeparator, names));
        return title;
    }
}
