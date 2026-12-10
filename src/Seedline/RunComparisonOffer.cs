using System.Text.Json.Nodes;

namespace Seedline;

// Read one item's recorded outcome, not the last action on the offer as a whole.
internal static class RunComparisonOffer
{
    internal static bool IsReturnedCard(JsonObject offer) => (string?)offer["source"] == "POWER.SWIPE_POWER";

    internal readonly record struct ItemOutcome(string State, int? AcquisitionOrder, int? Paid)
    {
        internal bool Taken => AcquisitionOrder.HasValue;
    }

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

    private static bool Acquired(string? result) => result is "success" or "bought" or "combat_reward";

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
