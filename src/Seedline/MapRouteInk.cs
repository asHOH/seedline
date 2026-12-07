using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace Seedline;

internal sealed partial class MapRouteInk : Node2D
{
    internal sealed record Mark(int Index, Control Target, Control Art, float Radius, bool Jump, bool Connect);
    internal List<Mark> Marks { get; } = [];
    private static readonly Color Fill = new("839fa4"), Stroke = new("69868c");

    public MapRouteInk() => Draw += DrawRoute;

    internal static Control Artwork(NMapPoint node) => node switch
    {
        NNormalMapPoint => node.GetNode<Control>("%Icon"),
        NAncientMapPoint => node.GetNode<Control>("Icon"),
        _ => node
    };

    // Use the rendered icon's transform (including vanilla jitter, anchor, scale and rotation).
    internal Vector2 Center(Control art) => ToLocal(art.GetGlobalTransform() * (art.Size / 2));

    private void DrawRoute()
    {
        for (var i = 1; i < Marks.Count; i++)
        {
            var b = Marks[i];
            if (!b.Connect) continue;
            var start = Center(Marks[i - 1].Art);
            var end = Center(b.Art);
            if (b.Jump) DrawDashedLine(start, end, Stroke, 7, 13, true, true);
            else DrawLine(start, end, Stroke, 7, true);
        }
        foreach (var mark in Marks) DrawCircle(Center(mark.Art), mark.Radius, Fill, true, -1, true);
    }
}

internal static class LiveActRows
{
    // Keep the pre-boss rest and boss level. The two Compass-only visits precede the rest.
    internal static float OnLiveMap(int row, int liveBossRow, bool partnerGolden, bool liveGolden)
    {
        if (partnerGolden == liveGolden) return row;
        var partnerBoss = liveBossRow + (partnerGolden ? 2 : -2);
        int rest = partnerBoss - 1;
        if (row >= rest) return row + liveBossRow - partnerBoss;
        if (partnerGolden && row >= rest - 2) return rest - 3 + (row - (rest - 3)) / 3f;
        return row;
    }
}
