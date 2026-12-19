using Godot;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace Seedline;

internal sealed partial class RoomDetailsBox : HBoxContainer
{
    private static readonly StringName notificationCallback = nameof(_Notification);
    private Vector2? grabOffset;
    private bool moved;
    private bool? onRight;
    internal bool IsGrabbed => grabOffset.HasValue;
    internal const string InventoryRelic = "inventory_relic";

    public RoomDetailsBox() => AddThemeConstantOverride("separation", 12);

    internal void Place(Rect2 owner, bool besideOwner, bool aboveOwner = false)
    {
        var anchor = new Vector2(owner.Position.X, aboveOwner ? owner.Position.Y - Size.Y - 4 : owner.End.Y + 4);
        if (besideOwner)
        {
            // Enter the upper room horizontally without passing through its lower partner.
            var rightSpace = GetViewportRect().Size.X - owner.End.X;
            onRight ??= Math.Max(Size.X, GetCombinedMinimumSize().X) + 12 <= rightSpace || rightSpace >= owner.Position.X;
            anchor = new(onRight.Value ? owner.End.X : owner.Position.X - Size.X, owner.Position.Y);
        }
        PositionInsideViewport(moved ? GlobalPosition : anchor);
    }

    internal void PlacePinned(Vector2 position) => PositionInsideViewport(moved ? GlobalPosition : position);

    private void PositionInsideViewport(Vector2 position)
    {
        var margin = new Vector2(12, 12);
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
            else if (IsGrabbed) grabOffset = null;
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

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut) grabOffset = null;
    }

    protected override bool HasGodotClassMethod(in godot_string_name method) =>
        method == notificationCallback || base.HasGodotClassMethod(in method);
}
