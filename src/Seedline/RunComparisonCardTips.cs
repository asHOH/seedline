using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static Control WithCardTip(Control owner, Func<HoverTip> tip)
    {
        owner.MouseFilter = Control.MouseFilterEnum.Pass;
        owner.MouseEntered += () =>
        {
            if (NHoverTipSet.CreateAndShow(owner, tip()) is not { } set) return;
            // Keep the tip outside both panels where possible, even when the pair has been dragged.
            var rect = owner.GetGlobalRect();
            var rooms = owner.GetAncestorOfType<RoomDetailsBox>()!.GetGlobalRect();
            var fitsLeft = rooms.Position.X >= NHoverTipSet.hoverTipWidth;
            var fitsRight = owner.GetViewportRect().Size.X - rooms.End.X >= NHoverTipSet.hoverTipWidth;
            if (fitsLeft || fitsRight)
            {
                var left = fitsLeft && (!fitsRight || rect.GetCenter().X < rooms.GetCenter().X);
                var row = new Rect2(rooms.Position.X, rect.Position.Y, rooms.Size.X, rect.Size.Y);
                set.SetAlignment(row, left ? HoverTipAlignment.Left : HoverTipAlignment.Right);
            }
            else set.SetAlignment(owner, HoverTip.GetHoverTipAlignment(owner));
            set.SetFollowOwner();
        };
        owner.MouseExited += () => NHoverTipSet.Remove(owner);
        return owner;
    }

    private static string Number(long index) => $"[gold]{(ulong)index + 1}[/gold]";

    private static string? GroupDescription(RewardCorrespondence.Position position)
    {
        var sequence = position.Sequence.Category switch
        {
            "non-Rare" => Comparison("No Rares"),
            "rare-bearing" => Comparison("One Rare"),
            "Common" => Comparison("Common only"),
            "Uncommon" => Comparison("Uncommon only"),
            "Rare" => Comparison("Rare only"),
            null when position.Sequence.Scope == "SCROLL_BOXES" => ModelName("RELIC.SCROLL_BOXES"),
            _ => null
        };
        return sequence == null ? null : Comparison("{0} · Group {1}", sequence, Number(position.Index));
    }

    private static string? CardSource(string? source)
    {
        if (source?.Split('.') is not [var type, var id]) return null;
        var table = type switch { "RELIC" => "relics", "EVENT" => "events", "CARD" => "cards", _ => null };
        return table == null ? null : LocString.GetIfExists(table, id + ".title")?.GetFormattedText();
    }

    private static HoverTip RewardTip(SerializableCard saved, string state, JsonObject? offer, JsonNode? item)
    {
        var card = CardModel.FromSerializable(saved);
        var outcome = Comparison(state);
        if (offer == null || item == null)
            return new(card.TitleLocString, outcome + "\n" + Comparison("Source not recorded."));
        var source = CardSource((string?)offer["source"]);
        if (RunComparisonOffer.IsReturnedCard(offer))
            return new(card.TitleLocString, Comparison("Stolen card offered back") + " · " + outcome);
        if ((string?)offer["kind"] == "transform" && item["original"] is { } original)
        {
            var before = original.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
            return new(card.TitleLocString, Comparison("Transformed from {0}", CardModel.FromSerializable(before).Title)
                + (source == null ? "" : "\n" + source));
        }

        var draw = RewardCorrespondence.ReadCardDraw(item);
        if (draw != null && DrawDescription(offer, item, card, draw, source) is { } description)
        {
            if (draw.Rug) description += "\n" + Comparison("Replaced by {0}", ModelName("RELIC.DINGY_RUG"));
            return new(new LocString("static_hover_tips", "CARD_REWARD.title"), description);
        }
        if (card.Id.Entry == "LANTERN_KEY") source = Comparison("Quest card");
        return new(card.TitleLocString, (source ?? Comparison("Source not recorded.")) + "\n" + outcome);
    }

    private static string? DrawDescription(JsonObject offer, JsonNode item, CardModel card,
        RewardCorrespondence.CardDraw draw, string? source)
    {
        if (draw.Group(offer) is { } position && GroupDescription(position) is { } group)
            return group + "\n" + Comparison("The same group can appear on different floors.");

        string Individual(string sequence) => Comparison("{0} · Card {1}", sequence, Number(draw.Index));
        string FromSource(string detail) => source == null ? detail : source + "\n" + detail;
        if (draw.Kind == "card offer" && draw.Source == "SCROLL_BOXES")
            return ModelName("RELIC.SCROLL_BOXES") + "\n" + Comparison("Bundle {0} · Card {1}",
                Number(draw.Index / 3), Number(draw.Index % 3));
        if (draw.Kind == "supplementary card" && draw.Index >= 3 && draw.Source == (string?)offer["address"])
            return FromSource(Comparison("Extra card {0}", Number(draw.Index - 3)));
        if (draw.Kind == "permanent card identity") return FromSource(Individual(Comparison("Permanent cards")));
        if (draw.Kind is not ("card identity" or "event card")) return null;

        var rarity = card.Rarity.ToLocString().GetFormattedText();
        var type = card.Type.ToLocString().GetFormattedText();
        var category = Comparison("{0} {1}", rarity, type);
        if (draw.Kind == "event card") return FromSource(Individual(category));
        switch (draw.Source)
        {
            case "extra Rare": return Individual(Comparison("Extra Rares"));
            case "Rug Power":
            case "Power":
                if (draw.Source == "Rug Power") category = Comparison("Colorless {0}", category);
                if (RunComparisonOffer.IsCandy(offer, item))
                    return ModelName("RELIC.LASTING_CANDY") + "\n" + Individual(category);
                return FromSource(Individual(category));
            case "colorless": return FromSource(Individual(Comparison("Colorless {0}", rarity)));
            case "other character":
                var character = ModelDb.AllCharacters.FirstOrDefault(c => c.CardPool.Id == card.Pool.Id);
                return FromSource(Individual(character == null ? rarity : $"{character.Title.GetFormattedText()} · {rarity}"));
            default: return null;
        }
    }

    private static HoverTip ShopCardTip(JsonNode item, RunComparisonOffer.ItemOutcome outcome)
    {
        var saved = item["value"].Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
        var card = CardModel.FromSerializable(saved);
        var draw = RewardCorrespondence.ReadCardDraw(item);
        var location = draw?.Kind switch
        {
            "shop card" => Comparison("Shop {0} · Slot {1}", Number((long)draw.Parts[1]!), Number(draw.Index)),
            "Courier card identity" => Comparison("Restock · Card {0}", Number(draw.Index)) + "\n" +
                (draw.Source == "colorless" ? Comparison("Colorless {0}", card.Rarity.ToLocString().GetFormattedText()) :
                    Comparison("{0} {1}", card.Rarity.ToLocString().GetFormattedText(), card.Type.ToLocString().GetFormattedText())),
            _ => Comparison("Shop")
        };
        var status = outcome.State == "stock" ? Comparison("Not bought") : Comparison(outcome.State);
        var price = outcome.Paid ?? (int?)item["initial_price"];
        return new(card.TitleLocString, location + "\n" + status + (price == null ? "" : " · " + Comparison("{0} gold", price)));
    }
}
