using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace Seedline;

internal partial class ComparisonButton : Button
{
    internal void StyleDisclosure(float inset = 0)
    {
        AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        var focus = new StyleBoxFlat { DrawCenter = false, BorderColor = Colors.White };
        focus.SetBorderWidthAll(2);
        focus.SetCornerRadiusAll(6);
        focus.SetExpandMarginAll(-inset);
        AddThemeStyleboxOverride("focus", focus);
        ReleaseFocusOnClick(this);
        var highlight = new StyleBoxFlat { BgColor = new Color(Colors.White, .14f) };
        highlight.SetCornerRadiusAll(6);
        highlight.SetExpandMarginAll(-inset);
        foreach (var state in new[] { "hover", "pressed", "hover_pressed" })
            AddThemeStyleboxOverride(state, highlight);
    }

    internal static void ReleaseFocusOnClick(Button button)
    {
        button.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
                Callable.From(button.ReleaseFocus).CallDeferred();
        };
    }

    public ComparisonButton()
    {
        bool selectDown = false;
        FocusExited += () => selectDown = false;
        GuiInput += input =>
        {
            if (Disabled || input.IsAction("ui_accept") || !input.IsAction(MegaInput.select)) return;
            AcceptEvent();
            if (input.IsActionPressed(MegaInput.select)) selectDown = true;
            else if (selectDown && input.IsActionReleased(MegaInput.select))
            {
                selectDown = false;
                EmitSignal(SignalName.Pressed);
            }
        };
    }
}
