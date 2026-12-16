using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.HoverTips;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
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
