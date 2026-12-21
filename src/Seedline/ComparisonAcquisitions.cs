using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class ComparisonAcquisitions
{
    internal static bool IsRelicGrantPatch(Type type) => type == typeof(Relics);

    internal sealed record Attempt(ComparisonRecorder.Item Item, int Order);
    private static readonly ConditionalWeakTable<CardModel, Attempt> cards = new();
    private sealed class Batch { internal int? Order; }
    private static readonly AsyncLocal<Batch?> batch = new();

    internal static Attempt? Begin(Player player, AbstractModel model, int? order = null)
    {
        var item = ComparisonRecorder.Acquisition(player, model);
        if (item == null) return null;
        ComparisonRecorder.Refresh(player, model);
        return new(item, order ?? ComparisonRecorder.Order(item.Offer.Run));
    }

    internal static void Complete(Attempt? attempt, bool success)
    {
        if (attempt == null) return;
        var kind = attempt.Item.Offer.Data["kind"]!.GetValue<string>();
        // Merchant completion owns payment, failure filtering and purchase order.
        if (kind is "shop" or "shop_removal" or "ancient" or "trade" || ComparisonShops.IsPurchasing(attempt.Item)) return;
        ComparisonRecorder.Action(attempt.Item, attempt.Order,
            success ? kind == "fake_merchant" ? "combat_reward" : "success" : "failed");
    }

    [HarmonyPatch(typeof(RelicCmd), nameof(RelicCmd.Obtain), [typeof(RelicModel), typeof(Player), typeof(int)])]
    private static class Relics
    {
        private static void Prefix(RelicModel relic, Player player, out Attempt? __state) => __state = Begin(player, relic);
        private static void Postfix(ref Task<RelicModel> __result, Attempt? __state) => __result = Finish(__result, __state);
        private static async Task<RelicModel> Finish(Task<RelicModel> task, Attempt? attempt)
        {
            var result = await task;
            Complete(attempt, true);
            return result;
        }
    }

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.RemoveBeforeUse))]
    private static class PotionUse
    {
        private static void Prefix(PotionModel __instance)
        {
            if (ComparisonRecorder.Run(__instance.Owner) is { } run && CombatManager.Instance.IsInProgress &&
                ComparisonLifecycle.Location(run) is { } at)
                RunCheckpoints.Require(run).Comparison.RecordCombatPotionUse(at, __instance.Id.ToString());
        }
    }

    [HarmonyPatch(typeof(PotionCmd), nameof(PotionCmd.TryToProcure), [typeof(PotionModel), typeof(Player), typeof(int)])]
    private static class Potions
    {
        private static void Prefix(PotionModel potion, Player player, out Attempt? __state)
        {
            __state = Begin(player, potion);
            if (__state != null && CombatManager.Instance.IsInProgress && (string?)__state.Item.Offer.Data["kind"] == "grant")
                __state.Item.Data["in_combat"] = true;
        }
        private static void Postfix(ref Task<PotionProcureResult> __result, Attempt? __state) => __result = Finish(__result, __state);
        private static async Task<PotionProcureResult> Finish(Task<PotionProcureResult> task, Attempt? attempt)
        {
            var result = await task;
            Complete(attempt, result.success);
            return result;
        }
    }

    [HarmonyPatch]
    private static class Cards
    {
        private static readonly Type[] parameters = [typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool)];
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(CardPileCmd), nameof(CardPileCmd.Add), parameters);
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Hook) && m.Name == nameof(Hook.ShouldAddToDeck),
                AccessTools.Method(typeof(Cards), nameof(ShouldAdd)));
        private static bool ShouldAdd(IRunState run, CardModel card, out AbstractModel? preventer)
        {
            if (card.Pile?.Type != PileType.Deck && ComparisonRecorder.Run(card.Owner) is { } owner)
            {
                var order = batch.Value is { } current ? current.Order ??= ComparisonRecorder.Order(owner) : ComparisonRecorder.Order(owner);
                if (Begin(card.Owner, card, order) is { } attempt) cards.AddOrUpdate(card, attempt);
            }
            return Hook.ShouldAddToDeck(run, card, out preventer);
        }

        [HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add), [typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool)])]
        private static class Completion
        {
            private static void Prefix(out Batch? __state)
            {
                __state = batch.Value;
                batch.Value = new();
            }
            private static void Finalizer(Batch? __state) => batch.Value = __state;
            private static void Postfix(ref Task<IReadOnlyList<CardPileAddResult>> __result) => __result = Finish(__result);
            private static async Task<IReadOnlyList<CardPileAddResult>> Finish(Task<IReadOnlyList<CardPileAddResult>> task)
            {
                var results = await task;
                foreach (var result in results)
                    if (cards.TryGetValue(result.cardAdded, out var attempt))
                    {
                        Complete(attempt, result.success);
                        cards.Remove(result.cardAdded);
                    }
                return results;
            }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardBeingAddedToDeck))]
    private static class Replacement
    {
        private static void Prefix(CardModel card, out CardModel __state) => __state = card;
        private static void Postfix(CardModel __state, CardModel __result)
        {
            var card = __state;
            ComparisonChoices.TransferTransform(card, __result);
            if (card == __result || !cards.TryGetValue(card, out var attempt)) return;
            cards.Remove(card);
            cards.AddOrUpdate(__result, attempt);
            ComparisonRecorder.Bind(__result, attempt.Item);
        }
    }
}
