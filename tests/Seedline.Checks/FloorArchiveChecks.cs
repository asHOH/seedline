using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Test;

namespace Seedline.Checks;

public static partial class Checks
{
    private sealed record ArchivedCombat(SavedRun Source, byte[] Entry, MapCoord Destination,
        ModelId Encounter, int Reloads);

    private static async Task<ArchivedCombat> ArchiveCombat(bool reloadOpening, RunState? run = null)
    {
        var manager = RunManager.Instance;
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        run ??= StartGoldRun(seed: "FLOORARCHIVE");
        manager.SavedMapsToLoad = null; // Earlier backend checks resume without consuming their saved maps.
        await game.LoadRun(run, null);
        // Give the entry a real inherited visit without requiring an Ancient choice.
        run.Map.StartingMapPoint.PointType = MapPointType.RestSite;
        await manager.EnterMapCoord(run.Map.StartingMapPoint.coord);
        if (reloadOpening)
        {
            // The source must have a nonzero reload count to distinguish inheritance from a reset.
            await game.ReturnToMainMenu();
            run = await ResumeEntry();
            await game.LoadRun(run, null);
        }
        var destination = run.Map.GetPointsInRow(1).First(p => p.PointType == MapPointType.Monster).coord;
        await manager.EnterMapCoord(destination);
        var original = File.ReadAllBytes(SwitchCheckpoint);
        var room = (CombatRoom)run.CurrentRoom!;
        room.MarkPreFinished();
        if (reloadOpening)
        {
            var disk = AccessTools.Field(typeof(SaveManager), "_runSaveManager").GetValue(saves)!;
            var field = AccessTools.Field(typeof(RunSaveManager), "_saveStore");
            var store = field.GetValue(disk);
            field.SetValue(disk, new MockGodotFileIo("failed") { ShouldFailWrites = true });
            try { await saves.SaveRun(room, saveProgress: false); }
            finally { field.SetValue(disk, store); }
            await ExpectFailure(() => HistoryReplay.StartFloor(new(run, 2), null));
            Assert(original.SequenceEqual(File.ReadAllBytes(SwitchCheckpoint)) && manager.DebugOnlyGetState() == run &&
                !FloorReplay.CanLeave(run), "a failed same-floor victory save invalidates the old entry");
        }
        await saves.SaveRun(room, saveProgress: false);
        var victory = saves.LoadRunSave().SaveData!;
        Assert(victory.PreFinishedRoom?.IsPreFinished == true && !original.SequenceEqual(File.ReadAllBytes(SwitchCheckpoint)),
            "combat victory replaces the travel checkpoint");

        await FloorArchive.Pending;
        Assert(FloorReplay.CanLeave(run) && RunCheckpoints.CurrentEntry(run) == null &&
            FloorReplay.Resolve(run, 1).FloorReached == 0 && FloorReplay.Resolve(run, 2).PreFinishedRoom == null,
            "a victory Continue protects the live run while replay defaults to room entry");
        var finished = FloorReplay.Resolve(run, 2, ReplayPoint.Victory);
        Assert(finished.PreFinishedRoom?.EncounterId == room.ModelId && finished.FloorReached == 2,
            "the live run can also resolve the finished fight");
        RunHistoryUtilities.CreateRunHistoryEntry(victory, false, true, 0, default);
        var name = $"{victory.StartTime}.run";
        var history = saves.LoadRunHistory(name).SaveData!;
        var records = RunHistoryLabels.ComparisonRecords(history)!;
        var runId = Guid.Parse((string)records["run_id"]!);
        var (floor, id) = ComparisonState.FloorEntries(records).Last();
        var revision = (string?)records["history_revision"];
        Assert(floor == 2 && floor == victory.FloorReached && Guid.TryParse(revision, out _) &&
            revision == (string?)RunHistoryLabels.ComparisonRecords(manager.History!)!["history_revision"],
            "persisted history keeps the entry and its original history revision");
        await FloorArchive.Pending;
        var recovered = FloorArchive.Open(runId).Read(id)!;
        var win = FloorReference.Find(records, floor, ReplayPoint.Victory)!.Value;
        Assert(OnlyPack(runId) && original.SequenceEqual(recovered) && win.Id != id &&
            File.ReadAllBytes(SwitchCheckpoint).SequenceEqual(FloorArchive.Open(runId).Read(win.Id)!),
            "history packs the exact entry and victory bytes separately without loose copies");
        void RejectVictory(string reason)
        {
            try { FloorReplay.Decode(new(history), floor, win, RunCheckpoints.Encode(finished)); }
            catch (InvalidDataException) { Assert(true, $"victory replay rejects {reason}"); return; }
            throw new Exception($"Victory replay accepted {reason}.");
        }
        finished.WinTime = 105;
        RejectVictory("a save after the run ended");
        finished.WinTime = 0;
        var last = finished.Acts[^1];
        var ancient = last.SerializableRooms.AncientId;
        last.SerializableRooms.AncientId = null;
        if (finished.Acts.Count == 4 && last.Id?.Entry == "THE_ENDING")
        {
            var early = FloorReplay.Decode(new(history), floor, win, RunCheckpoints.Encode(finished));
            Assert(early.CurrentActIndex == 0 && early.Acts[3].SerializableRooms.AncientId == null,
                "an Act 1 replay preserves The Ending without an Ancient");
            Assert(!ReplayActs.HasValidAncient(2, last) &&
                !ReplayActs.HasValidAncient(3, new() { Id = finished.Acts[0].Id, SerializableRooms = last.SerializableRooms }),
                "only The Ending in slot four may omit its Ancient");
            last.SavedMap = new()
            {
                StartingPoint = new() { PointType = MapPointType.RestSite },
                BossPoint = new() { PointType = MapPointType.Boss }
            };
            Assert(ReplayActs.HasValidAncient(3, last), "The Ending can start at a rest site without an Ancient");
            last.SavedMap.StartingPoint.PointType = MapPointType.Ancient;
            RejectVictory("The Ending with an Ancient start but no Ancient");
            last.SavedMap.StartingPoint.PointType = MapPointType.RestSite;
            last.SavedMap.Points.Add(new() { PointType = MapPointType.Ancient });
            RejectVictory("The Ending with a later Ancient point but no Ancient");
            last.SavedMap = null;
        }
        else RejectVictory("a missing required Ancient in a later act");
        last.SerializableRooms.AncientId = new("EVENT", "MISSING");
        RejectVictory("an unavailable Ancient in a later act");
        last.SerializableRooms.AncientId = last.SerializableRooms.BossId;
        RejectVictory("a non-Ancient model in the Ancient slot");
        last.SerializableRooms.AncientId = ancient;
        var combat = finished.PreFinishedRoom!;
        combat.ParentEventId = finished.Acts[0].SerializableRooms.EventIds.First();
        RejectVictory("an unrelated event");
        combat.ParentEventId = null;
        combat.ExtraRewards[finished.Players[0].NetId] =
            [new() { RewardType = MegaCrit.Sts2.Core.Rewards.RewardType.Relic, PredeterminedModelId = new("RELIC", "MISSING") }];
        RejectVictory("an unavailable reward");
        combat.ExtraRewards[finished.Players[0].NetId] = [new()];
        RejectVictory("a reward without a type");
        return new(new(history), recovered, destination, room.ModelId!, victory.NumReloads);
    }

