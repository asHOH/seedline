using System.Text.Json.Nodes;

namespace Seedline;

internal static class RunComparisonInventory
{
    internal sealed record Slot(string Address, int? A, int? B);
    internal sealed record CardSlot(int[] A, int[] B);
    private sealed record Item(int Index, string Source, string? Entry, int Floor, int Position);
    private sealed record Acquisition(JsonObject Offer, JsonObject Item, int Position, int Floor, int Order);

    internal static CardSlot[] AlignCards(JsonObject a, JsonObject b)
    {
        // Resolve ambiguous stack matches in a stable run order, independent of the A/B selector.
        if (string.CompareOrdinal(a.ToJsonString(), b.ToJsonString()) > 0)
            return AlignCards(b, a).Select(s => new CardSlot(s.B, s.A)).ToArray();
        var atomic = Align(a, b, "card");
        var left = CardGroups(a); var right = CardGroups(b);
        var cardsA = a["players"]![0]!["deck"]!.AsArray();
        var cardsB = b["players"]![0]!["deck"]!.AsArray();
        int Shared(int x, int y) => atomic.Count(s => s.A is { } ai && s.B is { } bi && left[x].Contains(ai) && right[y].Contains(bi));
        var choices = left.Select((group, x) => Enumerable.Range(0, right.Length).Where(y => Shared(x, y) > 0)
            .OrderByDescending(y => CardVariant(cardsA[group[0]]) == CardVariant(cardsB[right[y][0]]))
            .ThenByDescending(y => Shared(x, y)).ThenBy(y => right[y][0]).ToArray()).ToArray();
        var partners = Enumerable.Repeat(-1, right.Length).ToArray();
        bool Match(int x, HashSet<int> seen)
        {
            // Prefer a free counterpart before rearranging an earlier match.
            foreach (var y in choices[x].OrderBy(y => partners[y] >= 0))
            {
                if (!seen.Add(y)) continue;
                if (partners[y] >= 0 && !Match(partners[y], seen)) continue;
                partners[y] = x; return true;
            }
            return false;
        }
        foreach (var x in Enumerable.Range(0, left.Length).OrderBy(x => choices[x].Length)) Match(x, []);
        var slots = left.Select((group, x) =>
        {
            var y = Array.IndexOf(partners, x);
            return new CardSlot(group, y < 0 ? [] : right[y]);
        }).Concat(right.Where((_, y) => partners[y] < 0).Select(group => new CardSlot([], group)));
        int Position(CardSlot slot) => Array.FindIndex(atomic, s => s.A is { } ai && slot.A.Contains(ai) || s.B is { } bi && slot.B.Contains(bi));
        return slots.OrderBy(Position).ToArray();
    }

    private static int[][] CardGroups(JsonObject history) => history["players"]![0]!["deck"]!.AsArray()
        .Select((card, i) => (Key: CardVariant(card), Index: i)).GroupBy(c => c.Key).Select(g => g.Select(c => c.Index).ToArray()).ToArray();

    private static string CardVariant(JsonNode? card)
    {
        var value = (JsonObject)card!.DeepClone();
        value.Remove("floor_added_to_deck");
        if (value["props"] is JsonObject props)
        {
            if (props["strings"] is JsonArray strings)
                foreach (var item in strings.Where(p => p?["name"]?.GetValue<string>() == "SeedlineOccurrence").ToArray()) strings.Remove(item);
            foreach (var key in props.Where(p => p.Value is JsonArray { Count: 0 }).Select(p => p.Key).ToArray()) props.Remove(key);
            if (props.Count == 0) value.Remove("props");
        }
        return value.ToJsonString();
    }

    internal static Slot[] Align(JsonObject a, JsonObject b, string type)
    {
        if (type == "relic") return AlignRelics(a, b);
        var left = Items(a, type, "A");
        var right = Items(b, type, "B");
        var groups = left.Concat(right).GroupBy(i => i.Source)
            .OrderBy(g => g.Min(i => i.Floor)).ThenBy(g => g.Min(i => i.Index)).ThenBy(g => g.Key, StringComparer.Ordinal);
        var slots = new List<Slot>();
        foreach (var group in groups)
        {
            var aa = left.Where(i => i.Source == group.Key).OrderBy(i => i.Position).ToList();
            var bb = right.Where(i => i.Source == group.Key).OrderBy(i => i.Position).ToList();
            // Multi-pick rewards retain exact entry matches before pairing different choices.
            var pairs = new List<(Item? A, Item? B)>();
            foreach (var item in aa.ToArray())
            {
                var match = bb.FirstOrDefault(i => item.Entry != null && i.Entry == item.Entry);
                if (match == null) continue;
                pairs.Add((item, match)); aa.Remove(item); bb.Remove(match);
            }
            for (var i = 0; i < Math.Max(aa.Count, bb.Count); i++)
                pairs.Add((aa.ElementAtOrDefault(i), bb.ElementAtOrDefault(i)));
            var ordered = pairs.OrderBy(p => Math.Min(p.A?.Position ?? int.MaxValue, p.B?.Position ?? int.MaxValue))
                .ThenBy(p => Math.Max(p.A?.Position ?? -1, p.B?.Position ?? -1));
            foreach (var pair in ordered) slots.Add(new(group.Key, pair.A?.Index, pair.B?.Index));
        }
        return slots.ToArray();
    }

