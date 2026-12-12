using Godot;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private sealed record Visit(SavedRun Run, int Side, int Act, int Point);
    private sealed record Pin(Visit Visit, Control Panel);
    private readonly Pin?[] pins = new Pin?[2];
    private RoomDetailsBox? pinnedBox;

    private void ClearPins()
    {
        pinnedBox?.QueueFree();
        pinnedBox = null;
        Array.Clear(pins);
    }

    private void TogglePins(params Visit[] visits)
    {
        autoPair = false;
        ClearRoomDetails();
        NHoverTipSet.Clear();
        // With one side pinned, keep it as the reference even on completely shared routes.
        if (visits.Length == 2 && (pins[0] == null) != (pins[1] == null))
        {
            int empty = pins[0] == null ? 0 : 1;
            SetPin(empty, visits.Single(v => v.Side == empty));
            return;
        }
        var remove = visits.All(v => pins[v.Side]?.Visit == v);
        foreach (var visit in visits)
            SetPin(visit.Side, remove ? null : visit);
    }

    private void SetPin(int side, Visit? visit)
    {
        if (pins[side]?.Visit == visit) return;
        if (pins[side] is { } previous)
        {
            pinnedBox!.RemoveChild(previous.Panel);
            previous.Panel.QueueFree();
            pins[side] = null;
        }
        if (visit != null)
        {
            if (pinnedBox == null)
            {
                pinnedBox = new RoomDetailsBox { Name = "PinnedRooms", MouseFilter = Control.MouseFilterEnum.Pass };
                root.AddChild(pinnedBox);
                root.MoveChild(pinnedBox, menuBackdrop.GetIndex());
                pinnedBox.Resized += PlacePins;
            }
            var height = root.GetViewportRect().Size.Y - scroll.GlobalPosition.Y - 56;
            var panel = InspectionPanel(visit, height, true);
            pins[side] = new(visit, panel);
            pinnedBox.AddPanel(panel);
            if (side == 0) pinnedBox.MoveChild(panel, 0);
        }
        if (pins[0] == null && pins[1] == null) ClearPins();
        else PlacePins();
    }

    private void PlacePins()
    {
        if (pinnedBox == null) return;
        var center = root.GetViewportRect().Size.X / 2;
        var x = right.Selected == SingleRun ? center - pinnedBox.Size.X / 2 :
            pins[0] is { } leftPin ? center - leftPin.Panel.Size.X - 6 : center + 6;
        pinnedBox.PlacePinned(new(x, scroll.GlobalPosition.Y + 4));
    }

    private Control InspectionPanel(Visit visit, float maxHeight, bool pinned)
    {
        // The gold panel is lighter, especially when pinned, so its icon needs a brighter stroke.
        var accent = visit.Side == 0 ? new Color(pinned ? "fad890" : "f1cd88") : Blue;
        var button = Button("", $"PinRoom{visit.Side}");
        button.AccessibilityName = Comparison(pinned ? "Unpin room" : "Pin room");
        button.CustomMinimumSize = new(34, 34);
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        button.AddThemeConstantOverride("icon_max_width", 26);
        button.IconAlignment = HorizontalAlignment.Center;
        // Lighten the panel underneath, including translucent previews.
        var highlight = (StyleBoxFlat)button.GetThemeStylebox("normal").Duplicate();
        highlight.BgColor = new Color(Colors.White, .09f);
        foreach (var state in new[] { "hover", "pressed", "hover_pressed", "focus" })
            button.AddThemeStyleboxOverride(state, highlight);
        button.Icon = SvgIcon(pinned
            ? "<path d='M8 8L24 24M8 24L24 8'/>"
            : "<path d='M14 5L27 18M16 7L9 15L5 16L16 27L17 23L25 16M10 22L4 28'/>", accent);
        button.Pressed += () => TogglePins(visit);
        return RoomPanel(visit.Run.Room, visit.Run.InventoryOwner, visit.Side, visit.Act, visit.Point,
            maxHeight, pinButton: button, pinned: pinned);
    }
}
