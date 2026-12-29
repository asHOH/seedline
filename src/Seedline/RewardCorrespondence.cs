using System.Text.Json.Nodes;

namespace Seedline;

// One selected pair. Keys are the actual records used by the room panels, never display indices.
internal sealed class RewardCorrespondence
{
    internal sealed record Offer(JsonObject Record, int Act, int Point);
    internal sealed record Sequence(string Scope, string? Category);
    internal sealed record Position(Sequence Sequence, long Index);
    internal sealed record Draw(Offer Offer, JsonObject Item);
    internal enum MatchKind { Different, CardVariant, Exact }
    internal sealed record Match<T>(T Other, MatchKind Kind);

    private readonly Recorded a, b;
    private readonly Dictionary<JsonObject, Match<Offer>> offers = [];
    private readonly Dictionary<JsonObject, Match<Draw>> draws = [];
    internal Match<Offer>? CardOffer(JsonObject offer) => offers.GetValueOrDefault(offer);
    internal bool UniqueCardOffer(JsonObject offer) => a.UniqueCardOffer(offer) || b.UniqueCardOffer(offer);
    internal Match<Draw>? Item(JsonObject item) => draws.GetValueOrDefault(item);
    internal bool UniqueDraw(JsonObject item) => a.UniqueDraw(item) || b.UniqueDraw(item);

    // A duplicate leaves its key in the index with no unique record. It cannot prove absence.
    internal bool UnpairedCardOffer(JsonObject offer)
    {
        var key = (string)offer["address"]!;
        if (!UniqueCardOffer(offer) || a.Offers.ContainsKey(key) == b.Offers.ContainsKey(key)) return false;
        // Legacy relic pickers can record only the selected draw, even a later slot.
        return !offer["items"]!.AsArray().OfType<JsonObject>().Any(item =>
            Item(item)?.Other.Offer.Record is { } other && (string?)other["kind"] == "grant" &&
            RunComparisonOffer.Picker((string?)other["source"]) == CardPickerKind.ImplicitSkip);
    }

    internal bool UnpairedDraw(JsonObject item)
    {
        var key = ((string)item["type"]!, (string)item["entry"]!);
        return UniqueDraw(item) && a.Draws.ContainsKey(key) != b.Draws.ContainsKey(key);
    }

    internal RewardCorrespondence(JsonObject? left, JsonObject? right)
    {
        a = Index(left);
        b = Index(right);
        foreach (var (key, x) in a.Offers)
        {
            if (x == null || b.Offers.GetValueOrDefault(key) is not { } y) continue;
            var kind = CompareOffer(x.Record, y.Record);
            offers[x.Record] = new(y, kind);
            offers[y.Record] = new(x, kind);
        }
        foreach (var (key, x) in a.Draws)
        {
            if (x == null || b.Draws.GetValueOrDefault(key) is not { } y) continue;
            var kind = CompareItem(x.Item, y.Item);
            draws[x.Item] = new(y, kind);
            draws[y.Item] = new(x, kind);
        }
    }

    private static MatchKind CompareOffer(JsonObject x, JsonObject y)
    {
        var first = x["items"]!.AsArray();
        var second = y["items"]!.AsArray();
        if (first.Count != second.Count || !JsonNode.DeepEquals(x["bundles"], y["bundles"])) return MatchKind.Different;
        var kind = MatchKind.Exact;
        for (var i = 0; i < first.Count; i++)
        {
            var item = CompareItem(first[i]!, second[i]!);
            if (item == MatchKind.Different) return item;
            if (item == MatchKind.CardVariant) kind = item;
        }
        return kind;
    }

    private static MatchKind CompareItem(JsonNode x, JsonNode y)
    {
        if (JsonNode.DeepEquals(x["value"], y["value"])) return MatchKind.Exact;
        if ((string?)x["type"] != "card") return MatchKind.Different;
        return JsonNode.DeepEquals(BaseCard(x["value"]!), BaseCard(y["value"]!)) ? MatchKind.CardVariant : MatchKind.Different;
    }

    internal static JsonObject BaseCard(JsonNode value)
    {
        var card = value.DeepClone().AsObject();
        card.Remove("current_upgrade_level");
        card.Remove("enchantment");
        return card;
    }

    // A Rug replacement keeps the original draw's place. Keep its actual address for item matching.
    internal sealed record CardDraw(JsonArray Parts, bool Rug)
    {
        internal string Kind => (string)Parts[0]!;
        internal string Source => (string)Parts[1]!;
        internal long Index => (long)Parts[^1]!;

        internal Position? Group(RewardAddress? offer)
        {
            if (offer is not { } parsed || parsed.Purpose != Kind) return null;
            var group = parsed.Parts;
            for (int i = 0; i < group.Count; i++)
                if (!JsonNode.DeepEquals(group[i], Parts[i])) return null;
            return new(new(Source, Kind == "card triple" ? (string)Parts[2]! : null), (long)Parts[^2]!);
        }
    }

