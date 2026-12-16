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
            if (RewardAddress.Purpose(key, draw: false) != "gold reward") continue;
            var parts = JsonNode.Parse(key)!;
            var category = (string?)parts[1] switch
            {
                "normal" => Comparison("Normal fight"),
                "elite" => Comparison("Elite"),
                _ => null
            };
            if (category != null)
                lines.Add(Comparison("{0} · Reward {1} · {2} gold", category, Number((long)parts[2]!), offer["items"]![0]!["value"]!));
        }
        if (lines.Count > 0)
            WithRoomTip(owner, () => new HoverTip(TipTitle([Comparison("Base gold")]), string.Join("\n", lines)));
    }

    private static void BindItemTip(Control owner, JsonNode item, string title, bool taken)
    {
        var potion = (string?)item["type"] == "potion";
        if (item["entry"] is not JsonValue entry || !entry.TryGetValue<string>(out var address) ||
            RewardAddress.Purpose(address, draw: true) != (potion ? "potion identity" : "relic identity")) return;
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
        if (pool == null || rarity == null) return;
        WithRoomTip(owner, () => new HoverTip(TipTitle([title]),
            pool + "\n" + Comparison(potion ? "{0} · Potion {1}" : "{0} · Relic {1}", rarity, Number((long)parts[3]!))), taken);
    }
}
