using Godot;
using HarmonyLib;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static async Task CheckActiveReplay(bool manual)
    {
        var sample = RunComparisonScreen.LocalHistories().First(r => HistoryReplay.CanReplay(r.History)).History;
        var game = NGame.Instance!;
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(sample.Players[0].Character), UnlockState.all, 1);
        await game.StartNewSingleplayerRun(player, false, sample.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], sample.Seed, sample.GameMode, false, sample.Ascension);
        var menu = NRun.Instance!.GlobalUi.SubmenuStack;
        menu.ShowScreen(CapstoneSubmenuType.Compendium);
        var history = menu.Stack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        var hint = replay.GetNode<Control>("LockedHint");
        Check(!SaveManager.Instance.HasRunSave && inspect.IsVisibleInTree() && inspect.IsEnabled &&
            hint.IsVisibleInTree() && replay.FocusMode == Control.FocusModeEnum.None,
            "in-run history locks Play again even with no resumable save and leaves Inspect available");
        if (manual)
        {
            hint.GrabFocus();
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "In-run History with blocked Play again focused.");
            return;
        }
        await Screenshot("active-replay");

        // The second history deserializes, but vanilla cannot display a run with no players.
        var names = AccessTools.FieldRefAccess<NRunHistory, List<string>>(history, "_runNames");
        var file = Directory.GetFiles(root, names[1], SearchOption.AllDirectories).Single();
        var saved = File.ReadAllText(file);
        var select = AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun").CreateDelegate<Func<int, Task>>(history);
        try
        {
            var broken = JsonNode.Parse(saved)!;
            broken["players"] = new JsonArray();
            File.WriteAllText(file, broken.ToJsonString());
            Exception? failure = null;
            try { await select(1); } catch (Exception e) { failure = e; }
            Check(failure != null && !inspect.Visible && !inspect.IsEnabled && !replay.Visible && !replay.IsEnabled,
                "vanilla's display error propagates and clears both actions for the previous history");
            inspect.EmitSignal(NClickableControl.SignalName.Released, inspect);
            Check(!history.HasNode("SeedlineComparison"), "Inspect no longer holds the previous history");
            await select(0);
            broken = JsonNode.Parse(saved)!;
            broken["modifiers"] = new JsonArray((JsonNode?)null);
            File.WriteAllText(file, broken.ToJsonString());
            await select(1);
            Check(!inspect.Visible && !replay.Visible, "a missing modifier in a displayed history cannot target the previous run");
        }
        finally { File.WriteAllText(file, saved); }
        await select(1);
        Check(inspect.Visible && inspect.IsEnabled && hint.IsVisibleInTree(), "a valid selection restores both actions");
        Write("passed");
        Tree.Quit();
    }

    private static async Task CheckBlockedReplay(bool manual)
    {
        // Use a resumable run in the disposable profile, including in the manual window.
        var game = NGame.Instance!;
        var source = RunComparisonScreen.LocalHistories().First(r => HistoryReplay.CanReplay(r.History));
        await HistoryReplay.Start(source);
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
        using var audio = new ReplayAudioProbe(SaveUtil.CharacterOrDeprecated(source.History.Players[0].Character));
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
        audio.CheckBlocked();
        await Screenshot("blocked-replay");
        Write("passed");
        Tree.Quit();
    }
}
