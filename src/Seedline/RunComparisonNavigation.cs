using Godot;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.HoverTips;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private readonly List<SelectedRoom> routeRooms = [];
    private readonly List<Action> placeFrames = [];
    private sealed record ViewState(DecisionPage? Page, SelectedRoom? Room, Visit? LeftPin, Visit? RightPin);
    private readonly Stack<ViewState> back = [], forward = [];
    private bool stepping;

    private ViewState CurrentView() => new(activePage, selectedRoom, pins[0]?.Visit, pins[1]?.Visit);

    private void ResetNavigation()
    {
        roomClick.Stop();
        routeRooms.Clear();
        placeFrames.Clear();
        back.Clear();
        forward.Clear();
        stepping = false;
    }

    // Record the whole gesture, even when it changes both pins or opens Inventory on a new floor.
    private void RecordNavigation(Action change, bool step = false)
    {
        roomClick.Stop();
        var before = CurrentView();
        change();
        var after = CurrentView();
        if (before == after) return;
        forward.Clear();
        if (!step || !stepping) back.Push(before);
        stepping = step;
        if (step && back.Peek() == after)
        {
            back.Pop();
            stepping = false;
        }
    }

    private void Traverse(Stack<ViewState> from, Stack<ViewState> to)
    {
        roomClick.Stop();
        if (!from.TryPop(out var view)) return;
        stepping = false;
        to.Push(CurrentView());
        ClearRoomDetails();
        ClearPreview();
        NHoverTipSet.Clear();
        ResetHighlights();
        if (view.Page != activePage) ShowPage(view.Page);
        if (view.Room != selectedRoom)
        {
            SelectRoom(view.Room);
            scroll.ScrollVertical = 0;
        }
        SetPin(0, view.LeftPin);
        SetPin(1, view.RightPin);
    }

    // Handle arrows before the GUI moves focus. Seedline doesn't run Godot's script generator.
    private sealed partial class ComparisonRoot : Control
    {
        private static readonly StringName inputCallback = nameof(_Input);
        internal Action<InputEvent> Navigate = null!;
        public override void _Input(InputEvent inputEvent) => Navigate(inputEvent);
        protected override bool HasGodotClassMethod(in godot_string_name method) =>
            method == inputCallback || base.HasGodotClassMethod(in method);
    }

    private bool OwnsNavigation()
    {
        if (menuBackdrop.Visible || roomDetails?.IsGrabbed == true || pinnedBox?.IsGrabbed == true ||
            !NGame.IsGameFocusedWindow() || NDevConsole.IsConsoleVisible || NRun.Instance?.IsBehindCapstone(root) == true)
            return false;
        return NHotkeyManager.Instance!.BlockingScreens.LastOrDefault(node =>
            node.IsInsideTree() && (node is not CanvasItem item || item.IsVisibleInTree())) == root;
    }

    private void Navigate(InputEvent input)
    {
        if (input is not (InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true }) ||
            input is not InputEventWithModifiers { ShiftPressed: false, AltPressed: false, MetaPressed: false } ||
            !OwnsNavigation()) return;
        switch (input)
        {
            case InputEventKey { CtrlPressed: false, Keycode: Key.Left or Key.Right } key when activePage == null:
                StepFloor(key.Keycode == Key.Left ? -1 : 1);
                break;
            case InputEventKey { CtrlPressed: false, Keycode: Key.Backspace }:
            case InputEventKey { CtrlPressed: true, Keycode: Key.Z }:
            case InputEventMouseButton { CtrlPressed: false, ButtonIndex: MouseButton.Xbutton1 }:
                if (!input.IsEcho()) Traverse(back, forward);
                break;
            case InputEventKey { CtrlPressed: true, Keycode: Key.Y }:
            case InputEventMouseButton { CtrlPressed: false, ButtonIndex: MouseButton.Xbutton2 }:
                if (!input.IsEcho()) Traverse(forward, back);
                break;
            default:
                return;
        }
        root.GetViewport().SetInputAsHandled();
    }

    private void StepFloor(int direction)
    {
        // The last visible act isn't necessarily the last act until route construction finishes.
        if (work.Routes != null) return;
        int current = selectedRoom == null ? routeRooms.Count : routeRooms.IndexOf(selectedRoom);
        int next = current + direction;
        if (next < 0 || next > routeRooms.Count) return;
        autoPair = false;
        RecordNavigation(() => SelectRoom(routeRooms.ElementAtOrDefault(next)), step: true);
        scroll.ScrollVertical = 0;
    }

    private void SelectRoom(SelectedRoom? room)
    {
        selectedRoom = room;
        if (room != null) placeFrames[room.Act]();
        RenderInventory(runs[left.Selected], runs.ElementAtOrDefault(right.Selected));
    }
}
