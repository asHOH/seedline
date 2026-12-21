using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Saves;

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
        float TopEdge() => BrightnessAt(toggle.GetGlobalTransform() * new Vector2(toggle.Size.X / 2, 1));
        var collapsedEdge = TopEdge();
        await CheckDisclosureHover(toggle, "notice-hover");
        Click(toggle.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("notice-expanded");
        var expandedEdge = TopEdge();
        Check(list.Visible && list.Size.Y > 0 && tickbox.IsTicked, "additional content expands without changing the checkbox");
        Click(toggle.GetGlobalRect().GetCenter());
        Check(!list.Visible && tickbox.IsTicked, "additional content collapses without changing the checkbox");
        SaveManager.Instance.PrefsSave.KeyboardMode = true;
        foreach (var down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Down, PhysicalKeycode = Key.Down, Pressed = down });
            await Delay(.15);
        }
        Check(panel.YesButton.HasFocus(), "switching to keyboard navigation restores Proceed");
        NControllerManager.Instance!.ForceMouseMode();
        await Pad(JoyButton.DpadRight);
        Check(panel.YesButton.HasFocus(), "switching to controller restores Proceed");
        await Pad(JoyButton.DpadUp);
        Check(tickbox.HasFocus(), "D-pad Up reaches the checkbox from Proceed");
        await Pad(JoyButton.A);
        Check(ReferenceEquals(NModalContainer.Instance.OpenModal, modal) && !tickbox.IsTicked, "Select toggles the checkbox without proceeding");
        await Pad(JoyButton.DpadUp);
        Check(toggle.HasFocus(), "D-pad Up reaches the disclosure");
        await Screenshot("notice-controller-disclosure", .3);
        Check(TopEdge() > collapsedEdge + .4f, "controller focus outlines the collapsed disclosure");
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.DpadLeft);
        Check(toggle.HasFocus(), "the disclosure keeps focus at the edges of the notice");
        await Pad(JoyButton.A);
        Check(ReferenceEquals(NModalContainer.Instance.OpenModal, modal) && list.Visible, "Select opens the list without proceeding");
        await Pad(JoyButton.DpadDown);
        Check(list.HasFocus(), "D-pad Down reaches the expanded list");
        await Pad(JoyButton.DpadDown);
        Check(list.HasFocus() && list.GetVScrollBar().Value > 0, "D-pad scrolls the expanded list");
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.DpadUp);
        Check(toggle.HasFocus(), "D-pad Up returns from the top of the list");
        await Screenshot("notice-controller-expanded", .3);
        Check(TopEdge() > expandedEdge + .4f, "controller focus outlines the expanded disclosure unlike mouse activation");
        await Pad(JoyButton.A);
        Check(!list.Visible, "Select closes the list");
        await Pad(JoyButton.DpadDown);
        Check(tickbox.HasFocus(), "D-pad Down skips the collapsed list");
        await Pad(JoyButton.DpadDown);
        Check(panel.YesButton.HasFocus(), "D-pad Down returns to Proceed");
        await Pad(JoyButton.DpadLeft);
        Check(panel.NoButton.HasFocus(), "Left focuses Cancel");
        var proceeded = false;
        panel.YesButton.Released += _ => proceeded = true;
        await Pad(JoyButton.A);
        Check(NModalContainer.Instance.OpenModal == null && !proceeded && !setup.Lobby.LocalPlayer.isReady,
            "Select on Cancel closes the notice without proceeding");
        setup.GetNode<NConfirmButton>("ConfirmButton").ForceClick();
        await Delay(.4);
        Check(((Node)NModalContainer.Instance.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup").YesButton.HasFocus(),
            "opening in controller mode focuses Proceed");
        await Pad(JoyButton.B);
        Check(NModalContainer.Instance.OpenModal == null, "Back closes the notice");
    }
}
