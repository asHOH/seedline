using Godot;

namespace Seedline;

internal sealed partial class RouteSelectionFrame : Control
{
    private Tween? motion;
    private Rect2 destination;
    private Color upper, lower, targetTop, targetBottom;

    public RouteSelectionFrame() => Draw += DrawFrame;

    internal void MoveTo(Rect2 bounds, Color top, Color bottom)
    {
        if (Visible && destination.IsEqualApprox(bounds) && top == targetTop && bottom == targetBottom) return;
        destination = bounds;
        targetTop = top;
        targetBottom = bottom;
        motion?.Kill();
        if (!Visible)
        {
            Position = bounds.Position;
            Size = bounds.Size;
            upper = top;
            lower = bottom;
            Show();
            QueueRedraw();
            return;
        }
        var from = new Rect2(Position, Size);
        var fromTop = upper;
        var fromBottom = lower;
        motion = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
        motion.TweenMethod(Callable.From<float>(t =>
        {
            Position = from.Position.Lerp(bounds.Position, t);
            Size = from.Size.Lerp(bounds.Size, t);
            upper = fromTop.Lerp(top, t);
            lower = fromBottom.Lerp(bottom, t);
            QueueRedraw();
        }), 0f, 1f, .72);
    }

    internal void Clear()
    {
        motion?.Kill();
        Hide();
    }

    private void DrawFrame()
    {
        const float radius = 9;
        const int segments = 6;
        var points = new List<Vector2> { new(0, Size.Y / 2) };
        void Corner(Vector2 center, float angle)
        {
            for (int i = 0; i <= segments; i++)
                points.Add(center + Vector2.FromAngle(angle + Mathf.Pi / 2 * i / segments) * radius);
        }
        Corner(new(radius, radius), Mathf.Pi);
        Corner(new(Size.X - radius, radius), -Mathf.Pi / 2);
        points.Add(new(Size.X, Size.Y / 2));
        DrawPolyline(points.ToArray(), upper, 3, true);
        DrawPolyline(points.Select(p => new Vector2(p.X, Size.Y - p.Y)).ToArray(), lower, 3, true);
    }
}
