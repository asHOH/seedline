using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

public static partial class Probe
{
    private static async Task CheckContentNotice()
    {
        var stack = NGame.Instance!.MainMenu!.SubmenuStack;
        var setup = stack.GetSubmenuType<NCharacterSelectScreen>();
        setup.InitializeSingleplayer();
        stack.Push(setup);
        await Delay(1);
        if (!ManualInspection) Tree.Root.GrabFocus();
        setup.GetNode<NConfirmButton>("ConfirmButton").ForceClick();
        await Delay(.5);
        var panel = ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
        Check(panel.YesButton.HasFocus(), "Proceed has focus");
        var tickbox = panel.GetNode<NTickbox>("DontShowAgain");
        Check(!tickbox.IsTicked, "notice starts unchecked");
        if (ManualInspection)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Full content notice on character select.");
            return;
        }
        Move(new(20, 20));
        await Screenshot("notice");
        Click(tickbox.GetNode<Label>("Caption").GetGlobalRect().GetCenter());
        Check(tickbox.IsTicked, "clicking the caption checks the box");
        Move(new(20, 20));
        await Screenshot("notice-checked");
        var modal = NModalContainer.Instance.OpenModal;
        async Task Pad(JoyButton button)
        {
            foreach (var down in new[] { true, false })
            {
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
                await Delay(.15);
            }
        }
        await Pad(JoyButton.DpadRight);
        panel.YesButton.GrabFocus();
        await Pad(JoyButton.DpadUp);
        Check(tickbox.HasFocus(), "D-pad Up reaches the checkbox from Proceed");
        await Pad(JoyButton.A);
        Check(ReferenceEquals(NModalContainer.Instance.OpenModal, modal) && !tickbox.IsTicked, "Select toggles the checkbox without proceeding");
        await Pad(JoyButton.DpadDown);
        Check(panel.YesButton.HasFocus(), "D-pad Down returns to Proceed");
        Write("passed");
        Tree.Quit();
    }
}
