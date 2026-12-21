using System.Text.Json.Nodes;

namespace Seedline;

// Interpret original records so room panels and cross-run lookups share offer identity.
internal static class RunComparisonOffer
{
    internal static int? RerollParent(JsonArray offers, int index)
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

    // Reconstructing a special reward at victory loses its power source. The only other
    // special card reward is Lantern Key, a Quest card Hopper cannot steal.
    internal static bool IsReturnedCard(JsonObject offer) => (string?)offer["source"] == "POWER.SWIPE_POWER" ||
        (string?)offer["source"] == "SpecialCardReward.OnSelect" &&
        (string?)offer["items"]?[0]?["value"]?["id"] is { } id && id != "CARD.LANTERN_KEY";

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
