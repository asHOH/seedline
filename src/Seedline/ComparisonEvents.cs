using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace Seedline;

internal static class ComparisonEvents
{
    private sealed class Selection(ComparisonRecorder.Item item)
    {
        internal ComparisonRecorder.Item Item { get; } = item;
        internal int Order { get; } = ComparisonRecorder.Order(item.Offer.Run);
        internal int Paid;
        internal bool Granted;

        internal void Complete()
        {
            if (Item.Resolved) return;
            var bought = (string?)Item.Offer.Data["kind"] == "shop" && Granted;
            ComparisonRecorder.Action(Item, Order, bought ? "bought" : "success", bought ? Paid : null);
            Item.Offer.Close();
        }
    }
    private static readonly ConditionalWeakTable<EventOption, ComparisonRecorder.Item> options = new();
    private static readonly AsyncLocal<Selection?> current = new();

    internal static void Acquired(ComparisonRecorder.Item item)
    {
        if (current.Value is { } choice && choice.Item == item) choice.Complete();
    }

    internal static void RecordPayment(Player player, int amount)
    {
        if (current.Value is { } choice && choice.Item.Offer.Run == player.RunState) choice.Paid += amount;
    }

    internal static ComparisonRecorder.Item? BindGrant(Player player, AbstractModel model)
    {
        if (current.Value is not { } selection || selection.Item.Offer.Run != player.RunState || model is not RelicModel relic) return null;
        var option = selection.Item;
        var kind = option.Offer.Data["kind"]!.GetValue<string>();
        if (kind == "shop" && !selection.Granted && relic.Id.Entry != "WONGO_CUSTOMER_APPRECIATION_BADGE")
        {
            selection.Granted = true;
            var grant = ComparisonRecorder.Begin(player, "grant", "EVENT.WELCOME_TO_WONGOS", [relic],
                RewardEntries.Find(relic)?.Address, option.Offer, option.Index)!;
            return new(grant, 0);
        }
        if (kind == "ancient" && JsonNode.DeepEquals(option.Data["value"]?["relic"]?["id"], ComparisonRecorder.Snapshot(relic)["id"]))
        {
            ComparisonRecorder.Bind(relic, option);
            return option;
        }
        if (kind == "trade")
        {
            ComparisonRecorder.Bind(relic, option);
            return option;
        }
        return null;
    }

    private static void Observe(EventModel source, IReadOnlyList<EventOption> offered, RelicModel? featured = null)
    {
        var offer = ComparisonRecorder.Begin(source.Owner!, source is AncientEventModel ? "ancient" : "shop", source.Id.ToString(), []);
        if (offer == null) return;
        foreach (var option in offered)
        {
            var value = new JsonObject { ["option_id"] = option.TextKey };
            var relic = option.IsLocked ? null : option.Relic ?? (option.TextKey.Contains("FEATURED_ITEM", StringComparison.Ordinal) ? featured : null);
            if (relic != null) value["relic"] = ComparisonRecorder.Snapshot(relic);
            var item = new ComparisonRecorder.Item(offer, offer.Items.Count);
            offer.Items.Add(new JsonObject { ["type"] = "option", ["value"] = value });
            var wongos = source.Id.Entry == "WELCOME_TO_WONGOS";
            if (relic != null && (wongos ? EventRelicDraws.Entry(source, 0, relic) : RewardEntries.Find(relic)) is { } entry)
                item.Data["entry"] = entry.Address;
            if (wongos)
            {
                var cost = option.TextKey.Contains("FEATURED_ITEM", StringComparison.Ordinal) ? "FeaturedItemCost" :
                    option.TextKey.Contains("BARGAIN_BIN", StringComparison.Ordinal) ? "BargainBinCost" :
                    option.TextKey.Contains("MYSTERY_BOX", StringComparison.Ordinal) ? "MysteryBoxCost" : null;
                if (cost != null) item.Data["initial_price"] = (int)source.DynamicVars[cost].BaseValue;
            }
            options.AddOrUpdate(option, item);
            if (relic != null && source is AncientEventModel) ComparisonRecorder.Bind(relic, item);
        }
    }

    [HarmonyPatch(typeof(AncientEventModel), "SetInitialEventState")]
    private static class Ancients
    {
        private static void Postfix(AncientEventModel __instance, bool isPreFinished)
        {
            if (!isPreFinished && !__instance.IsFinished) Observe(__instance, __instance.CurrentOptions);
        }
    }

    [HarmonyPatch(typeof(EventRoom), "OnEventStateChanged")]
    private static class AncientCompletion
    {
        private static void Prefix(EventRoom __instance, EventModel eventModel)
        {
            // The room can capture its checkpoint before the Chosen task returns.
            if (eventModel is AncientEventModel { IsFinished: true } && current.Value is { } choice && choice.Item.Offer.Room == __instance)
                choice.Complete();
        }
    }

    [ModelPatch("Events.WelcomeToWongos", "GenerateInitialOptions")]
    private static class Wongos
    {
        private static void Postfix(EventModel __instance, IReadOnlyList<EventOption> __result, RelicModel? ____featuredItem) =>
            Observe(__instance, __result, ____featuredItem);
    }

    [ModelPatch("Events.RelicTrader", "GenerateInitialOptions")]
    private static class Trader
    {
        private static void Postfix(EventModel __instance, IReadOnlyList<EventOption> __result,
            IReadOnlyList<RelicModel>? ____ownedRelics, IReadOnlyList<RelicModel>? ____newRelics)
        {
            if (____ownedRelics == null || ____newRelics == null) return;
            var offer = ComparisonRecorder.Begin(__instance.Owner!, "trade", __instance.Id.ToString(), []);
            if (offer == null) return;
            for (var i = 0; i < Math.Min(____ownedRelics.Count, ____newRelics.Count); i++)
            {
                var item = ComparisonRecorder.Add(offer, ____newRelics[i], EventRelicDraws.Entry(____newRelics, i, ____newRelics[i]));
                item.Data["original"] = ComparisonRecorder.Snapshot(____ownedRelics[i]);
                if (RewardEntries.Find(____ownedRelics[i]) is { } entry) item.Data["original_entry"] = entry.Address;
                options.AddOrUpdate(__result[i], item);
            }
        }
    }

    [HarmonyPatch(typeof(EventOption), nameof(EventOption.Chosen))]
    private static class Chosen
    {
        private static void Prefix(EventOption __instance, out (Selection? Previous, Selection? Choice) __state)
        {
            ComparisonMenus.Chosen(__instance);
            var choice = !__instance.IsLocked && !__instance.WasChosen && options.TryGetValue(__instance, out var item) ? new Selection(item) : null;
            __state = (current.Value, choice);
            current.Value = choice;
        }
        private static void Finalizer((Selection? Previous, Selection? Choice) __state) => current.Value = __state.Previous;
        private static void Postfix(ref Task __result, (Selection? Previous, Selection? Choice) __state) => __result = Finish(__result, __state.Choice);
        private static async Task Finish(Task task, Selection? choice)
        {
            await task;
            choice?.Complete();
        }
    }
}
