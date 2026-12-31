using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static JsonObject DisplayedRecords(NRunHistory history)
    {
        var run = (RunHistory)HarmonyLib.AccessTools.Field(typeof(NRunHistory), "_history").GetValue(history)!;
        return RunHistoryLabels.ComparisonRecords(run)!;
    }

    private static void CheckReplaySourceLabels()
    {
        var win = new SavedRun(new RunHistory { Ascension = 10, Win = true, RunTime = 90 });
        var loss = new SavedRun(new RunHistory { Ascension = 10, MapPointHistory = [[new(), new()]] });
        var date = RunFormat.FormatDate(win.History);
        Check(ReplaySource.Labels(win, new(new() { Ascension = 9 })).SequenceEqual(
            [new(date, 10), new(date, 9)]),
            "different Ascensions take priority over outcome and time");
        Check(ReplaySource.Labels(win, loss).SequenceEqual(
            [new($"{date}\n{NoticeText.Comparison("Victory")}"), new($"{date}\n{NoticeText.Comparison("Defeat")}")]),
            "a shared Ascension gives way to the outcome");
        var dread = new SavedRun(new RunHistory { Ascension = 10, GameMode = GameMode.Dread });
        Check(ReplaySource.Labels(loss, dread).SequenceEqual(
            [new($"{date}\n{NoticeText.Comparison("Standard")}"), new($"{date}\n{NoticeText.Comparison("Dread")}")]),
            "mode distinguishes matching outcomes before final floor");
        var early = new SavedRun(new RunHistory { Ascension = 10, MapPointHistory = [[new()]], RunTime = 10 });
        Check(ReplaySource.Labels(loss, early).SequenceEqual(
            [new($"{date}\n{NoticeText.Comparison("Final floor")} 2"), new($"{date}\n{NoticeText.Comparison("Final floor")} 1")]),
            "different loss floors take priority over duration");
        var other = new SavedRun(win.History, new HistoryFile(HistorySource.Personal, "0.run", 2));
        Check(ReplaySource.Labels(win, other).SequenceEqual(
            [new($"{date}\n{RunFormat.ProfileName(1)}"), new($"{date}\n{RunFormat.ProfileName(2)}")]),
            "otherwise identical runs show their source profiles");
        static SavedRun At(long start) => new(new RunHistory { StartTime = start });
        Check(ReplaySource.Labels(At(0), At(60)).SequenceEqual(
            [new(date), new(RunFormat.FormatDate(At(60).History))]) &&
            ReplaySource.Labels(At(0), At(1)).SequenceEqual([new($"{date}:00"), new($"{date}:01")]) &&
            ReplaySource.Labels(At(0), At(0)).SequenceEqual([new(date), new(date)]),
            "tied runs show seconds only when they distinguish identical minute labels");

        var shortText = $"12-25 15:05\n{NoticeText.Comparison("Victory")}";
        var longText = $"2025-12-25 15:09\n{NoticeText.Comparison("Defeat")}";
        var left = ComparisonUi.Text(shortText, 20, ComparisonUi.Gold);
        var right = ComparisonUi.Text(longText, 20, ComparisonUi.Blue);
        Check(!ReplayProfilePicker.TryCompactSources([(left, null), (right, null)], 198) &&
            !ReplayProfilePicker.TryCompactSources([(right, null), (left, null)], 198) &&
            left.Text == shortText && right.Text == longText, "one long source keeps both captions on two lines");
        right.Text = $"12-25 15:09\n{NoticeText.Comparison("Defeat")}";
        Check(ReplayProfilePicker.TryCompactSources([(left, null), (right, null)], 198) &&
            left.Text == $"12-25 15:05 · {NoticeText.Comparison("Victory")}" &&
            right.Text == $"12-25 15:09 · {NoticeText.Comparison("Defeat")}", "two short captions share the compact layout");
        left.Text = "12-25 15:05";
        right.Text = "12-25 15:09";
        var flame = RunSummary.AscensionBadge("10");
        Check(ReplayProfilePicker.TryCompactSources([(left, flame), (right, flame)], 198),
            "short dates and Ascension badges fit on one line");
        right.Text = "2025-12-25 15:09";
        var dateWidth = right.GetThemeFont("font").GetStringSize(right.Text, fontSize: 20).X;
        Check(!ReplayProfilePicker.TryCompactSources([(left, flame), (right, flame)], dateWidth + 10),
            "the badge counts toward width even when the date alone fits");
        flame.Free();
        left.Free();
        right.Free();
    }

    private static async Task CheckCrossProfile(bool manual)
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var files = Directory.GetFiles(root, "*.run", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
        Check(saves.CurrentProfileId == 1 && saves.GetAllRunHistoryNames().Count == 3 && files.Count == 7,
            "native history only lists the three active-profile runs");
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        if (!manual)
        {
            CheckReplaySourceLabels();
            var records = DisplayedRecords(history);
            records["history_revision"] = Guid.NewGuid().ToString();
            records["floor_entries"] = new JsonArray(new JsonArray(1, Guid.NewGuid().ToString()));
            var room = history.GetNode<NMapPointHistory>("%MapPointHistory").DefaultFocusedControl!;
            await Screenshot("history-room-hint");
            Click(room.GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.55);
            var panel = ReplayChooser();
            Check(!panel.YesButton.IsEnabled && panel.HasNode("ReplayRoom/CheckpointWarning") &&
                panel.HasNode("Disposable") && !panel.HasNode("RememberProfile"),
                "a one-time room replay offers a disposable destination but requires a readable checkpoint");
            var single = panel.GetNode<PanelContainer>("ReplaySource0");
            Check(single.MouseFilter == Control.MouseFilterEnum.Ignore && single.FocusMode == Control.FocusModeEnum.None &&
                !single.HasNode("Mark") && panel.HasNode("ReplayDivider0") && !panel.HasNode("ReplayEntry") &&
                !panel.HasNode("ReplayVictory"), "a single entry-only source has no toggle, hover or checkpoint choices");
            Move(panel.GetNode<Button>("Profile1").GetGlobalRect().GetCenter());
            await Screenshot("floor-replay-profile");
            panel.NoButton.ForceClick();
            await Delay(.45);
        }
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
        var shared = ((Control)screen.FindChild("SharedMap_0_0", true, false)!).GetGlobalRect().GetCenter();
        Click(shared, MouseButton.Right);
        await Delay(.55);
        var choice = ReplayChooser();
        var description = choice.GetNode<RichTextLabel>("Description");
        Check(choice.HasNode("ReplaySource0") && choice.HasNode("ReplaySource1"),
            "a shared room offers both sources in the same confirmation");
        var roomRow = choice.GetNode<HBoxContainer>("ReplayRoom");
        var roomIcon = roomRow.GetNode<TextureRect>("RoomIcon");
        Check(roomIcon.IsVisibleInTree() && roomIcon.Texture != null &&
            roomRow.GetChild<Label>(0).GetGlobalRect().End.X <= roomIcon.GlobalPosition.X &&
            roomRow.FindChild("Heart", true, false) == null,
            "the room name and map icon stay inline without inventing HP for an absent local archive");
        var checkpointWarning = roomRow.GetNode<Label>("CheckpointWarning");
        Check(checkpointWarning.IsVisibleInTree() && checkpointWarning.Text == NoticeText.Comparison("Could not load checkpoint") &&
            roomIcon.GetGlobalRect().End.X <= checkpointWarning.GlobalPosition.X &&
            roomRow.GetGlobalRect().Encloses(checkpointWarning.GetGlobalRect()) &&
            !choice.YesButton.IsEnabled && choice.YesButton.FocusMode == Control.FocusModeEnum.None,
            "a failed preview warns beside the room icon and removes Replay from navigation");
        var disposable = choice.GetNode<Button>("Disposable");
        var profile = choice.GetNode<Button>("Profile1");
        var leftSource = choice.GetNode<Button>("ReplaySource0");
        var rightSource = choice.GetNode<Button>("ReplaySource1");
        foreach (var (button, selector) in new[] { (leftSource, left), (rightSource, right) })
        {
            var label = button.GetChildren().OfType<Label>().Single();
            var timer = button.GetChildren().OfType<HBoxContainer>().Single();
            var reference = selector.FindChild("Duration", true, false)!;
            var duration = reference.GetChild<Label>(1).Text;
            Check(label.Text == selector.Text && timer.GetChild<TextureRect>(0).Texture == reference.GetChild<TextureRect>(0).Texture &&
                timer.GetChild<Label>(1).Text == duration && button.AccessibilityName == $"{label.Text} · {NoticeText.Comparison("Duration")} {duration}" &&
                button.GetGlobalRect().Encloses(timer.GetGlobalRect()) && button.GetGlobalRect().Encloses(label.GetGlobalRect()) &&
                label.GetRect().End.Y <= timer.Position.Y && timer.Position.X == label.Position.X,
                $"{button.Name} fits the selector clock and duration below the date");
        }
        static TextureRect Mark(Button row) => row.GetNode<TextureRect>("Mark");
        static Color Caption(Button row) => row.GetChildren().OfType<Label>().Single().GetThemeColor("font_color");
        var selectedMark = Mark(disposable).Texture;
        bool Selected(Button row) => Mark(row).Texture == selectedMark;
        var destination = Mark(disposable).SelfModulate;
        var caption = disposable.GetChildren().OfType<Label>().Single();
        Check(caption.Text == NoticeText.Comparison("Do not save") && disposable.AccessibilityName == caption.Text &&
            caption.Position.X == profile.GetChildren().OfType<Label>().First().Position.X &&
            disposable.GetChildren().OfType<TextureRect>().Any(i => i.Position == profile.GetNode<TextureRect>("ProfileBadge").Position),
            "the unsaved destination aligns its icon and single accessible label with the profiles");
        Check(!Selected(profile) && Mark(disposable).Position == Mark(profile).Position &&
            destination.S < .05f && Selected(leftSource) && Mark(leftSource).SelfModulate == ComparisonUi.Gold,
            "Disposable shares the profile layout and has a neutral selection independent of the left source");
        static StyleBoxFlat Normal(Button row) => (StyleBoxFlat)row.GetThemeStylebox("normal");
        foreach (var row in new[] { disposable, profile, leftSource, rightSource })
        {
            var hover = (StyleBoxFlat)row.GetThemeStylebox("hover");
            Check(hover.BorderColor == Normal(row).BorderColor && hover.BorderWidthLeft == Normal(row).BorderWidthLeft &&
                hover.BgColor != Normal(row).BgColor, $"{row.Name} highlights the fill without changing the selection outline");
        }
        Move(leftSource.GetGlobalRect().GetCenter());
        await Screenshot("floor-replay-shared");
        var initial = Normal(disposable);
        var focus = (StyleBoxFlat)disposable.GetThemeStylebox("focus");
        Click(disposable.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Delay(.25);
        Check(initial.BorderWidthLeft > Normal(profile).BorderWidthLeft && initial.BorderColor == destination &&
            Normal(disposable).BorderColor == initial.BorderColor && Normal(disposable).BorderWidthLeft == initial.BorderWidthLeft &&
            !disposable.HasFocus() && focus.ExpandMarginLeft == 0 && focus.BgColor.A > 0,
            "the initial selection keeps its single outline after a click and still shows directional focus");
        Click(profile.GetGlobalRect().GetCenter());
        Check(!choice.YesButton.IsEnabled, "changing destination cannot enable an unreadable checkpoint");
        Click(rightSource.GetChildren().OfType<HBoxContainer>().Single().GetChild<TextureRect>(0).GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Delay(.25);
        Check(Selected(profile) && Mark(profile).SelfModulate == destination && !Selected(disposable),
            "switching sources preserves the numbered destination");
        Check(Caption(leftSource) == ComparisonUi.Gold && Caption(rightSource) == ComparisonUi.Blue &&
            Selected(rightSource) && Mark(rightSource).SelfModulate == Caption(rightSource) &&
            !Selected(leftSource), "the left source stays gold and the right stays blue when selected");
        Check(!choice.YesButton.IsEnabled && description.GetParsedText().Length > 0 && roomRow.GetChildCount() == 0,
            "the other source cannot borrow a checkpoint or room icon from the first");
        await Screenshot("floor-replay-unavailable");
        Click(disposable.GetGlobalRect().GetCenter());
        Click(leftSource.GetGlobalRect().GetCenter());
        await Delay(.25);
        Check(Selected(disposable) && !Selected(profile) && !choice.YesButton.IsEnabled,
            "reselecting Disposable deselects the profile without enabling an unreadable checkpoint");
        Check(roomRow.HasNode("CheckpointWarning"), "the preview warning returns with its source");
        choice.NoButton.ForceClick();
        await Delay(.4);
        Check(!screen.HasNode("PinnedRooms") && NModalContainer.Instance!.OpenModal == null, "cancel leaves the route unchanged");

        // Only the first run recorded victory at the shared boss. These in-memory references are for presentation only.
        var navigate = (Delegate)HarmonyLib.AccessTools.Field(screen.GetType(), "Navigate").GetValue(screen)!;
        var runs = (List<SavedRun>)HarmonyLib.AccessTools.Property(typeof(RunComparisonScreen), "runs").GetValue(navigate.Target)!;
        var first = runs[left.Selected].Records!;
        var other = runs[right.Selected].Records!;
        first["floor_entries"]!.AsArray().Add(new JsonArray(17, Guid.NewGuid().ToString()));
        first["floor_victories"] = new JsonArray(new JsonArray(17, Guid.NewGuid().ToString()));
        other["history_revision"] = Guid.NewGuid().ToString();
        other["floor_entries"] = new JsonArray(new JsonArray(17, Guid.NewGuid().ToString()));
        var sharedBoss = ((Control)screen.FindChild("SharedMap_0_16", true, false)!).GetGlobalRect().GetCenter();
        Click(sharedBoss, MouseButton.Right);
        await Delay(.55);
        var boss = ReplayChooser();
        var entry = boss.GetNode<Button>("ReplayEntry");
        var victory = boss.GetNode<Button>("ReplayVictory");
        var target = boss.GetNode<Button>("Profile1");
        Check(Selected(entry) && !victory.Disabled && boss.HasNode("ReplayDivider0") && boss.HasNode("ReplayDivider2"),
            "entry starts selected between the source and destination groups");
        Click(victory.GetGlobalRect().GetCenter());
        Click(target.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Delay(.25);
        Check(Selected(victory) && !Selected(entry) && Selected(target), "victory and profile can be chosen independently");
        await Screenshot("floor-replay-victory");
        var secondSource = boss.GetNode<Button>("ReplaySource1");
        Click(secondSource.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Delay(.25);
        Check(Selected(entry) && !Selected(victory) && entry.Disabled && victory.Disabled && !boss.YesButton.IsEnabled &&
            Selected(target) && secondSource.FocusNeighborBottom == boss.GetNode<Button>("Disposable").GetPath(),
            "the entry-only run disables both options and skips them in navigation without losing the destination");
        await Screenshot("floor-replay-disabled");
        Click(boss.GetNode<Button>("ReplaySource0").GetGlobalRect().GetCenter());
        await Delay(.25);
        Check(!entry.Disabled && !victory.Disabled && entry.Modulate == Colors.White && Selected(entry),
            "switching back restores both controls");
        boss.NoButton.ForceClick();
        await Delay(.4);
        other.Remove("floor_entries");
        Click(sharedBoss, MouseButton.Right);
        await Delay(.55);
        var missing = ReplayChooser();
        Click(missing.GetNode<Button>("ReplaySource1").GetGlobalRect().GetCenter());
        await Delay(.25);
        Check(!missing.YesButton.IsEnabled && new[] { "ReplayEntry", "ReplayVictory" }
            .Select(name => missing.GetNode<Button>(name)).All(b => b.Disabled && !Selected(b)),
            "a source without either checkpoint shows no selected starting point");
        await Screenshot("floor-replay-missing");
        missing.NoButton.ForceClick();
        await Delay(.4);
        other["floor_victories"] = new JsonArray(new JsonArray(2, Guid.NewGuid().ToString()));
        Click(((Control)screen.FindChild("MapHover1_0_1", true, false)!).GetGlobalRect().GetCenter(), MouseButton.Right);
        await Delay(.55);
        var branch = ReplayChooser();
        var only = branch.GetNode<PanelContainer>("ReplaySource0");
        Move(only.GetGlobalRect().GetCenter());
        Check(Descendants(only).OfType<Label>().First().GetThemeColor("font_color") == ComparisonUi.Blue &&
            !branch.HasNode("ReplaySource1"), "a right-only visit retains its blue source");
        var onlyVictory = branch.GetNode<Button>("ReplayVictory");
        var noEntry = branch.GetNode<Button>("ReplayEntry");
        Check(!branch.YesButton.IsEnabled && onlyVictory.Disabled && noEntry.Disabled && Selected(onlyVictory) && !Selected(noEntry),
            "a victory-only fork selects victory but cannot replay it without the archive");
        await Screenshot("floor-replay-single");
        branch.NoButton.ForceClick();
        await Delay(.4);
        // A run can be abandoned immediately after the first boss, even with another boss left to fight.
        RunHistory AfterFirstBoss(int ascension) => new()
        {
            Ascension = ascension,
            WasAbandoned = true,
            Acts = runs[left.Selected].History.Acts,
            MapPointHistory = [[], [], [new() { MapPointType = MegaCrit.Sts2.Core.Map.MapPointType.Boss }]]
        };
        Check(ReplayVisit.IsFinalBoss(AfterFirstBoss(9), 1) && !ReplayVisit.IsFinalBoss(AfterFirstBoss(10), 1),
            "only a single-boss run ends with the first boss of the final act");
        // Older archives could include the last boss's victory. Only the first of these two wins leaves play.
        foreach (var floor in new[] { 48, 49 })
        {
            first["floor_entries"]!.AsArray().Add(new JsonArray(floor, Guid.NewGuid().ToString()));
            first["floor_victories"]!.AsArray().Add(new JsonArray(floor, Guid.NewGuid().ToString()));
            var node = (Control)screen.FindChild($"SharedMap_2_{floor - 34}", true, false)!;
            Click(node.GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.55);
            var lastAct = ReplayChooser();
            var bossEntry = lastAct.GetNodeOrNull<Button>("ReplayEntry");
            var bossVictory = lastAct.GetNodeOrNull<Button>("ReplayVictory");
            Check(!lastAct.YesButton.IsEnabled && lastAct.HasNode("ReplayRoom/CheckpointWarning") && (floor == 48
                ? bossEntry is { Disabled: false } && bossVictory is { Disabled: false }
                : bossEntry == null && bossVictory == null), $"floor {floor} keeps entry and offers only playable victories");
            lastAct.NoButton.ForceClick();
            await Delay(.4);
        }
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
        Click(((Control)screen.FindChild("SharedMap_0_0", true, false)!).GetGlobalRect().GetCenter(), MouseButton.Right);
        await Delay(.55);
        var flames = ReplayChooser();
        Move(new(20, 20));
        await Screenshot("floor-replay-ascension");
        foreach (var (index, selector) in new[] { (0, left), (1, right) })
        {
            var button = flames.GetNode<Button>($"ReplaySource{index}");
            var date = button.GetChildren().OfType<Label>().Single();
            var flame = button.GetNode<TextureRect>("AscensionBadge");
            var reference = (TextureRect)selector.FindChild("AscensionBadge", true, false)!;
            var level = reference.GetChild<Label>(0).Text;
            // Once the fixture ages into a year-bearing date the badge may need its own line.
            var inline = date.GetCombinedMinimumSize().X + 8 + flame.Size.X <= 198;
            Check(date.Text == selector.Text && flame.Texture == reference.Texture && flame.GetChild<Label>(0).Text == level &&
                button.AccessibilityName == $"{date.Text} · {NoticeText.Comparison("Ascension")} {level}" &&
                button.GetGlobalRect().Encloses(flame.GetGlobalRect()) && (inline
                    ? date.GetRect().End.X < flame.Position.X && date.GetRect().GetCenter().Y == flame.GetRect().GetCenter().Y
                    : date.GetRect().End.Y <= flame.Position.Y),
                $"{button.Name} shows the selector's numbered flame alongside the date when it fits");
        }
        Click(flames.GetNode<Control>("ReplaySource1/AscensionBadge").GetGlobalRect().GetCenter());
        await Delay(.25);
        Check(Selected(flames.GetNode<Button>("ReplaySource1")), "clicking the flame selects its run");
        flames.NoButton.ForceClick();
        await Delay(.4);
        primary = await Open(left);
        primary[0].EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        Check(Profile(left) == 3 && Profile(right) == 2, "changing the left run keeps the eligible foreign partner");
        ((Button)screen.FindChild("SwapRuns", true, false)!).EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        Check(Profile(left) == 2 && Profile(right) == 3, "both profile badges follow Swap");
        await Screenshot("profiles-swap");
        ((Control)screen.FindChild("SharedMap_0_0", true, false)!).GrabFocus();
        PressKey(Key.R);
        await Delay(.55);
        var swapped = ReplayChooser();
        Check(!swapped.YesButton.IsEnabled && swapped.HasNode("ReplaySource1"),
            "focused R after Swap no longer offers the removed source");
        swapped.NoButton.ForceClick();
        await Delay(.4);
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
        await Pad(JoyButton.DpadRight);
        rows[0].GrabFocus();
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        Check(rows[2].HasFocus(), "Down twice reaches the third live partner");
        Check(picker.Scroll.GetGlobalRect().Encloses(rows[2].GetGlobalRect()),
            "the live partner list scrolls to show the focused run below the replay button");
        await Pad(JoyButton.A);
        Click(new(20, 20));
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
        Check(restored.Select(Profile).SequenceEqual([3, 3, 0, 2]) && picker.Selected == 3,
            "the shared ten-run limit keeps the restored partner selected after the same-name local file");
        await Screenshot("profiles-live-restored-picker");
        restored[0].EmitSignal(Button.SignalName.Pressed);
        await Screenshot("profiles-live-year");
        var badge = (Control)picker.FindChild("ProfileBadge", true, false)!;
        var arrow = picker.GetNode<Control>("SelectorDisclosure");
        var warning = (Control)picker.FindChild("PartnerWarning", true, false)!;
        Check(badge.GetGlobalRect().End.X <= arrow.GlobalPosition.X && warning.GetGlobalRect().End.X <= arrow.GlobalPosition.X &&
            ShowsLabel(picker, NoticeText.Comparison("Abandoned")) &&
            ShowsLabel(picker, RunFormat.ModeLabel(MegaCrit.Sts2.Core.Runs.GameMode.Dread)!),
            $"profile and warning fit beside an abandoned Dread run ({badge.GetGlobalRect()}, {warning.GetGlobalRect()}, {arrow.GetGlobalRect()})");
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
        await CheckDisposableUi();
    }

    private static async Task CheckDisposableUi()
    {
        var saves = SaveManager.Instance;
        var game = NGame.Instance!;
        saves.SetFtuesEnabled(false);
        NMapScreen.Instance!.Close(false);
        var manager = RunManager.Instance;
        var run = manager.DebugOnlyGetState()!;
        Check(!NRun.Instance!.GlobalUi.TopBar.Portrait.HasNode("DisposableReplay"), "a saved run has no temporary marker");
        await manager.EnterMapCoord(run.Map.StartingMapPoint.Children.First().coord);
        var combat = (CombatRoom)run.CurrentRoom!;
        combat.MarkPreFinished();
        await saves.SaveRun(combat, saveProgress: false);
        RunHistoryUtilities.CreateRunHistoryEntry(saves.LoadRunSave().SaveData!, false, true, 0, default);
        await FloorArchive.Pending;
        var original = RunCheckpoints.CurrentCheckpoint(run)!;
        var map = NMapScreen.Instance!;
        map.Open(true);
        await Delay(.6);
        Click(map.GetNode<Button>("%MapLegend/RouteSettings/ReplayRooms").GetGlobalRect().GetCenter());
        await Delay(.6);
        Click(((Button)ReplayChooser().FindChild("Floor2", true, false)!).GetGlobalRect().GetCenter());
        await Delay(.55);
        Click(ReplayChooser().GetNode<Button>("ReplayVictory").GetGlobalRect().GetCenter());
        await Delay(.25);
        await ConfirmFloorReplay(run.Players[0].Character, "live-after-combat-transition");
        Check(DisposableReplay.Active && manager.DebugOnlyGetState() is { TotalFloor: 2, CurrentRoom: CombatRoom { IsPreFinished: true } restored } &&
            restored.ModelId == combat.ModelId && NOverlayStack.Instance?.Peek() is NRewardsScreen && original.IsCurrent(),
            "live After combat opens the same fight's rewards without replacing Continue");
        saves.DeleteCurrentRun();
        await game.ReturnToMainMenu();
        await CheckDisposableStart(false);
        await CheckDisposableStart(true);
    }

    private static async Task CheckDisposableStart(bool victory)
    {
        var game = NGame.Instance!;
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var second = Descendants(history.GetNode<NMapPointHistory>("%MapPointHistory"))
            .OfType<NMapPointHistoryEntry>().Single(r => r.FloorNum == 2);
        // For the entry replay, make only the in-memory victory reference differ from the local history.
        var records = DisplayedRecords(history);
        var victories = records["floor_victories"];
        if (!victory) records["floor_victories"] = new JsonArray(new JsonArray(2, Guid.NewGuid().ToString()));
        Click(second.GetGlobalRect().GetCenter(), MouseButton.Right);
        await Delay(.55);
        var popup = ReplayChooser();
        var header = popup.GetNode<Control>("ReplayRoom");
        Check(header.FindChild("Heart", true, false) != null && popup.YesButton.IsEnabled,
            "room entry has a readable checkpoint and enables Replay");
        var afterCombat = popup.GetNode<Button>("ReplayVictory");
        Click(afterCombat.GetGlobalRect().GetCenter());
        await Delay(.25);
        if (victory) await Screenshot("floor-replay-after-combat");
        else
        {
            Check(header.HasNode("CheckpointWarning") && header.FindChild("Heart", true, false) == null && !popup.YesButton.IsEnabled,
                "a failed After combat preview replaces entry HP and disables Replay");
            var warning = header.GetNode<Label>("CheckpointWarning").Text;
            records["floor_victories"] = victories;
            Click(popup.GetNode<Button>("ReplayEntry").GetGlobalRect().GetCenter());
            await Delay(.25);
            Check(!header.HasNode("CheckpointWarning") && header.FindChild("Heart", true, false) != null && popup.YesButton.IsEnabled,
                "returning to the readable checkpoint restores HP and clears the warning");
            Click(afterCombat.GetGlobalRect().GetCenter());
            await Delay(.25);
            Check(afterCombat.Modulate == Colors.White && !header.HasNode("CheckpointWarning") &&
                header.FindChild("Heart", true, false) != null && popup.YesButton.IsEnabled,
                "reselecting the failed checkpoint retries the read after the history matches again");
            // A malformed payload throws a JSON error, unlike the missing reference at preview.
            var checkpoint = FloorReference.Find(records, 2, ReplayPoint.Victory)!.Value;
            var storage = ModStorage.For(ModEntry.Id);
            var path = $"floor/{checkpoint.Run:N}/pack";
            var pack = storage.ReadBytes(path) ?? throw new InvalidDataException("Missing combat archive");
            var entries = FloorArchive.Decode(checkpoint.Run, pack)!;
            entries[checkpoint.Id] = "{"u8.ToArray();
            Check(storage.WriteBytes(path, FloorArchive.Encode(checkpoint.Run, entries)!),
                "damage only the previewed After combat checkpoint before launch");
            try
            {
                popup.YesButton.ForceClick();
                await WaitForDraw("failed launch notice", () =>
                    NModalContainer.Instance!.OpenModal != null && !ReplayChooser().HasNode("ReplayRoom"));
            }
            finally { Check(storage.WriteBytes(path, pack), "restore the replay archive"); }
            var notice = ReplayChooser();
            Check(notice.GetNode<RichTextLabel>("Description").GetParsedText() == warning && !game.Transition.InTransition,
                "launch and preview report the same unreadable checkpoint before fading");
            await Screenshot("floor-replay-read-failed");
            notice.NoButton.ForceClick();
            await Delay(.45);
            Click(second.GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.55);
            popup = ReplayChooser();
        }
        popup.YesButton.ForceClick();
        for (int i = 0; i < 150 && (!DisposableReplay.Active || HistoryReplay.Launching); i++) await Delay(.1);
        Check(DisposableReplay.Active && !SaveManager.Instance.HasRunSave &&
            RunManager.Instance.DebugOnlyGetState() is { TotalFloor: 2, CurrentRoom: CombatRoom room } && room.IsPreFinished == victory,
            $"a disposable replay restores the chosen combat state without a save (victory={victory})");
        await Delay(2);
        var top = NRun.Instance!.GlobalUi.TopBar;
        var marker = top.Portrait.GetNode<Label>("DisposableReplay");
        Check(marker.IsVisibleInTree() && marker.Text == NoticeText.Comparison("Tmp") &&
            marker.MouseFilter == Control.MouseFilterEnum.Ignore && !top.RightContainer.HasNode("DisposableReplay"),
            "the portrait identifies a temporary replay without taking top-bar space or blocking hover");
        await Screenshot(victory ? "disposable-rewards" : "disposable-play");
        if (!victory)
        {
            Move(marker.GetGlobalRect().GetCenter());
            await Screenshot("disposable-portrait", .7);
            var description = Tips().Single().GetNode("textHoverTipContainer").GetChild(0).GetNode<RichTextLabel>("%Description");
            var lines = description.GetParsedText().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Check(lines.Length > 1 && lines[0] == NoticeText.Comparison("Temporary replay (not saved)"),
                "the replay notice appears above the portrait's native description");
        }
        top.Pause.ForceClick();
        await Delay(.75);
        var pause = Descendants(Tree.Root).OfType<NPauseMenu>().Single();
        Check(!pause.GetNode<Control>("%ButtonContainer/GiveUp").Visible,
            "disposable pause offers one exit without an abandon action");
        if (!victory) await Screenshot("disposable-pause");
        pause.GetNode<NPauseMenuButton>("%ButtonContainer/SaveAndQuit").ForceClick();
        for (int i = 0; i < 150 && (game.MainMenu == null || game.Transition.InTransition); i++) await Delay(.1);
        Check(!DisposableReplay.Active && !SaveManager.Instance.HasRunSave && game.MainMenu != null, "Exit replay returns to the menu");
    }
}
