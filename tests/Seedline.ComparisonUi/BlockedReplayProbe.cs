using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private static async Task CheckBlockedReplay(bool manual)
    {
        // Use a resumable run in the disposable profile, including in the manual window.
        var game = NGame.Instance!;
        await HistoryReplay.Start(RunComparisonScreen.LocalHistories().First(r => HistoryReplay.CanReplay(r.History)).History);
        await SaveManager.Instance.SaveRun(null);
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        var hint = replay.GetNode<Control>("LockedHint");
        bool AtRest() => replay.Scale.IsEqualApprox(Vector2.One) && replay.GetNode<Control>("Outline").Modulate.A == 0 &&
            replay.GetNode<Control>("Image").Modulate.IsEqualApprox(Colors.White);
        if (manual)
        {
            hint.GrabFocus(); // Control focus within the scene, not OS window focus.
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Run History with blocked Play again focused.");
            return;
        }
        bool HasTip() => Descendants(game.HoverTipsContainer!).OfType<NHoverTipSet>()
            .Where(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion())
            .SelectMany(Descendants).OfType<RichTextLabel>()
            .Any(label => label.GetParsedText() == NoticeText.Comparison("Finish your current run before playing again."));

        async Task Press(Func<bool, InputEvent> input)
        {
            foreach (var down in new[] { true, false })
            {
                Input.ParseInputEvent(input(down));
                await Delay(.12);
            }
        }
        Tree.Root.GrabFocus();
        Move(new(20, 20));
        SaveManager.Instance.PrefsSave.KeyboardMode = true;
        foreach (var controller in new[] { false, true })
        {
            InputEvent Down(bool pressed) => controller
                ? new InputEventJoypadButton { ButtonIndex = JoyButton.DpadDown, Pressed = pressed }
                : new InputEventKey { Keycode = Key.Down, PhysicalKeycode = Key.Down, Pressed = pressed };
            await Press(Down); // The first direction switches input mode and selects the game's default control.
            inspect.GrabFocus();
            await Press(Down);
            Check(hint.HasFocus(), $"{(controller ? "D-pad" : "Keyboard")} Down from Inspect focuses the lock hint (focus={Tree.Root.GuiGetFocusOwner()?.Name})");
            Check(HasTip(), "focused replay shows the lock reason");
            Check(AtRest(), $"focused replay stays at rest (scale={replay.Scale}, outline={replay.GetNode<Control>("Outline").Modulate}, image={replay.GetNode<Control>("Image").Modulate})");
        }
        foreach (var down in new[] { true, false })
            Tree.Root.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
        inspect.GrabFocus();
        await Delay(.2);
        Check(!HasTip(), "leaving blocked replay dismisses its native tip");
        Click(new(20, 20)); // Switch back from directional navigation before testing mouse hover alone.
        var point = replay.GetGlobalRect().GetCenter();
        Move(point);
        await Delay(.2);
        Check(HasTip(), $"hovering a locked replay shows the lock reason (hover={PointerViewport.GuiGetHoveredControl()?.GetPath()}, hint={hint.GetGlobalRect()}, point={point})");
        Check(AtRest(), "hovering a locked replay leaves its size, outline and image unchanged");
        foreach (var down in new[] { true, false })
        {
            PointerViewport.PushInput(new InputEventMouseButton { Position = point, GlobalPosition = point,
                ButtonIndex = MouseButton.Left, Pressed = down }, true);
            await Delay(.15);
            Check(AtRest(), $"locked replay has no {(down ? "press" : "release")} animation");
        }
        await Delay(1.2);
        Check(history.IsVisibleInTree() && NRun.Instance == null && SaveManager.Instance.HasRunSave && HasTip(),
            "mouse hover shows the same reason and neither Select nor click starts a replay");
        await Screenshot("blocked-replay");
        Write("passed");
        Tree.Quit();
    }
}
