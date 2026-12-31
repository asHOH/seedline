using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Ftue;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.Timeline;
using Seedline;

public static partial class Probe
{
    private static IEnumerable<SavedRun> LocalHistories()
    {
        var library = HistoryLibrary.Current;
        foreach (var file in library.Files(HistorySource.Personal))
            if (library.LoadInspectable(file) is { } run) yield return run;
    }

    private static async Task OpenInspection(string? scenario)
    {
        if (scenario is "content-notice" or "vanilla-seed" or "reset-prompts")
        {
            // Open on a fresh profile before the comparison fixtures unlock everything.
            await Delay(2.1);
            if (scenario == "reset-prompts") await CheckResetPrompts(true);
            else if (scenario == "vanilla-seed") await CheckSeededOptOut(true, vanillaSeed: true);
            else await CheckContentNotice();
            return;
        }
        var saves = SaveManager.Instance;
        var runs = scenario == "discovery-sparse"
            ? System.Environment.GetEnvironmentVariable("COMPARISON_FIXTURES")!.Split(',')
                .Select(name => HistoryLibrary.Current.LoadInspectable(HistoryFile.Personal(name))!).ToArray()
            : LocalHistories().ToArray();
        Check(runs.Length > 0, "the inspection profile has an inspectable run");
        if (scenario == "solo-only")
            Check(saves.GetAllRunHistoryNames().Count == 1, "solo inspection has exactly one history");
        if (scenario is "inspection" or "discovery-sparse")
        {
            var required = scenario == "inspection" ? 3 : 2;
            var paired = runs.GroupBy(r => r.History.Seed).Count(group => group.Any(a =>
                group.Any(b => a != b && RunComparisonData.Problems(a.Setup, b.Setup).Length == 0)));
            Check(paired >= required, $"{scenario} needs compatible pairs on at least {required} seeds, found {paired}");
        }

        saves.PrefsSave.FastMode = FastModeType.Fast;
        saves.SavePrefsFile();
        saves.SetFtuesEnabled(false);
        // Ascension introductions are one-time popups, independent of the tutorial setting.
        saves.MarkFtueAsComplete(NAcceptTutorialsFtue.id);
        saves.MarkFtueAsComplete(NAscensionSingleplayerFtue.id);
        saves.MarkFtueAsComplete(NAscensionMultiplayerFtue.id);
        // Imported histories do not populate profile statistics. Avoid vanilla first-run encounters and rewards.
        foreach (var group in runs.GroupBy(r => (r.History.Players[0].Character, r.History.GameMode)))
        {
            var stats = saves.Progress.GetOrCreateCharacterStats(group.Key.Character).GetStatsForMode(group.Key.GameMode, true);
            stats.TotalWins = group.Count(r => r.History.Win);
            stats.TotalLosses = group.Count(r => !r.History.Win);
        }
        var unlock = new UnlockConsoleCmd().Process(null, ["all"]);
        NGame.Instance!.MainMenu!.RefreshButtons();
        Check(unlock.success && saves.Progress.GetTotalNumberOfRuns() > 0 && !saves.Progress.EnableFtues &&
            saves.SeenPopup(NAscensionSingleplayerFtue.id) && saves.SeenPopup(NAscensionMultiplayerFtue.id) &&
            EpochModel.AllEpochIds.All(saves.Progress.IsEpochRevealed), "manual inspection profile unlocked without tutorials");
        await Delay(2.1);
        if (scenario == "cross-profile") { await CheckCrossProfile(true); return; }
        if (scenario == "seeded-opt-out") { await CheckSeededOptOut(true); return; }
        if (scenario == "blocked-replay") { await CheckBlockedReplay(true); return; }
        if (scenario == "replay-profiles") { await CheckReplayProfiles(true); return; }
        if (scenario == "extended-profiles") { await CheckExtendedProfiles(true); return; }
        if (scenario == "active-replay") { await CheckActiveReplay(true); return; }
        if (scenario is "run-end-victory" or "run-end-defeat" or "run-end-floor-one") { await CheckRunEnd(scenario, true); return; }
        if (scenario == "live-partner-resume") { await CheckPartnerResume(true); return; }
        if (scenario is "live-map" or "live-landmarks" or "live-grant") { await CheckLiveMap([], true, scenario); return; }
        if (scenario == "live-map-act2") { await CheckActTwoMap(true); return; }
        if (scenario == "live-shop") { await CheckLiveShop(true); return; }
        if (scenario == "live-route-colors") { await CheckRouteColors(true); return; }
        if (scenario == "live-partner-modes") { await CheckPartnerModes(true); return; }

        if (scenario is "inspection" or "run-sharing") InstallInspectionArchives(runs);
        await OpenInspectionView(scenario, runs, 0);
        if (!ManualInspection)
        {
            await NGame.Instance!.ReturnToMainMenu();
            await OpenInspectionView(scenario, runs, 1);
        }
    }

