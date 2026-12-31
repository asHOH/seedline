using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal static class ComparisonRecorder
{
    internal sealed class Offer(RunState run, int index, AbstractRoom? room)
    {
        internal RunState Run { get; } = run;
        internal int Index { get; } = index;
        internal AbstractRoom? Room { get; private set; } = room;
        internal JsonObject Data => RunCheckpoints.Require(Run).Comparison.Offers[Index]!.AsObject();
        internal JsonArray Items => Data["items"]!.AsArray();
        internal bool Open => Data["state"]!.GetValue<string>() == "unresolved";
        internal void Close(string state = "closed") => Data["state"] = state;

        internal void ChooseNoItems(int order, string? alternative = null)
        {
            var action = new JsonObject { ["order"] = order, ["items"] = new JsonArray(), ["result"] = "success" };
            if (alternative != null) action["alternative"] = alternative;
            Data["actions"]!.AsArray().Add(action);
        }

        internal bool LeaveRoom(AbstractRoom departed)
        {
            if (Room != departed) return false;
            Room = null;
            if (Open) Close();
            return true;
        }
    }

    internal sealed record Item(Offer Offer, int Index)
    {
        internal JsonObject Data => Offer.Items[Index]!.AsObject();
        internal bool Resolved => Offer.Data["actions"]!.AsArray().Any(a =>
            a!["result"]!.GetValue<string>() != "failed" && a["items"]!.AsArray().Any(i => i!.GetValue<int>() == Index));
    }

    private sealed class Recording(ComparisonState state)
    {
        internal List<Offer> Offers { get; } = [];
        // A delayed acquisition can still refer to a closed offer while its model is alive.
        internal ConditionalWeakTable<AbstractModel, Item> Models { get; } = new();
        internal int NextOrder = state.Offers.SelectMany(o => o!["actions"]!.AsArray())
            .Select(a => a!["order"]!.GetValue<int>() + 1).DefaultIfEmpty().Max();
    }

    private static readonly ConditionalWeakTable<RunState, Recording> recordings = new();
    private static Recording Runtime(RunState run) => recordings.GetValue(run, r => new(RunCheckpoints.Require(r).Comparison));
    internal static RunState? Run(Player player) => player.RunState is RunState run && RunCheckpoints.Find(run) != null ? run : null;
    internal static int Order(RunState run) => Runtime(run).NextOrder++;

    internal static string Source(string fallback)
    {
        if (CardHistory.AcquisitionSource is { } source) return source.Id.ToString();
        foreach (var frame in new StackTrace().GetFrames())
        {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            while (type?.DeclaringType != null) type = type.DeclaringType;
            if (type != null && !type.IsAbstract && typeof(AbstractModel).IsAssignableFrom(type))
                return ModelDb.GetId(type).ToString();
        }
        return fallback;
    }

    internal static Offer? Begin(Player player, string kind, string source, IEnumerable<AbstractModel> models,
        string? address = null, Offer? parent = null, int? parentItem = null)
    {
        if (Run(player) is not { } run) return null;
        if (ComparisonLifecycle.IsReconstructing(run)) return null;
        var state = RunCheckpoints.Require(run).Comparison;
        var copies = models.ToArray();
        address ??= copies.OfType<CardModel>().Select(c => CardOffers.Find(c)?.Offer).FirstOrDefault(a => a != null);
        if (address == null)
        {
            var ordinal = state.Offers.Count(o => o!["kind"]!.GetValue<string>() == kind && o["source"]!.GetValue<string>() == source);
            address = new JsonArray("history", kind, source, ordinal).ToJsonString();
        }
        var at = ComparisonLifecycle.Location(run);
        var data = new JsonObject
        {
            ["kind"] = kind,
            ["source"] = source,
            ["address"] = address,
            ["at"] = at,
            ["state"] = "unresolved",
            ["items"] = new JsonArray(),
            ["actions"] = new JsonArray()
        };
        if (parent != null)
        {
            var link = new JsonObject { ["offer"] = parent.Index };
            if (parentItem.HasValue) link["item"] = parentItem.Value;
            data["parent"] = link;
        }
        var offer = new Offer(run, state.Offers.Count, run.CurrentRoom);
        state.Offers.Add(data);
        Runtime(run).Offers.Add(offer);
        foreach (var model in copies) Add(offer, model);
        return offer;
    }

    internal static Item Add(Offer offer, AbstractModel model, SupplyEntry? draw = null)
    {
        var item = new Item(offer, offer.Items.Count);
        var data = new JsonObject { ["type"] = model is CardModel ? "card" : model is RelicModel ? "relic" : "potion", ["value"] = Snapshot(model) };
        if ((draw ?? RewardEntries.Find(model)) is { } entry) data["entry"] = entry.Address;
        offer.Items.Add(data);
        Bind(model, item);
        return item;
    }

    internal static void Bind(AbstractModel model, Item item) => Runtime(item.Offer.Run).Models.AddOrUpdate(model, item);

    internal static Item? Find(Player player, AbstractModel model)
    {
        if (Run(player) is not { } run) return null;
        var runtime = Runtime(run);
        if (runtime.Models.TryGetValue(model, out var item)) return item;
        if (model is RelicModel)
        {
            var saved = RunCheckpoints.Require(run).Comparison.Offers;
            var location = ComparisonLifecycle.Location(run);
            for (var index = saved.Count - 1; index >= 0; index--)
            {
                var data = saved[index]!;
                if (data["kind"]!.GetValue<string>() != "fake_merchant" || data["state"]!.GetValue<string>() != "unresolved" ||
                    location == null || data["at"]?[0]?.GetValue<int>() != location[0]!.GetValue<int>() ||
                    data["at"]?[1]?.GetValue<int>() != location[1]!.GetValue<int>()) continue;
                var offered = data["items"]!.AsArray();
                for (var i = 0; i < offered.Count; i++)
                    if (offered[i]!["value"]?["id"]?.GetValue<string>() == model.Id.ToString())
                    {
                        var restored = new Item(new(run, index, null), i);
                        if (restored.Resolved) continue;
                        Bind(model, restored);
                        return restored;
                    }
            }
        }
        var address = RewardEntries.Find(model)?.Address;
        if (address == null) return null;
        foreach (var offer in runtime.Offers.AsEnumerable().Reverse().Where(o => o.Open))
            for (var i = 0; i < offer.Items.Count; i++)
                if (offer.Items[i]?["entry"]?.GetValue<string>() == address)
                {
                    item = new(offer, i);
                    Bind(model, item);
                    return item;
                }
        return null;
    }

    internal static Item? Acquisition(Player player, AbstractModel model)
    {
        if (ComparisonEvents.BindGrant(player, model) is { } eventItem) return eventItem;
        var item = Find(player, model);
        if (item is { Resolved: false } && (item.Offer.Open || item.Offer.Data["kind"]!.GetValue<string>() is not ("grant" or "transform"))) return item;
        // Tooth releases the stored occurrence only after Add completes. Nested copies have their own addresses.
        var source = model switch
        {
            PotionModel potion => PotionRewards.GrantOrigin(potion),
            CardModel card when CardOccurrences.Find(card) is { Acquisition: not null } info &&
                CardHistory.StoredByTooth(player, info.Address) => RunComparisonOffer.Tooth,
            _ => null
        };
        source ??= Source(model is RelicModel ? "RelicCmd.Obtain" : model is PotionModel ? "PotionCmd.TryToProcure" : "CardPileCmd.Add");
        var offer = Begin(player, "grant", source, [model], RewardEntries.Find(model)?.Address);
        return offer == null ? null : new(offer, 0);
    }

    internal static void Refresh(Player player, AbstractModel model)
    {
        if (Find(player, model) is not { Resolved: false } item) return;
        if (item.Data["type"]!.GetValue<string>() == "option") item.Data["value"]!["relic"] = Snapshot(model);
        else item.Data["value"] = Snapshot(model);
    }

    internal static JsonObject Snapshot(AbstractModel model)
    {
        if (!model.IsMutable) model = model.MutableClone();
        if (model is CardModel card)
        {
            var save = card.ToSerializable();
            save.FloorAddedToDeck = null;
            return InventoryProjection.Clean(JsonSerializer.SerializeToNode(save,
                JsonSerializationUtility.GetTypeInfo<MegaCrit.Sts2.Core.Saves.Runs.SerializableCard>())!.AsObject());
        }
        if (model is RelicModel relic)
            return InventoryProjection.Clean(JsonSerializer.SerializeToNode(relic.ToSerializable(),
                JsonSerializationUtility.GetTypeInfo<MegaCrit.Sts2.Core.Saves.Runs.SerializableRelic>())!.AsObject());
        return JsonSerializer.SerializeToNode(((PotionModel)model).ToSerializable(0), JsonSerializationUtility.GetTypeInfo<MegaCrit.Sts2.Core.Saves.Runs.SerializablePotion>())!.AsObject();
    }

    internal static void Action(Item item, int order, string result, int? paid = null)
    {
        var action = new JsonObject { ["order"] = order, ["items"] = new JsonArray(item.Index), ["result"] = result };
        if (paid.HasValue) action["paid"] = paid.Value;
        item.Offer.Data["actions"]!.AsArray().Add(action);
        if (item.Offer.Data["kind"]!.GetValue<string>() is "grant" or "transform") item.Offer.Close();
    }

    internal static void CloseRoom(RunState run, AbstractRoom room)
    {
        if (run.IsGameOver || RunManager.Instance.IsAbandoned) return;
        Runtime(run).Offers.RemoveAll(offer => offer.LeaveRoom(room));
        if (ComparisonLifecycle.Location(run, room) is { } at)
            foreach (var offer in RunCheckpoints.Require(run).Comparison.Offers)
                if (JsonNode.DeepEquals(offer!["at"], at) && offer["state"]!.GetValue<string>() == "unresolved") offer["state"] = "closed";
    }
}
