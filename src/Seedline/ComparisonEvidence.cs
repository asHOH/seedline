using System.Text.Json.Nodes;

namespace Seedline;

// History and Continue share the core record validator. These optional fields are
// required only by comparison readers. An omitted field can have a legacy fallback.
internal static class ComparisonEvidence
{
    private static bool Name(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text);

    internal static bool OptionalName(JsonObject row, string key) =>
        !row.TryGetPropertyValue(key, out var node) || Name(node);

    internal static bool OptionalIndex(JsonObject row, string key) =>
        !row.TryGetPropertyValue(key, out var node) || node is JsonValue value && value.TryGetValue<int>(out var n) && n >= 0;

    private static bool Flag(JsonObject row, string key) =>
        !row.TryGetPropertyValue(key, out var node) || node is JsonValue value && value.TryGetValue<bool>(out var set) && set;

    private static bool Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out _);

    private static bool ValidModelId(JsonNode? node)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var id)) return false;
        var dot = id.IndexOf('.');
        return dot > 0 && dot < id.Length - 1 && id.LastIndexOf('.') == dot &&
            !id.AsSpan(0, dot).EndsWith("_MODEL", StringComparison.Ordinal);
    }

    internal static bool ReadableModel(JsonNode? node)
    {
        if (node is not JsonObject model || !ValidModelId(model["id"]) ||
            !OptionalIndex(model, "current_upgrade_level") || !OptionalIndex(model, "floor_added_to_deck")) return false;
        if (model["enchantment"] is { } enchantment &&
            (!ReadableModel(enchantment) || !((string)enchantment["id"]!).StartsWith("ENCHANTMENT.", StringComparison.Ordinal) ||
             enchantment.AsObject().TryGetPropertyValue("amount", out var amount) && !Integer(amount))) return false;
        if (model["props"] == null) return true;
        if (model["props"] is not JsonObject props) return false;
        static bool Card(JsonNode? card) => ReadableModel(card) && ((string)card!["id"]!).StartsWith("CARD.", StringComparison.Ordinal);
        bool Properties(string key, Func<JsonNode?, bool> valid) => props[key] == null ||
            props[key] is JsonArray rows && rows.All(p => p is JsonObject row && Name(row["name"]) && valid(row["value"]));
        return Properties("ints", Integer) &&
            Properties("bools", n => n is JsonValue v && v.TryGetValue<bool>(out _)) &&
            Properties("strings", n => n is JsonValue v && v.TryGetValue<string>(out _)) &&
            Properties("int_arrays", n => n is JsonArray values && values.All(Integer)) &&
            Properties("model_ids", ValidModelId) &&
            Properties("cards", Card) &&
            Properties("card_arrays", n => n is JsonArray cards && cards.All(Card));
    }

    internal static bool ReadableAlternatives(JsonObject offer) =>
        !offer.TryGetPropertyValue("alternatives", out var node) || node is JsonArray options && options.All(Name);

    internal static string? FirstType(JsonObject offer) => offer["items"] is JsonArray { Count: > 0 } items
        ? (string?)items[0]?["type"] : null;

    internal static bool EmptyPicker(JsonObject offer) => offer["items"] is JsonArray { Count: 0 } &&
        (string?)offer["kind"] == "reward" && ((string?)offer["source"] == "CardReward.OnSelect" ||
            offer["address"] is JsonValue key && key.TryGetValue<string>(out var address) &&
            RewardAddress.ReadPurpose(address, draw: false) is "card triple" or "card offer");

    internal static bool ReadableOffer(JsonObject offer) => ReadableContents(offer) &&
        ((string?)offer["kind"] != "reward" || FirstType(offer) != "card" || ReadableAlternatives(offer));

    // Continue already checks item values, actions and their indices. Check the
    // extra fields used by this kind of offer, including models shown in previews.
    internal static bool ReadableContents(JsonObject offer)
    {
        if (offer["items"] is not JsonArray items || EmptyPicker(offer)) return false;
        var kind = (string?)offer["kind"];
        var shop = kind is "shop" or "fake_merchant" or "shop_removal";
        if (shop && offer["parent"] is JsonObject parent && parent.TryGetPropertyValue("item", out var slot) &&
            (slot is not JsonValue number || !number.TryGetValue<int>(out var index) ||
             offer.Parent?[(int)parent["offer"]!]?["items"] is not JsonArray previous || (uint)index >= previous.Count)) return false;
        var first = FirstType(offer);
        if (first == "gold") return kind is "reward" or "grant" && items.Count == 1;
        if (items.Count == 1 && kind is "reward" or "grant" or "transform" &&
            !RewardAddress.TryReadDraw(items[0]!.AsObject(), out _)) return false;
        if (offer["actions"] is JsonArray actions && actions.OfType<JsonObject>().Any(a =>
            shop ? !OptionalIndex(a, "paid") : first == "card" && !OptionalName(a, "alternative"))) return false;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i]!.AsObject();
            var type = (string?)item["type"];
            if (shop && (!OptionalIndex(item, "slot") || !OptionalIndex(item, "initial_price"))) return false;
            if (kind == "reward" && type != first) return false;
            if (kind is "transform" or "trade")
            {
                var original = item["original"];
                var trade = kind == "trade";
                if (type != (trade ? "relic" : "card") || !ReadableModel(original) ||
                    !((string)original!["id"]!).StartsWith(trade ? "RELIC." : "CARD.", StringComparison.Ordinal)) return false;
            }
            if (type == "card" && kind == "reward" && (!Flag(item, "lasting_candy") ||
                items.Count > 1 && !OptionalName(item, "entry"))) return false;
            if (type == "potion" && kind == "grant" && !Flag(item, "in_combat")) return false;
            if (type == "removal" && (!shop || item["value"] == null && RunComparisonOffer.ForItem(offer, i).Taken)) return false;
            if (type == "option" && (kind is not ("shop" or "ancient") || item["slot"] != null)) return false;
            var value = type == "option" ? item["value"]?["relic"] : item["value"];
            if (value != null && !ReadableModel(value)) return false;
        }
        return true;
    }
}
