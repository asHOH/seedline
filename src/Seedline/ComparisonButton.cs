using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace Seedline;

internal partial class ComparisonButton : Button
{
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
