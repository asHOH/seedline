using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckFloorArchive(string? replayRoot = null)
    {
        var manager = RunManager.Instance;
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var profile = saves.CurrentProfileId;
        var run = StartGoldRun(seed: "FLOORARCHIVE");
        manager.SavedMapsToLoad = null; // Earlier backend checks resume without consuming their saved maps.
        await game.LoadRun(run, null);
        // Give the entry a real inherited visit without requiring an Ancient choice.
        run.Map.StartingMapPoint.PointType = MapPointType.RestSite;
        await manager.EnterMapCoord(run.Map.StartingMapPoint.coord);
        if (replayRoot != null)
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
        await saves.SaveRun(room, saveProgress: false);
        var victory = saves.LoadRunSave().SaveData!;
        Assert(victory.PreFinishedRoom?.IsPreFinished == true && !original.SequenceEqual(File.ReadAllBytes(SwitchCheckpoint)),
            "combat victory replaces the travel checkpoint");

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
        var storage = ModStorage.For(ModEntry.Id);
        var folder = $"floor/{runId:N}";
        bool OnlyPack() => storage.List(folder) is [var path] && path == $"{folder}/pack";
        var recovered = FloorArchive.Open(runId).Read(id)!;
        Assert(OnlyPack() && original.SequenceEqual(recovered),
            "history packs the exact entry bytes without leaving loose entries or a victory archive");
        var source = new RunComparisonScreen.SavedRun(history);
        var resolved = FloorReplay.Resolve(source, floor).Save;
        Assert(resolved.FloorReached == 1 && resolved.VisitedMapCoords[^1] == destination && resolved.PreFinishedRoom == null &&
            RunCheckpoints.Require(resolved).RunId == runId && FloorReplay.Resolve(source, 1).Save.FloorReached == 0,
            "both visits resolve to the original run before their respective rooms");
        var primary = File.ReadAllBytes(SwitchCheckpoint);
        var reference = FloorReference.Find(records, floor)!.Value;
        void Reject(string reason, Action<JsonNode> edit)
        {
            var root = JsonNode.Parse(original)!;
            edit(root);
            try { FloorReplay.Decode(source, floor, reference, JsonSerializer.SerializeToUtf8Bytes(root)); }
            catch (InvalidDataException) { Assert(true, $"floor replay rejects {reason}"); return; }
            throw new Exception($"Floor replay accepted {reason}.");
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
        RunHistoryUtilities.CreateRunHistoryEntry(manager.ToSave(null), false, true, 0, default);
        var replacement = RunHistoryLabels.ComparisonRecords(saves.LoadRunHistory(name).SaveData!)!;
        Assert(ComparisonState.FloorEntries(replacement).SequenceEqual(ComparisonState.FloorEntries(records)) &&
            (string?)replacement["history_revision"] is { } next && next != revision,
            "replacing the same run history changes its revision without recapturing the entry");
        try { FloorReplay.Resolve(source, floor); throw new Exception("Accepted a replaced history."); }
        catch (InvalidDataException)
        {
            Assert(saves.CurrentProfileId == profile && primary.SequenceEqual(File.ReadAllBytes(SwitchCheckpoint)) &&
                original.SequenceEqual(FloorArchive.Open(runId).Read(id)!), "failed resolution leaves the profile, Continue and archive intact");
        }
        saves.DeleteCurrentRun();
        await game.ReturnToMainMenu();

        // Vanilla can discard a Continue with a matching history in the same profile.
        try
        {
            saves.InitProfileId(profile == 1 ? 2 : 1);
            Assert(!saves.GetAllRunHistoryNames().Contains(name), "isolated Continue profile has no matching history");
            File.WriteAllBytes(SwitchCheckpoint, recovered);
            var resumed = await ResumeEntry();
            await game.LoadRun(resumed, null);
            Assert(resumed.CurrentMapCoord == destination && resumed.CurrentRoom is CombatRoom fight &&
                fight.ModelId == room.ModelId && RunCheckpoints.Require(resumed).RunId == runId,
                "Continue regenerates the archived encounter with Seedline active");
            var rewrite = saves.LoadRunSave().SaveData!;
            await FloorArchive.Pending;
            Assert(rewrite.NumReloads == victory.NumReloads + 1 &&
                ComparisonState.FloorEntries(RunCheckpoints.Require(rewrite).Comparison.Records)
                    .SequenceEqual(ComparisonState.FloorEntries(records)) && OnlyPack(),
                "the reload rewrite preserves the original reference without recapturing it");
            if (replayRoot != null)
                File.WriteAllText(Path.Combine(replayRoot, "control.json"), await PlayFloor(resumed));
        }
        finally
        {
            manager.CleanUp(graceful: false); // The isolated game exits immediately after this check.
            saves.InitProfileId(profile);
        }
    }
}
