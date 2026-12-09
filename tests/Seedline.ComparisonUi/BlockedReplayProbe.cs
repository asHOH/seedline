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
        if (manual)
        {
            replay.GrabFocus(); // Control focus within the scene, not OS window focus.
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
            Check(replay.HasFocus() && HasTip(), $"{(controller ? "D-pad" : "Keyboard")} Down from Inspect focuses blocked replay and shows the native reason (mode={NControllerManager.Instance!.InputType}, focus={Tree.Root.GuiGetFocusOwner()?.Name})");
        }
        foreach (var down in new[] { true, false })
            Tree.Root.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
        inspect.GrabFocus();
        await Delay(.2);
        Check(!HasTip(), "leaving blocked replay dismisses its native tip");
        Click(replay.GetGlobalRect().GetCenter());
        await Delay(1.2);
        Check(history.IsVisibleInTree() && NRun.Instance == null && SaveManager.Instance.HasRunSave && HasTip(),
            "mouse hover shows the same reason and neither Select nor click starts a replay");
        await Screenshot("blocked-replay");
        Write("passed");
        Tree.Quit();
    }
}
