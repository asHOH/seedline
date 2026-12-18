using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static async Task CheckCrossProfile(bool manual)
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var files = Directory.GetFiles(root, "*.run", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
        Check(saves.CurrentProfileId == 1 && saves.GetAllRunHistoryNames().Count == 3 && files.Count == 7,
            "native history only lists the three active-profile runs");
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
        var screen = history.GetNode<Control>("SeedlineComparison");
        await WaitForComparison(screen);
        var left = (RunPicker)screen.FindChild("LeftRun", true, false)!;
        var right = (RunPicker)screen.FindChild("RightRun", true, false)!;
        static int Profile(Button button)
        {
            if (button.FindChild("ProfileBadge", true, false) is not Control badge) return 0;
            Check(button.AccessibilityName.Contains(badge.AccessibilityName, StringComparison.Ordinal),
                "the selector announces the same profile as its badge");
            return Enumerable.Range(1, 3).Single(n => badge.AccessibilityName == NoticeText.Comparison("Profile {0}", n));
        }
        Check(Profile(left) == 0 && Profile(right) == 3, "automatic pairing prefers the newest match across profiles");
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Profile 1 paired with Profile 3, with all three profiles in both selectors.");
            return;
        }
        Move(new(20, 20));
        await Screenshot("profiles-pair");
        async Task<Button[]> Open(RunPicker picker)
        {
            picker.EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(screen);
            return picker.Rows.GetChildren().Cast<Button>().ToArray();
        }
        var primary = await Open(left);
        Check(primary.Select(Profile).SequenceEqual([3, 0, 2, 0, 0, 3, 3]) && primary[0].Disabled,
            "the left selector merges all seeds by filename and disables only the right run");
        await Screenshot("profiles-left");
        left.Menu.Hide();
        var matches = await Open(right);
        Check(matches.Select(Profile).SequenceEqual([0, 3, 2, 0, 0]),
            "the right selector includes Single run and only eligible partners, including the colliding filename");
        await Screenshot("profiles-right");
        matches[2].EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        Check(left.Text == right.Text && Profile(right) == 2, "same-time runs remain separately selectable");
        primary = await Open(left);
        primary[0].EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        Check(Profile(left) == 3 && Profile(right) == 2, "changing the left run keeps the eligible foreign partner");
        ((Button)screen.FindChild("SwapRuns", true, false)!).EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        Check(Profile(left) == 2 && Profile(right) == 3, "both profile badges follow Swap");
        await Screenshot("profiles-swap");
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.3);
        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);

        var source = saves.LoadRunHistory("1797513936.run").SaveData!;
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(source.Players[0].Character), UnlockState.all, 1);
        HistoryReplay.MarkSeeded(player);
        await game.StartNewSingleplayerRun(player, true, source.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], source.Seed, source.GameMode, true, source.Ascension);
        var (picker, ahead) = await OpenRouteSettings();
        CompareToggle(picker).ForceToggleTick();
        ahead.ForceToggleTick();
        await Delay(5);
        Check(Profile(picker) == 3, "enabling live comparison picks the newest eligible profile");
        picker.EmitSignal(Button.SignalName.Pressed);
        var rows = picker.Rows.GetChildren().Cast<Button>().ToArray();
        Check(rows.Select(Profile).SequenceEqual([3, 0, 2, 0, 0]), "live picker merges all three profiles");
        await Screenshot("profiles-live-picker");
        rows[2].EmitSignal(Button.SignalName.Pressed);
        var selected = LiveMapComparison.ActivePartner!.HistoryId;
        Check(selected.Profile == 2 && selected.StartTime == source.StartTime && Profile(picker) == 2,
            "live route uses the selected profile even when the active file has the same name and time");
        await game.ReturnToMainMenu();
        // Seven newer histories push two older active-profile matches out of the combined recent ten.
        var filler = files.Keys.Single(path => Path.GetFileName(path) == "1797358573.run");
        var directory = Path.GetDirectoryName(filler)!;
        for (var i = 0; i < 6; i++)
            File.Copy(filler, Path.Combine(directory, $"{1797520000 + i}.run"));
        var dread = JsonNode.Parse(files[Path.Combine(directory, "1797514382.run")])!;
        // A renamed older recording needs the year and the widest result/mode label.
        dread["start_time"] = new DateTimeOffset(2024, 8, 28, 20, 58, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        dread["game_mode"] = "dread";
        dread["win"] = false;
        dread["was_abandoned"] = true;
        File.WriteAllText(Path.Combine(directory, "1797520006.run"), dread.ToJsonString());
        await ContinueSavedRun();
        (picker, ahead) = await OpenRouteSettings();
        Check(LiveMapComparison.ActivePartner?.HistoryId == selected && Profile(picker) == 2 && ahead.IsTicked,
            "Continue restores the foreign route and full-route setting");
        await Screenshot("profiles-live-continued", 5);
        picker.EmitSignal(Button.SignalName.Pressed);
        var restored = picker.Rows.GetChildren().Cast<Button>().ToArray();
        Check(restored.Select(Profile).SequenceEqual([2, 3, 3, 0]),
            "one shared ten-run limit, with the restored partner listed once alongside the same-name local file");
        restored[1].EmitSignal(Button.SignalName.Pressed);
        await Screenshot("profiles-live-year");
        var badge = (Control)picker.FindChild("ProfileBadge", true, false)!;
        var arrow = picker.GetNode<Control>("SelectorDisclosure");
        Check(badge.GetGlobalRect().End.X <= arrow.GlobalPosition.X && ShowsLabel(picker, NoticeText.Comparison("Abandoned")) &&
            ShowsLabel(picker, RunPickerRows.ModeLabel(MegaCrit.Sts2.Core.Runs.GameMode.Dread)!),
            $"profile fits beside an abandoned Dread run ({badge.GetGlobalRect()}, {arrow.GetGlobalRect()})");
        Check(saves.CurrentProfileId == 1 && saves.GetAllRunHistoryNames().Count == 3 &&
            files.All(pair => File.ReadAllText(pair.Key) == pair.Value), "no profile switch or history changes");
        var path = files.Keys.Single(f => f.Contains("profile2", StringComparison.Ordinal));
        var repaired = files[path].TrimEnd()[..^1] + ",}";
        File.WriteAllText(path, repaired);
        Check(HistoryLibrary.Current.Load(selected.File, selected.StartTime) != null &&
            File.ReadAllText(path) == repaired && !File.Exists(path + ".pre-repair"),
            "recoverable JSON in another profile is read without writing a repair copy");
        File.Move(path, path + ".hidden");
        Check(HistoryLibrary.Current.Load(selected.File, selected.StartTime) == null,
            "missing foreign partner never resolves to the active run with the same filename and start");
        Write("passed");
        Tree.Quit();
    }
}
