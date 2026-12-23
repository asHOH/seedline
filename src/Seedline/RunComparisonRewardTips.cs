using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.HoverTips;
using static Seedline.NoticeText;
using MatchKind = Seedline.RewardCorrespondence.MatchKind;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    internal sealed record RewardFloorLinks(RunComparisonPair Pair, RoomRun Left, RoomRun Right,
        Func<int, int, int, bool>? Visible = null);

    private readonly record struct RewardFloors(RewardFloorLinks? Links, int Side, int Floor)
    {
        internal string Group(JsonObject offer)
        {
            if (Links == null) return "";
            var rewards = Links.Pair.Rewards;
            var match = rewards.CardOffer(offer);
            return Row(match?.Other, match?.Kind, rewards.UniqueCardOffer(offer));
        }

        internal string Draw(JsonNode item)
        {
            if (Links == null) return "";
            var rewards = Links.Pair.Rewards;
            var match = rewards.Item(item.AsObject());
            return Row(match?.Other.Offer, match?.Kind, rewards.UniqueDraw(item.AsObject()));
        }

        private string Row(RewardCorrespondence.Offer? other, MatchKind? kind, bool unique)
        {
            if (!unique || Links == null) return "";
            var partner = Side == 0 ? Links.Right : Links.Left;
            var match = "-";
            var note = "";
            if (other != null && kind != MatchKind.Different && Links.Visible?.Invoke(1 - Side, other.Act, other.Point) != false)
            {
                match = partner.Floor(other.Act, other.Point).ToString();
                if (kind == MatchKind.CardVariant) note = " " + TipText(Comparison("(Options differ)"), Muted);
            }
            else if ((bool?)partner.Records?["complete"] != true || partner.Records["offers"] is not JsonArray)
                return "";
            var here = Floor.ToString();
            var (first, second) = Side == 0 ? (here, match) : (match, here);
            const string icon = "[img width=24]res://images/atlases/ui_atlas.sprites/top_bar/top_bar_floor.tres[/img]";
            var slash = $"[font_size={TipSeparatorSize}]{TipText(TipNameSeparator, Muted)}[/font_size]";
            return $"\n{icon} {TipText(first, Gold)}{slash}{TipText(second, Blue)}{note}";
        }
    }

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

    private static string? EffectDetail(RoomSequenceStep? step)
    {
        if (step == null) return null;
        var action = step.Action switch
        {
            "use" => "Used · Effect {0}",
            "skip" => "Skipped · Effect {0}",
            "blocked" => "Blocked · Effect {0}",
            _ => "Discarded or traded · Effect {0}"
        };
        var position = Comparison(action, Number(step.Before));
        return step.Detail switch
        {
            "advanced" when step.After - step.Before == 1 => position,
            "exempt" when step.After == step.Before => position + "\n" + Comparison("{0} kept this position.", ModelName("RELIC.CAULDRON")),
            _ => null
        };
    }

    private static void BindEffectTip(Control owner, string title, RoomSequenceStep? step)
    {
        if (EffectDetail(step) is not { } detail) return;
        owner.Name = "PotionEffect";
        WithRoomTip(owner, () =>
        {
            var text = detail;
            if (step is { Action: "use", Cards: { Count: 3 } cards })
                text += "\n" + string.Join(TipText(TipNameSeparator, Muted), cards.Select(card =>
                {
                    using var scope = HistoryCards.Enter(null, card);
                    var name = ModelName((string)card!["id"]!);
                    return TipText(name, (bool?)card["chosen"] == true ? Gain : Colors.White);
                }));
            return new HoverTip(TipTitle([title]), text);
        });
    }

    private static Control MissedPotion(JsonArray check)
    {
        var title = Comparison("Potion drop");
        var flask = Icon(SvgIcon("<path d='M10 4h12m-10 0v7a10 10 0 1 0 8 0V4 M13 17l6 6m0-6-6 6'/>", Muted),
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
            if (RewardAddress.Parse((string?)offer["address"], draw: false) is not
                { Purpose: "gold reward" or "chest gold" } address) continue;
            var parts = address.Parts;
            var amount = offer["items"]![0]!["value"]!;
            if (address.Purpose == "chest gold")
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
        string? potionDetail = null, long? shopVisit = null, RewardFloors floors = default)
    {
        var offer = RewardAddress.Parse(offerAddress, draw: false);
        var chest = offer is { Purpose: "chest" } source ? ChestNumber(source.Parts) : null;
        // Single-item rewards often use the same identity address for the offer and its draw.
        var entry = item["entry"] is JsonValue value && value.TryGetValue<string>(out var key) ? key : null;
        var identity = entry == offerAddress ? offer : RewardAddress.Parse(entry, draw: true);
        var draw = ItemDraw(identity, (string?)item["type"] == "potion", shopVisit);
        var detail = chest == null ? draw : draw == null ? chest : chest + " · " + draw;
        if (potionDetail != null) detail = detail == null ? potionDetail : potionDetail + "\n" + detail;
        if (detail == null) return;
        WithRoomTip(owner, () => new HoverTip(TipTitle([title]), detail + (draw == null ? "" : floors.Draw(item))), taken);
    }

    private static string? ItemDraw(RewardAddress? identity, bool potion, long? shopVisit)
    {
        if (identity is not { } draw || draw.Purpose != (potion ? "potion identity" : "relic identity")) return null;
        var parts = draw.Parts;
        // Only the exclusive slot draws once per visit. Wongos can also draw from ordinary shop stock.
        if (!potion && (string?)parts[1] == "shop" && (string?)parts[2] == "Shop" &&
            shopVisit is long visit && visit == (long)parts[3]!)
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
