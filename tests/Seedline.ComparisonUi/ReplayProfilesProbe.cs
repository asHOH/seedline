using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private static NVerticalPopup ReplayChooser() =>
        ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");

    private static void CheckReplayHp(SerializableRun checkpoint)
    {
        var player = checkpoint.Players[0];
        var header = ReplayChooser().GetNode<Control>("ReplayRoom");
        var icon = header.GetNode<Control>("RoomIcon");
        var heart = Descendants(header).OfType<Control>().Single(c => c.Name == "Heart");
        var metric = heart.GetParent<Control>();
        var expected = $"{player.CurrentHp}/{player.MaxHp}";
        CheckHeart(heart.GetChild<TextureProgressBar>(0), player.CurrentHp, player.MaxHp);
        Check(heart.IsVisibleInTree() && !header.HasNode("CheckpointWarning") && icon.GetGlobalRect().End.X <= heart.GlobalPosition.X &&
            header.GetGlobalRect().Encloses(metric.GetGlobalRect()) &&
            string.Concat(Descendants(metric).OfType<Label>().Select(l => l.Text)) == expected,
            $"the heart and totals beside the room icon match the selected checkpoint ({expected})");
    }

    private static async Task WaitForReplay(int profile, bool disposable = false)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while ((NMapScreen.Instance == null || RunManager.Instance.DebugOnlyGetState()?.CurrentRoom == null ||
            NGame.Instance!.Transition.InTransition || HistoryReplay.Launching) && deadline.Elapsed.TotalSeconds < 35)
            await Delay(.1);
        var saves = SaveManager.Instance;
        Check(saves.CurrentProfileId == profile && NRun.Instance != null && DisposableReplay.Active == disposable &&
            (disposable ? !RunManager.Instance.ShouldSave : saves.LoadRunSave().SaveData?.IsCustomGame == true),
            $"Profile {profile} is active with a {(disposable ? "disposable" : "saved")} replay");
    }

    private static async Task CheckReplayProfiles(bool manual)
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        saves.Progress.TotalPlaytime = 138865;
        saves.SaveProgressFile();
        async Task<NConfirmButton> History()
        {
            var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
            await Delay(2);
            return history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        }
        var replay = await History();
        replay.ForceClick();
        await Delay(.6);
        var panel = ReplayChooser();
        LabeledTickbox Remember() => panel.GetNode<LabeledTickbox>("RememberProfile");
        Check(panel.YesButton.IsEnabled && !replay.GetNode<Control>("ReplayProfile").Visible,
            "the first start offers the current profile without a saved destination");
        var (description, unsaved, caption) = MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language switch
        {
            "zhs" => ("计入存档 1 的历史和统计", "不计入历史和统计", "为存档1记住此选择"),
            "zht" => ("計入存檔 1 的歷史和統計", "不計入歷史和統計", "為存檔1記住此選擇"),
            _ => ("Counts toward Profile 1’s history and stats.", "This replay won’t affect history or stats.", "Remember for Profile 1")
        };
        string Description() => panel.GetNode<RichTextLabel>("Description").GetParsedText();
        Check(Description() == description, "the description names the initially selected profile");
        Check(!Remember().IsTicked && Remember().AccessibilityName == caption &&
            Remember().GetNode<Label>("Caption").Text == caption,
            "remembering is opt-in and names the originating profile");
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Choose where Play again should save replays from Profile 1.");
            return;
        }

        // Native history opens the last file in the active profile. Keep its identity across the switch.
        var newest = saves.GetAllRunHistoryNames()[^1];
        var expected = HistoryId.From(saves.LoadRunHistory(newest).SaveData!.StartTime,
            new HistoryFile(HistorySource.Personal, newest, 1));
        await Screenshot("replay-choose");
        Tree.Root.GrabFocus();
        await Pad(JoyButton.DpadDown);
        Check(panel.GetNode<Button>("Profile1").HasFocus(), "switching to controller focuses the selected profile");
        await Pad(JoyButton.DpadDown);
        Check(panel.GetNode<Button>("Profile2").HasFocus() && Description() == description,
            "moving focus leaves the selected destination in the description");
        await Screenshot("replay-focus-unselected");
        await Pad(JoyButton.A);
        Check(ReplayChooser() == panel && panel.GetNode<Button>("Profile2").HasFocus() && Description() == description.Replace('1', '2'),
            "controller selection does not also confirm the replay");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        Check(Remember().HasFocus(), "Down from the last profile focuses Remember");
        await Pad(JoyButton.A);
        Check(ReplayChooser() == panel && Remember().IsTicked, "controller toggles Remember without launching");
        await Pad(JoyButton.DpadDown);
        Check(panel.YesButton.HasFocus(), "the controller can reach Play again from the profile rows");
        await Pad(JoyButton.DpadUp);
        Check(Remember().HasFocus(), "Up from Play again returns to Remember");
        await Pad(JoyButton.B);
        Check(NModalContainer.Instance!.OpenModal == null, "controller Back cancels without launching");
        replay.GrabFocus();
        await Pad(JoyButton.A);
        panel = ReplayChooser();
        Check(panel.GetNode<Button>("Profile1").HasFocus() && !Remember().IsTicked,
            "opening with the controller focuses the selected row and discards the canceled tick");
        panel.NoButton.ForceClick();
        Click(new(20, 20));
        await Delay(.5);
        Check(saves.CurrentProfileId == 1 && new ReplayProfiles() is { Default: null, Slots: [_, { Id: null }, { Id: null }] },
            "cancel leaves the source active, with no preference or new profiles");
        Click(replay.GetGlobalRect().GetCenter());
        await Delay(.5);
        panel = ReplayChooser();
        Click(panel.GetNode<Button>("Disposable").GetGlobalRect().GetCenter());
        Check(Description() == unsaved, "Do not save explains that history and stats stay unchanged");
        Click(panel.GetNode<Button>("Profile2").GetGlobalRect().GetCenter());
        Check(Description() == description.Replace('1', '2'), "choosing a profile restores its history and stats description");
        Click(Remember().GetNode<Label>("Caption").GetGlobalRect().GetCenter());
        Move(new(20, 20));
        Check(Remember().IsTicked && saves.CurrentProfileId == 1 && new ReplayProfiles().Default == null,
            "clicking the Remember caption opts in without saving before confirmation");
        await Screenshot("replay-empty");
        Click(panel.YesButton.GetGlobalRect().GetCenter());
        await WaitForReplay(2);
        Check(new ReplayProfiles() is { Default: null, Slots: [{ Busy: false }, { Busy: true }, _] } &&
            LiveMapComparison.ActivePartner?.HistoryId == expected,
            "the source is the live partner and the destination does not inherit the source's default");
        await game.ReturnToMainMenu();
        await ContinueSavedRun();
        var (picker, ahead) = await OpenRouteSettings();
        Check(LiveMapComparison.ActivePartner?.HistoryId == expected &&
            picker.AccessibilityName.Contains(RunFormat.ProfileName(1)), "Continue recalls the selected history in Profile 1");
        if (!ahead.IsTicked) ahead.ForceToggleTick();
        await Screenshot("replay-continued", 5);
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Delay(.1);
        var checkpoint = Directory.GetFiles(root, "current_run.save", SearchOption.AllDirectories).Single();
        var saved = File.ReadAllText(checkpoint);
        async Task ReturnToOrigin()
        {
            saves.SwitchProfileId(1);
            saves.InitPrefsData();
            saves.InitProgressData();
            game.ReloadMainMenu();
            await Delay(2.2);
        }
        await ReturnToOrigin();
        replay = await History();
        var icon = replay.GetNode<Control>("ReplayProfile");
        Check(icon.IsVisibleInTree() && new ReplayProfiles().Default is { Number: 2, Busy: true },
            "the original profile remembers the new slot, now busy");
        Move(new(20, 20));
        await Screenshot("replay-remembered");
        Move(icon.GetGlobalRect().GetCenter());
        await Screenshot("replay-destination");
        Click(icon.GetGlobalRect().GetCenter());
        await Delay(.6);
        panel = ReplayChooser();
        Check(Remember().IsTicked && !panel.GetNode<Button>("Profile1").Disabled && panel.GetNode<Button>("Profile2").Disabled &&
            !panel.YesButton.IsEnabled, "the change control reopens the chooser without selecting a fallback");
        Check(Descendants(panel).OfType<ComparisonButton>().All(b => b.GetCursorShape() == Control.CursorShape.Arrow),
            "available and unavailable replay profiles keep the game pointer");
        await Screenshot("replay-change");
        Click(Remember().GetGlobalRect().GetCenter());
        Check(!Remember().IsTicked, "an existing preference can be unchecked");
        await Pad(JoyButton.DpadDown);
        Check(panel.GetNode<Button>("Disposable").HasFocus(), "a busy default offers Do not save without selecting it");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        Check(panel.GetNode<Button>("Profile3").HasFocus(), "Down skips the occupied middle slot");
        await Pad(JoyButton.DpadDown);
        Check(Remember().HasFocus(), "editing a busy default still reaches Remember");
        await Pad(JoyButton.DpadDown);
        Check(panel.NoButton.HasFocus(), "Down from Remember skips the disabled Play again button");
        await Pad(JoyButton.A);
        await Delay(.5);
        Check(NModalContainer.Instance!.OpenModal == null && new ReplayProfiles().Default?.Number == 2,
            "canceling an edit preserves the default");
        NControllerManager.Instance!.ForceMouseMode();
        Click(replay.GetNode<Label>("Caption").GetGlobalRect().GetCenter());
        await Delay(.6);
        panel = ReplayChooser();
        Check(!panel.YesButton.IsEnabled && panel.GetNode<Button>("Profile2").Disabled && !panel.HasNode("RememberProfile"),
            "an unfinished default needs an explicit one-time alternative");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        Check(panel.NoButton.HasFocus(), "Down from the last one-time option goes to Cancel before selection");
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.A);
        Check(panel.GetNode<Button>("Profile1").HasFocus() && panel.YesButton.IsEnabled,
            "selecting a one-time alternative enables Play again without activating it");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        Check(panel.YesButton.HasFocus(), "Down from the last option reaches the re-enabled Play again");
        Move(new(20, 20));
        await Screenshot("replay-once");
        panel.YesButton.ForceClick();
        await WaitForReplay(1);
        Check(new ReplayProfiles().Default?.Number == 2 && File.ReadAllText(checkpoint) == saved,
            "a one-time alternative preserves the saved preference and the unfinished run");
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Delay(.1);
        // Simulate the end of the disposable destination's run.
        File.Delete(checkpoint);
        File.Delete(checkpoint + ".backup");
        replay = await History();
        var progress = Path.Combine(Path.GetDirectoryName(checkpoint)!, "progress.save");
        var before = File.ReadAllText(progress);
        var profiles = new ReplayProfiles();
        var choice = new ReplayProfiles.Choice(profiles.Origin, profiles.Default!);
        var source = LocalHistories().First();
        var originalProgress = saves.Progress;
        var replacement = JsonNode.Parse(before)!;
        replacement["unique_id"] = "NEWUSER";
        File.WriteAllText(progress, replacement.ToJsonString());
        replay.ForceClick();
        await Delay(.6);
        panel = ReplayChooser();
        Check(panel.GetNode<Button>("Profile1").Disabled && !panel.GetNode<Button>("Profile2").Disabled &&
            !panel.YesButton.IsEnabled && !replay.GetNode<Control>("ReplayProfile").Visible,
            "a reused destination slot prompts again without silently switching");
        await Screenshot("replay-replaced");
        panel.NoButton.ForceClick();
        await Delay(.5);
        // Bypass the UI recheck to exercise a replacement during native activation.
        await HistoryReplay.Start(source, choice);
        Check(NModalContainer.Instance!.OpenModal is NErrorPopup && saves.CurrentProfileId == 1 && saves.Progress == originalProgress &&
            saves.HasRunSave && !File.Exists(checkpoint), "failed activation restores the source and its progress");
        NModalContainer.Instance.Clear();
        await Delay(.3);
        replacement["character_stats"] = new JsonArray((JsonNode?)null);
        var damaged = replacement.ToJsonString();
        File.WriteAllText(progress, damaged);
        replay.ForceClick();
        await Delay(.5);
        panel = ReplayChooser();
        Check(panel.GetNode<Button>("Profile2").Disabled && File.ReadAllText(progress) == damaged &&
            saves.CurrentProfileId == 1, "unloadable progress cannot be selected or rewritten by opening the chooser");
        await Screenshot("replay-unavailable");
        panel.NoButton.ForceClick();
        await Delay(.5);
        File.WriteAllText(progress, before);
        File.WriteAllText(checkpoint, saved);
        game.MainMenu!.SubmenuStack.Pop();
        await Delay(.5);
        replay = await History();
        await Pad(JoyButton.DpadDown);
        replay.GrabFocus();
        await Pad(JoyButton.DpadRight);
        Check(replay.GetNode<Control>("ReplayProfile").HasFocus(), "Right reaches the profile icon from Play again");
        await Pad(JoyButton.A);
        await Delay(.6);
        panel = ReplayChooser();
        await Pad(JoyButton.DpadDown);
        Check(panel.GetNode<Button>("Profile3").HasFocus(), "editing a busy default can reach the only free profile");
        await Pad(JoyButton.A);
        await Screenshot("replay-new-default");
        await Pad(JoyButton.DpadDown);
        Check(Remember().HasFocus() && Remember().IsTicked, "changing a saved default keeps Remember checked");
        await Pad(JoyButton.DpadDown);
        Check(panel.YesButton.HasFocus(), "controller selection enables confirmation");
        await Pad(JoyButton.A);
        await WaitForReplay(3);
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Delay(.1);
        game.MainMenu!.RefreshButtons();
        game.MainMenu.AbandonRun();
        Check(saves.GetAllRunHistoryNames().Count == 1 && !saves.HasRunSave,
            "the replay writes its history to the new destination");
        await ReturnToOrigin();
        Check(new ReplayProfiles().Default is { Number: 3, Busy: false } && saves.GetAllRunHistoryNames().Count == 2,
            "changing through the icon saves a new default and leaves the source history alone");
        replay = await History();
        Click(new(20, 20));
        Move(new(20, 20));
        await Screenshot("replay-ready");
        Click(replay.GetNode<Control>("ReplayProfile").GetGlobalRect().GetCenter());
        await Delay(.5);
        panel = ReplayChooser();
        Click(panel.GetNode<Button>("Disposable").GetGlobalRect().GetCenter());
        Check(!Remember().Visible && panel.YesButton.IsEnabled, "a disposable replay cannot replace the remembered profile");
        Click(panel.GetNode<Button>("Profile3").GetGlobalRect().GetCenter());
        Check(Remember().Visible && Remember().IsTicked, "returning to a profile restores the Remember choice");
        Click(panel.GetNode<Button>("Disposable").GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("replay-disposable");
        panel.YesButton.ForceClick();
        await WaitForReplay(1, disposable: true);
        Check(LiveMapComparison.ActivePartner?.HistoryId.File.Name == newest, "a disposable fresh start compares with the source");
        (picker, _) = await OpenRouteSettings();
        await Screenshot("disposable-map", 5);
        await Pad(JoyButton.DpadRight);
        NMapScreen.Instance!.GetNode("MapLegend/LegendItems").GetChildren().OfType<NMapLegendItem>().Last().GrabFocus();
        await Pad(JoyButton.DpadDown);
        Check(!picker.HasNode("../ReplayRooms") && CompareToggle(picker).HasFocus(),
            "a disposable replay goes straight from the legend to Compare without offering another replay");
        Click(new(20, 20)); // Return to mouse input before the one-click launch check.
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Delay(.1);
        Check(new ReplayProfiles().Default is { Number: 3, Busy: false } && File.ReadAllText(checkpoint) == saved,
            "playing without saving preserves the remembered destination and existing Continue");
        replay = await History();
        Click(replay.GetNode<Label>("Caption").GetGlobalRect().GetCenter());
        await WaitForReplay(3);
        Check(NModalContainer.Instance!.OpenModal == null && new ReplayProfiles().Slots[0].Busy &&
            File.ReadAllText(checkpoint) == saved,
            "one click launches the new default despite unfinished runs on both other profiles");
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Delay(.1);
        game.MainMenu!.RefreshButtons();
        game.MainMenu.AbandonRun();
        await ReturnToOrigin();
        replay = await History();
        Click(replay.GetNode<Control>("ReplayProfile").GetGlobalRect().GetCenter());
        await Delay(.5);
        panel = ReplayChooser();
        Check(Remember().IsTicked && panel.YesButton.IsEnabled, "the saved choice opens checked and ready to launch");
        Click(Remember().GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("replay-forget");
        panel.YesButton.ForceClick();
        await WaitForReplay(3);
        await game.ReturnToMainMenu();
        while (game.Transition.InTransition) await Delay(.1);
        await ReturnToOrigin();
        Check(new ReplayProfiles().Default == null, "confirming without Remember clears the originating profile's default");
        replay = await History();
        Check(!replay.GetNode<Control>("ReplayProfile").Visible, "the banner no longer shows a remembered profile");
    }
}
