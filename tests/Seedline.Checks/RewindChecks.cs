using System.Collections;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline.Checks;

public static partial class Checks
{
    private static bool SkipRewindStatsWrite() => false;

    private static async Task CheckRewind(string root, bool rewindFirst)
    {
        var mods = ModManager.GetLoadedMods().Select(m => m.manifest!.id).ToList();
        Assert(mods.Contains("Rewind") && mods.Contains("Seedline") &&
            (mods.IndexOf("Rewind") < mods.IndexOf("Seedline")) == rewindFirst &&
            Harmony.GetPatchInfo(AccessTools.Method(typeof(CombatReplay), nameof(CombatReplay.Deserialize)))?.Owners
                .Contains("Seedline.Rewind") == true, "Rewind bridge loaded in the requested order");
        // Rewind's lifetime counters are independent of the isolated game profile.
        new Harmony("Seedline.Checks.Rewind").Patch(AccessTools.Method(AccessTools.TypeByName("Rewind.Scripts.RunStatsTracker"), "Save"),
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
        state.Random.Advance(address);
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
        run.AddVisitedMapCoord(run.Map.GetPointsInRow(2).First(p => p.PointType == MapPointType.Monster).coord);
        state.Random.Advance(address);
        await SaveManager.Instance.SaveRun(null, saveProgress: false);

        var maps = AccessTools.TypeByName("Rewind.Threading.StatelessTask");
        var first = ((IEnumerable)AccessTools.Method(maps, "ExecuteStaticPublisher").Invoke(null, null)!).Cast<object>()
            .Single(e => GameModels.Property<int>(e, "Sequence") == 1);
        var load = AccessTools.Method(maps, "ParseTask");
        var mode = AccessTools.Field(load.GetParameters()[1].ParameterType, "_FunctionCreator").GetValue(null);
        Task LoadFirst() => ((Task)load.Invoke(null, [first, mode])!).WaitAsync(TimeSpan.FromSeconds(30));
        var path = Directory.GetFiles(root, "checkpoint_0001.save", SearchOption.AllDirectories).Single();
        var original = File.ReadAllText(path);
        var primary = Directory.GetFiles(root, "current_run.save", SearchOption.AllDirectories).Single();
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
            await LoadFirst();
            Assert(manager.DebugOnlyGetState() == run && before.SequenceEqual(File.ReadAllBytes(primary)),
                "F9 rejects a missing or foreign Seedline checkpoint before overwriting the active save");
        }
        File.WriteAllText(path, original);
        await LoadFirst();

        var turns = AccessTools.TypeByName("Rewind.Scripts.TurnRewindManager");
        T Status<T>(string name) => (T)AccessTools.Property(turns, name).GetValue(null)!;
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

        await WaitFor(() => Status<bool>("CanRewind"), "first turn");
        Assert(Matches(RunCheckpoints.Require(Active())) && DiskMatches(), "F9 restores the earlier checkpoint in memory and on disk");

        var redo = AccessTools.Method(maps, "DecodeTask");
        Task Redo() => ((Task)redo.Invoke(null, [mode])!).WaitAsync(TimeSpan.FromSeconds(30));
        var later = Directory.GetFiles(root, "checkpoint_0002.save", SearchOption.AllDirectories).Single();
        var laterJson = File.ReadAllText(later);
        var firstRoom = Active();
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
        await LoadFirst();
        await WaitFor(() => Status<bool>("CanRewind"), "combat after redo");
        Assert(Matches(RunCheckpoints.Require(Active())) && DiskMatches(), "F9 remains usable after redo");

        var stats = AccessTools.TypeByName("Rewind.Scripts.RunStatsTracker");
        int Undos() => (int)AccessTools.Property(stats, "UndoCountThisRun").GetValue(null)!;
        var initialUndos = Undos();
        var input = AccessTools.TypeByName("Rewind.Scripts.InputHandler");
        void F4() => AccessTools.Method(input, "HandleRewind").Invoke(AccessTools.Property(input, "Instance").GetValue(null), ["F4"]);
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

        JsonNode History() => JsonNode.Parse(File.ReadAllText(Directory.GetFiles(root, "*.run", SearchOption.AllDirectories).Single()))!;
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
}
