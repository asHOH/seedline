using Godot;

namespace Seedline;

internal sealed partial class RouteSelectionFrame : Control
{
    private Tween? motion;
    private Color upper, lower;

    public RouteSelectionFrame() => Draw += DrawFrame;

    internal void MoveTo(Rect2 bounds, Color top, Color bottom)
    {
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
        motion = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        motion.TweenMethod(Callable.From<float>(t =>
        {
            Position = from.Position.Lerp(bounds.Position, t);
            Size = from.Size.Lerp(bounds.Size, t);
            upper = fromTop.Lerp(top, t);
            lower = fromBottom.Lerp(bottom, t);
            QueueRedraw();
        }), 0f, 1f, .18);
    }

    internal void Clear()
    {
        motion?.Kill();
        Hide();
    }

    private void DrawFrame()
    {
        var half = Size.Y / 2;
        DrawPolyline([new(0, half), Vector2.Zero, new(Size.X, 0), new(Size.X, half)], upper, 3, true);
        DrawPolyline([new(0, half), new(0, Size.Y), Size, new(Size.X, half)], lower, 3, true);
    }
}
