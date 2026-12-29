using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using Seedline;

public static partial class Probe
{
    private static void PressKey(Key key, bool ctrl = false)
    {
        foreach (var down in new[] { true, false })
            PointerViewport.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, CtrlPressed = ctrl, Pressed = down }, true);
    }

    private static async Task StepFloor(Control screen, Key key, string? expected)
    {
        PressKey(key);
        await WaitForComparison(screen);
        var actual = (screen.FindChild("InventoryFloor", true, false) as Button)?.Text;
        Check(actual == expected, $"{key} selects {expected ?? "Final"} (got {actual ?? "Final"})");
    }

    private static async Task CheckNavigationHistory(Control screen)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false);
        bool Inventory(string? floor) => At("ComparisonScroll").Visible &&
            (At("InventoryFloor") as Button)?.Text == floor;
        bool Potions() => At("DecisionScrollPotions").Visible;
        string? Pin(int side) => screen.GetNodeOrNull<Control>($"PinnedRooms/RoomPanel{side}") is { } panel
            ? RoomFloorLabel(panel).Text : null;
        async Task Act(Action action)
        {
            action();
            Move(new(20, 20));
            await WaitForComparison(screen);
        }
        Task Choose(string name, MouseButton button = MouseButton.Left) =>
            Act(() => Click(At(name).GetGlobalRect().GetCenter(), button));
        Task Mouse(MouseButton button) => Act(() => Click(new(20, 20), button));
        Task Keypress(Key key) => Act(() => PressKey(key, key is Key.Z or Key.Y));

        var split = Descendants(screen).OfType<Control>().First(c => c.Name.ToString().StartsWith("MapHover"));
        split.GrabFocus();
        PressKey(Key.R);
        await Delay(.55);
        var notice = ReplayChooser();
        Check(!notice.YesButton.Visible && notice.NoButton.IsVisibleInTree(),
            "focused R on an unrecorded split visit offers only Close");
        await Screenshot("floor-replay-missing");
        notice.NoButton.ForceClick();
        await Delay(.4);

        // The previous arrow sequence went out and back to the Act 3 entrance.
        await Keypress(Key.Backspace);
        Check(Inventory(null), "a round trip leaves no extra Back stop");
        await Keypress(Key.Right);
        await Mouse(MouseButton.Xbutton2);
        Check(Inventory("36/34"), "an arrow at the boundary preserves Forward");
        await Choose("LeftRun");
        await Keypress(Key.Z);
        Check(((RunPicker)At("LeftRun")).Menu.Visible && Inventory("36/34"), "the run picker blocks history shortcuts");
        await Mouse(MouseButton.Left);
        var relic = Descendants(screen).OfType<ComparisonRelicSlot>().First(r => r.IsVisibleInTree());
        await Act(() => Click(relic.GetGlobalRect().GetCenter()));
        var inspector = NGame.Instance!.GetInspectRelicScreen();
        await Keypress(Key.Left);
        Check(inspector.IsVisibleInTree() && Inventory("36/34"), "the relic inspector keeps arrow input");
        inspector.Close();
        await Delay(.4);
        await StepFloor(screen, Key.Left, "35/33");
        await StepFloor(screen, Key.Left, "34/32");
        Click(At("SharedMap_0_0").GetGlobalRect().GetCenter());
        await Choose("DecisionTabPotions");
        await Delay(.4);
        Check(Potions(), "a newer tab choice cancels a pending single room click");
        await Mouse(MouseButton.Xbutton1);
        Check(Inventory("34/32"), "mouse Back restores the inspected floor");
        await Keypress(Key.Z);
        Check(Inventory("36/34"), "Ctrl+Z undoes consecutive arrow steps together");
        await Keypress(Key.Y);
        Check(Inventory("34/32"), "Ctrl+Y restores the last arrow destination");
        await Mouse(MouseButton.Xbutton2);
        Check(Potions(), "mouse Forward reopens Potions");
        await Act(() => DoubleClick(At("SharedMap_0_0").GetGlobalRect().GetCenter()));
        Check(Potions() && Pin(0) == "1", "double-click pins without leaving the decision tab");
        await Keypress(Key.Backspace);
        Check(Potions() && Pin(0) == null, "a double-click has only one undo step");
        await Choose("SharedMap_0_0");
        Check(Inventory("1"), "clicking a room on a decision tab selects its entry");
        await Keypress(Key.Backspace);
        Check(Potions() && At("InventoryBody").GetChildCount() == 0,
            "one Back restores the tab without building its hidden inventory");
        await Choose("InventoryTab");
        Check(Inventory("34/32"), "returning to Inventory restores the floor selected before the room click");
        await Keypress(Key.Y);
        Check(Inventory("34/32"), "a new tab choice discards forward history");

        await Act(() => DoubleClick(At("SharedMap_0_0").GetGlobalRect().GetCenter()));
        await Act(() => DoubleClick(At("SharedMap_2_0").GetGlobalRect().GetCenter()));
        Check(Pin(0) == "36" && Pin(1) == "34", "replace both pins");
        await Keypress(Key.Z);
        Check(Pin(0) == "1" && Pin(1) == "1", "one undo restores both replaced pins");
        await StepFloor(screen, Key.Right, "35/33");
        Check(Pin(0) == "1" && Pin(1) == "1", "stepping keeps both pins");
        await Act(() => screen.GetNode<NBackButton>("CloseComparison").ForceClick());
        Check(!screen.HasNode("PinnedRooms"), "the on-screen Back dismisses pins");
        await Keypress(Key.Backspace);
        Check(Pin(0) == "1" && Pin(1) == "1" && Inventory("35/33"), "restore dismissed pins in one step");
        await Screenshot("navigation-pins");
        await Choose("SwapRuns");
        await Keypress(Key.Backspace);
        Check(Inventory(null) && !screen.HasNode("PinnedRooms"), "swapping clears Back without exiting");
        await Keypress(Key.Y);
        Check(Inventory(null) && !screen.HasNode("PinnedRooms"), "swapping clears Forward without exiting");
        await Choose("DecisionTabPotions");
        await Choose("SharedMap_0_0");
        Check(Inventory("1") && At("RouteSelection").Visible, "a room click from Potions marks its floor");
        await Keypress(Key.Backspace);
        Check(Potions() && !At("RouteSelection").Visible, "Back to Potions with Final selected clears the floor outline");
    }
}
