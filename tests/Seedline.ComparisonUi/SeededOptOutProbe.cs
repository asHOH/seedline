using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using Seedline;

public static partial class Probe
{
    private static async Task CheckSeededOptOut(bool manual, bool vanillaSeed = false)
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

        if (vanillaSeed)
        {
            await CheckVanillaSeedNotice(setup, start, manual);
            if (manual) return;
        }
        else await RightClickStart();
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
            if (vanillaSeed)
            {
                start.ForceClick();
                await Delay(.4);
                var warning = ((Node)NModalContainer.Instance.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
                Check(warning.HasNode("DontShowAgain"), "cancelling opt-out does not save the checked dismissal");
                warning.GetNode<NTickbox>("DontShowAgain").ForceToggleTick();
                Click(warning.YesButton.GetGlobalRect().GetCenter(), MouseButton.Right);
                await Delay(.3);
            }
            else
            {
                await RightClickStart();
                await Pad(JoyButton.DpadDown);
                await Pad(JoyButton.DpadLeft);
                var panel = ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
                Check(panel.NoButton.HasFocus(), "the controller can reach Cancel in opt-out confirmation");
                await Pad(JoyButton.A);
                Check(NModalContainer.Instance.OpenModal == null && !SeededRunOptOut.IsMarked(setup.Lobby) &&
                    !setup.Lobby.LocalPlayer.isReady, "Select on Cancel neither marks nor starts the run");
                NControllerManager.Instance!.ForceMouseMode();
                await RightClickStart();
            }
            foreach (var down in new[] { true, false })
            {
                Tree.Root.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
                await Delay(.1);
            }
        }
        for (var i = 0; i < 100 && NRun.Instance == null; i++) await Delay(.1);
        await Delay(1);
        Check(NRun.Instance != null && RunScope.IsBypassed, "the game's Select binding starts the confirmed inactive run");
        if (vanillaSeed)
        {
            var storage = ModStorage.For(ModEntry.Id);
            var profile = UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId);
            Check(storage.ReadText($"{profile}/hide-vanilla-seed-notice.json") == "true" &&
                storage.ReadText($"{profile}/hide-content-notice.json") == null &&
                storage.ReadText($"{UserDataPathProvider.GetProfileDir(3)}/hide-vanilla-seed-notice.json") == null,
                "a confirmed opt-out saves only the active profile's vanilla warning preference");
        }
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

    private static async Task CheckVanillaSeedNotice(NCustomRunScreen setup, NConfirmButton start, bool manual)
    {
        var account = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
        var history = Directory.CreateDirectory(Path.Combine(account, RunHistorySaveManager.GetHistoryPath(3, false)));
        File.WriteAllText(Path.Combine(history.FullName, "1.run"), JsonSerializationUtility.ToJson(new MegaCrit.Sts2.Core.Runs.RunHistory { Seed = "BASEGAME" }));
        var modal = NModalContainer.Instance!;
        NVerticalPopup Panel() => ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
        async Task<NVerticalPopup> Open()
        {
            start.ForceClick();
            for (int i = 0; i < 60 && modal.OpenModal == null; i++) await Delay(.05);
            await Delay(.3);
            var panel = Panel();
            var body = panel.GetNode<RichTextLabel>("Description");
            var play = NoticeText.Get("PlayWithSeedline");
            Check(panel.YesButton.HasFocus() && panel.YesButton.GetNode<Label>("%Label").Text == play &&
                panel.NoButton.GetNode<Label>("%Label").Text == NoticeText.Get("Cancel") &&
                body.Text == NoticeText.Get("VanillaSeedBody", play) && body.GetContentHeight() <= body.Size.Y &&
                !panel.GetNode<NTickbox>("DontShowAgain").IsTicked, "another unmodded profile's seed shows a complete warning before full content");
            return panel;
        }

        var warning = await Open();
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Vanilla seed warning on Custom Run.");
            return;
        }
        Move(new(20, 20));
        await Screenshot("vanilla-seed");
        Click(warning.GetNode<Label>("DontShowAgain/Caption").GetGlobalRect().GetCenter());
        Click(warning.NoButton.GetGlobalRect().GetCenter());
        await Delay(.3);
        Check(modal.OpenModal == null && setup.Lobby.Seed == "BASEGAME" && !setup.Lobby.LocalPlayer.isReady,
            "Cancel returns to setup without starting");
        warning = await Open();
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.A);
        Check(warning.GetNode<NTickbox>("DontShowAgain").IsTicked, "controller toggles the warning checkbox");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadLeft);
        await Pad(JoyButton.DpadLeft);
        Check(warning.NoButton.HasFocus(), "the controller stays on Cancel at the left edge");
        await Pad(JoyButton.A);
        Check(modal.OpenModal == null && !setup.Lobby.LocalPlayer.isReady &&
            ModStorage.For(ModEntry.Id).ReadText(PromptPreferences.Current.VanillaSeed) == null,
            "Select on Cancel does not start or hide the checked warning");
        NControllerManager.Instance!.ForceMouseMode();
        warning = await Open();
        Click(warning.YesButton.GetGlobalRect().GetCenter());
        await Delay(.4);
        Check(Panel().HasNode("AdditionalContent") && RunContent.Covers(setup.Lobby), "left-click continues to the independent full-content notice");
        await Screenshot("full-content");
        Panel().NoButton.ForceClick();
        await Delay(.3);
        warning = await Open();
        Click(warning.GetNode<Label>("DontShowAgain/Caption").GetGlobalRect().GetCenter());
        Check(warning.GetNode<NTickbox>("DontShowAgain").IsTicked, "warning checkbox toggles");
        Click(warning.YesButton.GetGlobalRect().GetCenter(), MouseButton.Right);
        await Delay(.3);
        Check(Panel().GetNode<RichTextLabel>("Description").Text == NoticeText.Get("InactiveRun") &&
            Panel().YesButton.HasFocus() && !setup.Lobby.LocalPlayer.isReady, "right-click opens the usual opt-out confirmation");
    }
}
