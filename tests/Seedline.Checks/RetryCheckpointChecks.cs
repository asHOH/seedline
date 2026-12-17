using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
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
            })
            {
                var root = JsonNode.Parse(updated)!;
                root["seedline"]![RetryObservations.Field] = invalid;
                var malformed = root.ToJsonString();
                store.WriteFile(path, updated);
                store.WriteFile(path, malformed);
                Assert(saves.LoadRunSave().Status == ReadSaveStatus.ValidationFailed && store.ReadFile(path) == malformed &&
                    store.ReadFile(path + ".backup") == updated, "Retry: invalid observations reject the primary without replacing it from backup");
            }
        }
        finally { manager.CleanUp(); }
    }
}
