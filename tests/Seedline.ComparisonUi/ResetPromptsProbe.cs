using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private static async Task CheckResetPrompts(bool manual)
    {
        var saves = SaveManager.Instance;
        var tutorials = saves.Progress.EnableFtues;
        var storage = ModStorage.For(ModEntry.Id);
        string[] Paths(int profile) => new[] { "hide-content-notice.json", "hide-vanilla-seed-notice.json", "replay-profile.json" }
            .Select(file => $"{UserDataPathProvider.GetProfileDir(profile)}/{file}").ToArray();
        var current = Paths(1);
        foreach (var name in current.Take(2)) storage.WriteText(name, "true");
        var origin = new ReplayProfiles().Origin;
        new ReplayProfiles.Choice(origin, origin, ReplayProfiles.PreferenceChange.Remember).ApplyPreferenceAfterStart();
        foreach (var name in Paths(2)) storage.WriteText(name, "untouched");
        var live = new LiveMapPreference(Guid.NewGuid(), null, null, false);
        live.Write();
        Check(current.All(storage.Exists) && new ReplayProfiles().Default?.Number == 1, "all three prompts are initially suppressed");

        var stack = NGame.Instance!.MainMenu!.SubmenuStack;
        var screen = stack.PushSubmenuType<NSettingsScreen>();
        await Delay(1);
        var content = screen.GetNode<NSettingsPanel>("%GeneralSettings").Content;
        var export = content.GetNode<NButton>("SeedlineDiagnostics/ExportButton");
        var reset = content.GetNode<NButton>("SeedlinePrompts/ResetButton");
        async Task Pad(JoyButton button)
        {
            foreach (var down in new[] { true, false })
            {
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
                await Delay(.15);
            }
        }
        if (manual)
        {
            var scroll = screen.GetNode<NScrollableContainer>("%ScrollContainer");
            for (int i = 0; i < 18; i++)
                scroll._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Factor = 1 });
            await Delay(.8);
            Check(scroll.GetGlobalRect().HasPoint(reset.GetGlobalRect().GetCenter()), "Reset prompts is visible in the inspection window");
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "General settings with both notices hidden and a replay destination remembered.");
            return;
        }
        Tree.Root.GrabFocus();
        await Pad(JoyButton.DpadDown);
        export.GrabFocus();
        await Pad(JoyButton.DpadDown);
        await Delay(.8);
        Check(reset.IsVisibleInTree() && reset.HasFocus(), "controller navigation reaches Reset prompts from diagnostics");
        await Pad(JoyButton.A);
        var modal = NModalContainer.Instance!;
        Check(modal.OpenModal is Node popup && popup.GetNode<NVerticalPopup>("VerticalPopup").YesButton.HasFocus(),
            $"controller opens confirmation with focus on Yes (focus={Tree.Root.GuiGetFocusOwner()?.Name})");
        await Pad(JoyButton.B);
        await Delay(.6);
        Check(modal.OpenModal == null && reset.HasFocus() && current.All(storage.Exists) && new ReplayProfiles().Default?.Number == 1,
            $"controller cancel keeps preferences and returns focus to Reset prompts (focus={Tree.Root.GuiGetFocusOwner()?.Name})");
        await Pad(JoyButton.A);
        await Pad(JoyButton.DpadLeft);
        Check(((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup").NoButton.HasFocus(), "Left focuses Cancel");
        await Pad(JoyButton.A);
        Check(modal.OpenModal == null && current.All(storage.Exists), "selecting Cancel does not also activate Yes");
        NControllerManager.Instance!.ForceMouseMode();
        Move(new(20, 20));
        await Screenshot("reset-settings", 1.5);
        Click(reset.GetGlobalRect().GetCenter());
        await Delay(.5);
        Check(modal.OpenModal != null, $"pointer opens confirmation at {reset.GetGlobalRect()}");
        var panel = ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
        var description = panel.GetNode<RichTextLabel>("Description");
        Check(description.GetParsedText() == NoticeText.Get("ResetPromptsBody") && description.GetLineCount() == 1 &&
            description.GetContentHeight() <= description.Size.Y, "the localized confirmation fits on one line");
        Check(panel.YesButton.GetNode<Label>("%Label").Text == NoticeText.Get("Restore") &&
            panel.NoButton.GetNode<Label>("%Label").Text == NoticeText.Get("Cancel"),
            "the prompt reset dialog offers localized Restore and Cancel actions");
        await Screenshot("reset-confirm");
        Click(panel.YesButton.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("reset-done", .8);
        Check(modal.OpenModal == null && screen.GetNode<RichTextLabel>("%Toast/Label").GetParsedText() == NoticeText.Get("PromptsReset") &&
            !current.Any(storage.Exists) && new ReplayProfiles().Default == null, "confirmation resets both notices and the replay choice");
        Check(Paths(2).All(name => storage.ReadText(name) == "untouched") && LiveMapPreference.Read(live.RunId) == live &&
            saves.Progress.EnableFtues == tutorials && saves.CurrentProfileId == 1, "other profiles, map preferences and tutorials are unchanged");

        // Deny deletion of just the first notice while the second can still be restored.
        foreach (var name in current.Take(2)) storage.WriteText(name, "true");
        var locked = Directory.GetFiles(root, "hide-content-notice.json", SearchOption.AllDirectories)
            .Single(path => path.Replace('\\', '/').EndsWith(current[0], StringComparison.Ordinal));
        using (File.Open(locked, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
        {
            reset.ForceClick();
            await Delay(.4);
            ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup").YesButton.ForceClick();
            await Screenshot("reset-failed", .8);
            Check(screen.GetNode<RichTextLabel>("%Toast/Label").GetParsedText() == NoticeText.Get("ResetPromptsFailed") &&
                storage.Exists(current[0]) && !storage.Exists(current[1]), "a locked notice reports failure without blocking other notices");
        }
        await Pad(JoyButton.DpadDown);
        reset.GrabFocus();
        await Pad(JoyButton.A);
        Check(modal.OpenModal != null, "controller reopens the dialog after reset");
        await Pad(JoyButton.A);
        await Delay(.6);
        Check(modal.OpenModal == null && reset.HasFocus() && !current.Any(storage.Exists) &&
            screen.GetNode<RichTextLabel>("%Toast/Label").GetParsedText() == NoticeText.Get("PromptsReset"),
            "retry with other preferences already absent succeeds and restores controller focus");
        NControllerManager.Instance.ForceMouseMode();

        stack.Pop();
        await Delay(.6);
        var history = stack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        history.GetNode<NConfirmButton>("ReplaySeedlineRun").ForceClick();
        await Delay(.6);
        Check(!ReplayChooser().GetNode<LabeledTickbox>("RememberProfile").IsTicked, "Play again asks again without opting into Remember");
        await Screenshot("reset-replay");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.3);
        stack.Pop();
        await Delay(.6);
        // The existing vanilla seed flow checks both notices in order.
        await CheckSeededOptOut(false, vanillaSeed: true);
    }
}
