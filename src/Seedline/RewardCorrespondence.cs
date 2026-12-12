using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

// One selected pair. Keys are the actual records used by the room panels, never display indices.
internal sealed class RewardCorrespondence
{
    internal sealed record Offer(JsonObject Record, int Act, int Point);
    internal sealed record Draw(Offer Offer, JsonObject Item);
    internal sealed record Match<T>(T Other, bool SameOutcome);

    private readonly Dictionary<JsonObject, Match<Offer>> offers = [];
    private readonly Dictionary<JsonObject, Match<Draw>> draws = [];
    internal Match<Offer>? CardOffer(JsonObject offer) => offers.GetValueOrDefault(offer);
    internal Match<Draw>? Item(JsonObject item) => draws.GetValueOrDefault(item);

    internal RewardCorrespondence(JsonObject? left, JsonObject? right)
    {
        var a = Index(left);
        var b = Index(right);
        foreach (var (key, x) in a.Offers)
        {
            if (x == null || b.Offers.GetValueOrDefault(key) is not { } y) continue;
            // Compare the options as offered. Different picks or a reroll do not change this result.
            var first = x.Record["items"]!.AsArray();
            var second = y.Record["items"]!.AsArray();
            var same = JsonNode.DeepEquals(x.Record["bundles"], y.Record["bundles"]) &&
                first.Count == second.Count && first.Zip(second).All(pair =>
                    JsonNode.DeepEquals(pair.First!["value"], pair.Second!["value"]));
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

    private sealed class Recorded
    {
        internal readonly Dictionary<string, Offer?> Offers = [];
        internal readonly Dictionary<(string Type, string Entry), Draw?> Draws = [];
    }

    private static Recorded Index(JsonObject? records)
    {
        var index = new Recorded();
        if (!RunComparisonData.KnownSchema(records) || records?["offers"] is not JsonArray list) return index;
        foreach (var row in list.OfType<JsonObject>())
        {
            if (RunComparisonOffer.IsReturnedCard(row) || row["items"] is not JsonArray { Count: > 0 } items ||
                row["at"] is not JsonArray { Count: 3 } at) continue;
            var offer = new Offer(row, (int)at[0]!, (int)at[1]!);
            if ((string?)row["kind"] is "reward" or "grant" && items.All(i => (string?)i?["type"] == "card") &&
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
