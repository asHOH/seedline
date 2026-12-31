using System.Text.Json.Nodes;

namespace Seedline;

internal enum CardPickerKind { Standard, Multiple, ImplicitSkip }

// Interpret original records so room panels and cross-run lookups share offer identity.
internal static class RunComparisonOffer
{
    // Sea Glass allows an empty selection. The single-card relic pickers offer Skip outside the menu.
    internal static CardPickerKind Picker(string? source) => source switch
    {
        "RELIC.SEA_GLASS" => CardPickerKind.Multiple,
        "RELIC.HEFTY_TABLET" or "RELIC.LEAD_PAPERWEIGHT" => CardPickerKind.ImplicitSkip,
        _ => CardPickerKind.Standard
    };

    internal static JsonObject? RerollParent(JsonObject? offer)
    {
        if (offer?["parent"] == null || offer.Parent is not JsonArray offers ||
            RerollParent(offers, offers.IndexOf(offer)) is not int previous ||
            !JsonNode.DeepEquals(offers[previous]!["at"], offer["at"])) return null;
        return offers[previous]!.AsObject();
    }

    private static int? RerollParent(JsonArray offers, int index)
    {
        if (offers[index]?["parent"] is not JsonObject parent || parent["item"] != null ||
            parent["offer"] is not JsonValue value || !value.TryGetValue<int>(out var previous) ||
            previous < 0 || previous >= index || (string?)offers[previous]?["state"] != "rerolled") return null;
        return previous;
    }

    internal static JsonObject[] AtPoint(JsonObject? records, int act, int point)
    {
        if (records?["offers"] is not JsonArray offers) return [];
        // A reroll may have been recorded after other rewards on the same screen.
        int ChainStart(int i)
        {
            while (RerollParent(offers, i) is int previous) i = previous;
            return i;
        }
        return Enumerable.Range(0, offers.Count)
            .Where(i => offers[i]?["at"] is JsonArray at && (int)at[0]! == act && (int)at[1]! == point)
            .OrderBy(ChainStart).Select(i => offers[i]!.AsObject()).ToArray();
    }

    internal const string Tooth = "RELIC.PAELS_TOOTH";
    internal static bool IsToothReturn(JsonObject offer) =>
        (string?)offer["kind"] == "grant" && (string?)offer["source"] == Tooth;

    // Older histories give the return a generic source but retain the occurrence stored at Pael.
    // Project only confirmed returns. Never change the original history or live checkpoint.
    internal static JsonObject? WithToothSources(JsonObject? records, Func<int, int, IEnumerable<string?>> removed)
    {
        if (records?["offers"] is not JsonArray offers) return records;
        JsonObject? projected = null;
        HashSet<string?>? stored = null;
        for (var i = 0; i < offers.Count; i++)
        {
            var offer = offers[i]!.AsObject();
            if ((string?)offer["kind"] == "ancient" && (string?)offer["source"] == "EVENT.PAEL" &&
                offer["at"] is JsonArray at && AcquiredItems(offer).Any(a =>
                    (string?)offer["items"]![a.Position]!["value"]?["relic"]?["id"] == Tooth))
                stored = removed((int)at[0]!, (int)at[1]!).ToHashSet();
            if (stored == null || (string?)offer["kind"] != "grant" || (string?)offer["source"] != "CardPileCmd.Add" ||
                (string?)offer["items"]?[0]?["entry"] is not { } address || !stored.Remove(address)) continue;
            projected ??= records.DeepClone().AsObject();
            projected["offers"]![i]!["source"] = Tooth;
        }
        return projected ?? records;
    }

    // Reconstructing a special reward at victory loses its power source. The only other
    // special card reward is Lantern Key, a Quest card Hopper cannot steal.
    internal static bool IsReturnedCard(JsonObject offer) => (string?)offer["source"] == "POWER.SWIPE_POWER" ||
        (string?)offer["source"] == "SpecialCardReward.OnSelect" &&
        (string?)offer["items"]?[0]?["value"]?["id"] is { } id && id != "CARD.LANTERN_KEY";

    internal const string HopperEscape = "Thieving Hopper escaped — no combat gold dropped";

