using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Save;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal static class FloorReplayCredit
{
    // Progress marks even an empty act as seen. Scoring needs those empty positions
    // to keep Act 2 worth 20 points per floor. Neither view replaces the real run.
    private sealed class CreditRun(SerializableRun original) : SerializableRun
    {
        internal SerializableRun Original => original;
    }

    private static JsonObject? Source(SerializableRun run) => run.IsCustomGame
        ? RunCheckpoints.Find(run)?.Comparison.Records["replay_source"] as JsonObject : null;

    private static SerializableRun ScoreView(SerializableRun run, JsonObject source)
    {
        var view = new SerializableRun { Players = run.Players, GameMode = run.GameMode, Ascension = run.Ascension };
        var skip = (int)source["floor"]! - ((bool?)source["victory"] == true ? 0 : 1);
        foreach (var act in run.MapPointHistory)
        {
            view.MapPointHistory.Add(act.Skip(skip).ToList());
            skip = Math.Max(0, skip - act.Count);
        }
        return view;
    }

    // Used for profile and platform Architect damage, and score toward unlocks.
    [HarmonyPatch(typeof(ScoreUtility), nameof(ScoreUtility.CalculateScore), [typeof(SerializableRun), typeof(bool)])]
    private static class Score
    {
        private static void Prefix(ref SerializableRun run)
        {
            var original = run is CreditRun credit ? credit.Original : run;
            if (Source(original) is { } source) run = ScoreView(original, source);
        }
    }

    [HarmonyPatch(typeof(ProgressSaveManager), nameof(ProgressSaveManager.UpdateWithRunData))]
    private static class Progress
    {
        private static void Prefix(ref SerializableRun serializableRun)
        {
            var run = serializableRun;
            if (Source(run) is not { } source) return;
            var player = run.Players[0];
            var history = ScoreView(run, source).MapPointHistory;
            var elapsed = run.WinTime > 0 ? run.WinTime : run.RunTime;
            var earned = player.ExtraFields.WongoPoints - ((int?)source["wongo"] ?? 0);
            var kills = run.ExtraFields.TestSubjectKills - ((int?)source["kills"] ?? 0);
            serializableRun = new CreditRun(run)
            {
                IsCustomGame = true,
                GameMode = run.GameMode,
                Ascension = run.Ascension,
                RunTime = Math.Max(0, elapsed - ((long?)source["seconds"] ?? 0)),
                ExtraFields = new() { TestSubjectKills = Math.Max(0, kills) },
                Players = [new() { CharacterId = player.CharacterId, NetId = player.NetId,
                    ExtraFields = new() { WongoPoints = Math.Max(0, earned) } }],
                Acts = run.Acts.Where((_, i) => i < history.Count && history[i].Count > 0).ToList(),
                MapPointHistory = history.Where(act => act.Count > 0).ToList()
            };
        }

        private static void Postfix(ref PostRunProgressUpdateResult __result)
        {
            if (__result.run is CreditRun credit) __result.run = credit.Original;
        }
    }
}
