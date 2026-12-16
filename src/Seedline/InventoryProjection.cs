using System.Text.Json.Nodes;

namespace Seedline;

internal static class InventoryProjection
{
    internal static Action<JsonObject>? CaptureCard { private get; set; }

    // Only call on detached serialized inventory items. Cards held by relics have occurrence metadata too.
    internal static JsonObject Clean(JsonObject item)
    {
        CaptureCard?.Invoke(item);
        if (item["enchantment"] is JsonObject enchantment) Clean(enchantment);
        if (item["props"] is not JsonObject props) return item;
        if (props["cards"] is JsonArray cards)
            foreach (var property in cards) Clean(property!["value"]!.AsObject());
        if (props["card_arrays"] is JsonArray groups)
            foreach (var property in groups)
                foreach (var card in property!["value"]!.AsArray()) Clean(card!.AsObject());
        if (props["strings"] is JsonArray strings)
        {
            for (var i = strings.Count - 1; i >= 0; i--)
                if ((string?)strings[i]?["name"] == CardOccurrences.SavedName) strings.RemoveAt(i);
            if (strings.Count == 0) props.Remove("strings");
        }
        if (props.Count == 0) item.Remove("props");
        return item;
    }
}