    internal static bool HopperEscaped(JsonObject[] offers, bool stolen, bool won, bool complete)
    {
        if (offers.Any(IsReturnedCard)) return false;
        var rewards = offers.Where(o => (string?)o["kind"] == "reward");
        var postCombat = rewards.Any(o => (string?)o["source"] is "CardReward.OnSelect" or "MODIFIER.VINTAGE");
        // Swipe clears the theft on death, even if the player leaves the return unclaimed.
        if (stolen) return won || postCombat;
        // With no eligible card to steal, only a recorded reward set can establish the
        // missing combat gold. A victory reload can strip the source from Royalties,
        // but only the fixed extra gets a history address. Midas replaces both kinds.
        static bool CouldBeCombatGold(JsonObject offer) => (string?)offer["items"]?[0]?["type"] == "gold" &&
            (string?)offer["source"] switch
            {
                "POWER.ROYALTIES_POWER" or "RELIC.AMETHYST_AUBERGINE" => false,
                "GoldReward.OnSelect" => (string?)offer["address"] is not { } address ||
                    !address.StartsWith("[\"history\",\"reward\",\"GoldReward.OnSelect\",", StringComparison.Ordinal),
                _ => true
            };
        return complete && postCombat && !rewards.Any(CouldBeCombatGold);
    }

    internal static JsonObject? PotionDropReward(JsonObject[] offers, JsonArray check)
    {
        if (!(bool)check[2]!) return null;
        // After a victory reload, Punch Off's extra potion can lose its event source.
        // The order of equal-priority rewards does not identify the combat drop.
        var candidates = offers.Where(o => (string?)o["kind"] == "reward" &&
            (string?)o["source"] == "PotionReward.OnSelect" && JsonNode.DeepEquals(o["at"], check[0])).ToArray();
        return candidates is [var reward] ? reward : null;
    }

    internal static bool IsCandy(JsonObject offer, JsonNode item)
    {
        if ((bool?)item["lasting_candy"] == true) return true;
        // Older combat rewards identify the added Power by its generation address.
        return (string?)offer["source"] == "CardReward.OnSelect" && offer["items"] is JsonArray { Count: > 1 } &&
            (string?)offer["address"] is { } reward && reward.StartsWith("[\"card triple\",", StringComparison.Ordinal) &&
            (string?)item["entry"] is { } entry && (entry.StartsWith("[\"card identity\",\"Power\",", StringComparison.Ordinal) ||
                entry.StartsWith("[\"card identity\",\"Rug Power\",", StringComparison.Ordinal));
    }

    internal readonly record struct ItemOutcome(string State, int? AcquisitionOrder, int? Paid)
    {
        internal bool Taken => AcquisitionOrder.HasValue;
        internal string Caption => State == "combat_reward" ? "Combat reward" : State;
    }

    internal static bool IsRestock(JsonObject offer) => offer["parent"]?["item"] != null;

    internal static bool IsStock(JsonObject offer) =>
        (string?)offer["kind"] is "shop_removal" or "fake_merchant" ||
        (string?)offer["kind"] == "shop" && offer["items"]!.AsArray().Any(i => i?["slot"] != null);

