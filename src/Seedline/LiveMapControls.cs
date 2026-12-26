using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace Seedline;

internal sealed partial class LiveMapControls : VBoxContainer
{
    internal static LiveMapControls Below(Control legend)
    {
        if (legend.GetNodeOrNull<LiveMapControls>("RouteSettings") is { } existing) return existing;
        var controls = new LiveMapControls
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
        legend.AddChild(controls);
        return controls;
    }

    // Replay and comparison can appear independently, in either order.
    internal void LinkFocus()
    {
        var last = GetParent().GetNode("LegendItems").GetChildren().OfType<NMapLegendItem>().Last();
        Control above = last;
        if (GetNodeOrNull<Button>("ReplayRooms") is { } replay)
        {
            last.FocusNeighborBottom = replay.GetPath();
            replay.FocusNeighborTop = last.GetPath();
            above = replay;
        }
        if (GetNodeOrNull<Control>("PartnerRow/Compare") is not { } compare) return;
        above.FocusNeighborBottom = compare.GetPath();
        compare.FocusNeighborLeft = last.GetPath();
        compare.FocusNeighborTop = GetNode<Control>("PartnerRow/ShowAhead").FocusNeighborTop = above.GetPath();
    }
}