    private static Slot[] AlignRelics(JsonObject a, JsonObject b)
    {
        // Keep tie-breaking stable when the selectors are exchanged.
        if (string.CompareOrdinal(a.ToJsonString(), b.ToJsonString()) > 0)
            return AlignRelics(b, a).Select(s => new Slot(s.Address, s.B, s.A)).ToArray();
        var left = Items(a, "relic", "A");
        var right = Items(b, "relic", "B");
        var matches = new int[left.Length + 1, right.Length + 1];
        for (var x = left.Length - 1; x >= 0; x--)
            for (var y = right.Length - 1; y >= 0; y--)
                matches[x, y] = left[x].Source == right[y].Source ? 1 + matches[x + 1, y + 1]
                    : Math.Max(matches[x + 1, y], matches[x, y + 1]);
        var slots = new List<Slot>();
        var i = 0; var j = 0;
        // Longest common source sequence: gaps may move, but neither inventory can reorder.
        while (i < left.Length || j < right.Length)
        {
            if (i < left.Length && j < right.Length && left[i].Source == right[j].Source)
                slots.Add(new(left[i].Source, left[i++].Index, right[j++].Index));
            else if (i < left.Length && (j == right.Length || matches[i + 1, j] >= matches[i, j + 1]))
                slots.Add(new(left[i].Source, left[i++].Index, null));
            else slots.Add(new(right[j].Source, null, right[j++].Index));
        }
        return slots.ToArray();
    }

    private static Item[] Items(JsonObject history, string type, string side)
    {
        var saved = history["players"]?[0]?[type == "card" ? "deck" : "relics"] as JsonArray ?? [];
        var offers = history["seedline_comparison"]?["offers"] as JsonArray ?? [];
        var acquisitions = new List<Acquisition>();
        foreach (var offer in offers.OfType<JsonObject>())
        {
            var entries = offer["items"] as JsonArray ?? [];
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] is not JsonObject item) continue;
                var action = (offer["actions"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(a => (a["items"] as JsonArray ?? []).Any(n => n?.GetValue<int>() == i))
                    .OrderBy(a => a["order"]!.GetValue<int>()).LastOrDefault();
                if (action?["result"]?.GetValue<string>() is not ("success" or "bought" or "combat_reward")) continue;
                if (item["type"]?.GetValue<string>() != type && !(type == "relic" && item["type"]?.GetValue<string>() == "option" && item["value"]?["relic"] != null)) continue;
                var at = offer["at"] as JsonArray;
                var floor = at == null ? 0 : (history["map_point_history"] as JsonArray ?? []).Take(at[0]!.GetValue<int>())
                    .OfType<JsonArray>().Sum(a => a.Count) + at[1]!.GetValue<int>() + 1;
                acquisitions.Add(new(offer, item, i, floor, action["order"]!.GetValue<int>()));
            }
        }
        var used = new HashSet<Acquisition>();
        return saved.Select((value, index) =>
        {
            var entry = type == "card" ? CardAddress(value) : null;
            var floor = value?["floor_added_to_deck"]?.GetValue<int>() ?? 0;
            var id = value?["id"]?.GetValue<string>();
            // Floors disambiguate acquisition records within this run, never correspondence between runs.
            var candidates = acquisitions.Where(a => !used.Contains(a) && (type == "card"
                ? entry != null && a.Item["entry"]?.GetValue<string>() == entry
                : (a.Item["value"]?["relic"] ?? a.Item["value"])?["id"]?.GetValue<string>() == id && (a.Floor == floor || a.Floor == 0 && floor <= 1)));
            var acquired = candidates.OrderByDescending(a => a.Item["type"]?.GetValue<string>() == type)
                .ThenByDescending(a => a.Order).FirstOrDefault();
            if (acquired != null)
            {
                used.Add(acquired);
                var source = acquired.Offer["address"]!.GetValue<string>();
                if (acquired.Offer["kind"]?.GetValue<string>() is "shop" or "fake_merchant" or "trade")
                    source = new JsonArray(source, acquired.Item["slot"]?.GetValue<int>() ?? acquired.Position).ToJsonString();
                return new Item(index, source, acquired.Item["entry"]?.GetValue<string>(), floor, acquired.Position);
            }
            // Starting cards have explicit occurrence addresses. Only verified character starters can bypass missing acquisition records.
            var fallback = entry ?? (type == "relic" && floor <= 1 && id == StartingRelic(history) && acquisitions.All(a =>
                (a.Item["value"]?["relic"] ?? a.Item["value"])?["id"]?.GetValue<string>() != id)
                ? new JsonArray("starting relic", id).ToJsonString() : new JsonArray("unrecorded", side, index).ToJsonString());
            return new Item(index, fallback, entry, floor, index);
        }).ToArray();
    }

    // CharacterModel.StartingRelics in the target build. Unknown/modded starters remain unmatched.
    private static string? StartingRelic(JsonObject history) => history["players"]?[0]?["character"]?.GetValue<string>() switch
    {
        "CHARACTER.IRONCLAD" => "RELIC.BURNING_BLOOD",
        "CHARACTER.SILENT" => "RELIC.RING_OF_THE_SNAKE",
        "CHARACTER.DEFECT" => "RELIC.CRACKED_CORE",
        "CHARACTER.NECROBINDER" => "RELIC.BOUND_PHYLACTERY",
        "CHARACTER.REGENT" => "RELIC.DIVINE_RIGHT",
        _ => null
    };

    private static string? CardAddress(JsonNode? card)
    {
        var json = (card?["props"]?["strings"] as JsonArray)?.FirstOrDefault(p => p?["name"]?.GetValue<string>() == "SeedlineOccurrence")?["value"]?.GetValue<string>();
        if (json == null) return null;
        try { return JsonNode.Parse(json)?["Address"]?.GetValue<string>(); }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