    internal static RewardAddress? ReadCardGroup(JsonObject offer)
    {
        if (RunComparisonOffer.IsReturnedCard(offer) || offer["address"] is not JsonValue key ||
            !key.TryGetValue<string>(out var address)) return null;
        // Older Hefty Tablet histories saved the selected card's draw as a grant, without its siblings.
        if ((string?)offer["kind"] == "grant" && (string?)offer["source"] == "RELIC.HEFTY_TABLET")
            return RewardAddress.Parse(address, draw: true) is { Purpose: "card triple" } tablet &&
                (string)tablet.Parts[2]! == "Rare" && address == tablet.Parts.ToJsonString() ? tablet : null;
        return (string?)offer["kind"] == "reward" &&
            RewardAddress.Parse(address, draw: false) is { Purpose: "card triple" or "card offer" } group ? group : null;
    }

    internal static CardDraw? ReadCardDraw(JsonNode? item)
    {
        if ((string?)item?["type"] != "card" || item["entry"] is not JsonValue entry ||
            !entry.TryGetValue<string>(out var address)) return null;
        return ReadCardAddress(address);
    }

    internal static CardDraw? ReadCardAddress(string? address)
    {
        if (RewardAddress.Parse(address, draw: true) is not { } draw) return null;
        if (draw.Purpose == "Rug colorless identity")
        {
            var original = RewardAddress.Parse((string)draw.Parts[1]!, draw: true);
            return original is { Purpose: "card triple" or "card identity" } inner ? new(inner.Parts, true) : null;
        }
        return draw.Purpose is "card triple" or "card offer" or "card identity" or "event card" or "supplementary card"
            or "shop card" or "Courier card identity" or "permanent card identity"
            ? new(draw.Parts, false) : null;
    }

    private sealed class Recorded
    {
        internal readonly Dictionary<string, Offer?> Offers = [];
        internal readonly Dictionary<(string Type, string Entry), Draw?> Draws = [];
        internal bool UniqueCardOffer(JsonObject row) =>
            row["address"] is JsonValue key && key.TryGetValue<string>(out var address) &&
            ReferenceEquals(Offers.GetValueOrDefault(address)?.Record, row);
        internal bool UniqueDraw(JsonObject item) =>
            ReferenceEquals(Draws.GetValueOrDefault(((string)item["type"]!, (string)item["entry"]!))?.Item, item);
    }

    private static Recorded Index(JsonObject? records)
    {
        var index = new Recorded();
        if (!RunComparisonData.KnownSchema(records) || records?["offers"] is not JsonArray list) return index;
        foreach (var row in list.OfType<JsonObject>())
        {
            if (RunComparisonOffer.IsReturnedCard(row) || RunComparisonOffer.IsToothReturn(row) ||
                row["items"] is not JsonArray { Count: > 0 } items ||
                row["at"] is not JsonArray { Count: 3 } at) continue;
            var offer = new Offer(row, (int)at[0]!, (int)at[1]!);
            if ((string?)row["kind"] is "reward" or "grant" && items.All(item => (string?)item?["type"] == "card" && item["value"]?["id"] != null) &&
                (string?)row["address"] is { } key && IsCardOffer(key, row, items))
            {
                // A second occurrence makes the whole key ambiguous in both directions.
                if (!index.Offers.TryAdd(key, offer)) index.Offers[key] = null;
            }
            // A failed direct potion grant only previewed the next draw. That position is
            // still available to a subsequent reward, unlike an unclaimed offer.
            if ((string?)row["kind"] == "grant" && (string?)items[0]?["type"] == "potion" &&
                !RunComparisonOffer.ForItem(row, 0).Taken) continue;
            foreach (var item in items.OfType<JsonObject>())
            {
                if ((string?)item["type"] is not ("card" or "relic" or "potion") ||
                    item["entry"] is not JsonValue entry || !entry.TryGetValue<string>(out var address) ||
                    RewardAddress.ReadPurpose(address, draw: true) == null) continue;
                var draw = ((string)item["type"]!, address);
                if (!index.Draws.TryAdd(draw, new(offer, item))) index.Draws[draw] = null;
            }
        }
        return index;
    }

    private static bool IsCardOffer(string key, JsonObject row, JsonArray items)
    {
        // The recorder supplies the pre-presentation address, even when cards are reordered.
        var purpose = RewardAddress.ReadPurpose(key, draw: false);
        if (purpose is "card triple" or "card offer") return true;
        if (purpose is "card occurrence" or "card copy" && (string?)row["kind"] != "grant") return false;
        return purpose is "card occurrence" or "card copy" or "card identity" or "event card" or "permanent card identity" &&
            items.Any(i => i?["entry"] is JsonValue entry && entry.TryGetValue<string>(out var address) && address == key);
    }
}
