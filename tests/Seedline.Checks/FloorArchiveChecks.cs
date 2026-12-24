using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckFloorArchive()
    {
        var manager = RunManager.Instance;
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var profile = saves.CurrentProfileId;
        var run = StartGoldRun(seed: "FLOORARCHIVE");
        run.ExtraFields.StartedWithNeow = false; // Use the game's opening combat instead of an Ancient.
        manager.SavedMapsToLoad = null; // Earlier backend checks resume without consuming their saved maps.
        await game.LoadRun(run, null);
        var destination = run.Map.StartingMapPoint.coord;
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
        var (floor, id) = ComparisonState.FloorEntries(records).Single();
        var revision = (string?)records["history_revision"];
        Assert(floor == victory.FloorReached && Guid.TryParse(revision, out _) &&
            revision == (string?)RunHistoryLabels.ComparisonRecords(manager.History!)!["history_revision"],
            "persisted history keeps the entry and its original history revision");
        await FloorArchive.Pending;
        var storage = ModStorage.For(ModEntry.Id);
        var folder = $"floor/{runId:N}";
        bool OnlyPack() => storage.List(folder) is [var path] && path == $"{folder}/pack";
        var recovered = FloorArchive.Open(runId).Read(id)!;
        Assert(OnlyPack() && original.SequenceEqual(recovered),
            "history packs the exact entry bytes without leaving loose entries or a victory archive");
        RunHistoryUtilities.CreateRunHistoryEntry(manager.ToSave(null), false, true, 0, default);
        var replacement = RunHistoryLabels.ComparisonRecords(saves.LoadRunHistory(name).SaveData!)!;
        Assert(ComparisonState.FloorEntries(replacement).Single() == (floor, id) &&
            (string?)replacement["history_revision"] is { } next && next != revision,
            "replacing the same run history changes its revision without recapturing the entry");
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
                ComparisonState.FloorEntries(RunCheckpoints.Require(rewrite).Comparison.Records) is [var entry] &&
                entry == (floor, id) && OnlyPack(),
                "the reload rewrite preserves the original reference without recapturing it");
        }
        finally
        {
            manager.CleanUp(graceful: false); // The isolated game exits immediately after this check.
            saves.InitProfileId(profile);
        }
    }
}
