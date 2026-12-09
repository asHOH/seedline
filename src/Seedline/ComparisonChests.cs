using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class ComparisonChests
{
    private static readonly ConditionalWeakTable<TreasureRoomRelicSynchronizer, ComparisonRecorder.Offer> offers = new();

    internal static RelicModel AcquisitionCopy(RelicModel relic)
    {
        var entry = RunManager.Instance.DebugOnlyGetState() is { } run ? ChestRewards.Entry(run, relic) : null;
        var copy = new RewardDraw<RelicModel>(relic, entry).Materialize();
        if (offers.TryGetValue(RunManager.Instance.TreasureRoomRelicSynchronizer, out var offer) && offer.Open &&
            ComparisonRecorder.Find(offer.Run.Players[0], relic) is { Resolved: false } item && item.Offer == offer)
            ComparisonRecorder.Bind(copy, item);
        return copy;
    }

    [HarmonyPatch]
    private static class Pickup
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(NTreasureRoomRelicCollection), "AnimateRelicAwards");
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(RelicModel) && m.Name == nameof(RelicModel.ToMutable),
                AccessTools.Method(typeof(ComparisonChests), nameof(AcquisitionCopy)));
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
    private static class Relics
    {
        private static void Postfix(TreasureRoomRelicSynchronizer __instance, IRunState ____runState)
        {
            if (____runState is not RunState run || __instance.CurrentRelics is not { Count: > 0 } relics) return;
            var offer = ComparisonRecorder.Begin(run.Players[0], "reward", "TreasureRoomRelicSynchronizer.BeginRelicPicking", [],
                ChestRewards.RelicAddress(run));
            if (offer == null) return;
            foreach (var relic in relics) ComparisonRecorder.Add(offer, relic, ChestRewards.Entry(run, relic));
            offers.AddOrUpdate(__instance, offer);
        }
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), "AwardRelics")]
    private static class Award
    {
        private static void Postfix(TreasureRoomRelicSynchronizer __instance)
        {
            if (offers.TryGetValue(__instance, out var offer) && __instance.GetPlayerVote(offer.Run.Players[0]).index == null) offer.Close();
        }
    }

    [HarmonyPatch]
    private static class Gold
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(OneOffSynchronizer), "DoTreasureRoomRewards");
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(PlayerCmd) && m.Name == nameof(PlayerCmd.GainGold),
                AccessTools.Method(typeof(Gold), nameof(Grant)));
        private static async Task Grant(decimal amount, Player player, bool wasGoldStolenBack)
        {
            var address = ComparisonRecorder.Run(player) is { } run ? ChestRewards.GoldAddress(run) : null;
            var offer = ComparisonRecorder.Begin(player, "grant", "OneOffSynchronizer.DoTreasureRoomRewards", [], address);
            var order = offer == null ? 0 : ComparisonRecorder.Order(offer.Run);
            offer?.Items.Add(new JsonObject { ["type"] = "gold", ["value"] = (int)amount });
            await PlayerCmd.GainGold(amount, player, wasGoldStolenBack);
            if (offer != null) ComparisonRecorder.Action(new(offer, 0), order, "success");
        }
    }
}
