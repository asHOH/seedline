using System.Text.Json.Nodes;

namespace Seedline;

internal sealed record RoomSequenceStep(string Address, long Before, long After, string Action, string Detail, JsonArray? Cards = null)
{
    internal static RoomSequenceStep[] AtFloor(JsonObject? records, int floor)
    {
        if (records?["sequence_steps"] is not JsonArray rows) return [];
        var steps = new List<RoomSequenceStep>();
        var batches = records["potion_cards"] as JsonObject;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is JsonArray { Count: 6 } row && row[0] is JsonValue at && at.TryGetValue<int>(out var n) && n == floor &&
                row[1] is JsonValue key && key.TryGetValue<string>(out var address) &&
                row[2] is JsonValue from && from.TryGetValue<long>(out var before) && before >= 0 &&
                row[3] is JsonValue to && to.TryGetValue<long>(out var after) && after >= before &&
                row[4] is JsonValue verb && verb.TryGetValue<string>(out var action) &&
                row[5] is JsonValue info && info.TryGetValue<string>(out var detail))
                steps.Add(new(address, before, after, action, detail, batches?[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] as JsonArray));
        }
        return steps.ToArray();
    }

    internal static Dictionary<JsonObject, long> DishPositions(RoomSequenceStep[] steps, List<JsonObject> menus)
    {
        const string prefix = "ENDLESS_CONVEYOR.pages.ALL.options.";
        var key = RandomAddress.For("dish selection").Key;
        var accepted = steps.Where(s => s.Address == key && s.Action == "accept").ToArray();
        var positions = new Dictionary<JsonObject, long>();
        var next = 0;
        foreach (var menu in menus)
        {
            // The first option is the dish. A final unaffordable offer hides its identity.
            if (menu["options"]?[0] is not JsonValue option || !option.TryGetValue<string>(out var text) ||
                !text.StartsWith(prefix, StringComparison.Ordinal)) return [];
            var dish = text[prefix.Length..];
            if (dish == "LOCKED") break;
            if (dish == "SEAPUNK_SALAD") continue;
            if (next == accepted.Length || accepted[next].Detail != dish) return [];
            positions.Add(menu, accepted[next++].Before);
        }
        return positions;
    }

    // Native use and discard lists preserve order within each action, not across actions.
    internal static RoomSequenceStep?[] PotionActions(RoomSequenceStep[] steps, IEnumerable<string> types, string action)
    {
        var ids = types.ToArray();
        var result = new RoomSequenceStep?[ids.Length];
        if (steps.Length == 0) return result;
        foreach (var group in Enumerable.Range(0, ids.Length).GroupBy(i => ids[i]))
        {
            var key = PotionEffects.Counter(group.Key).Key;
            var matches = steps.Where(s => s.Address == key && s.Action == action).ToArray();
            if (matches.Length != group.Count()) continue;
            foreach (var (i, step) in group.Zip(matches)) result[i] = step;
        }
        return result;
    }

    // A floor-level skip or block has no offer ID. Never assign it by reward display order.
    internal static RoomSequenceStep? UnclaimedPotion(RoomSequenceStep[] steps, JsonObject[] offers, JsonObject offer)
    {
        if (steps.Length == 0 || (string?)offer["kind"] != "reward") return null;
        static string? Unclaimed(JsonObject o) => (string?)o["kind"] == "reward" &&
            o["items"] is JsonArray { Count: 1 } items && (string?)items[0]?["type"] == "potion" &&
            !RunComparisonOffer.ForItem(o, 0).Taken ? (string?)items[0]?["value"]?["id"] : null;

        if (Unclaimed(offer) is not { } id || !id.StartsWith("POTION.", StringComparison.Ordinal) ||
            offers.Count(o => Unclaimed(o) == id) != 1) return null;
        var key = PotionEffects.Counter(id["POTION.".Length..]).Key;
        var matches = steps.Where(s => s.Address == key && s.Action is "skip" or "blocked").ToArray();
        return matches is [var step] ? step : null;
    }
}