    private static void InstallInspectionArchives(SavedRun[] runs)
    {
        var packs = Directory.GetFiles(root, "*.run.pack", SearchOption.AllDirectories);
        if (packs.Length == 0 && ManualInspection) return;
        Check(packs.Length == runs.Length, "one room archive per inspection history");
        var storage = ModStorage.For(ModEntry.Id);
        foreach (var run in runs)
        {
            var name = run.HistoryId.File.Name;
            var pack = packs.Single(path => Path.GetFileName(path) == name + ".pack");
            var reference = FloorReference.Find(run.Records, 1) ?? throw new InvalidDataException($"Missing first room in {name}");
            Check(storage.WriteBytes($"floor/{reference.Run:N}/pack", File.ReadAllBytes(pack)), $"installed archive for {name}");
        }
        foreach (var run in runs)
        {
            var floors = run.History.MapPointHistory.Sum(act => act.Count);
            for (int floor = 1; floor <= floors; floor++) FloorReplay.Resolve(run, floor);
            Check(floors > 0, $"resolved all {floors} rooms of {run.HistoryId.File.Name}");
        }
    }

    private static async Task OpenInspectionView(string? scenario, SavedRun[] runs, int side)
    {
        var history = NGame.Instance!.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        if (scenario == "inspection")
        {
            Check(runs.All(r => HistoryReplay.CanReplay(r.History)), "all default inspection runs support Play again");
            var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
            Check(replay.IsVisibleInTree() && replay.IsEnabled, "Play again is available in the default inspection window");
        }
        history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
        var screen = history.GetNode<Control>("SeedlineComparison");
        await WaitForComparison(screen);
        var picks = Descendants(screen).OfType<RunPicker>().ToArray();
        string ready;
        if (scenario == "discovery-sparse")
        {
            Check(SaveManager.Instance.GetAllRunHistoryNames().Count == 1000 && picks.Single(p => p.Name == "RightRun").Selected >= 0,
                "sparse inspection opened the discovered pair in the full 1,000-history library");
            ready = "Opened the sparse discovery library.";
        }
        else
        {
            var initial = Enumerable.Range(0, runs.Length).ToArray();
            int Floors(int i) => runs[i].History.MapPointHistory.Sum(act => act.Count);
            if (scenario is "inspection" or "standard" or "potion-checks")
            {
                // Prefer two substantial routes even when the newest fixtures are short losses.
                var candidates = from seed in initial.GroupBy(i => runs[i].History.Seed)
                                 from a in seed
                                 from b in seed
                                 where a < b && RunComparisonData.Problems(runs[a].Setup, runs[b].Setup).Length == 0
                                 select new[] { a, b };
                initial = candidates.MaxBy(pair => Math.Min(Floors(pair[0]), Floors(pair[1]))) ?? initial;
            }
            var left = scenario switch
            {
                "hp-trend" or "double-boss" or "defeat-floor" or "room-spacing" => initial.First(i => runs[i].History.Ascension == 9),
                "observations" or "solo-only" or "solo-unmatched" or "boots-compass" => initial[0],
                _ => initial.Length > 1 ? initial[1] : initial[0]
            };
            var right = scenario is "solo-only" or "solo-unmatched" ? -1 :
                initial.FirstOrDefault(i => i != left && RunComparisonData.Problems(runs[left].Setup, runs[i].Setup).Length == 0, -1);
            // Request the full library as a player would before selecting a non-default fixture.
            var selector = picks.Single(p => p.Name == "LeftRun");
            selector.EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(screen);
            while (selector.Rows.GetNodeOrNull<Button>("ShowMore") is { } more)
            {
                more.EmitSignal(Button.SignalName.Pressed);
                await WaitForComparison(screen);
            }
            selector.Menu.Hide();
            // Rows follow filename order, but automatic discovery can assign IDs out of order.
            var options = Traverse.Create(selector).Field("retained").GetValue<Dictionary<int, (Button Row, TextureRect Dot)>>();
            int IdAt(int row) => options.Single(option => option.Value.Row.GetIndex() == row).Key;
            var partner = picks.Single(p => p.Name == "RightRun");
            selector.Select(IdAt(left));
            partner.Choose(right < 0 ? -1 : IdAt(right));
            await WaitForComparison(screen);
            Check(options[selector.Selected].Row.GetIndex() == left &&
                (right < 0 ? partner.Selected == -1 : options[partner.Selected].Row.GetIndex() == right),
                "both selectors show the requested inspection histories");
            if (!ManualInspection)
            {
                await CheckInspectionReplay(screen, side, runs[side == 0 ? left : right]);
                return;
            }
            ready = right < 0 ? $"Opened {runs[left].History.Seed} at floor {Floors(left)}."
                : $"Opened {runs[left].History.Seed} at floors {Floors(left)} and {Floors(right)}.";
        }
        if (scenario == "wide-hp")
        {
            WideHpRoom(screen).GrabFocus();
            CheckRouteOrigins(screen);
        }
        if (scenario == "observations")
            Move(Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover0_0_7" || c.Name == "SharedMap_0_7").GetGlobalRect().GetCenter());
        if (scenario is "double-boss" or "defeat-floor")
            Move(Descendants(screen).OfType<Control>().Single(c => c.Name == "SharedMap_2_14").GetGlobalRect().GetCenter());
        if (scenario == "room-spacing")
            Move(Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover1_1_7").GetGlobalRect().GetCenter());
        Check(screen.IsVisibleInTree() && picks.All(p => !p.Menu.Visible), "manual inspection visible with both selectors closed");
        File.WriteAllText(Path.Combine(root, "inspection.ready"), ready);
    }

    private static async Task CheckInspectionReplay(Control screen, int side, SavedRun source)
    {
        Move(new(20, 20));
        if (side == 0) await Screenshot("inspection-pair");
        var room = (Control)screen.FindChild("SharedMap_0_7", true, false)
            ?? throw new InvalidDataException("The longest inspection pair must share floor 8.");
        // Exercise a write pending on open and one that starts after a readable preview.
        var release = new TaskCompletionSource();
        void HoldArchive() => FloorArchive.Enqueue(Guid.NewGuid(), _ => release.Task.Wait(TimeSpan.FromSeconds(10)));
        if (side == 1) HoldArchive();
        try
        {
            Click(room.GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.55);
            var panel = ReplayChooser();
            if (side == 1)
                Check(panel.FindChild("Heart", true, false) == null && !panel.YesButton.IsEnabled,
                    "HP and Replay wait for the archive on open");
            else
            {
                Check(panel.YesButton.IsEnabled, "the first preview is ready before the next write");
                HoldArchive();
            }
            Click(panel.GetNode<Button>($"ReplaySource{side}").GetGlobalRect().GetCenter());
            await Delay(.15);
            Check(!panel.YesButton.IsEnabled && panel.YesButton.FocusMode == Control.FocusModeEnum.None,
                "selecting a source during a write disables Replay even after a successful preview");
        }
        finally { release.SetResult(); }
        var chooser = ReplayChooser();
        await WaitForDraw("selected checkpoint HP", () => chooser.FindChild("Heart", true, false) != null);
        Move(new(20, 20));
        await Screenshot($"inspection-source-{side}");
        CheckReplayHp(FloorReplay.Resolve(source, 8).Save);
        Check(chooser.YesButton.IsEnabled && chooser.YesButton.FocusMode == Control.FocusModeEnum.All,
            $"source {side} enables Replay and restores navigation after the write");
        await ConfirmFloorReplay(SaveUtil.CharacterOrDeprecated(source.History.Players[0].Character), $"inspection-transition-{side}");
        Check(DisposableReplay.Active && RunManager.Instance.DebugOnlyGetState() is { TotalFloor: 8 } run &&
            RunCheckpoints.Require(run).Comparison.Records["replay_source"] is { } link && FloorReplay.MatchesParent(source, link) &&
            LiveMapComparison.ActivePartner?.HistoryId == source.HistoryId, $"restored floor 8 from source {side} with its comparison partner");
        await Screenshot($"inspection-play-{side}", 2);
        if (side == 0) return;

        await NGame.Instance!.ReturnToMainMenu();
        var origin = new ReplayProfiles().Origin;
        var saved = await HistoryReplay.StartFloor(new(source, 8), new(origin, origin));
        var original = RunCheckpoints.CurrentCheckpoint(saved)!;
        var (picker, _) = await OpenRouteSettings();
        await Screenshot("inspection-replay-map", 1);
        Click(picker.GetNode<Button>("../ReplayRooms").GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("inspection-replay-rooms");
        Button Room(int floor) => (Button)ReplayChooser().FindChild($"Floor{floor}", true, false)!;
        Check(Enumerable.Range(1, 8).All(i => !Room(i).Disabled), "the saved replay offers all seven earlier rooms and its own entry");
        Move(Room(8).GetGlobalRect().GetCenter());
        await Screenshot("inspection-replay-hover");
        Click(Room(7).GetGlobalRect().GetCenter());
        await Delay(.55);
        CheckReplayHp(FloorReplay.Resolve(saved, 7));
        Check(ReplayChooser().GetNode<RichTextLabel>("Description").GetParsedText().Contains(NoticeText.Comparison("Your original run is saved.")),
            "the live checkpoint preview keeps the original-run notice");
        await Screenshot("inspection-earlier-room");
        await ConfirmFloorReplay(saved.Players[0].Character, "inspection-earlier-transition");
        Check(DisposableReplay.Active && RunManager.Instance.DebugOnlyGetState() is { TotalFloor: 7 } earlier &&
            (string?)RunCheckpoints.Require(earlier).Comparison.Records["replay_source"]!["run_id"] == (string?)source.Records!["run_id"] &&
            original.IsCurrent(), "replaying an earlier room uses its original archive and preserves the saved replay");
    }

    private static Control WideHpRoom(Control screen) => (Control)screen.FindChild("MapHover0_1_13", true, false);
}