    internal static ItemOutcome ForItem(JsonObject offer, int index)
    {
        var stock = IsStock(offer);
        var action = (offer["actions"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(a => !(stock && (string?)a["result"] == "failed") && a["items"]!.AsArray().Any(i => (int)i! == index))
            .MaxBy(a => (int)a["order"]!);
        if (action == null)
        {
            var state = (string?)offer["state"];
            return new(stock ? "stock" : state == "closed" ? "skipped" : state ?? "unresolved", null, null);
        }

        var result = (string)action["result"]!;
        int? acquired = Acquired(result) ? (int)action["order"]! : null;
        return new(result, acquired, (int?)action["paid"]);
    }

    internal static bool Acquired(string? result) => result is "success" or "bought" or "combat_reward";

    internal static bool RefusedPotion(JsonObject offer, IEnumerable<JsonObject> visit, JsonArray? choices, bool shop, bool complete)
    {
        if ((string?)offer["kind"] != "reward" || (string?)offer["items"]?[0]?["type"] != "potion") return false;
        var outcome = ForItem(offer, 0);
        if (outcome.Taken) return false;
        if (outcome.State == "skipped" && offer["actions"] is JsonArray { Count: > 0 }) return true;
        if (choices == null) return false;

        // Older histories combine native refusals with unsold stock. Count each
        // remaining slot once, including restocks but not their sold predecessors.
        var id = (string)offer["items"]![0]!["value"]!["id"]!;
        var stock = visit.Where(IsStock).ToArray();
        var unsold = 0;
        if (shop)
        {
            var shelves = stock.Where(o => (string?)o["kind"] == "shop").ToArray();
            if (!complete || shelves.Any(o => (string?)o["state"] != "closed") ||
                shelves.Where(o => !IsRestock(o)).ToArray() is not [var initial] ||
                initial["items"]!.AsArray().Count(i => (string?)i?["type"] == "potion") != 3) return false;
            unsold = shelves.Sum(s => s["items"]!.AsArray().Where((item, i) =>
                (string?)item!["type"] == "potion" && (string?)item["value"]!["id"] == id && !ForItem(s, i).Taken).Count());
        }
        else if (stock.Length != 0) return false;

        // A full belt can leave a failed attempt before the refusal. Native
        // choices identify the type, so they must cover every untaken copy.
        var untaken = visit.Where(o => (string?)o["kind"] == "reward" && (string?)o["items"]?[0]?["type"] == "potion" &&
            (string?)o["items"]![0]!["value"]!["id"] == id && !ForItem(o, 0).Taken).ToArray();
        return untaken.All(o => (string?)o["state"] == "closed") && untaken.Length + unsold ==
            choices.Count(c => (string?)c!["choice"] == id && (bool?)c["was_picked"] == false);
    }

    // Older runs could end inside AfterObtained. Recover only the pickup, never
    // the subsequent effects. All views share this copy and leave the save alone.
    internal static JsonObject? WithEventPickup(JsonObject history, JsonObject? records)
    {
        if (records?["offers"] is not JsonArray offers || history["map_point_history"] is not JsonArray acts ||
            acts.LastOrDefault() is not JsonArray points || points.LastOrDefault() is not JsonObject point ||
            point["rooms"] is not (JsonArray and [JsonObject room]) || (string?)room["room_type"] != "event" ||
            (string?)room["model_id"] is not { } source ||
            point["player_stats"]?[0]?["relic_choices"] is not (JsonArray and [JsonObject choice]) ||
            (bool?)choice["was_picked"] != true || (string?)choice["choice"] is not { } picked) return records;

        var ancient = (string?)point["map_point_type"] == "ancient";
        var visit = AtPoint(records, acts.Count - 1, points.Count - 1);
        // A relic can open its own card picker before the old recorder finishes the parent.
        if (visit is not [var offer, ..] || (string?)offer["kind"] != (ancient ? "ancient" : "grant") ||
            (int?)offer["at"]![2] != 0 || (string?)offer["source"] != source ||
            (string?)offer["state"] != "unresolved" || offer["actions"] is not JsonArray { Count: 0 } ||
            offer["items"] is not JsonArray items) return records;
        if (!ancient && (visit.Length != 1 || items.Count != 1 || items[0]?["entry"] != null)) return records;
        var matches = items.Where(item => ancient
            ? (string?)item?["type"] == "option" && (string?)item["value"]?["relic"]?["id"] == picked
            : (string?)item?["type"] == "relic" && (string?)item["value"]?["id"] == picked).ToArray();
        if (matches is not [var acquired] || visit.Skip(1).Any(child =>
            (string?)child["source"] != picked || (string?)child["kind"] is not ("reward" or "grant") ||
            child["items"]!.AsArray().Any(i => (string?)i?["type"] != "card"))) return records;

        var projected = records.DeepClone().AsObject();
        var copy = projected["offers"]![offers.IndexOf(offer)]!;
        var order = offers.Take(offers.IndexOf(offer)).SelectMany(o => o!["actions"]!.AsArray())
            .Select(a => (int)a!["order"]! + 1).DefaultIfEmpty().Max();
        copy["state"] = "closed";
        copy["actions"]!.AsArray().Add(new JsonObject
        { ["order"] = order, ["items"] = new JsonArray(items.IndexOf(acquired)), ["result"] = "success" });
        return projected;
    }

    // Same latest non-failed stock action as ForItem, read in bulk for the inventory index.
    internal static IEnumerable<(int Position, int Order)> AcquiredItems(JsonObject offer)
    {
        if (offer["actions"] is not JsonArray { Count: > 0 } actions) yield break;
        var latest = new (int? Order, bool Taken)[offer["items"]!.AsArray().Count];
        foreach (var action in actions.OfType<JsonObject>())
        {
            var result = (string?)action["result"];
            if (result == "failed" && IsStock(offer)) continue;
            var order = (int)action["order"]!;
            var taken = Acquired(result);
            foreach (var item in action["items"]!.AsArray())
            {
                int position = (int)item!;
                if ((uint)position < latest.Length && (latest[position].Order == null || order > latest[position].Order))
                    latest[position] = (order, taken);
            }
        }
        for (int position = 0; position < latest.Length; position++)
            if (latest[position] is (int order, true)) yield return (position, order);
    }
}
