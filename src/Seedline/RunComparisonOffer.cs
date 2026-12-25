using System.Text.Json.Nodes;

namespace Seedline;

// Interpret original records so room panels and cross-run lookups share offer identity.
internal static class RunComparisonOffer
{
    internal static JsonObject? RerollParent(JsonObject? offer, int? index = null)
    {
        if (offer?["parent"] == null || offer.Parent is not JsonArray offers ||
            RerollParent(offers, index ?? offers.IndexOf(offer)) is not int previous ||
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

    // Reconstructing a special reward at victory loses its power source. The only other
    // special card reward is Lantern Key, a Quest card Hopper cannot steal.
    internal static bool IsReturnedCard(JsonObject offer) => (string?)offer["source"] == "POWER.SWIPE_POWER" ||
        (string?)offer["source"] == "SpecialCardReward.OnSelect" && offer["items"] is JsonArray { Count: > 0 } items &&
        items[0]?["value"] is JsonObject card && (string?)card["id"] is { } id && id != "CARD.LANTERN_KEY";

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
        static bool CouldBeCombatGold(JsonObject offer) => ComparisonEvidence.FirstType(offer) == "gold" &&
            (string?)offer["source"] switch
            {
                "POWER.ROYALTIES_POWER" or "RELIC.AMETHYST_AUBERGINE" => false,
                "GoldReward.OnSelect" => (string?)offer["address"] is not { } address ||
                    !address.StartsWith("[\"history\",\"reward\",\"GoldReward.OnSelect\",", StringComparison.Ordinal),
                _ => true
            };
        return complete && postCombat && !rewards.Any(CouldBeCombatGold);
    }

    // Failed direct grants preview the next draw without consuming it.
    internal static bool PotionPreview(JsonObject offer) => (string?)offer["kind"] == "grant" &&
        ComparisonEvidence.FirstType(offer) == "potion" && !ForItem(offer, 0).Taken;

    internal static JsonObject? PotionDropReward(JsonObject[] offers, JsonArray check)
    {
        if (!(bool)check[2]!) return null;
        // After a victory reload, Punch Off's extra potion can lose its event source.
        // The order of equal-priority rewards does not identify the combat drop.
        var candidates = offers.Where(o => (string?)o["kind"] == "reward" &&
            (string?)o["source"] == "PotionReward.OnSelect" && JsonNode.DeepEquals(o["at"], check[0])).ToArray();
        return candidates is [var reward] && ComparisonEvidence.FirstType(reward) == "potion" ? reward : null;
    }

    internal static bool IsCandy(JsonObject offer, JsonNode item)
    {
        if ((string?)offer["kind"] != "reward" || (string?)item["type"] != "card") return false;
        if ((bool?)item["lasting_candy"] == true) return true;
        // Older combat rewards identify the added Power by its generation address.
        return (string?)offer["source"] == "CardReward.OnSelect" && offer["items"] is JsonArray { Count: > 1 } &&
            (string?)offer["address"] is { } reward && reward.StartsWith("[\"card triple\",", StringComparison.Ordinal) &&
            (string?)item["entry"] is { } entry && (entry.StartsWith("[\"card identity\",\"Power\",", StringComparison.Ordinal) ||
                entry.StartsWith("[\"card identity\",\"Rug Power\",", StringComparison.Ordinal));
    }

    internal static bool CombatPotion(JsonObject offer, JsonNode item) =>
        (string?)offer["kind"] == "grant" && (string?)item["type"] == "potion" && (bool?)item["in_combat"] == true;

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
        return new(result, acquired, action["paid"] is JsonValue value && value.TryGetValue<int>(out var paid) ? paid : null);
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
