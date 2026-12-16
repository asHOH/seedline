using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.HoverTips;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static bool IsCollectedGold(JsonObject offer) =>
        offer["items"] is JsonArray { Count: 1 } items && (string?)items[0]?["type"] == "gold" &&
        RunComparisonOffer.ForItem(offer, 0).Taken;

    // The floor total can include other gains and modifiers. Label only the recorded base rewards.
    private static void BindGoldTip(Control owner, IEnumerable<JsonObject> offers)
    {
        var lines = new List<string>();
        foreach (var offer in offers)
        {
            var key = (string)offer["address"]!;
            var purpose = RewardAddress.Purpose(key, draw: false);
            if (purpose is not ("gold reward" or "chest gold")) continue;
            var parts = JsonNode.Parse(key)!;
            var amount = offer["items"]![0]!["value"]!;
            if (purpose == "chest gold")
            {
                lines.Add(Comparison("{0} · {1} gold", ChestNumber(parts), amount));
                continue;
            }
            var category = (string?)parts[1] switch
            {
                "normal" => Comparison("Normal fight"),
                "elite" => Comparison("Elite"),
                _ => null
            };
            if (category != null)
                lines.Add(Comparison("{0} · Reward {1} · {2} gold", category, Number((long)parts[2]!), amount));
        }
        if (lines.Count > 0)
            WithRoomTip(owner, () => new HoverTip(TipTitle([Comparison("Base gold")]), string.Join("\n", lines)));
    }

    private static string ChestNumber(JsonNode parts) => Comparison("Chest {0}", Number((long)parts[1]!));

    private static void BindItemTip(Control owner, JsonNode item, string title, bool taken, string? offerAddress = null)
    {
        var chest = offerAddress != null && RewardAddress.Purpose(offerAddress, draw: false) == "chest"
            ? ChestNumber(JsonNode.Parse(offerAddress)!) : null;
        var draw = ItemDraw(item);
        if (draw == null && chest == null) return;
        var detail = chest == null ? draw! : draw == null ? chest : chest + " · " + draw;
        WithRoomTip(owner, () => new HoverTip(TipTitle([title]), detail), taken);
    }

    private static string? ItemDraw(JsonNode item)
    {
        var potion = (string?)item["type"] == "potion";
        if (item["entry"] is not JsonValue entry || !entry.TryGetValue<string>(out var address) ||
            RewardAddress.Purpose(address, draw: true) != (potion ? "potion identity" : "relic identity")) return null;
        var parts = JsonNode.Parse(address)!;
        var pool = (string?)parts[1] switch
        {
            "generic" => Comparison("Reward pool"),
            "shop" => Comparison("Shop pool"),
            "effects" when potion => Comparison("Potion effect pool"),
            "Courier" => Comparison("Courier pool"),
            _ => null
        };
        var rarity = (string?)parts[2] switch
        {
            "Common" or "Uncommon" or "Rare" => Comparison((string)parts[2]!),
            "Shop" when !potion => Comparison("Shop only"),
            _ => null
        };
        if (pool == null || rarity == null) return null;
        return pool + "\n" + Comparison(potion ? "{0} · Potion {1}" : "{0} · Relic {1}", rarity, Number((long)parts[3]!));
    }
}
