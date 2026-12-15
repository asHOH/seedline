using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

// One selected pair. Keys are the actual records used by the room panels, never display indices.
internal sealed class RewardCorrespondence
{
    internal sealed record Offer(JsonObject Record, int Act, int Point, int Index);
    internal enum Outcome { InsufficientEvidence, Match, UnexplainedDifference, ExplainedDifference }
    internal readonly record struct CardComparison(Outcome Result, Offer? EarlierReroll = null);
    internal sealed record Sequence(string Scope, string? Category);
    internal sealed record Position(Sequence Sequence, long Index);
    internal sealed record Draw(Offer Offer, JsonObject Item);
    internal sealed record Match<T>(T Other, bool SameOutcome);

    private readonly Recorded a, b;
    private readonly Dictionary<JsonObject, Match<Offer>> offers = [];
    private readonly Dictionary<JsonObject, Match<Draw>> draws = [];
    internal Match<Offer>? CardOffer(JsonObject offer) => offers.GetValueOrDefault(offer);
    internal Match<Draw>? Item(JsonObject item) => draws.GetValueOrDefault(item);

    internal RewardCorrespondence(JsonObject? left, JsonObject? right)
    {
        a = Index(left);
        b = Index(right);
        foreach (var (key, x) in a.Offers)
        {
            if (x == null || b.Offers.GetValueOrDefault(key) is not { } y) continue;
            var same = SameCards(x.Record, y.Record);
            offers[x.Record] = new(y, same);
            offers[y.Record] = new(x, same);
        }
        foreach (var (key, x) in a.Draws)
        {
            if (x == null || b.Draws.GetValueOrDefault(key) is not { } y) continue;
            var same = JsonNode.DeepEquals(x.Item["value"], y.Item["value"]);
            draws[x.Item] = new(y, same);
            draws[y.Item] = new(x, same);
        }
    }

    // The caller selects two offers (e.g. in corresponding rooms). This is independent
    // of whether both rooms have exit checkpoints and of what the player chose.
    internal CardComparison CompareCards(JsonObject? left, JsonObject? right)
    {
        if (a.Unique(left) is not { } x || b.Unique(right) is not { } y)
            return new(Outcome.InsufficientEvidence);
        if (SameCards(x.Record, y.Record)) return new(Outcome.Match);
        var reroll = EarlierReplacement(a, x, y) ?? EarlierReplacement(b, y, x);
        return reroll == null ? new(Outcome.UnexplainedDifference) : new(Outcome.ExplainedDifference, reroll);
    }

    private static bool SameCards(JsonObject x, JsonObject y)
    {
        var first = x["items"]!.AsArray();
        var second = y["items"]!.AsArray();
        return JsonNode.DeepEquals(x["bundles"], y["bundles"]) &&
            first.Count == second.Count && first.Zip(second).All(pair =>
                JsonNode.DeepEquals(pair.First!["value"], pair.Second!["value"]));
    }

    // Establish only a single skipped position. An ordinal gap alone proves no cause.
    private Offer? EarlierReplacement(Recorded run, Offer current, Offer other)
    {
        if (CardOffer(other.Record) is not { SameOutcome: true, Other: var replacement } ||
            replacement.Index >= current.Index || run.Rows is not { } rows ||
            RunComparisonOffer.RerollParent(rows, replacement.Index) is not int parent ||
            run.Unique(rows[parent] as JsonObject) is not { } original ||
            !JsonNode.DeepEquals(original.Record["at"], replacement.Record["at"]) ||
            CardOffer(original.Record) is not { Other: var baseline } || baseline.Index >= other.Index ||
            (string?)baseline.Record["state"] != "closed") return null;

        var before = SequencePosition(original.Record);
        var used = SequencePosition(replacement.Record);
        var now = SequencePosition(current.Record);
        var expected = SequencePosition(other.Record);
        return used != null && used == expected && before?.Sequence == used.Sequence && now?.Sequence == used.Sequence &&
            before.Index == used.Index - 1 && used.Index == now.Index - 1 ? replacement : null;
    }

    // A Rug replacement keeps the original draw's place. Keep its actual address for item matching.
    internal sealed record CardDraw(JsonArray Parts, bool Rug)
    {
        internal string Kind => (string)Parts[0]!;
        internal string Source => (string)Parts[1]!;
        internal long Index => (long)Parts[^1]!;

        internal Position? Group(JsonObject offer)
        {
            if (Kind is not ("card triple" or "card offer") || RunComparisonOffer.IsReturnedCard(offer) ||
                offer["address"] is not JsonValue key || !key.TryGetValue<string>(out var address)) return null;
            // Older Hefty Tablet histories saved the selected card's draw as a grant, without its siblings.
            if ((string?)offer["kind"] == "grant" && (string?)offer["source"] == "RELIC.HEFTY_TABLET" &&
                Kind == "card triple" && (string?)Parts[2] == "Rare" && address == Parts.ToJsonString())
                return new(new(Source, "Rare"), (long)Parts[3]!);
            if ((string?)offer["kind"] != "reward" || Purpose(address, draw: false) != Kind) return null;
            var group = JsonNode.Parse(address)!.AsArray();
            for (int i = 0; i < group.Count; i++)
                if (!JsonNode.DeepEquals(group[i], Parts[i])) return null;
            return new(new(Source, Kind == "card triple" ? (string)Parts[2]! : null), (long)group[^1]!);
        }
    }

