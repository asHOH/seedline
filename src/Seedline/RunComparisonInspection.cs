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
    private Pin? preview;

    private void ClearPins()
    {
        ClearRoomDetails();
        preview = null;
        pinnedBox?.QueueFree();
        pinnedBox = null;
        Array.Clear(pins);
    }

    private void ClearPreview()
    {
        if (preview == null) return;
        pinnedBox!.RemoveChild(preview.Panel);
        preview.Panel.QueueFree();
        preview = null;
    }

    private float InspectionTop => (activePage?.Scroll ?? scroll).GlobalPosition.Y;
    // Pins opened in Inventory keep their height when a decision tab adds a line of history notices.
    private float InspectionHeight => root.GetViewportRect().Size.Y - InspectionTop - 56 - (comparisonBar.Visible ? 32 : 0);

    private void PreviewBesidePin(Visit[] visits)
    {
        if (pinnedBox == null || pins[0] != null && pins[1] != null) return;
        var reference = (pins[0] ?? pins[1])!.Visit;
        // A shared node supplies the other run. A split node always shows the room under the pointer.
        var visit = visits.Length == 1 ? visits[0] : visits[1 - reference.Side];
        if (visit == reference || visit == preview?.Visit) return;
        ClearPreview();
        var panel = AddInspectionPanel(pinnedBox, visit, InspectionHeight, false);
        panel.Name = "RoomPreview";
        preview = new(visit, panel);
        if (reference.Side == 1) pinnedBox.MoveChild(panel, 0);
        PlacePins();
    }

    private void TogglePins(params Visit[] visits)
    {
        autoPair = false;
        ClearRoomDetails();
        ClearPreview();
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
                pinnedBox = new RoomDetailsBox
                {
                    Name = "PinnedRooms",
                    MouseFilter = Control.MouseFilterEnum.Pass,
                    DragEnded = PlacePins
                };
                root.AddChild(pinnedBox);
                root.MoveChild(pinnedBox, menuBackdrop.GetIndex());
                pinnedBox.Resized += PlacePins;
            }
            var panel = AddInspectionPanel(pinnedBox, visit, InspectionHeight, true);
            pins[side] = new(visit, panel);
            if (side == 0) pinnedBox.MoveChild(panel, 0);
        }
        if (pins[0] == null && pins[1] == null) ClearPins();
        else PlacePins();
    }

    private void PlacePins()
    {
        if (pinnedBox == null) return;
        var center = root.GetViewportRect().Size.X / 2;
        var first = pins[0] ?? preview;
        var x = right.Selected == SingleRun && preview == null ? center - pinnedBox.Size.X / 2 :
            first != null ? center - first.Panel.Size.X - 6 : center + 6;
        pinnedBox.PlacePinned(new(x, InspectionTop + 4), comparisonBar.Visible ? comparisonBar.GetGlobalRect() : null);
    }

    private Control AddInspectionPanel(RoomDetailsBox box, Visit visit, float maxHeight, bool pinned)
    {
        // Pins and decision previews can overlap the selectors or comparison text.
        var persistent = pinnedBox != null || activePage != null;
        var accent = visit.Side == 0 ? new Color(persistent ? "fad890" : "f1cd88") : Blue;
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
        var panel = RoomPanel(visit.Run.Room, visit.Run.InventoryOwner, visit.Side, visit.Act, visit.Point,
            maxHeight, pinButton: button, persistent: persistent);
        var floor = visit.Run.Room.Floor(visit.Act, visit.Point);
        box.AddPanel(panel, (owner, id) =>
        {
            void Leave()
            {
                if (activeRoomRelic?.Owner == owner) ResetHighlights();
            }
            owner.MouseEntered += () => HighlightRoomRelic(owner, visit.Side, floor, id);
            owner.MouseExited += Leave;
            owner.TreeExiting += Leave;
        });
        return panel;
    }
}
