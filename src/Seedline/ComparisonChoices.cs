using System.Reflection;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class ComparisonChoices
{
    private sealed class TransformBatch { internal int? Order; }
    private static readonly AsyncLocal<TransformBatch?> transformBatch = new();

    [HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Transform),
        [typeof(IEnumerable<CardTransformation>), typeof(MegaCrit.Sts2.Core.Random.Rng), typeof(CardPreviewStyle)])]
    private static class TransformScope
    {
        private static void Prefix(out TransformBatch? __state)
        {
            __state = transformBatch.Value;
            transformBatch.Value = new();
        }
        private static void Finalizer(TransformBatch? __state) => transformBatch.Value = __state;
    }

    private static async Task<T> Selected<T>(Task<T> task, ComparisonRecorder.Offer? offer)
    {
        var selected = await task;
        if (offer == null) return selected;
        // Cancellation never reaches here. A completed picker can explicitly return
        // no cards. Nonempty picks are recorded by their later acquisitions.
        if (selected == null)
            offer.ChooseNoItems(ComparisonRecorder.Order(offer.Run), "Skip");
        else if (RunComparisonOffer.Picker((string?)offer.Data["source"]) == CardPickerKind.Multiple &&
            selected is IEnumerable<CardModel> cards && !cards.Any())
            offer.ChooseNoItems(ComparisonRecorder.Order(offer.Run));
        offer.Close();
        return selected;
    }

    // These relics use the same picker as in-combat card generation. Record only their permanent offers.
    [HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen))]
    private static class RelicChoice
    {
        private static void Prefix(Player player, IReadOnlyList<CardModel> cards, out ComparisonRecorder.Offer? __state)
        {
            __state = null;
            if (cards.Count == 0 || CardOffers.Find(cards[0]) == null) return;
            var source = ComparisonRecorder.Source("");
            if (RunComparisonOffer.Picker(source) == CardPickerKind.ImplicitSkip)
                __state = ComparisonRecorder.Begin(player, "reward", source, cards);
        }

        private static void Postfix(ref Task<CardModel?> __result, ComparisonRecorder.Offer? __state)
        {
            if (__state != null) __result = Selected(__result, __state);
        }
    }

    [HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromSimpleGridForRewards))]
    private static class Grid
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(List<CardCreationResult> cards, Player player, out ComparisonRecorder.Offer? __state) =>
            __state = cards.Count == 0 ? null : ComparisonRecorder.Begin(player, "reward", ComparisonRecorder.Source("CardSelectCmd.FromSimpleGridForRewards"), cards.Select(c => c.Card));
        private static void Postfix(ref Task<IEnumerable<CardModel>> __result, ComparisonRecorder.Offer? __state) => __result = Selected(__result, __state);
    }

    [HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseABundleScreen))]
    private static class Bundles
    {
        private static void Prefix(Player player, IReadOnlyList<IReadOnlyList<CardModel>> bundles, out ComparisonRecorder.Offer? __state)
        {
            __state = bundles.Count == 0 ? null : ComparisonRecorder.Begin(player, "reward", ComparisonRecorder.Source("CardSelectCmd.FromChooseABundleScreen"), bundles.SelectMany(b => b));
            if (__state == null) return;
            var next = 0;
            __state.Data["bundles"] = new JsonArray(bundles.Select(b => (JsonNode)new JsonArray(
                b.Select(_ => (JsonNode?)JsonValue.Create(next++)).ToArray())).ToArray());
        }
        private static void Postfix(ref Task<IEnumerable<CardModel>> __result, ComparisonRecorder.Offer? __state) => __result = Selected(__result, __state);
    }

    [HarmonyPatch(typeof(RunManager), "ExitCurrentRoom")]
    private static class Exit
    {
        private static void Prefix(RunManager __instance, out RunState? __state) => __state = __instance.DebugOnlyGetState();
        private static void Postfix(ref Task<AbstractRoom?> __result, RunState? __state) => __result = Finish(__result, __state);
        private static async Task<AbstractRoom?> Finish(Task<AbstractRoom?> task, RunState? run)
        {
            var room = await task;
            if (run != null && room != null && RunCheckpoints.Find(run) != null) ComparisonRecorder.CloseRoom(run, room);
            return room;
        }
    }

    [HarmonyPatch]
    private static class Transform
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(CardCmd), nameof(CardCmd.Transform),
            [typeof(IEnumerable<CardTransformation>), typeof(MegaCrit.Sts2.Core.Random.Rng), typeof(CardPreviewStyle)]);
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(CardTransformation) && m.Name == nameof(CardTransformation.GetReplacement),
                AccessTools.Method(typeof(Transform), nameof(Replacement)));
        private static CardModel? Replacement(ref CardTransformation transformation, MegaCrit.Sts2.Core.Random.Rng? rng)
        {
            var replacement = transformation.GetReplacement(rng);
            var original = transformation.Original;
            if (replacement == null || original.Pile?.Type != PileType.Deck) return replacement;
            var offer = ComparisonRecorder.Begin(original.Owner, "transform", ComparisonRecorder.Source("CardCmd.Transform"), [replacement], RewardEntries.Find(replacement)?.Address);
            if (offer == null) return replacement;
            var item = new ComparisonRecorder.Item(offer, 0);
            item.Data["original"] = ComparisonRecorder.Snapshot(original);
            if (RewardEntries.Find(original) is { } entry) item.Data["original_entry"] = entry.Address;
            var order = transformBatch.Value is { } batch ? batch.Order ??= ComparisonRecorder.Order(offer.Run) : ComparisonRecorder.Order(offer.Run);
            pending.AddOrUpdate(replacement, new(item, order));
            return replacement;
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardModel, ComparisonAcquisitions.Attempt> pending = new();

    internal static void TransferTransform(CardModel original, CardModel result)
    {
        if (original == result || !pending.TryGetValue(original, out var attempt)) return;
        pending.Remove(original);
        pending.AddOrUpdate(result, attempt);
        ComparisonRecorder.Bind(result, attempt.Item);
    }

    [HarmonyPatch(typeof(CardPile), nameof(CardPile.AddInternal))]
    private static class TransformCompletion
    {
        private static void Postfix(CardPile __instance, CardModel card)
        {
            if (__instance.Type != PileType.Deck || !pending.TryGetValue(card, out var attempt)) return;
            attempt.Item.Data["value"] = ComparisonRecorder.Snapshot(card);
            ComparisonAcquisitions.Complete(attempt, true);
            pending.Remove(card);
        }
    }
}
