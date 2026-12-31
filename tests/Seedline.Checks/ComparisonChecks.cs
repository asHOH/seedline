using System.Text;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckComparisonLifecycle(SerializableRun snapshot)
    {
        var manager = RunManager.Instance;
        var previousBuild = ModEntry.GameBuild.Split('/', 2)[0] + "/previous-commit";
        foreach (var mode in new[] { "missing", "partial", "changed" })
        {
            var root = JsonNode.Parse(RunCheckpoints.Encode(snapshot))!;
            var records = root["seedline"]!["comparison"]!;
            if (mode == "missing") root["seedline"]!.AsObject().Remove("comparison");
            else
            {
                records["complete"] = mode == "changed";
                records["environments"]![0]!["game_build"] = previousBuild;
                records["environments"]![0]!["seedline_version"] = "0.1.8";
                if (mode == "changed") records["floor_entries"] = new JsonArray(new JsonArray(1, Guid.NewGuid().ToString()));
            }
            var loaded = RunCheckpoints.Decode(root.ToJsonString(), snapshot.SchemaVersion);
            if (mode != "missing") loaded.VisitedMapCoords.Add(new MapCoord(0, 0));
            var before = RunCheckpoints.Require(loaded).Comparison.ToJson();
            Assert(RunCheckpoints.Require(loaded).Comparison.SinglePlayedBuild ==
                (mode == "changed" ? previousBuild : null),
                $"{mode}: loading alone neither adds the installed build nor invents complete provenance");

            if (mode == "changed")
            {
                var probe = new Harmony("Seedline.Checks.ComparisonMenu");
                probe.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory)),
                    prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureHistory)));
                try
                {
                    var disk = (RunSaveManager)AccessTools.Field(typeof(SaveManager), "_runSaveManager").GetValue(SaveManager.Instance)!;
                    await disk.SaveRun(loaded, false);
                    var menu = NGame.Instance!.MainMenu!;
                    AccessTools.Field(typeof(NMainMenu), "_readRunSaveResult").SetValue(menu, SaveManager.Instance.LoadRunSave());
                    menu.AbandonRun();
                    var history = JsonNode.Parse(JsonSerializationUtility.ToJson(recordedHistory!))!;
                    Assert(before["floor_entries"] != null && history[RunHistoryLabels.ComparisonName]!["floor_entries"] == null &&
                        history[RunHistoryLabels.ComparisonName]!["history_revision"] == null,
                        "menu abandonment omits the unvisited destination and leaves no empty replay revision");
                    Assert(history[RunHistoryLabels.ComparisonName]!["elapsed_ms"]!.GetValue<long>() == before["elapsed_ms"]!.GetValue<long>(),
                        "main-menu abandonment ends at the saved checkpoint time");
                    Assert(JsonNode.DeepEquals(history[RunHistoryLabels.ComparisonName]!["environments"], before["environments"]) &&
                        history[RunHistoryLabels.ComparisonName]!["reload_locations"] == null,
                        "main-menu abandon preserves played environments and records no resume");
                }
                finally { probe.UnpatchAll(probe.Id); }
            }

            var run = RunState.FromSerializable(loaded);
            await manager.SetUpSavedSingleplayer(run, loaded);
            try
            {
                var live = RunCheckpoints.Require(run).Comparison;
                Assert(live.ToJson()["reload_locations"]?.ToJsonString() == (mode == "missing" ? null : """[[1,"entry",1]]"""),
                    $"{mode}: resume counts the upcoming floor only when the save has a destination");
                var persisted = SaveManager.Instance.LoadRunSave().SaveData!;
                var rewritten = RunCheckpoints.Require(persisted).Comparison.ToJson();
                Assert(JsonNode.DeepEquals(rewritten, RunCheckpoints.Require(loaded).Comparison.ToJson()) &&
                    JsonNode.DeepEquals(rewritten["elapsed_ms"], before["elapsed_ms"]), $"{mode}: reload rewrite preserves the clock sample");
                rewritten.Remove("elapsed_ms");
                Assert(JsonNode.DeepEquals(live.ToJson(), rewritten), $"{mode}: live state consumes only the checkpoint clock sample");
                var environment = live.ToJson()["environments"]!.AsArray().Last()!;
                Assert(environment["reload"]!.GetValue<int>() == loaded.NumReloads &&
                    environment["game_build"]!.GetValue<string>() == ModEntry.GameBuild &&
                    environment["from"]!.GetValue<int>() == live.Offers.Count,
                    $"{mode}: resume records current build, incremented reload count and offer boundary");
                Assert(live.SinglePlayedBuild == null && live.Complete == (mode == "changed"),
                    $"{mode}: changed builds and partial recording cannot establish whole-run agreement");

                var frozen = manager.ToSave(null);
                var bytes = RunCheckpoints.Encode(frozen);
                var random = RandomJson(RunCheckpoints.Require(run).Random);
                run.AddVisitedMapCoord(new MapCoord(4, 1));
                run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
                run.AddVisitedMapCoord(new MapCoord(6, 2)); // Saved destination, not yet an entered history point.
                Assert(live.ToJson()["map_coords"]![run.CurrentActIndex]![0]!.ToJsonString() == "[4,1]",
                    $"{mode}: coordinates are captured at history append, not inferred from future destinations");
                Assert(bytes.SequenceEqual(RunCheckpoints.Encode(frozen)) &&
                    random == RandomJson(RunCheckpoints.Require(run).Random),
                    $"{mode}: observation changes neither frozen checkpoints nor gameplay random state");
                var rolledBack = RunCheckpoints.Decode(Encoding.UTF8.GetString(bytes), frozen.SchemaVersion);
                Assert(JsonNode.DeepEquals(RunCheckpoints.Require(rolledBack).Comparison.ToJson(),
                    RunCheckpoints.Require(frozen).Comparison.ToJson()), $"{mode}: checkpoint restore discards later observations");
            }
            finally { manager.CleanUp(); }
            if (mode == "changed")
            {
                var persisted = SaveManager.Instance.LoadRunSave().SaveData!;
                await manager.SetUpSavedSingleplayer(RunState.FromSerializable(persisted), persisted);
                try
                {
                    var twice = SaveManager.Instance.LoadRunSave().SaveData!;
                    Assert(RunCheckpoints.Require(twice).Comparison.ToJson()["reload_locations"]!.ToJsonString() == """[[1,"entry",2]]""",
                        "two resumes of the same entry checkpoint persist one row with count two");
                }
                finally { manager.CleanUp(); }
            }
        }
    }
}
