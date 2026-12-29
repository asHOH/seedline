using System.Collections;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static bool SkipRewindStatsWrite() => false;

    private static async Task CheckRewind(string root, bool rewindFirst)
    {
        if (System.Environment.GetEnvironmentVariable("SEEDLINE_RITSU_CHECKS") == "1") CheckRitsuSetup();
        var mods = ModManager.GetLoadedMods().Select(m => m.manifest!.id).ToList();
        Assert(mods.Contains("Rewind") && mods.Contains("Seedline") &&
            (mods.IndexOf("Rewind") < mods.IndexOf("Seedline")) == rewindFirst &&
            Harmony.GetPatchInfo(AccessTools.Method(typeof(CombatReplay), nameof(CombatReplay.Deserialize)))?.Owners
                .Contains("Seedline.Rewind") == true, "Rewind bridge loaded in the requested order");
        // Rewind's lifetime counters are independent of the isolated game profile.
        var stats = AccessTools.TypeByName("Rewind.Scripts.RunStatsTracker");
        var token = Path.Combine(root, "continue-token.json");
        AccessTools.StaticFieldRefAccess<string>(stats, "StatsDirectory") = root;
        AccessTools.StaticFieldRefAccess<string>(stats, "LegitimateContinueTokenPath") = token;
        new Harmony("Seedline.Checks.Rewind").Patch(AccessTools.Method(stats, "Save"),
            prefix: new HarmonyMethod(typeof(Checks), nameof(SkipRewindStatsWrite)));

        var run = StartGoldRun(seed: "REWINDPROBE");
        object prefs = JsonSerializationUtility.FromJson<PrefsSave>(JsonSerializationUtility.ToJson(new PrefsSave()));
        Assert(prefs is ReadSaveResult<PrefsSave> { Success: true, SaveData: not null },
            "the shared JSON reader still restores unrelated save types");
        var manager = RunManager.Instance;
        await manager.GenerateMap();
        run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
        run.AddVisitedMapCoord(run.Map.GetPointsInRow(1).First(p => p.PointType == MapPointType.Monster).coord);
        var address = RandomAddress.For("Rewind check");
        var state = RunCheckpoints.Require(run);
        var maps = AccessTools.TypeByName("Rewind.Threading.StatelessTask");
        var load = AccessTools.Method(maps, "ParseTask");
        var mode = AccessTools.Field(load.GetParameters()[1].ParameterType, "_FunctionCreator").GetValue(null);
        Task Load(object first) => ((Task)load.Invoke(null, [first, mode])!).WaitAsync(TimeSpan.FromSeconds(30));
        var redo = AccessTools.Method(maps, "DecodeTask");
        Task Redo() => ((Task)redo.Invoke(null, [mode])!).WaitAsync(TimeSpan.FromSeconds(30));
        var turns = AccessTools.TypeByName("Rewind.Scripts.TurnRewindManager");
        T Status<T>(string name) => (T)AccessTools.Property(turns, name).GetValue(null)!;
        var input = AccessTools.TypeByName("Rewind.Scripts.InputHandler");
        var dialog = AccessTools.Field(AccessTools.TypeByName("Rewind.Tagging.ValueTag"), "convertibleFunction");
        void F9() => AccessTools.Method(input, "HandleCheckpointLoad").Invoke(AccessTools.Property(input, "Instance").GetValue(null), null);
        void F4() => AccessTools.Method(input, "HandleRewind").Invoke(AccessTools.Property(input, "Instance").GetValue(null), ["F4"]);
        RunState Active() => manager.DebugOnlyGetState() ?? throw new InvalidOperationException("Rewind lost the run.");
        bool Matches(CheckpointState saved) => saved.RunId == state.RunId && saved.Random.Position(address) == 1;
        bool DiskMatches() => SaveManager.Instance.LoadRunSave() is { Success: true, SaveData: { } save } &&
            Matches(RunCheckpoints.Require(save));
        static async Task WaitFor(Func<bool> ready, string operation)
        {
            for (var i = 0; i < 300; i++)
            {
                if (ready()) return;
                await Task.Delay(70);
            }
            throw new TimeoutException(operation);
        }

        state.Random.Advance(address);
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var primary = Directory.GetFiles(root, "current_run.save", SearchOption.AllDirectories).Single();
        await CheckRooms();
        await CheckTurnBranches();
        await CheckOptOut();
        await CheckSphereRewind();
        await CheckDisposableRewind();

        async Task CheckDisposableRewind()
        {
            var game = NGame.Instance!;
            await game.ReturnToMainMenu();
            var live = StartGoldRun(seed: "REWINDPROBE");
            await game.LoadRun(live, null);
            var first = live.Map.StartingMapPoint;
            var second = first.Children.First();
            var third = second.Children.First();
            foreach (var point in new[] { first, second, third })
            {
                point.PointType = MapPointType.RestSite;
                await manager.EnterMapCoord(point.coord);
            }
            object Room(int sequence) => ((IEnumerable)AccessTools.Method(maps, "ExecuteStaticPublisher").Invoke(null, null)!)
                .Cast<object>().Single(e => GameModels.Property<int>(e, "Sequence") == sequence);
            await Load(Room(2));
            var original = Active();
            int Undos() => (int)AccessTools.Property(stats, "UndoCountThisRun").GetValue(null)!;
            var undos = Undos();
            Assert(original != live && original.CurrentMapCoord == second.coord && undos > 0,
                "room rewind leaves a saved run with undo and redo history");
            var directory = Path.GetDirectoryName(Directory.GetFiles(root, "checkpoint_0001.save", SearchOption.AllDirectories).Single())!;
            string[] Files() => Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
            var checkpoints = Files().ToDictionary(path => path, File.ReadAllBytes);
            var before = File.ReadAllBytes(primary);
            bool Preserved() => before.SequenceEqual(File.ReadAllBytes(primary)) && Undos() == undos &&
                Files().Length == checkpoints.Count &&
                checkpoints.All(p => File.Exists(p.Key) && p.Value.SequenceEqual(File.ReadAllBytes(p.Key)));

            var trial = await HistoryReplay.StartFloor(new(original, 1), null);
            _ = Room(1); // A lazy history read also used to clear the checkpoint directory.
            Assert(Preserved(), "disposable setup and history reads preserve Rewind checkpoints and run counters");
            foreach (var coord in new[] { second.coord, third.coord })
            {
                trial.Map.GetAllMapPoints().First(p => p.coord == coord).PointType = MapPointType.RestSite;
                await manager.EnterMapCoord(coord);
            }
            F9();
            Assert(dialog.GetValue(null) == null && Preserved(), "two disposable rooms neither capture checkpoints nor offer F9");
            // Use the same guarded entry points as Rewind's map, not the private loaders.
            AccessTools.Method(maps, "ExecuteMixedAdapter").Invoke(null, [1, mode]);
            AccessTools.Method(maps, "SynchronizeSequentialQueue").Invoke(null, [mode]);
            Assert(Active() == trial && DisposableReplay.Active && !manager.ShouldSave && Preserved(),
                "direct room rewind and redo cannot replace Continue or turn saving on");
            var fight = trial.Map.GetAllMapPoints().First(p => p.coord == third.coord).Children.First();
            fight.PointType = MapPointType.Monster;
            await manager.EnterMapCoord(fight.coord);
            await WaitFor(() => trial.Players[0].PlayerCombatState?.Phase == PlayerTurnPhase.Play && !manager.ActionExecutor.IsRunning,
                "disposable combat turn");
            F4();
            Assert(!Status<bool>("CanRewind") && !Status<bool>("IsReplaying") && Active() == trial && Preserved(),
                "F4 cannot rewind a disposable combat");
            var marked = File.ReadAllBytes(token);
            AccessTools.Method(stats, "MarkLegitimateContinueForActiveRun").Invoke(null, null);
            Assert(marked.SequenceEqual(File.ReadAllBytes(token)), "Exit replay cannot replace the original Save & Quit token");
            NRun.Instance!.ShowGameOverScreen(manager.OnEnded(false));
            await WaitFor(() => game.MainMenu != null && !game.Transition.InTransition, "end disposable replay");
            Assert(!DisposableReplay.Active && Preserved() &&
                !(bool)AccessTools.Field(stats, "_settlementRecordedThisRun").GetValue(null)!,
                "ending disposable play preserves the original run and does not settle it");

            var history = new RunHistory
            {
                Seed = "FRESHREPLAY",
                Players = [new() { Character = original.Players[0].Character.Id }],
                Acts = original.Acts.Select(act => act.Id).ToList()
            };
            await HistoryReplay.Start(new(history), null);
            Assert(DisposableReplay.Active && Active().Rng.StringSeed == history.Seed && Preserved(),
                "a disposable fresh start leaves Rewind checkpoints and counters intact");
            await game.ReturnToMainMenu();
            Assert(!DisposableReplay.Active && Preserved() && marked.SequenceEqual(File.ReadAllBytes(token)),
                "leaving disposable Play again preserves the original Continue token");

            await (Task)AccessTools.Method(typeof(NMainMenu), "OnContinueButtonPressedAsync").Invoke(game.MainMenu, null)!;
            Assert(Undos() == 0 && (bool)AccessTools.Property(stats, "ContinueReloadThisRun").GetValue(null)! &&
                !(bool)AccessTools.Property(stats, "HardReloadThisRun").GetValue(null)! && !File.Exists(token),
                "main-menu Continue resumes normal accounting without a hard reload");
            var continued = Active();
            AccessTools.Method(maps, "SynchronizeSequentialQueue").Invoke(null, [mode]);
            await WaitFor(() => manager.DebugOnlyGetState() is { } current && current != continued && !Loading(), "redo after Continue");
            Assert(Active().CurrentMapCoord == third.coord && RunCheckpoints.Require(Active()).RunId == RunCheckpoints.Require(original).RunId,
                "Continue can still redo the original third room");
            var later = Active();
            AccessTools.Method(maps, "ExecuteMixedAdapter").Invoke(null, [1, mode]);
            await WaitFor(() => manager.DebugOnlyGetState() is { } current && current != later && !Loading(), "room rewind after Continue");
            Assert(Active().CurrentMapCoord == first.coord && manager.ShouldSave,
                "the original room checkpoints work again after disposable play");
        }

        bool Loading() => (bool)AccessTools.Method(maps, "SynchronizeSimpleDecorator").Invoke(null, null)!;

        async Task CheckSphereRewind()
        {
            await NGame.Instance!.ReturnToMainMenu();
            var sphereRun = StartGoldRun(seed: "SPHERE44");
            sphereRun.CurrentActIndex = 1;
            sphereRun.Players[0].Gold = 200;
            await NGame.Instance.LoadRun(sphereRun, null);
            await manager.EnterMapCoord(sphereRun.Map.GetAllMapPoints().First(p => p.PointType == MapPointType.RestSite).coord);
            var prior = ComparisonState.FloorEntries(RunCheckpoints.Require(sphereRun).Comparison.Records).Single();
            // Force only the encounter. Let room entry create both saves and the event generate its board.
            var destination = sphereRun.Map.GetAllMapPoints().First(p => p.PointType == MapPointType.Unknown).coord;
            var odds = sphereRun.Odds.UnknownMapPoint;
            odds.MonsterOdds = odds.TreasureOdds = odds.ShopOdds = 0;
            var pool = RunCheckpoints.Require(sphereRun).Events;
            pool.Act = sphereRun.CurrentActIndex;
            pool.Conditions.Clear();
            pool.Conditions["gold 100"] = new EventCondition { Order = ["CRYSTAL_SPHERE"], Remaining = 1 };
            await manager.EnterMapCoord(destination);
            Assert(ComparisonState.FloorEntries(RunCheckpoints.Require(sphereRun).Comparison.Records).Length == 2,
                "both travel entries commit before the room rewind");

            async Task<CrystalSphereMinigame> PayGold()
            {
                var sphere = (CrystalSphere)manager.EventSynchronizer.GetLocalEvent();
                _ = sphere.CurrentOptions[0].Chosen();
                await WaitFor(() => NOverlayStack.Instance?.Peek() is NCrystalSphereScreen, "Crystal Sphere board");
                var game = (CrystalSphereMinigame)AccessTools.Field(typeof(NCrystalSphereScreen), "_entity")
                    .GetValue(NOverlayStack.Instance!.Peek())!;
                game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                return game;
            }

            CrystalSphereObservations SavedClues() => RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).CrystalSphere;
            var before = await PayGold();
            await before.CellClicked(before.cells[9, 6]);
            Assert(before.cells[9, 6].Item!.ToSerializable().cardRarity == CardRarity.Rare &&
                SavedClues() == new CrystalSphereObservations(8, 0), "Crystal Sphere saves the first Rare discovery before F9");

            // Invoke F9 while the board is open and confirm the default room without editing either file.
            F9();
            await WaitFor(() => dialog.GetValue(null) != null, "F9 confirmation");
            var popup = dialog.GetValue(null)!;
            var actions = (IList)AccessTools.Field(popup.GetType(), "_actions").GetValue(popup)!;
            var confirm = AccessTools.Method(actions[0]!.GetType(), "ParseVisualUser").Invoke(actions[0], null);
            AccessTools.Method(popup.GetType(), "InvokeAndClose").Invoke(popup, [confirm]);
            await WaitFor(() => manager.DebugOnlyGetState() is { } live && live != sphereRun && !Loading(),
                "F9 Crystal Sphere reload");
            Assert(RunCheckpoints.Require(Active()).RunId == RunCheckpoints.Require(sphereRun).RunId &&
                Active().CurrentMapCoord == destination && SavedClues() == CrystalSphereObservations.Empty,
                "F9 restores the same room's original checkpoint without later discoveries");
            // Rewind snapshots the room before the travel save adds the current floor's ID.
            Assert(ComparisonState.FloorEntries(RunCheckpoints.Require(Active()).Comparison.Records).Single() == prior &&
                ComparisonState.FloorEntries(RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).Comparison.Records).Single() == prior,
                "F9 restores prior entries without borrowing the later ID from the primary");
            var after = await PayGold();
            Assert(CrystalSphereSymmetry.For(after).Observations == CrystalSphereObservations.Empty,
                "F9 clears both prior orientation constraints and banner order on the new board");
            await after.CellClicked(after.cells[6, 9]);
            Assert(after.cells[6, 9].Item!.ToSerializable().cardRarity == CardRarity.Rare &&
                after.cells[9, 6].Item!.ToSerializable().cardRarity != CardRarity.Rare &&
                SavedClues() == new CrystalSphereObservations(8, 1), "F9 lets a different first discovery receive Rare");
        }

        async Task CheckRooms()
        {
            run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
            run.AddVisitedMapCoord(run.Map.GetPointsInRow(2).First(p => p.PointType == MapPointType.Monster).coord);
            // Guarantee a manual choice and a random exhaust in the redo room's opening hand.
            var owner = run.Players[0];
            foreach (var card in owner.Deck.Cards.ToArray()) owner.Deck.RemoveInternal(card, silent: true);
            foreach (var card in new CardModel[] { run.CreateCard<TrueGrit>(owner), run.CreateCard<TrueGrit>(owner),
                         run.CreateCard<StrikeIronclad>(owner), run.CreateCard<DefendIronclad>(owner), run.CreateCard<Bash>(owner) })
            {
                CardOccurrences.Create(card, RandomAddress.For("rewind hand").At(owner.Deck.Cards.Count).Key);
                owner.Deck.AddInternal(card, silent: true);
            }
            CardCmd.Upgrade(owner.Deck.Cards[0]);
            state.Random.Advance(address);
            await SaveManager.Instance.SaveRun(null, saveProgress: false);
            var first = ((IEnumerable)AccessTools.Method(maps, "ExecuteStaticPublisher").Invoke(null, null)!).Cast<object>()
                .Single(e => GameModels.Property<int>(e, "Sequence") == 1);
            var path = Directory.GetFiles(root, "checkpoint_0001.save", SearchOption.AllDirectories).Single();
            var original = File.ReadAllText(path);
            var before = File.ReadAllBytes(primary);
            var legacy = JsonNode.Parse(original)!.AsObject();
            legacy.Remove("seedline");
            var foreign = JsonNode.Parse(original)!.AsObject();
            foreign["seedline"]!["run_id"] = Guid.NewGuid();
            foreach (var invalid in new[] { legacy, foreign })
            {
                var json = invalid.ToJsonString();
                Assert(JsonSerializationUtility.FromJson<SerializableRun>(json).Success,
                    "unrelated JSON reads still accept the fixture outside Rewind");
                File.WriteAllText(path, json);
                await Load(first);
                Assert(manager.DebugOnlyGetState() == run && before.SequenceEqual(File.ReadAllBytes(primary)),
                    "F9 rejects a missing or foreign Seedline checkpoint before overwriting the active save");
            }
            // Give the selected entry distinct retry data to exercise Rewind's real
            // room deserialization and direct primary replacement, independent of combat.
            var earlier = JsonNode.Parse(original)!;
            var clues = new CrystalSphereObservations(4, 1);
            earlier["seedline"]![RetryObservations.Field] = RetryObservations.Encode(clues);
            File.WriteAllText(path, earlier.ToJsonString());
            await Load(first);
            await WaitFor(() => Status<bool>("CanRewind"), "first turn");
            Assert(Matches(RunCheckpoints.Require(Active())) && DiskMatches(), "F9 restores the earlier checkpoint in memory and on disk");
            Assert(RunCheckpoints.CurrentEntry(Active())?.CrystalSphere == clues &&
                RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).CrystalSphere == clues,
                "F9 restores the selected entry's own retry observations");

            var later = Directory.GetFiles(root, "checkpoint_0002.save", SearchOption.AllDirectories).Single();
            var laterJson = File.ReadAllText(later);
            var firstRoom = Active();
            var replay = AccessTools.Field(turns, "_serializedReplay");
            var wrongRoom = (byte[])replay.GetValue(null)!;
            before = File.ReadAllBytes(primary);
            File.WriteAllText(later, legacy.ToJsonString());
            await Redo();
            Assert(Active() == firstRoom && before.SequenceEqual(File.ReadAllBytes(primary)),
                "redo rejects a missing checkpoint before changing the session or primary");
            File.WriteAllText(later, laterJson);
            await Redo();
            Assert(RunCheckpoints.Require(Active()).Random.Position(address) == 2 &&
                RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).Random.Position(address) == 2,
                "room redo recovers the later checkpoint");
            Assert(RunCheckpoints.CurrentEntry(Active())?.CrystalSphere == CrystalSphereObservations.Empty &&
                RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).CrystalSphere == CrystalSphereObservations.Empty,
                "room redo does not merge retry observations across branches");
            await WaitFor(() => Status<bool>("CanRewind"), "redo combat");
            await CheckReplayChoices();
            // Continue from the save written by turn replay, then use room rewind again.
            await NGame.Instance!.ReturnToMainMenu();
            var saved = SaveManager.Instance.LoadRunSave().SaveData!;
            var continued = RunState.FromSerializable(saved);
            await manager.SetUpSavedSingleplayer(continued, saved);
            await NGame.Instance.LoadRun(continued, saved.PreFinishedRoom);
            await WaitFor(() => Status<bool>("CanRewind"), "continued combat");
            Assert(Active() == continued && RunCheckpoints.Require(continued).RunId == state.RunId &&
                RunCheckpoints.Require(continued).Random.Position(address) == 2, "continue after F4 retains the redo room");

            // A run ID and seed alone cannot distinguish these two turn-one packets.
            before = File.ReadAllBytes(primary);
            replay.SetValue(null, wrongRoom);
            F4();
            await WaitFor(() => !Status<bool>("IsReplaying"), "stale packet rejection");
            Assert(Active() == continued && !Status<bool>("CanRewind") && before.SequenceEqual(File.ReadAllBytes(primary)),
                "a stale replay from the same run fails before teardown or save replacement");
            await Load(first);
            await WaitFor(() => Status<bool>("CanRewind"), "combat after redo");
            Assert(Matches(RunCheckpoints.Require(Active())) && DiskMatches(), "F9 remains usable after redo");
        }

        async Task CheckTurnBranches()
        {
            int Undos() => (int)AccessTools.Property(stats, "UndoCountThisRun").GetValue(null)!;
            var initialUndos = Undos();
            var fair = AccessTools.TypeByName("Rewind.Scripts.FairModeTracker");
            var enabled = AccessTools.Property(fair, "FairModeEnabled");
            enabled.SetValue(null, true);
            AccessTools.Method(fair, "OnNewInfoRevealed").Invoke(null, ["integration check"]);
            F4();
            Assert(!Status<bool>("IsReplaying") && Undos() == initialUndos, "Fair Mode refuses a rewind after new information");
            enabled.SetValue(null, false);
            var player = Active().Players[0];
            var combat = player.PlayerCombatState!;
            var defend = combat.Hand.Cards.First(c => c.Id.Entry == "DEFEND_IRONCLAD");
            var energy = combat.Energy;
            manager.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(defend, null));
            await WaitFor(() => combat.Energy < energy, "play Defend");
            manager.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(player, combat.TurnNumber));
            await WaitFor(() => Status<int>("CurrentTurnNumber") == 2 && Status<bool>("CanRewind"), "second turn");

            string Hand() => string.Join(",", Active().Players[0].PlayerCombatState!.Hand.Cards.Select(c => c.Id.Entry));
            var hand = Hand();
            var hp = player.Creature.CurrentHp;
            int EnemyHp() => Active().Players[0].Creature.CombatState!.Enemies[0].CurrentHp;
            var originalEnemyHp = EnemyHp();
            var expectedReloads = SaveManager.Instance.LoadRunSave().SaveData!.NumReloads + 1;
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                var previous = Active();
                RunCheckpoints.Require(previous).Random.Advance(address);
                F4();
                await WaitFor(() => !Status<bool>("IsReplaying"), "turn rewind");
                Assert(Active() != previous && Status<int>("CurrentTurnNumber") == 2 && Status<bool>("CanRewind") &&
                    Hand() == hand && hand.Length > 0 && Active().Players[0].Creature.CurrentHp == hp &&
                    Matches(RunCheckpoints.Require(Active())) && DiskMatches() &&
                    RunCheckpoints.Require(Active()).Attempt!.Reload == expectedReloads &&
                    SaveManager.Instance.LoadRunSave().SaveData!.NumReloads == expectedReloads,
                    $"F4 attempt {attempt} replays Defend and the enemy turn, dropping later RNG consumption");
            }

            Assert(Undos() == initialUndos + 2 && !(bool)AccessTools.Property(stats, "ShouldAwardNoUndoBadge").GetValue(null)!,
                "Rewind counts both undos and excludes the NoUndo badge");
            AccessTools.Method(turns, "ExecuteRewindToTurn").Invoke(null, [1]);
            await WaitFor(() => !Status<bool>("IsReplaying"), "select turn one");
            Assert(Status<int>("CurrentTurnNumber") == 1 && Matches(RunCheckpoints.Require(Active())),
                "turn selection restores the opening checkpoint");
            player = Active().Players[0];
            var strike = player.PlayerCombatState!.Hand.Cards.First(c => c.Id.Entry == "STRIKE_IRONCLAD");
            manager.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(strike, player.Creature.CombatState!.Enemies[0]));
            await WaitFor(() => EnemyHp() < originalEnemyHp, "branch Strike");
            manager.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(player, player.PlayerCombatState!.TurnNumber));
            await WaitFor(() => Status<int>("CurrentTurnNumber") == 2 && Status<bool>("CanRewind"), "alternate second turn");
            var branch = Active();
            var branchHand = Hand();
            var branchEnemyHp = EnemyHp();
            Assert(branchEnemyHp < originalEnemyHp, "Strike distinguishes the new branch from Defend");
            F4();
            await WaitFor(() => !Status<bool>("IsReplaying"), "alternate branch rewind");
            Assert(Active() != branch && EnemyHp() == branchEnemyHp && Hand() == branchHand && Matches(RunCheckpoints.Require(Active())) && DiskMatches(),
                "F4 replays the new branch after selecting an earlier turn");

            var lost = Active();
            await CreatureCmd.Kill(lost.Players[0].Creature, force: true);
            await WaitFor(() => NOverlayStack.Instance?.Peek() is NGameOverScreen && Status<bool>("HasGameOverRewind"), "death screen");
            AccessTools.Method(turns, "ExecuteGameOverRewind").Invoke(null, [NOverlayStack.Instance!.Peek()]);
            await WaitFor(() => !Status<bool>("IsReplaying"), "death rewind");
            Assert(Active() != lost && EnemyHp() == branchEnemyHp && Hand() == branchHand && !Active().Players[0].Creature.IsDead &&
                Matches(RunCheckpoints.Require(Active())) && DiskMatches(), "death-screen rewind restores the surviving branch");

            JsonNode History()
            {
                var json = File.ReadAllText(Directory.GetFiles(root, "*.run", SearchOption.AllDirectories).Single());
                return JsonNode.Parse(RunHistoryLabels.SerializeHistory(JsonSerializationUtility.FromJson<RunHistory>(json).SaveData!))!;
            }
            bool HasTurns(JsonNode history, int count) =>
                history["map_point_history"]![0]![0]!["rooms"]![0]!["turns_taken"]!.GetValue<int>() == count &&
                history["seedline_comparison"]!["combat_hp_loss"]!.AsArray().Single()!["turns"]!.AsArray().Count == count;
            Assert(HasTurns(History(), 2), "the game and Seedline recorded the original defeat on turn two");
            AccessTools.Method(turns, "ExecuteRewindToTurn").Invoke(null, [1]);
            await WaitFor(() => !Status<bool>("IsReplaying"), "earlier turn after recovery");
            await CreatureCmd.Kill(Active().Players[0].Creature, force: true);
            await WaitFor(() => NOverlayStack.Instance?.Peek() is NGameOverScreen, "second defeat");
            var final = History();
            Assert(HasTurns(final, 1) && final["seedline_comparison"]!["run_id"]!.GetValue<Guid>() == state.RunId,
                "ending the recovered run replaces the earlier defeat in the same Seedline history");
        }

        async Task CheckOptOut()
        {
            await NGame.Instance!.ReturnToMainMenu();
            var optedOut = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
            SeededRunOptOut.SetMarker(optedOut, true);
            var vanilla = RunState.CreateForNewRun([optedOut], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
                [], GameMode.Standard, false, 7, "REWINDPROBE");
            manager.SetUpNewSingleplayer(vanilla, true);
            LocalContext.NetId = manager.NetService.NetId;
            await manager.GenerateMap();
            vanilla.AddVisitedMapCoord(vanilla.Map.StartingMapPoint.coord);
            vanilla.AddVisitedMapCoord(vanilla.Map.GetPointsInRow(1).First(p => p.PointType == MapPointType.Monster).coord);
            await SaveManager.Instance.SaveRun(null, saveProgress: false);
            var first = ((IEnumerable)AccessTools.Method(maps, "ExecuteStaticPublisher").Invoke(null, null)!).Cast<object>().Single();
            var path = (string)AccessTools.Method(maps, "ExecuteSegmentedCompressor").Invoke(null, [first])!;
            var original = File.ReadAllText(path);
            var before = File.ReadAllBytes(primary);
            var unmarked = JsonNode.Parse(original)!.AsObject();
            Assert(unmarked.Remove(SeededRunOptOut.SavedName), "opted-out room carries its vanilla marker");
            File.WriteAllText(path, unmarked.ToJsonString());
            await Load(first);
            Assert(Active() == vanilla && before.SequenceEqual(File.ReadAllBytes(primary)), "missing opt-out cannot replace the save");
            File.WriteAllText(path, original);
            await Load(first);
            await WaitFor(() => Status<bool>("CanRewind"), "opted-out combat");
            bool StillVanilla() => RunCheckpoints.Find(Active()) == null && SeededRunOptOut.IsMarked(Active().Players[0]) &&
                SeededRunOptOut.IsMarked(SaveManager.Instance.LoadRunSave().SaveData!);
            Assert(Active() != vanilla && StillVanilla(), "room rewind retains the opt-out in memory and on disk");
            var entered = Active();
            F4();
            await WaitFor(() => !Status<bool>("IsReplaying"), "opted-out rewind");
            Assert(Active() != entered && StillVanilla(), "turn rewind retains the opt-out in memory and on disk");
        }

        async Task CheckReplayChoices()
        {
            var live = Active();
            var p = live.Players[0];
            var pcs = p.PlayerCombatState!;
            var handUi = NPlayerHand.Instance!;
            void Play(bool upgraded) => manager.ActionQueueSynchronizer.RequestEnqueue(
                new PlayCardAction(pcs.Hand.Cards.OfType<TrueGrit>().Single(c => c.IsUpgraded == upgraded), null));
            Play(true);
            await WaitFor(() => Status<bool>("HasPendingPlayerChoice") && handUi.IsInCardSelection, "pending True Grit+");
            F4();
            Assert(Active() == live && !Status<bool>("IsReplaying") && Status<bool>("HasPendingPlayerChoice"),
                "Rewind blocks F4 during an outstanding choice");
            var target = pcs.Hand.Cards.OfType<StrikeIronclad>().Single();
            AccessTools.Method(typeof(NPlayerHand), "OnHolderPressed").Invoke(handUi, [handUi.GetCardHolder(target)]);
            if (handUi.IsInCardSelection)
                AccessTools.Method(typeof(NPlayerHand), "OnSelectModeConfirmButtonPressed").Invoke(handUi, [null]);
            await WaitFor(() => pcs.ExhaustPile.Cards.Contains(target), "manual exhaust");
            Play(false);
            await WaitFor(() => pcs.ExhaustPile.Cards.Count == 2, "random exhaust");
            manager.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(p, pcs.TurnNumber));
            await WaitFor(() => Status<int>("CurrentTurnNumber") == 2 && Status<bool>("CanRewind"), "turn after choices");
            string[] Exhausted() => Active().Players[0].PlayerCombatState!.ExhaustPile.Cards.Select(c => CombatCards.Info(c).Key).ToArray();
            var exhausted = Exhausted();
            F4();
            await WaitFor(() => !Status<bool>("IsReplaying"), "replay choices");
            Assert(Active() != live && Status<int>("CurrentTurnNumber") == 2 && exhausted.Length == 2 &&
                Exhausted().SequenceEqual(exhausted), "F4 reproduces manual and random exhaust targets");
        }
    }
}
