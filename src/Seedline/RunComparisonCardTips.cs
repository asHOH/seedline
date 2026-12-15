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
        if (sequence == null) return null;
        var group = Comparison("{0} · Group {1}", sequence, Number(position.Index));
        if (position.Sequence.Scope.Contains('/')) group = Comparison("Multi-character pool") + "\n" + group;
        return group + "\n" + Comparison("The same group can appear on different floors.");
    }

    // Keep one native hover owner across adjacent cards from the same group.
    // Split the space between different draws at the midpoint, including Candy's extra card.
    private static void BindRewardTips(GridContainer grid, JsonObject offer, int[] indices)
    {
        var items = indices.Select(i => offer["items"]![i]!).ToArray();
        var draws = items.Select(RewardCorrespondence.ReadCardDraw).ToArray();
        var positions = draws.Select(d => d?.Group(offer)).ToArray();
        for (int start = 0, end; start < items.Length; start = end)
        {
            end = start + 1;
            if ((string?)items[start]["type"] != "card") continue;
            var group = positions[start];
            while (group != null && end < items.Length && end % grid.Columns != 0 && positions[end] == group) end++;

            var first = grid.GetChild<Control>(start);
            var last = grid.GetChild<Control>(end - 1);
            var previous = start % grid.Columns == 0 ? null : grid.GetChild<Control>(start - 1);
            var next = end == items.Length || end % grid.Columns == 0 ? null : grid.GetChild<Control>(end);
            var slot = start;
            var count = end - start;
            var owner = WithCardTip(new Control(), () =>
            {
                if (group == null || GroupDescription(group) is not { } description)
                    return RewardTip(offer, items[slot], draws[slot], first.GetMeta("outcome").AsString());

                var replaced = Enumerable.Range(slot, count).Where(i => draws[i]!.Rug).ToArray();
                if (replaced.Length > 0)
                {
                    description += "\n" + Comparison("Replaced by {0}", ModelName("RELIC.DINGY_RUG"));
                    if (replaced.Length < count)
                        description += " · " + string.Join(" / ", replaced.Select(i => CardModel.FromSerializable(SavedCard(items[i])).Title));
                }
                return new HoverTip(new LocString("static_hover_tips", "CARD_REWARD.title"), description);
            });
            grid.AddChild(owner, false, Node.InternalMode.Back);
            grid.SortChildren += () =>
            {
                var left = previous == null ? first.Position.X : (previous.GetRect().End.X + first.Position.X) / 2;
                var right = next == null ? last.GetRect().End.X : (last.GetRect().End.X + next.Position.X) / 2;
                owner.Position = new(left, first.Position.Y);
                owner.Size = new(right - left, first.Size.Y);
            };
        }
    }

    private static SerializableCard SavedCard(JsonNode item) =>
        item["value"].Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;

    private static string? CardSource(string? source)
    {
        if (source?.Split('.') is not [var type, var id]) return null;
        var table = type switch { "RELIC" => "relics", "EVENT" => "events", "CARD" => "cards", _ => null };
        return table == null ? null : LocString.GetIfExists(table, id + ".title")?.GetFormattedText();
    }

    private static HoverTip RewardTip(JsonObject offer, JsonNode item, RewardCorrespondence.CardDraw? draw, string state)
    {
        var card = CardModel.FromSerializable(SavedCard(item));
        var outcome = Comparison(state);
        var source = CardSource((string?)offer["source"]);
        if (RunComparisonOffer.IsReturnedCard(offer))
            return new(card.TitleLocString, Comparison("Stolen card offered back") + " · " + outcome);
        if ((string?)offer["kind"] == "transform" && item["original"] is { } original)
        {
            var before = original.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
            return new(card.TitleLocString, Comparison("Transformed from {0}", CardModel.FromSerializable(before).Title)
                + (source == null ? "" : "\n" + source));
        }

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
                if (((string?)draw.Parts[2])?.Contains('/') == true) category = Comparison("Multi-character pool") + "\n" + category;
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
        var card = CardModel.FromSerializable(SavedCard(item));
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