    internal static CardDraw? ReadCardDraw(JsonNode? item)
    {
        if ((string?)item?["type"] != "card" || item["entry"] is not JsonValue entry ||
            !entry.TryGetValue<string>(out var address)) return null;
        var kind = Purpose(address, draw: true);
        var rug = kind == "Rug colorless identity";
        if (rug)
        {
            address = (string)JsonNode.Parse(address)![1]!;
            kind = Purpose(address, draw: true);
            if (kind is not ("card triple" or "card identity")) return null;
        }
        return kind is "card triple" or "card offer" or "card identity" or "event card" or "supplementary card"
            or "shop card" or "Courier card identity" or "permanent card identity"
            ? new(JsonNode.Parse(address)!.AsArray(), rug) : null;
    }

    // Only a position shared by every draw can explain a shift between whole offers.
    internal static Position? SequencePosition(JsonObject offer)
    {
        if ((string?)offer["kind"] != "reward" || offer["items"] is not JsonArray { Count: > 0 } items) return null;
        Position? position = null;
        foreach (var item in items)
        {
            if (ReadCardDraw(item)?.Group(offer) is not { } group || position != null && position != group) return null;
            position = group;
        }
        return position;
    }

    private sealed class Recorded
    {
        internal JsonArray? Rows;
        internal Offer? Unique(JsonObject? row) =>
            row?["address"] is JsonValue key && key.TryGetValue<string>(out var address) &&
            Offers.GetValueOrDefault(address) is { } found && ReferenceEquals(found.Record, row) ? found : null;

        internal readonly Dictionary<string, Offer?> Offers = [];
        internal readonly Dictionary<(string Type, string Entry), Draw?> Draws = [];
    }

    private static Recorded Index(JsonObject? records)
    {
        var index = new Recorded();
        if (!RunComparisonData.KnownSchema(records) || records?["offers"] is not JsonArray list) return index;
        index.Rows = list;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject row || RunComparisonOffer.IsReturnedCard(row) || row["items"] is not JsonArray { Count: > 0 } items ||
                row["at"] is not JsonArray { Count: 3 } at) continue;
            var offer = new Offer(row, (int)at[0]!, (int)at[1]!, i);
            if ((string?)row["kind"] is "reward" or "grant" && items.All(item => (string?)item?["type"] == "card" && item["value"]?["id"] != null) &&
                (string?)row["address"] is { } key && IsCardOffer(key, row, items))
            {
                // A second occurrence makes the whole key ambiguous in both directions.
                if (!index.Offers.TryAdd(key, offer)) index.Offers[key] = null;
            }
            foreach (var item in items.OfType<JsonObject>())
            {
                if ((string?)item["type"] is not ("card" or "relic" or "potion") ||
                    item["entry"] is not JsonValue entry || !entry.TryGetValue<string>(out var address) ||
                    Purpose(address, draw: true) == null) continue;
                var draw = ((string)item["type"]!, address);
                if (!index.Draws.TryAdd(draw, new(offer, item))) index.Draws[draw] = null;
            }
        }
        return index;
    }

    private static bool IsCardOffer(string key, JsonObject row, JsonArray items)
    {
        // The recorder supplies the pre-presentation address, even when cards are reordered.
        var purpose = Purpose(key, draw: false);
        if (purpose is "card triple" or "card offer") return true;
        if (purpose is "card occurrence" or "card copy" && (string?)row["kind"] != "grant") return false;
        return purpose is "card occurrence" or "card copy" or "card identity" or "event card" or "permanent card identity" &&
            items.Any(i => i?["entry"] is JsonValue entry && entry.TryGetValue<string>(out var address) && address == key);
    }

    // History validation only requires a nonempty offer address. Treat unrecognized data as absent.
    private static string? Purpose(string key, bool draw)
    {
        try
        {
            using var json = JsonDocument.Parse(key);
            var parts = json.RootElement;
            if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() < 2 ||
                parts[0].ValueKind != JsonValueKind.String) return null;
            var purpose = parts[0].GetString();
            int length = parts.GetArrayLength();
            bool Shape(int names, int ordinals)
            {
                if (length != 1 + names + ordinals) return false;
                for (int i = 1; i <= names; i++)
                    if (parts[i].ValueKind != JsonValueKind.String || string.IsNullOrEmpty(parts[i].GetString())) return false;
                for (int i = names + 1; i < length; i++)
                    if (parts[i].ValueKind != JsonValueKind.Number || !parts[i].TryGetInt64(out var n) || n < 0) return false;
                return true;
            }
            bool known = purpose switch
            {
                "card triple" => Shape(2, draw ? 2 : 1),
                "card offer" => Shape(1, draw ? 2 : 1),
                "card identity" => Shape(3, 1) || Shape(2, 1),
                "event card" => Shape(3, 1),
                "card occurrence" => Shape(1, 2),
                "card copy" => Shape(1, 2) || Shape(2, 2),
                "permanent card identity" or "supplementary card" => Shape(1, 1),
                "Rug colorless identity" => Shape(1, 0),
                "shop card" => Shape(0, 2),
                "relic identity" or "potion identity" or "Courier card identity" => Shape(2, 1),
                _ => false
            };
            return known ? purpose : null;
        }
        catch (JsonException) { return null; }
    }
}