    private static bool OnlyPack(Guid runId)
    {
        var folder = $"floor/{runId:N}";
        return ModStorage.For(ModEntry.Id).List(folder) is [var path] && path == $"{folder}/pack";
    }

    private static async Task CheckFloorArchive()
    {
        var combat = await ArchiveCombat(reloadOpening: false);
        var saves = SaveManager.Instance;
        var profile = saves.CurrentProfileId;
        var source = combat.Source;
        const int floor = 2;
        var reference = FloorReference.Find(source.Records, floor)!.Value;
        var resolved = FloorReplay.Resolve(source, floor).Save;
        Assert(resolved.FloorReached == 1 && resolved.VisitedMapCoords[^1] == combat.Destination && resolved.PreFinishedRoom == null &&
            RunCheckpoints.Require(resolved).RunId == reference.Run && FloorReplay.Resolve(source, 1).Save.FloorReached == 0,
            "both visits resolve to the original run before their respective rooms");
        var primary = File.ReadAllBytes(SwitchCheckpoint);
        static void ExpectRejection(string reason, Action action)
        {
            try { action(); }
            catch (InvalidDataException) { Assert(true, $"floor replay rejects {reason}"); return; }
            throw new Exception($"Floor replay accepted {reason}.");
        }
        void Reject(string reason, Action<JsonNode> edit)
        {
            var root = JsonNode.Parse(combat.Entry)!;
            edit(root);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(root);
            ExpectRejection(reason, () => FloorReplay.Decode(source, floor, reference, bytes));
        }
        Reject("another branch", root => root["seedline"]!["comparison"]!["floor_entries"]![1]![1] = Guid.NewGuid());
        Reject("a later entry", root => root["seedline"]!["comparison"]!["floor_entries"]!.AsArray().Add(new JsonArray(3, Guid.NewGuid().ToString())));
        Reject("another game commit", root => root["seedline"]!["game_build"] = ModEntry.GameBuild.Split('/')[0] + "/other");
        Reject("an unknown capture version", root => root["seedline"]!["comparison"]!["environments"]![0]!["seedline_version"] = "unknown");
        Reject("a capture across a comparison boundary", root => root["seedline"]!["comparison"]!["environments"]![0]!["seedline_version"] = "0.2.17");
        Reject("a missing map", root => root["acts"]![0]!.AsObject().Remove("saved_map"));
        Reject("an unavailable encounter", root => root["acts"]![0]!["rooms"]!["normal_encounter_ids"]![0] = "ENCOUNTER.MISSING");
        Reject("an elite in the normal queue", root => root["acts"]![0]!["rooms"]!["normal_encounter_ids"]![0] =
            root["acts"]![0]!["rooms"]!["elite_encounter_ids"]![0]!.DeepClone());
        Reject("a missing run stream", root => RemoveStream(root["rng"]!));
        Reject("a missing player stream", root => RemoveStream(root["players"]![0]!["rng"]!));
        Reject("an incomplete stream", root => root["rng"]!["rngs"]!["shuffle"]!.AsObject().Remove("s1"));
        Reject("a different Ascension in the same group", root => root["ascension"] = 8);
        Reject("a different mode", root => root["game_mode"] = "dread");
        static void RemoveStream(JsonNode rng)
        {
            var streams = rng["rngs"]!.AsObject();
            streams.Remove(streams.First().Key);
        }
        RunHistoryUtilities.CreateRunHistoryEntry(RunManager.Instance.ToSave(null), false, true, 0, default);
        var name = source.HistoryId.File.Name;
        var ending = saves.LoadRunHistory(name).SaveData!;
        var replacement = RunHistoryLabels.ComparisonRecords(ending)!;
        Assert(ComparisonState.FloorEntries(replacement).SequenceEqual(ComparisonState.FloorEntries(source.Records!)) &&
            (string?)replacement["history_revision"] is { } next && next != reference.Revision.ToString(),
            "replacing the same run history changes its revision without recapturing the entry");
        ExpectRejection("a replaced history", () => FloorReplay.Resolve(source, floor));

        // Rename the replacement, leaving the selected revision in the original .backup.
        var path = Path.Combine(Path.GetDirectoryName(SwitchCheckpoint)!, "history", name);
        var alias = Path.ChangeExtension(path, "renamed.run");
        File.Move(path, alias);
        try
        {
            var backup = saves.LoadRunHistory(name).SaveData!;
            Assert(FloorReference.Find(RunHistoryLabels.ComparisonRecords(backup), floor) == reference,
                "the vanilla history loader still finds the selected ending in the backup");
            ExpectRejection("a backup-only history", () => FloorReplay.Resolve(source, floor));
            var unlisted = new SavedRun(backup, HistoryFile.Personal(name + ".backup"));
            ExpectRejection("an unlisted alias for the backup", () => FloorReplay.Resolve(unlisted, floor));
            var renamed = new SavedRun(ending, HistoryFile.Personal(Path.GetFileName(alias)));
            Assert(FloorReplay.Resolve(renamed, floor).Revision.ToString() == (string?)replacement["history_revision"],
                "a listed personal alias resolves its own revision");
        }
        finally { File.Move(alias, path); }
        Assert(saves.CurrentProfileId == profile && primary.SequenceEqual(File.ReadAllBytes(SwitchCheckpoint)) &&
            combat.Entry.SequenceEqual(FloorArchive.Open(reference.Run).Read(reference.Id)!),
            "failed resolution leaves the profile, Continue and archive intact");
        await ContinueArchivedCombat(combat);
    }

