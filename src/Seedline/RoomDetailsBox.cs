using Godot;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace Seedline;

internal sealed partial class RoomDetailsBox : HBoxContainer
{
    private static readonly StringName notificationCallback = nameof(_Notification);
    internal const int ViewportMargin = 12;
    internal const int HoverGap = 4;
    private Vector2? grabOffset;
    private bool moved;
    private bool? onRight;
    internal bool IsGrabbed => grabOffset.HasValue;
    internal Action? DragEnded { get; init; }
    internal const string InventoryRelic = "inventory_relic";

    public RoomDetailsBox() => AddThemeConstantOverride("separation", 12);

    internal void Place(Rect2 owner, bool besideOwner, bool aboveOwner = false)
    {
        var anchor = new Vector2(owner.Position.X, aboveOwner ? owner.Position.Y - Size.Y - HoverGap : owner.End.Y + HoverGap);
        if (besideOwner)
        {
            // Enter the upper room horizontally without passing through its lower partner.
            var rightSpace = GetViewportRect().Size.X - owner.End.X;
            onRight ??= Math.Max(Size.X, GetCombinedMinimumSize().X) + ViewportMargin <= rightSpace || rightSpace >= owner.Position.X;
            anchor = new(onRight.Value ? owner.End.X : owner.Position.X - Size.X, owner.Position.Y);
        }
        PositionInsideViewport(moved ? GlobalPosition : anchor);
    }

    internal void PlaceBesideRoute(Rect2 owner, float tabsTop, IEnumerable<Control> highlighted)
    {
        var size = Size.Max(GetCombinedMinimumSize());
        // The tabs guide placement, not height. Score linked visits at the actual on-screen position.
        var y = Math.Max(ViewportMargin, Math.Min(owner.Position.Y, tabsTop - size.Y - HoverGap));
        var left = owner.Position.X - ViewportMargin;
        var right = GetViewportRect().Size.X - owner.End.X - ViewportMargin;
        float x;
        if (size.X <= Math.Max(left, right))
        {
            // Prefer the nearer edge, unless that would hide a linked visit.
            var toRight = size.X > left || size.X <= right && right < left;
            if (size.X <= Math.Min(left, right))
            {
                int Covered(float start)
                {
                    var panel = new Rect2(new Vector2(start, y), size);
                    return highlighted.Count(node => panel.HasPoint(node.GetGlobalRect().GetCenter()));
                }
                var a = Covered(owner.Position.X - size.X);
                var b = Covered(owner.End.X);
                if (a != b) toRight = a > b;
            }
            x = toRight ? owner.End.X : owner.Position.X - size.X;
        }
        else if (GetChildCount() == 2 && GetChild<Control>(0).GetCombinedMinimumSize().X <= left &&
            GetChild<Control>(1).GetCombinedMinimumSize().X <= right)
        {
            // Wide paired rooms can straddle the trigger. Keep the gap transparent to clicks.
            MouseFilter = MouseFilterEnum.Ignore;
            AddThemeConstantOverride("separation", Mathf.CeilToInt(owner.Size.X));
            x = owner.Position.X - GetChild<Control>(0).GetCombinedMinimumSize().X;
        }
        else
        {
            Place(owner, false);
            return;
        }
        PositionInsideViewport(moved ? GlobalPosition : new Vector2(x, y));
    }

    internal void PlacePinned(Vector2 position, Rect2? tabs)
    {
        if (moved)
        {
            position = GlobalPosition;
            if (tabs is { } strip && strip.Intersects(GetGlobalRect())) position.Y = strip.End.Y + 4;
        }
        PositionInsideViewport(position);
    }

    private void PositionInsideViewport(Vector2 position)
    {
        var margin = new Vector2(ViewportMargin, ViewportMargin);
        GlobalPosition = position.Clamp(margin, (GetViewportRect().Size - Size - margin).Max(margin));
    }

    internal void AddPanel(Control panel, Action<Control, string>? bindRelic = null)
    {
        AddChild(panel);
        ConnectSurface(panel, bindRelic);
    }

    private void ConnectSurface(Control surface, Action<Control, string>? bindRelic)
    {
        if (surface is BaseButton or ScrollBar or NClickableControl) return;
        if (bindRelic != null && surface is PanelContainer && surface.HasMeta(InventoryRelic))
            bindRelic(surface, surface.GetMeta(InventoryRelic).AsString());
        surface.GuiInput += input => HandleDrag(surface, input);
        foreach (var child in surface.GetChildren().OfType<Control>()) ConnectSurface(child, bindRelic);
    }

    private void HandleDrag(Control surface, InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            if (click.Pressed)
            {
                var hovered = GetViewport().GuiGetHoveredControl();
                while (hovered != surface)
                {
                    if (hovered is null or BaseButton or ScrollBar or NClickableControl) return;
                    hovered = hovered.GetParentControl();
                }
                grabOffset = surface.GetGlobalTransform() * click.Position - GlobalPosition;
            }
            else if (IsGrabbed) EndDrag();
            else return;
        }
        else if (input is InputEventMouseMotion motion && grabOffset is { } offset)
        {
            moved = true;
            PositionInsideViewport(surface.GetGlobalTransform() * motion.Position - offset);
        }
        else return;
        surface.AcceptEvent();
    }

    private void EndDrag()
    {
        grabOffset = null;
        if (moved) DragEnded?.Invoke();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut && IsGrabbed) EndDrag();
    }

    protected override bool HasGodotClassMethod(in godot_string_name method) =>
        method == notificationCallback || base.HasGodotClassMethod(in method);
}
