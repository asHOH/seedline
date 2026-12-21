using Godot;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private readonly List<SelectedRoom> routeRooms = [];
    private readonly List<Action> placeFrames = [];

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
        if (activePage != null || input is not InputEventKey { Pressed: true, CtrlPressed: false, ShiftPressed: false,
                AltPressed: false, MetaPressed: false, Keycode: Key.Left or Key.Right } key || !OwnsNavigation()) return;
        root.GetViewport().SetInputAsHandled();
        // The last visible act isn't necessarily the last act until route construction finishes.
        if (work.Routes != null) return;
        int current = selectedRoom == null ? routeRooms.Count : routeRooms.IndexOf(selectedRoom);
        int next = current + (key.Keycode == Key.Left ? -1 : 1);
        if (next < 0 || next > routeRooms.Count) return;
        autoPair = false;
        SelectRoom(routeRooms.ElementAtOrDefault(next));
        scroll.ScrollVertical = 0;
    }

    private void SelectRoom(SelectedRoom? room)
    {
        selectedRoom = room;
        if (room != null) placeFrames[room.Act]();
        RenderInventory(runs[left.Selected], runs.ElementAtOrDefault(right.Selected));
    }
}
