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
        int? acquired = result is "success" or "bought" or "combat_reward" ? (int)action["order"]! : null;
        return new(result, acquired, (int?)action["paid"]);
    }
}
