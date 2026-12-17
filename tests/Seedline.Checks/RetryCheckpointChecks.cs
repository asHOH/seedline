using System.Diagnostics;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Test;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckRetryCheckpoint()
    {
        var manager = RunManager.Instance;
        var run = StartGoldRun();
        try
        {
            var store = new MockGodotFileIo("retry");
            var saves = new RunSaveManager(1, store, new MigrationManager(store));
            var path = RunSaveManager.GetRunSavePath(1, RunSaveManager.runSaveFileName);
            var saved = 0;
            saves.Saved += () => saved++;
            run.AddVisitedMapCoord(new(3, 0));
            var snapshot = manager.ToSave(null);
            await saves.SaveRun(snapshot, false);
            var frozen = store.ReadFile(path)!;
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<CrystalSphere>().Id);
            var entry = RunCheckpoints.CurrentEntry(run)!;
            Assert(entry.CrystalSphere == CrystalSphereObservations.Empty &&
                JsonNode.Parse(frozen)!["seedline"]![RetryObservations.Field] == null,
                "Retry: an entry without observations retains the legacy format");

            var next = new CrystalSphereObservations(8, 2, 0);
            run.Players[0].Gold += 50;
            RunCheckpoints.Require(run).Random.NextUInt64(RandomAddress.For("retry check"));
            _ = manager.ToSave(null);
            entry.Record(next);
            var updated = store.ReadFile(path)!;
            var original = JsonNode.Parse(updated)!;
            original["seedline"]!.AsObject().Remove(RetryObservations.Field);
            Assert(JsonNode.DeepEquals(original, JsonNode.Parse(frozen)) && saved == 1 &&
                store.ReadFile(path + ".backup") == frozen && ReferenceEquals(entry, RunCheckpoints.CurrentEntry(run)),
                "Retry: only observations change on disk, with no extra Saved callback or promotion of a replay capture");
            var before = store.Calls.Count;
            entry.Record(next);
            Assert(store.Calls.Count == before, "Retry: unchanged observations perform no store operations");
            var loaded = saves.LoadRunSave().SaveData!;
            loaded.NumReloads++;
            await saves.SaveRun(loaded, false);
            Assert(RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == next &&
                RunCheckpoints.Require(snapshot).CrystalSphere == CrystalSphereObservations.Empty,
                "Retry: reload-count rewrites retain both banners without mutating the original snapshot");

            var future = RetryObservations.Encode(next);
            future["version"] = 2;
            var tooMany = RetryObservations.Encode(next);
            tooMany["crystal_sphere"]!["banners"]!.AsArray().Add(1);
            foreach (var invalid in new JsonNode?[]
            {
                null, future, tooMany,
                RetryObservations.Encode(new(0)), RetryObservations.Encode(new(16)), RetryObservations.Encode(new(3, 1)),
                RetryObservations.Encode(new(1, -1)), RetryObservations.Encode(new(1, 3)), RetryObservations.Encode(new(1, 0, 0))
            }) Reject(invalid);

            var wrongVersion = RetryObservations.Encode(next);
            wrongVersion["version"] = true;
            Reject(wrongVersion, "version");
            var wrongMask = RetryObservations.Encode(next);
            wrongMask["crystal_sphere"]!["orientations"] = "8";
            Reject(wrongMask, "crystal_sphere.orientations");
            var wrongBanner = RetryObservations.Encode(next);
            wrongBanner["crystal_sphere"]!["banners"]![0] = null;
            Reject(wrongBanner, "crystal_sphere.banners[0]");
            wrongBanner = RetryObservations.Encode(next);
            wrongBanner["crystal_sphere"]!["banners"]![1] = 1.5;
            Reject(wrongBanner, "crystal_sphere.banners[1]");

            void Reject(JsonNode? invalid, string? field = null)
            {
                var root = JsonNode.Parse(updated)!;
                root["seedline"]![RetryObservations.Field] = invalid;
                var malformed = root.ToJsonString();
                store.WriteFile(path, updated);
                store.WriteFile(path, malformed);
                var result = saves.LoadRunSave();
                Assert(result.Status == ReadSaveStatus.ValidationFailed && store.ReadFile(path) == malformed &&
                    store.ReadFile(path + ".backup") == updated, "Retry: invalid observations reject the primary without replacing it from backup");
                if (field != null)
                    Assert(result.ErrorMessage!.Contains($"{RetryObservations.Field}.{field}"),
                        $"Retry: invalid integer identifies {field}");
            }
        }
        finally { manager.CleanUp(); }
        await CheckRetryFailures();
        await CheckRetryCleanup();
        await CheckRetryDisk();
    }

    private static async Task CheckRetryFailures()
    {
        var manager = RunManager.Instance;
        var run = StartGoldRun();
        var local = new MockGodotFileIo("retry-local") { getCurrentTime = () => DateTimeOffset.UtcNow };
        var remote = new MockCloudGodotFileIo("retry-remote") { getCurrentTime = () => DateTimeOffset.UtcNow };
        var saves = new SaveManager(new CloudSaveStore(local, remote));
        var path = RunSaveManager.GetRunSavePath(1, RunSaveManager.runSaveFileName);
        saves.InitProfileId(1);
        SaveManager.MockInstanceForTesting(saves);
        try
        {
            run.AddVisitedMapCoord(new(3, 0));
            await saves.SaveRun(null, saveProgress: false);
            var frozen = local.ReadFile(path)!;
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<CrystalSphere>().Id);
            var game = new CrystalSphereMinigame(run.Players[0], new Rng(0), 6);
            game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            local.ShouldFailWrites = true;
            await game.CellClicked(game.cells[0, 3]);
            var entry = RunCheckpoints.CurrentEntry(run)!;
            Assert(local.ReadFile(path) == frozen && entry.CrystalSphere == CrystalSphereObservations.Empty &&
                CrystalSphereSymmetry.For(game).Observations == new CrystalSphereObservations(7),
                "Retry: failed observation write leaves the entry intact and the clue in memory");
            local.ShouldFailWrites = false;
            var pending = new TaskCompletionSource();
            var saveTask = AccessTools.Property(typeof(SaveManager), nameof(SaveManager.CurrentRunSaveTask));
            saveTask.SetValue(saves, pending.Task);
            try
            {
                // Both this blank and the next are new cells that leave the mask unchanged.
                await game.CellClicked(game.cells[0, 5]);
                Assert(local.ReadFile(path) == frozen && entry.CrystalSphere == CrystalSphereObservations.Empty &&
                    CrystalSphereSymmetry.For(game).Observations == new CrystalSphereObservations(7),
                    "Retry: observation updates skip an in-flight ordinary save");
            }
            finally
            {
                pending.SetResult();
                saveTask.SetValue(saves, null);
            }
            await game.CellClicked(game.cells[1, 8]);
            var first = local.ReadFile(path)!;
            Assert(first != frozen && first == remote.ReadFile(path) && entry.CrystalSphere == new CrystalSphereObservations(7),
                "Retry: even a new blank with no additional constraints retries pending observations through the cloud store");
            remote.ShouldFailWrites = true;
            await game.CellClicked(game.cells[0, 4]);
            var second = local.ReadFile(path)!;
            remote.ShouldFailWrites = false;
            Assert(first != second && remote.ReadFile(path) == first && entry.CrystalSphere == new CrystalSphereObservations(3),
                "Retry: a remote write failure does not undo the local update");
            local.SetFileContent(path, "{torn");
            Assert(RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == new CrystalSphereObservations(7),
                "Retry: backup recovery uses its own observations without merging the latest attempt");
            local.SetFileContent(path, first);
            await game.CellClicked(game.cells[0, 7]);
            Assert(local.ReadFile(path) == first && local.ReadFile(path + ".backup") == first,
                "Retry: a replacement from the same run and floor cannot be overwritten");
            local.DeleteFile(path);
            await game.CellClicked(game.cells[2, 8]);
            Assert(!local.FileExists(path) && local.ReadFile(path + ".backup") == first,
                "Retry: clicks cannot recreate a deleted primary");

            local.WriteFile(path, second);
            run.AddVisitedMapCoord(new(4, 1));
            local.ShouldFailWrites = true;
            await saves.SaveRun(null, saveProgress: false); // Vanilla logs the failure and continues.
            local.ShouldFailWrites = false;
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<CrystalSphere>().Id);
            var unbound = new CrystalSphereMinigame(run.Players[0], new Rng(43), 3);
            await unbound.CellClicked(unbound.cells[7, 7]);
            Assert(RunCheckpoints.CurrentEntry(run) == null && local.ReadFile(path) == second &&
                CrystalSphereSymmetry.For(unbound).Observations == new CrystalSphereObservations(8, 0),
                "Retry: entering after a failed checkpoint cannot inherit or overwrite the previous room's clues");
        }
        finally
        {
            SaveManager.ClearInstanceForTesting();
            manager.CleanUp();
        }
    }

    private static async Task CheckRetryCleanup()
    {
        var manager = RunManager.Instance;
        var path = RunSaveManager.GetRunSavePath(1, RunSaveManager.runSaveFileName);
        var saveTask = AccessTools.Property(typeof(SaveManager), nameof(SaveManager.CurrentRunSaveTask));
        foreach (var scenario in new[] { "recovered", "busy click", "already saved", "still failing", "still busy", "replaced", "deleted", "moved" })
        {
            var run = StartGoldRun();
            var store = new MockGodotFileIo("cleanup");
            var saves = new SaveManager(store);
            saves.InitProfileId(1);
            SaveManager.MockInstanceForTesting(saves);
            var busy = new TaskCompletionSource();
            try
            {
                run.AddVisitedMapCoord(new(3, 0));
                await saves.SaveRun(null, saveProgress: false);
                var original = store.ReadFile(path)!;
                run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<CrystalSphere>().Id);
                var game = new CrystalSphereMinigame(run.Players[0], new Rng(0), 6);
                game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                await game.CellClicked(game.cells[0, 3]);
                var first = store.ReadFile(path)!;
                if (scenario == "busy click") saveTask.SetValue(saves, busy.Task);
                else store.ShouldFailWrites = scenario != "already saved";
                await game.CellClicked(game.cells[0, 4]);
                var clues = CrystalSphereSymmetry.For(game).Observations;
                Assert(clues == new CrystalSphereObservations(3) && first != original &&
                    (store.ReadFile(path) == first) == (scenario != "already saved"),
                    $"Retry: {scenario} starts cleanup with the expected last click on disk or pending");

                store.ShouldFailWrites = scenario == "still failing";
                if (scenario == "busy click") busy.SetResult();
                if (scenario == "still busy") saveTask.SetValue(saves, busy.Task);
                if (scenario == "replaced") store.SetFileContent(path, original);
                if (scenario == "deleted") store.DeleteFile(path);
                if (scenario == "moved") run.AddVisitedMapCoord(new(4, 1));
                var before = store.ReadFile(path);
                var backup = store.ReadFile(path + ".backup");
                store.Calls.Clear();
                manager.CleanUp();
                var writes = store.Calls.Count(call => call.Method == "WriteFile");
                if (scenario is "recovered" or "busy click")
                    Assert(writes == 1 && store.ReadFile(path + ".backup") == first &&
                        RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == clues,
                        $"Retry: cleanup persists the last pending clue once after {scenario}");
                else
                    Assert(writes == (scenario == "still failing" ? 1 : 0) &&
                        (scenario != "already saved" || store.Calls.Count == 0) &&
                        store.ReadFile(path) == before && store.ReadFile(path + ".backup") == backup,
                        $"Retry: cleanup leaves both files intact when {scenario}");
            }
            finally
            {
                busy.TrySetResult();
                SaveManager.ClearInstanceForTesting();
                manager.CleanUp();
            }
        }
    }

    private static async Task CheckRetryDisk()
    {
        var run = StartGoldRun();
        try
        {
            // Exercise real atomic writes and backup rotation with a large frozen RNG payload.
            var random = RunCheckpoints.Require(run).Random;
            for (var i = 0; i < 4096; i++) random.Advance(RandomAddress.For("retry disk sample", "card selection").At(i));
            run.AddVisitedMapCoord(new(4, 1));
            var store = new GodotFileIo("user://retry-disk");
            const string path = "current_run.save";
            var snapshot = RunManager.Instance.ToSave(null);
            await CheckpointStore.Write(store, path, snapshot, false, null);
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<CrystalSphere>().Id);
            var game = new CrystalSphereMinigame(run.Players[0], new Rng(2), 6);
            var initial = store.ReadFile(path)!;
            // Vanilla decrements before clearing anything. Interrupt at that point.
            game.DivinationCountChanged += () => throw new OperationCanceledException();
            var started = Stopwatch.GetTimestamp();
            try
            {
                await game.CellClicked(game.cells[5, 2]);
                throw new InvalidOperationException("Divination was not interrupted");
            }
            catch (OperationCanceledException) { }
            var elapsed = Stopwatch.GetElapsedTime(started);
            Log.Info($"Seedline retry update: {store.GetFileSize(path)} bytes in {elapsed.TotalMilliseconds:F2} ms.");
            var saved = CheckpointStore.Read(store, path, snapshot.SchemaVersion).SaveData!;
            Assert(game.cells[5, 2].IsHidden && store.ReadFile(path + ".backup") == initial &&
                RunCheckpoints.Require(saved).CrystalSphere == new CrystalSphereObservations(1, 0, 1),
                "Retry: interruption before the first clear retains both off-center banners on disk and the original backup");
        }
        finally { RunManager.Instance.CleanUp(); }
    }
}
