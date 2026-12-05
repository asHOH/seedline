using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;

namespace Seedline;

internal static class ComparisonShops
{
    internal sealed class Purchase(ComparisonRecorder.Item item)
    {
        internal ComparisonRecorder.Item Item { get; } = item;
        internal int Order { get; } = ComparisonRecorder.Order(item.Offer.Run);
        internal int Paid;
        internal PurchaseStatus? Failure;
    }
    private static readonly AsyncLocal<Purchase?> current = new();
    private static readonly AsyncLocal<FakeMerchant?> fakeMerchant = new();
    private static readonly ConditionalWeakTable<MerchantEntry, ComparisonRecorder.Item> entries = new();
    internal static bool IsPurchasing(ComparisonRecorder.Item item) => current.Value?.Item == item;

    [HarmonyPatch(typeof(FakeMerchant), "BeforeEventStarted")]
    private static class FakeStock
    {
        private static void Prefix(FakeMerchant __instance, out FakeMerchant? __state)
        {
            __state = fakeMerchant.Value;
            fakeMerchant.Value = __instance;
        }
        private static void Finalizer(FakeMerchant? __state) => fakeMerchant.Value = __state;
    }

    [HarmonyPatch(typeof(FakeMerchant), "OnEventFinished")]
    private static class FakeFinished
    {
        private static void Postfix(FakeMerchant __instance)
        {
            if (__instance.StartedFight) return;
            foreach (var entry in __instance.Inventory.AllEntries)
                if (entries.TryGetValue(entry, out var item)) item.Offer.Close();
        }
    }

    private static AbstractModel? Model(MerchantEntry entry) => entry switch
    {
        MerchantCardEntry card => card.CreationResult?.Card,
        MerchantRelicEntry relic => relic.Model,
        MerchantPotionEntry potion => potion.Model,
        _ => null
    };

    private static void Attach(MerchantEntry entry, ComparisonRecorder.Offer offer)
    {
        ComparisonRecorder.Item item;
        if (Model(entry) is { } model) item = ComparisonRecorder.Add(offer, model);
        else
        {
            item = new(offer, offer.Items.Count);
            offer.Items.Add(new JsonObject { ["type"] = "removal", ["value"] = null });
        }
        if (entry.Id.HasValue) item.Data["slot"] = entry.Id.Value;
        item.Data["initial_price"] = entry.Cost;
        entries.AddOrUpdate(entry, item);
    }

    [HarmonyPatch(typeof(MerchantInventory), nameof(MerchantInventory.Setup))]
    private static class Stock
    {
        private static void Postfix(MerchantInventory __instance)
        {
            var source = fakeMerchant.Value?.Id.ToString() ?? ComparisonRecorder.Source("MerchantInventory.Setup");
            var fake = source == ModelDb.GetId<FakeMerchant>().ToString();
            var run = ComparisonRecorder.Run(__instance.Player);
            var ordinal = run == null ? -1 : RunCheckpoints.Require(run).Random.Position(RandomAddress.For("shop")) - 1;
            var offer = ComparisonRecorder.Begin(__instance.Player, fake ? "fake_merchant" : "shop", source, [],
                !fake && ordinal >= 0 ? RandomAddress.For("shop").At(ordinal).Key : null);
            if (offer == null) return;
            foreach (var entry in __instance.AllEntries.Where(e => e.IsStocked))
            {
                if (entry is MerchantCardRemovalEntry)
                {
                    var removal = ComparisonRecorder.Begin(entry.Player, "shop_removal", "MerchantCardRemovalEntry.DoCardRemoval", []);
                    if (removal != null) Attach(entry, removal);
                }
                else Attach(entry, offer);
            }
        }
    }

    [HarmonyPatch]
    private static class Restock
    {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { typeof(MerchantCardEntry), typeof(MerchantRelicEntry), typeof(MerchantPotionEntry) }
            .Select(t => AccessTools.DeclaredMethod(t, "RestockAfterPurchase"));
        private static void Postfix(MerchantEntry __instance)
        {
            if (!entries.TryGetValue(__instance, out var previous) || Model(__instance) is not { } model) return;
            var offer = ComparisonRecorder.Begin(__instance.Player, "shop", "MerchantEntry.RestockAfterPurchase", [],
                RewardEntries.Find(model)?.Address, previous.Offer, previous.Index);
            if (offer != null) Attach(__instance, offer);
        }
    }

    [HarmonyPatch(typeof(MerchantCardEntry), "UpdateEntry")]
    private static class Refresh
    {
        private static void Postfix(MerchantCardEntry __instance)
        {
            if (__instance.CreationResult?.Card is { } card) ComparisonRecorder.Refresh(__instance.Player, card);
        }
    }

    [HarmonyPatch(typeof(MerchantEntry), nameof(MerchantEntry.OnTryPurchaseUnsynchronized))]
    private static class Buy
    {
        private static void Prefix(MerchantEntry __instance, out (Purchase? Previous, Purchase? Attempt) __state)
        {
            var attempt = entries.TryGetValue(__instance, out var item) ? new Purchase(item) : null;
            __state = (current.Value, attempt);
            current.Value = attempt;
        }
        private static void Finalizer((Purchase? Previous, Purchase? Attempt) __state) => current.Value = __state.Previous;
        private static void Postfix(ref Task<bool> __result, (Purchase? Previous, Purchase? Attempt) __state) => __result = Finish(__result, __state.Attempt);
        private static async Task<bool> Finish(Task<bool> task, Purchase? attempt)
        {
            var success = await task;
            if (attempt != null && (success || attempt.Failure is PurchaseStatus.FailureSpace or PurchaseStatus.FailureForbidden))
                ComparisonRecorder.Action(attempt.Item, attempt.Order, success ? "bought" : "failed", success ? attempt.Paid : null);
            return success;
        }
    }

    [HarmonyPatch(typeof(MerchantEntry), nameof(MerchantEntry.InvokePurchaseFailed))]
    private static class Failure
    {
        private static void Prefix(PurchaseStatus status)
        {
            if (current.Value is { } purchase) purchase.Failure = status;
        }
    }

    [HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.LoseGold))]
    private static class Payment
    {
        private static void Prefix(decimal amount, Player player, GoldLossType goldLossType)
        {
            if (goldLossType != GoldLossType.Spent) return;
            if (current.Value is { } purchase && purchase.Item.Offer.Run == player.RunState)
                purchase.Paid += Math.Min(player.Gold, (int)amount);
            ComparisonEvents.RecordPayment(player, Math.Min(player.Gold, (int)amount));
        }
    }

    [HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.RemoveFromDeck), [typeof(CardModel), typeof(bool)])]
    private static class Removal
    {
        private static void Prefix(CardModel card)
        {
            if (current.Value is not { } purchase || purchase.Item.Data["type"]!.GetValue<string>() != "removal") return;
            purchase.Item.Data["value"] = ComparisonRecorder.Snapshot(card);
            if (RewardEntries.Find(card) is { } entry) purchase.Item.Data["entry"] = entry.Address;
        }
    }
}
