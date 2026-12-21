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
    private Rect2 approach;
    internal bool IsGrabbed => grabOffset.HasValue;
    internal bool ContainsPointer(Vector2 mouse) => GetGlobalRect().HasPoint(mouse) || !moved && approach.HasPoint(mouse);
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

    internal void PlaceInventory(Rect2 owner, bool upper, float routeTop, Rect2 inventory, Rect2? tabs, IEnumerable<Rect2> highlighted)
    {
        var size = Size.Max(GetCombinedMinimumSize());
        // Leave the centered solo inventory clear, with a short path below the route into the preview.
        if (!upper && !moved && onRight == null)
        {
            var left = owner.GetCenter().X < inventory.GetCenter().X;
            var edge = left ? inventory.Position.X - HoverGap : inventory.End.X + HoverGap;
            var gap = left ? owner.Position.X - edge : edge - owner.End.X;
            var x = left ? edge - size.X : edge;
            // Angle the path down past the adjacent node before crossing into its column.
            var start = new Vector2(x, owner.End.Y + HoverGap + gap / 4);
            if (gap >= 0 && gap <= 2 * owner.Size.X && ClampPosition(start, size) == start)
            {
                approach = new Rect2(left ? edge : owner.Position.X, owner.GetCenter().Y, gap + owner.Size.X, gap + owner.Size.Y);
                GlobalPosition = start;
                return;
            }
        }
        approach = default;
        var bottom = tabs?.Position.Y ?? inventory.Position.Y;
        var y = Math.Max(routeTop, Math.Min(owner.Position.Y, bottom - size.Y - HoverGap));
        if (!moved && onRight == null)
        {
            // Keep the tabs clickable, then favor visible linked items and clear inventory space.
            var candidates = new List<(bool? Right, Vector2 Position)>();
            if (!upper)
                candidates.Add((null, new(owner.Position.X, owner.End.Y + HoverGap)));
            if (owner.End.X + size.X + ViewportMargin <= GetViewportRect().Size.X)
                candidates.Add((true, new(owner.End.X, y)));
            if (owner.Position.X - size.X >= ViewportMargin)
                candidates.Add((false, new(owner.Position.X - size.X, y)));
            if (candidates.Count > 0)
                onRight = candidates.MinBy(candidate =>
                {
                    var panel = new Rect2(ClampPosition(candidate.Position, size), size);
                    return (tabs is { } bar ? panel.Intersection(bar).Area : 0,
                        highlighted.Count(item => panel.Intersects(item)), panel.Intersection(inventory).Area);
                }).Right;
        }
        if (onRight is { } right)
            PositionInsideViewport(moved ? GlobalPosition : new(right ? owner.End.X : owner.Position.X - size.X, y));
        else Place(owner, upper);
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

    private void PositionInsideViewport(Vector2 position) => GlobalPosition = ClampPosition(position, Size);

    private Vector2 ClampPosition(Vector2 position, Vector2 size)
    {
        var margin = new Vector2(ViewportMargin, ViewportMargin);
        return position.Clamp(margin, (GetViewportRect().Size - size - margin).Max(margin));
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
