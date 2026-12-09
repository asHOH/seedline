using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using Seedline;

public static partial class Probe
{
    private static async Task CheckSeededOptOut(bool manual)
    {
        var stack = NGame.Instance!.MainMenu!.SubmenuStack;
        var setup = stack.GetSubmenuType<NCustomRunScreen>();
        setup.InitializeSingleplayer();
        stack.Push(setup);
        await Delay(.6);
        if (!manual) Tree.Root.GrabFocus();
        var field = setup.GetNode<LineEdit>("%SeedInput");
        field.GrabFocus();
        field.Edit();
        foreach (var letter in "BASEGAME")
            Tree.Root.PushInput(new InputEventKey { Keycode = (Key)letter, Unicode = letter, Pressed = true }, true);
        await Delay(.1);
        Check(setup.Lobby.Seed == "BASEGAME" && field.IsEditing(), $"seed editor ready (text={field.Text}, seed={setup.Lobby.Seed}, focus={Tree.Root.GuiGetFocusOwner()?.Name})");

        var start = setup.GetNode<NConfirmButton>("ConfirmButton");
        async Task RightClickStart()
        {
            var point = start.GetGlobalTransformWithCanvas() * (start.Size / 2);
            Move(point);
            foreach (var down in new[] { true, false })
                Tree.Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Position = point, Pressed = down }, true);
            await Delay(.3);
            Check(NModalContainer.Instance!.OpenModal != null, $"Start opens confirmation (point={point}, hovered={Tree.Root.GuiGetHoveredControl()?.GetPath()}, enabled={start.IsEnabled})");
            var panel = ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
            Check(panel.YesButton.HasFocus() && !field.IsEditing(), "confirmation owns keyboard focus");
        }
        async Task Keypress(Key key)
        {
            foreach (var down in new[] { true, false })
            {
                Tree.Root.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down }, true);
                await Delay(.1);
            }
        }

        await RightClickStart();
        if (manual)
        {
            ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup").YesButton.ForceClick();
        }
        else
        {
            await Screenshot("inactive-confirmation");
            await Keypress(Key.Backspace);
            await Keypress(Key.Escape);
            Check(NModalContainer.Instance!.OpenModal == null && setup.Lobby.Seed == "BASEGAME" && !setup.Lobby.LocalPlayer.isReady,
                "Backspace leaves the seed alone and Escape cancels without starting");
            await RightClickStart();
            foreach (var down in new[] { true, false })
            {
                Tree.Root.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
                await Delay(.1);
            }
        }
        for (var i = 0; i < 100 && NRun.Instance == null; i++) await Delay(.1);
        await Delay(1);
        Check(NRun.Instance != null && RunScope.IsBypassed, "the game's Select binding starts the confirmed inactive run");
        Check(Descendants(NRun.Instance!).OfType<Label>().Any(label => label.Name == "ModdedWarning" && label.IsVisibleInTree()) &&
            !Descendants(NRun.Instance!).Any(node => node.Name == "SeedlineVersion"), "inactive HUD retains MODDED without the Seedline version");
        if (manual)
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Confirmed inactive seeded run; vanilla HUD.");
        else
        {
            await Screenshot("inactive-hud");
            Write("passed");
            Tree.Quit();
        }
    }
}
