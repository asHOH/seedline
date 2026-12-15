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
        var toggle = panel.GetNode<Button>("ToggleContent");
        var list = panel.GetNode<RichTextLabel>("AdditionalContent");
        var modal = NModalContainer.Instance.OpenModal;
        Check(!list.Visible, "additional content starts collapsed");
        Click(toggle.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("notice-expanded");
        Check(list.Visible && list.Size.Y > 0 && tickbox.IsTicked, "additional content expands without changing the checkbox");
        Click(toggle.GetGlobalRect().GetCenter());
        Check(!list.Visible && tickbox.IsTicked, "additional content collapses without changing the checkbox");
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
        await Pad(JoyButton.DpadUp);
        Check(toggle.HasFocus(), "D-pad Up reaches the disclosure");
        await Pad(JoyButton.A);
        Check(ReferenceEquals(NModalContainer.Instance.OpenModal, modal) && list.Visible, "Select opens the list without proceeding");
        await Pad(JoyButton.DpadDown);
        Check(list.HasFocus(), "D-pad Down reaches the expanded list");
        await Pad(JoyButton.DpadDown);
        Check(list.HasFocus() && list.GetVScrollBar().Value > 0, "D-pad scrolls the expanded list");
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.DpadUp);
        Check(toggle.HasFocus(), "D-pad Up returns from the top of the list");
        await Pad(JoyButton.A);
        Check(!list.Visible, "Select closes the list");
        await Pad(JoyButton.DpadDown);
        Check(tickbox.HasFocus(), "D-pad Down skips the collapsed list");
        await Pad(JoyButton.DpadDown);
        Check(panel.YesButton.HasFocus(), "D-pad Down returns to Proceed");
        Write("passed");
        Tree.Quit();
    }
}
