using Godot;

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
}
