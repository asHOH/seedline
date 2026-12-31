using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace Seedline;

internal sealed partial class MapRouteInk : Node2D
{
    internal sealed record Mark(int Index, Control Target, Control Art, float Radius, bool Jump, bool Connect, bool Match);
    internal List<Mark> Marks { get; } = [];
    private Color routeColor;
    private static readonly Color MatchColor = new("94bf86");

    public MapRouteInk() => Draw += DrawRoute;

    internal static MapRouteInk ForAct(ActModel act) => new()
    {
        // About 1.5:1 contrast against each painted scroll.
        routeColor = new Color(act.Id.Entry switch
        {
            "OVERGROWTH" => "95b6cc",
            "UNDERDOCKS" => "9fc1e2",
            "HIVE" => "9fbcd5",
            "GLORY" => "98bee0",
            _ => "839fa4"
        })
    };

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
            if (b.Jump) DrawJump(start, end);
            else DrawLine(start, end, routeColor, 7, true);
        }
        foreach (var mark in Marks) DrawCircle(Center(mark.Art), mark.Radius, mark.Match ? MatchColor : routeColor, true, -1, true);
    }

    internal static Curve2D JumpCurve(Vector2 start, Vector2 end)
    {
        var delta = end - start;
        // Even a jump within the same column needs a visible sideways departure.
        var reach = Math.Max(Math.Abs(delta.X) * .8f, Math.Abs(delta.Y) * .65f);
        var curve = new Curve2D();
        curve.AddPoint(start, Vector2.Zero, new Vector2(delta.X > 0 ? reach : -reach, 0));
        curve.AddPoint(end, new Vector2(0, -delta.Y * .8f));
        return curve;
    }

    private void DrawJump(Vector2 start, Vector2 end)
    {
        using var curve = JumpCurve(start, end);
        var length = curve.GetBakedLength();
        const float dash = 13;
        for (float from = 0; from < length; from += 2 * dash)
        {
            var to = Math.Min(from + dash, length);
            DrawPolyline([curve.SampleBaked(from), curve.SampleBaked((from + to) / 2), curve.SampleBaked(to)], routeColor, 7, true);
        }
    }
}

// Different layouts can share only a connected opening. Once split, never rejoin.
internal sealed class LiveRouteAttachment(ActLayout partner, ActLayout live)
{
    internal bool SameLayout { get; } = partner == live;
    internal bool CompassMismatch { get; } = (partner == ActLayout.GoldenCompass) != (live == ActLayout.GoldenCompass);
    internal bool Detached { get; private set; }

    internal void Advance(int index, bool hasNode, bool connected)
    {
        if (SameLayout) return;
        var limit = CompassMismatch ? 2 : 5;
        Detached |= index >= limit || !hasNode || index > 0 && !connected;
    }
}

internal static class LiveActRows
{
    // Five Compass visits and three ordinary visits span the same first and last centers.
    internal static float OnLiveMap(int row, int liveBossRow, bool partnerGolden, bool liveGolden)
    {
        if (partnerGolden == liveGolden) return row;
        var partnerBoss = liveBossRow + (partnerGolden ? 2 : -2);
        if (row >= partnerBoss) return row + liveBossRow - partnerBoss;
        var first = partnerBoss - (partnerGolden ? 5 : 3);
        return row < first ? row : first + (row - first) * (partnerGolden ? .5f : 2f);
    }
}