    private static async Task ContinueArchivedCombat(ArchivedCombat combat, string? controlPath = null)
    {
        var saves = SaveManager.Instance;
        var game = NGame.Instance!;
        var profile = saves.CurrentProfileId;
        var records = combat.Source.Records!;
        var runId = Guid.Parse((string)records["run_id"]!);
        saves.DeleteCurrentRun();
        await game.ReturnToMainMenu();

        // Vanilla can discard a Continue with a matching history in the same profile.
        try
        {
            saves.InitProfileId(profile == 1 ? 2 : 1);
            Assert(!saves.GetAllRunHistoryNames().Contains(combat.Source.HistoryId.File.Name), "isolated Continue profile has no matching history");
            File.WriteAllBytes(SwitchCheckpoint, combat.Entry);
            var resumed = await ResumeEntry();
            await game.LoadRun(resumed, null);
            Assert(resumed.CurrentMapCoord == combat.Destination && resumed.CurrentRoom is CombatRoom fight &&
                fight.ModelId == combat.Encounter && RunCheckpoints.Require(resumed).RunId == runId,
                "Continue regenerates the archived encounter with Seedline active");
            var rewrite = saves.LoadRunSave().SaveData!;
            await FloorArchive.Pending;
            Assert(rewrite.NumReloads == combat.Reloads + 1 &&
                ComparisonState.FloorEntries(RunCheckpoints.Require(rewrite).Comparison.Records)
                    .SequenceEqual(ComparisonState.FloorEntries(records)) && OnlyPack(runId),
                "the reload rewrite preserves the original reference without recapturing it");
            if (controlPath != null) File.WriteAllText(controlPath, await PlayFloor(resumed));
        }
        finally
        {
            RunManager.Instance.CleanUp(graceful: false); // The isolated game exits immediately after this check.
            saves.InitProfileId(profile);
        }
    }
}
