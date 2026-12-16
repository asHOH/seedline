using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.HoverTips;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static IEnumerable<JsonArray> PotionChecks(JsonObject? records, int act, int point, int room)
    {
        if (records?["potion_drops"] is not JsonArray checks) yield break;
        foreach (var check in checks.OfType<JsonArray>())
        {
            var at = check[0]!;
            if ((int)at[0]! == act && (int)at[1]! == point && (int)at[2]! == room) yield return check;
        }
    }

    private static string PotionCheckDetail(JsonArray check) => check[1] is { } ordinal
        ? Comparison("Check {0} · {1}", Number((long)ordinal), Comparison((bool)check[2]! ? "Dropped" : "No drop"))
        : Comparison("Guaranteed drop");

    private static Control MissedPotion(JsonArray check)
    {
        var title = Comparison("Potion drop");
        var flask = RoomIcon(SvgIcon("<path d='M10 4h12m-10 0v7a10 10 0 1 0 8 0V4 M13 17l6 6m0-6-6 6'/>", Muted),
            $"{title} · {Comparison("No drop")}", RewardIconSize);
        flask.Name = "PotionDrop";
        return WithRoomTip(flask, () => new HoverTip(TipTitle([title]), PotionCheckDetail(check)));
    }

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

    private static void BindItemTip(Control owner, JsonNode item, string title, bool taken, string? offerAddress = null,
        string? drop = null)
    {
        var chest = offerAddress != null && RewardAddress.Purpose(offerAddress, draw: false) == "chest"
            ? ChestNumber(JsonNode.Parse(offerAddress)!) : null;
        var draw = ItemDraw(item, offerAddress);
        var detail = chest == null ? draw : draw == null ? chest : chest + " · " + draw;
        if (drop != null) detail = detail == null ? drop : drop + "\n" + detail;
        if (detail == null) return;
        WithRoomTip(owner, () => new HoverTip(TipTitle([title]), detail), taken);
    }

    private static long? ShopVisit(string? address) =>
        address != null && RewardAddress.Purpose(address, draw: false) == "shop" ? (long)JsonNode.Parse(address)![1]! : null;

    private static string? ItemDraw(JsonNode item, string? offerAddress)
    {
        var potion = (string?)item["type"] == "potion";
        if (item["entry"] is not JsonValue entry || !entry.TryGetValue<string>(out var address) ||
            RewardAddress.Purpose(address, draw: true) != (potion ? "potion identity" : "relic identity")) return null;
        var parts = JsonNode.Parse(address)!;
        // Only the exclusive slot draws once per visit. Wongos can also draw from ordinary shop stock.
        if (!potion && (string?)parts[1] == "shop" && (string?)parts[2] == "Shop" &&
            ShopVisit(offerAddress) is long visit && visit == (long)parts[3]!)
            return Comparison("Shop {0} · Exclusive relic", Number(visit));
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
