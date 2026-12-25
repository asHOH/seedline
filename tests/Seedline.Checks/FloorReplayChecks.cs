using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Test;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task RecordFloorReplay(string root)
    {
        var combat = await ArchiveCombat(reloadOpening: true);
        await ContinueArchivedCombat(combat, Path.Combine(root, "control.json"));
    }

    private static async Task WaitForFloor(Func<bool> ready, string step)
    {
        for (var i = 0; i < 400; i++)
        {
            if (ready()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException(step);
    }

    private static async Task<string> PlayFloor(RunState run)
    {
        var player = run.Players[0];
        var manager = RunManager.Instance;
        List<string[]> hands = [];
        for (var turn = 1; turn <= 3; turn++)
        {
            await WaitForFloor(() => player.PlayerCombatState is { Phase: PlayerTurnPhase.Play } pcs &&
                pcs.TurnNumber == turn && !manager.ActionExecutor.IsRunning, $"floor replay turn {turn}");
            var combat = player.PlayerCombatState!;
            hands.Add(combat.Hand.Cards.Select(c => $"{c.Id}:{CombatCards.Info(c).Key}").ToArray());
            if (turn == 2) Assert(combat.DrawPile.Cards.Count < 5 && combat.DiscardPile.Cards.Count > 0,
                "third hand requires a reshuffle");
            if (turn < 3) manager.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(player, turn));
        }
        return JsonSerializer.Serialize(new
        {
            room = ((CombatRoom)run.CurrentRoom!).ModelId!.ToString(),
            hands,
            hp = player.Creature.CurrentHp,
            random = RandomJson(RunCheckpoints.Require(run).Random)
        });
    }

    private static async Task CheckFloorReplay(string root)
    {
        var manager = RunManager.Instance;
        var saves = SaveManager.Instance;
        var game = NGame.Instance!;
        var origin = new ReplayProfiles().Origin;
        var name = saves.GetAllRunHistoryNames().Single();
        var source = new RunComparisonScreen.SavedRun(saves.LoadRunHistory(name).SaveData!);
        var reference = FloorReference.Find(source.Records, 2)!.Value;
        var historyPath = Path.Combine(Path.GetDirectoryName(SwitchCheckpoint)!, "history", name);
        var originalHistory = File.ReadAllBytes(historyPath);
        var storage = ModStorage.For(ModEntry.Id);
        var pack = $"floor/{reference.Run:N}/pack";
        var originalPack = storage.ReadBytes(pack)!;
        Task<RunState> Launch() => HistoryReplay.StartFloor(source, 2, origin);
        SerializableRun? Cached() => (AccessTools.Field(typeof(NMainMenu), "_readRunSaveResult")
            .GetValue(game.MainMenu!) as ReadSaveResult<SerializableRun>)?.SaveData;
        Task Continue() => (Task)AccessTools.Method(typeof(NMainMenu), "OnContinueButtonPressedAsync").Invoke(game.MainMenu, null)!;

        Assert(manager.ActionQueueSet == null && origin.CanStart, "floor replay starts cold with no run services or Continue");
        var backup = SwitchCheckpoint + ".backup";
        var original = FloorArchive.Open(reference.Run).Read(reference.Entry)!;
        File.WriteAllBytes(backup, original);
        await ExpectFailure(Launch);
        Assert(!File.Exists(SwitchCheckpoint) && File.Exists(backup), "backup-only slot blocks launch");
        saves.DeleteCurrentRun();

        var disk = (RunSaveManager)AccessTools.Field(typeof(SaveManager), "_runSaveManager").GetValue(saves)!;
        var field = AccessTools.Field(typeof(RunSaveManager), "_saveStore");
        var store = field.GetValue(disk);
        field.SetValue(disk, new MockGodotFileIo("failed") { ShouldFailWrites = true });
        try { await Launch(); throw new Exception("Expected a failed first write."); }
        catch (InvalidOperationException ex) when (ex.Message == "Simulated write failure") { }
        finally { field.SetValue(disk, store); }
        Assert(!manager.IsInProgress && !saves.HasRunSave && Cached() == null && !HistoryReplay.Launching,
            "cold write failure returns to the menu without a phantom Continue");

        disk.Saved += FailSavedCallback;
        try { await Launch(); throw new Exception("Expected a failed Saved callback."); }
        catch (InvalidOperationException ex) when (ex.Message == "callback failure") { }
        finally { disk.Saved -= FailSavedCallback; }
        await CheckRecovery("Saved callback");

        static void FailRoom() => throw new InvalidOperationException("room failure");
        manager.RoomEntered += FailRoom;
        try { await Launch(); throw new Exception("Expected a failed room load."); }
        catch (InvalidOperationException ex) when (ex.Message == "room failure") { }
        finally { manager.RoomEntered -= FailRoom; }
        await CheckRecovery("room load");

        async Task CheckRecovery(string step)
        {
            Assert(!manager.IsInProgress && !HistoryReplay.Launching && manager.SavedMapsToLoad == null &&
                manager.MapDrawingsToLoad == null && saves.HasRunSave && Cached() is { IsCustomGame: true },
                $"failed {step} leaves the committed fork in the menu cache");
            var recoveredId = RunCheckpoints.Require(Cached()!).RunId;
            await Continue();
            Assert(RunCheckpoints.Require(manager.DebugOnlyGetState()!).RunId == recoveredId,
                $"the menu can resume the fork after the failed {step}");
            await game.ReturnToMainMenu();
            game.MainMenu!.AbandonRun();
        }

        var run = await Launch();
        var live = RunCheckpoints.Require(run);
        var save = saves.LoadRunSave().SaveData!;
        var state = RunCheckpoints.Require(save);
        var records = state.Comparison.Records;
        var archived = JsonNode.Parse(original)!;
        var inherited = archived["seedline"]!["comparison"]!;
        string[] retained = ["map_coords", "inventories", "offers", "potion_belts", "floor_times", "floor_times_ms", "elapsed_ms"];
        Assert(inherited["trace_path"] != null && retained.All(key =>
            inherited[key] != null && JsonNode.DeepEquals(inherited[key], records[key])),
            "the fork retains the original route, inventory, offers and clocks");
        var parent = records["replay_source"]!;
        var entry = ComparisonState.FloorEntries(records).Single();
        Assert(run.IsCustomGame && live.ExplicitSeed && live.RunId == state.RunId && state.RunId != reference.Run &&
            save.StartTime != source.History.StartTime && (int)archived["num_reloads"]! == 1 &&
            (int)parent["reloads"]! == 1 && save.NumReloads == 2 &&
            (int)parent["floor"]! == 2 && parent["history"]!.Deserialize<HistoryId>() == source.HistoryId &&
            (string?)parent["run_id"] == reference.Run.ToString() && (string?)parent["history_revision"] == reference.Revision.ToString() &&
            entry.Floor == 2 && entry.Id != reference.Entry && run.TotalFloor == 2 && records["trace_path"] == null &&
            state.CrystalSphere == CrystalSphereObservations.Empty && !File.Exists(backup),
            "one real rewrite forks identity, entry, trace and immediate source while retaining the route");
        await FloorArchive.Pending;
        var archive = FloorArchive.Open(state.RunId);
        var startingBytes = File.ReadAllBytes(SwitchCheckpoint);
        Assert(startingBytes.SequenceEqual(archive.Read(entry.Id)!), "the fork archives its own starting write");
        await ExpectFailure(Launch);
        Assert(await PlayFloor(run) == File.ReadAllText(Path.Combine(root, "control.json")),
            "the fork matches normal Continue through the reshuffle in the same encounter");

        var player = run.Players[0];
        var combat = player.PlayerCombatState!;
        var card = combat.Hand.Cards.First(c => c.Id.Entry is "STRIKE_IRONCLAD" or "DEFEND_IRONCLAD");
        var target = card.Id.Entry == "STRIKE_IRONCLAD" ? player.Creature.CombatState!.Enemies[0] : null;
        var energy = combat.Energy;
        manager.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(card, target));
        await WaitForFloor(() => combat.Energy < energy && !manager.ActionExecutor.IsRunning, "divergent play");
        await game.ReturnToMainMenu();
        await Continue();
        var resumed = manager.DebugOnlyGetState()!;
        Assert(RunCheckpoints.Require(resumed).RunId == state.RunId && resumed.TotalFloor == 2 &&
            saves.LoadRunSave().SaveData!.NumReloads == save.NumReloads + 1, "the diverged fork resumes independently");
        manager.Abandon();
        await WaitForFloor(() => manager.HasRunEnded && !saves.HasRunSave, "finish floor replay");
        await FloorArchive.Pending;
        var result = saves.LoadRunHistory($"{save.StartTime}.run").SaveData!;
        var ended = RunHistoryLabels.ComparisonRecords(result)!;
        Assert(result.IsCustomGame && result.WasAbandoned && result.MapPointHistory.Sum(a => a.Count) == 2 &&
            (string?)ended["run_id"] == state.RunId.ToString() && JsonNode.DeepEquals(ended["replay_source"], parent) &&
            ComparisonState.FloorEntries(ended).Single() == entry && startingBytes.SequenceEqual(archive.Read(entry.Id)!) &&
            originalHistory.SequenceEqual(File.ReadAllBytes(historyPath)) && originalPack.SequenceEqual(storage.ReadBytes(pack)!),
            "independent history keeps the fork entry and parent while source history and pack remain byte-exact");
    }
}
