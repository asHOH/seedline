using Godot;
using HarmonyLib;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static async Task CheckActiveReplay(bool manual)
    {
        var sample = LocalHistories().First(r => HistoryReplay.CanReplay(r.History)).History;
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
        bool AtRest() => replay.Scale.IsEqualApprox(Vector2.One) && replay.GetNode<Control>("Outline").Modulate.A == 0 &&
            replay.GetNode<Control>("Image").Modulate.IsEqualApprox(Colors.White);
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
        using var audio = new ReplayAudioProbe(SaveUtil.CharacterOrDeprecated(sample.Players[0].Character));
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
            PointerViewport.PushInput(new InputEventMouseButton
            {
                Position = point,
                GlobalPosition = point,
                ButtonIndex = MouseButton.Left,
                Pressed = down
            }, true);
            await Delay(.15);
            Check(AtRest(), $"locked replay has no {(down ? "press" : "release")} animation");
        }
        await Delay(1.2);
        Check(history.IsVisibleInTree() && NRun.Instance != null && !SaveManager.Instance.HasRunSave && HasTip(),
            "mouse hover shows the same reason and neither Select nor click starts a replay");
        audio.CheckBlocked();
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
        inspect.ForceClick();
        var screen = history.GetNode<Control>("SeedlineComparison");
        await WaitForComparison(screen);
        await CheckRoomHelp(screen, "active-replay-room-help", replay: false);
    }

    private static async Task CheckBlockedReplay(bool manual)
    {
        // Use a resumable run in the disposable profile, including in the manual window.
        var game = NGame.Instance!;
        var source = LocalHistories().First(r => HistoryReplay.CanReplay(r.History));
        await HistoryReplay.Start(source);
        await SaveManager.Instance.SaveRun(null);
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var inspect = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
        var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        Check(inspect.IsEnabled && replay.IsEnabled && !replay.GetNode<Control>("LockedHint").Visible,
            "a saved run blocks only its own profile");
        replay.ForceClick();
        await Delay(.6);
        var panel = ReplayChooser();
        Check(panel.GetNode<Button>("Profile1").Disabled && !panel.GetNode<Button>("Profile2").Disabled &&
            !panel.YesButton.IsEnabled, "the occupied source is disabled and no other profile is chosen automatically");
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Choose another profile while Profile 1 has a save.");
            return;
        }

        await Screenshot("blocked-replay");
        var original = Directory.GetFiles(root, "current_run.save", SearchOption.AllDirectories).Single();
        var saved = File.ReadAllText(original);
        string FillSlot(int number, string name)
        {
            var dir = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
            var path = Path.Combine(dir, RunSaveManager.GetRunSavePath(number, name));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, saved);
            return path;
        }
        using (var audio = new ReplayAudioProbe(SaveUtil.CharacterOrDeprecated(source.History.Players[0].Character)))
        {
            Tree.Root.GrabFocus();
            await Pad(JoyButton.DpadDown);
            await Pad(JoyButton.DpadDown);
            Check(panel.GetNode<Button>("Profile2").HasFocus(), "the first free profile follows Do not save");
            await Pad(JoyButton.A);
            Check(panel.YesButton.IsEnabled, "choosing an available profile enables Play again");
            var confirmed = false;
            panel.YesButton.Released += _ => confirmed = true;
            await Pad(JoyButton.DpadDown);
            await Pad(JoyButton.DpadDown);
            await Pad(JoyButton.DpadDown);
            await Pad(JoyButton.DpadLeft);
            Check(panel.NoButton.HasFocus(), "Cancel is reachable after enabling Play again");
            await Pad(JoyButton.A);
            Check(NModalContainer.Instance!.OpenModal == null && !confirmed && SaveManager.Instance.CurrentProfileId == 1,
                "Select on Cancel does not activate the re-enabled Play again shortcut");
            NControllerManager.Instance!.ForceMouseMode();
            replay.ForceClick();
            await Delay(.5);
            panel = ReplayChooser();
            Click(panel.GetNode<Button>("Profile2").GetGlobalRect().GetCenter());
            var backup = FillSlot(2, "current_run.save.backup");
            var occupied = FillSlot(3, "current_run.save");
            panel.YesButton.ForceClick();
            await Delay(.6);
            panel = ReplayChooser();
            Check(!panel.YesButton.IsEnabled && !panel.HasNode("RememberProfile") &&
                Enumerable.Range(1, 3).All(i => panel.GetNode<Button>($"Profile{i}").Disabled) &&
                File.ReadAllText(backup) == saved, "confirmation rechecks all slots, including backup-only runs");
            await Screenshot("replay-all-busy");
            Tree.Root.GrabFocus();
            await Pad(JoyButton.DpadDown);
            Check(panel.GetNode<Button>("Disposable").HasFocus(), "Do not save remains available when all profiles are busy");
            await Pad(JoyButton.A);
            Check(panel.YesButton.IsEnabled, "selecting Do not save enables Play again without a free profile");
            await Pad(JoyButton.DpadDown);
            Check(panel.YesButton.HasFocus(), "confirmation skips every occupied profile");
            await Pad(JoyButton.DpadLeft);
            Check(panel.NoButton.HasFocus(), "the disposable choice can still be canceled");
            // Recheck a newly unavailable disposable destination at confirmation, just like an occupied profile.
            var mods = (ICollection<Mod>)ModManager.Mods;
            var rewind = new Mod { path = "Rewind", state = ModLoadState.Loaded, manifest = new() { id = "Rewind" } };
            mods.Add(rewind);
            try
            {
                panel.YesButton.ForceClick();
                await Delay(.6);
                panel = ReplayChooser();
                Check(panel.GetNode<Button>("Disposable").Disabled && !panel.YesButton.IsEnabled,
                    "Rewind conflict disables the last destination without starting a replay");
                await Screenshot("replay-conflict");
                await Pad(JoyButton.DpadUp);
                await Pad(JoyButton.DpadRight);
                Check(panel.NoButton.HasFocus(), "only Cancel receives focus when no destination is available");
            }
            finally { mods.Remove(rewind); }
            await Pad(JoyButton.A);
            await Delay(.5);
            Check(NModalContainer.Instance!.OpenModal == null && new ReplayProfiles().Default == null && SaveManager.Instance.CurrentProfileId == 1,
                "canceling with no available slots changes nothing");
            NControllerManager.Instance!.ForceMouseMode();
            audio.CheckBlocked();
            File.Delete(backup);
            File.Delete(occupied);
        }
        await CheckReplayRecovery(source, history, original, saved);
        var stack = game.MainMenu!.SubmenuStack;
        history = stack.Peek() as NRunHistory ?? stack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        replay.ForceClick();
        await Delay(.5);
        panel = ReplayChooser();
        Click(panel.GetNode<Button>("Profile2").GetGlobalRect().GetCenter());
        panel.YesButton.ForceClick();
        await WaitForReplay(2);
        Check(File.ReadAllText(original) == saved, "replaying elsewhere preserves the unfinished source run byte for byte");
    }

    private static async Task CheckReplayRecovery(SavedRun source, NRunHistory history, string original, string saved)
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var progress = saves.Progress;
        saves.PrefsSave.KeyboardMode = true;
        saves.SavePrefsFile();
        var profiles = new ReplayProfiles();
        var choice = new ReplayProfiles.Choice(profiles.Origin, profiles.Slots[1], ReplayProfiles.PreferenceChange.Remember);
        var modal = NModalContainer.Instance!;
        async Task DismissError()
        {
            Check(modal.OpenModal is NErrorPopup && !HistoryReplay.Launching && !RunManager.Instance.IsInProgress && !DisposableReplay.Active &&
                saves.CurrentProfileId == 1 && saves.Progress == progress && saves.PrefsSave.KeyboardMode &&
                File.ReadAllText(original) == saved && new ReplayProfiles().Default == null,
                "the error leaves the original profile, progress, preferences and unfinished run intact");
            modal.Clear();
            await Delay(.3);
        }

        var broken = JsonNode.Parse(RunHistoryLabels.SerializeHistory(source.History))!;
        broken["modifiers"] = JsonNode.Parse("""[{"id":"MODIFIER.CHARACTER_CARDS","props":{"ints":[{"name":"CharacterModel","value":1}]}}]""");
        var damaged = JsonSerializationUtility.FromJson<RunHistory>(broken.ToJsonString()).SaveData!;
        Check(SavedRun.CanInspect(damaged) && !HistoryReplay.CanReplay(damaged),
            "invalid modifier properties block Play again without blocking inspection");
        var older = Directory.GetFiles(root, "*.run", SearchOption.AllDirectories).Min()!;
        var bytes = File.ReadAllBytes(older);
        try
        {
            var displayed = JsonNode.Parse(bytes)!;
            displayed["modifiers"] = broken["modifiers"]!.DeepClone();
            File.WriteAllText(older, displayed.ToJsonString());
            history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
            await Delay(.35);
            Check(history.GetNode<NConfirmButton>("CompareSeedlineRuns").IsVisibleInTree() &&
                !history.GetNode<NConfirmButton>("ReplaySeedlineRun").IsVisibleInTree(),
                "Run History offers inspection but hides Play again for malformed modifier settings");
            await Screenshot("invalid-replay-modifier");
        }
        finally { File.WriteAllBytes(older, bytes); }
        history.GetNode<NRunHistoryArrowButton>("RightArrow").ForceClick();
        await Delay(.35);
        Check(history.GetNode<NConfirmButton>("ReplaySeedlineRun").IsVisibleInTree(),
            "returning to the valid history restores Play again");
        var switches = new List<int>();
        saves.ProfileIdChanged += switches.Add;
        try { await HistoryReplay.Start(new(damaged), choice); }
        finally { saves.ProfileIdChanged -= switches.Add; }
        Check(switches.Count == 0 && history.IsVisibleInTree(), "invalid modifiers fail before switching away from History");
        await DismissError();

        var account = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
        var run = Path.Combine(account, RunSaveManager.GetRunSavePath(2, "current_run.save"));
        var backup = run + ".backup";
        void Occupy(int profile)
        {
            if (profile == 2) File.WriteAllText(backup, saved);
        }
        saves.ProfileIdChanged += Occupy;
        try { await HistoryReplay.Start(source, choice); }
        finally { saves.ProfileIdChanged -= Occupy; }
        Check(File.ReadAllText(backup) == saved && !File.Exists(run) && history.IsVisibleInTree() &&
            !File.Exists(Path.Combine(account, PrefsSaveManager.GetPrefsPath(2))) &&
            !File.Exists(Path.Combine(account, ProgressSaveManager.GetProgressPathForProfile(2))),
            "a backup appearing during activation blocks initialization of the destination");
        File.Delete(backup);
        await DismissError();

        // Native Launch runs after loading the run assets but before replacing the menu scene.
        foreach (var destination in new ReplayProfiles.Choice?[] { choice, null })
        {
            var interrupted = false;
            void Interrupt(RunState _)
            {
                interrupted = destination == null ? DisposableReplay.Active && saves.Progress != progress : saves.CurrentProfileId == 2;
                throw new InvalidOperationException("Interrupted replay launch");
            }
            RunManager.Instance.RunStarted += Interrupt;
            try { await HistoryReplay.Start(source, destination); }
            finally { RunManager.Instance.RunStarted -= Interrupt; }
            for (int i = 0; i < 100 && game.Transition.InTransition; i++) await Delay(.1);
            Check(interrupted && game.MainMenu != null && !game.Transition.InTransition && !File.Exists(run),
                "interrupted launch returns to a usable menu before retrying");
            await DismissError();
        }
    }
}
