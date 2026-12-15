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
    private static Control WithCardTip(Control owner, Func<HoverTip> tip) =>
        WithCardTip(owner, () => (tip(), null));

    private static Control WithCardTip(Control owner, Func<(HoverTip Tip, string[]? Names)> content,
        List<ShopCard>? shop = null)
    {
        owner.MouseFilter = Control.MouseFilterEnum.Pass;
        owner.MouseEntered += () =>
        {
            var (tip, names) = content();
            if (NHoverTipSet.CreateAndShow(owner, tip) is not { } set) return;
            // Keep the tip outside both panels where possible, even when the pair has been dragged.
            var rect = owner.GetGlobalRect();
            var rooms = owner.GetAncestorOfType<RoomDetailsBox>()!.GetGlobalRect();
            // Native alignment assumes a 360-unit flow, even when several names widen the tip.
            var flow = set.GetNode<VFlowContainer>("textHoverTipContainer");
            var panel = flow.GetChild<Control>(0);
            var rightSpace = owner.GetViewportRect().Size.X - rooms.End.X;
            var available = Math.Max(NHoverTipSet.hoverTipWidth, Math.Max(rooms.Position.X, rightSpace));
            if (names != null && (names.Length > 1 || shop != null))
                LayoutCardColumns(panel, available, names, shop);
            if (panel.Size.X > available)
            {
                panel.GetNode<Label>("%Title").AutowrapMode = TextServer.AutowrapMode.WordSmart;
                panel.GetNode<RichTextLabel>("%Description").AutowrapMode = TextServer.AutowrapMode.WordSmart;
                panel.ResetSize();
            }
            var width = Math.Max(NHoverTipSet.hoverTipWidth, panel.Size.X);
            flow.Size = new(width, panel.Size.Y + 5);
            var fitsLeft = rooms.Position.X >= width;
            var fitsRight = rightSpace >= width;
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

    // The native title is a plain label. Keep its full text and draw the names separately
    // so punctuation can recede and the two shop rows can share the same column widths.
    private static void LayoutCardColumns(Control panel, float available, string[] names, List<ShopCard>? shop)
    {
        var title = panel.GetNode<Label>("%Title");
        var body = panel.GetNode<RichTextLabel>("%Description").GetParent<VBoxContainer>();
        var remaining = available - (panel.GetCombinedMinimumSize().X - body.GetCombinedMinimumSize().X);
        title.Hide();
        var heading = title.GetParent<HBoxContainer>();
        heading.AddThemeConstantOverride("separation", 0);
        var rows = shop == null ? new[] { heading } : [heading, Row(0), Row(0)];
        foreach (var row in rows)
        {
            row.MouseFilter = Control.MouseFilterEnum.Ignore;
            if (row != heading) body.AddChild(row);
        }

        var columns = new List<Label[]>();
        var separator = Comparison(", ");
        var size = title.GetThemeFontSize("font_size");
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0)
            {
                var comma = Text(separator, 15, Muted);
                comma.VerticalAlignment = VerticalAlignment.Bottom;
                heading.AddChild(comma);
                var gap = comma.GetCombinedMinimumSize().X;
                remaining -= gap;
                foreach (var row in rows.Skip(1))
                    row.AddChild(new Control { CustomMinimumSize = new(gap, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
            }
            var name = Text(names[i], size, title.GetThemeColor("font_color"));
            name.AddThemeFontOverride("font", title.GetThemeFont("font"));
            Label[] cells = shop == null ? [name] : [name, Text(shop[i].Price ?? "—", 17, Gold),
                Text(shop[i].Status, 16, shop[i].Outcome.State == "bought" ? Gain : Muted)];
            for (var j = 0; j < cells.Length; j++)
            {
                cells[j].HorizontalAlignment = HorizontalAlignment.Center;
                rows[j].AddChild(cells[j]);
            }
            columns.Add(cells);
        }

        // Try a smaller heading before wrapping long names. Short columns keep their natural width.
        static float Width(Label[] cells) => cells.Max(cell => cell.GetCombinedMinimumSize().X);
        while (size > 17 && columns.Sum(Width) > remaining)
        {
            size--;
            foreach (var cells in columns) cells[0].AddThemeFontSizeOverride("font_size", size);
        }
        var count = names.Length;
        foreach (var cells in columns.OrderBy(Width))
        {
            var width = Math.Min(Width(cells), MathF.Floor(remaining / count--));
            foreach (var cell in cells)
            {
                if (cell.GetCombinedMinimumSize().X > width) cell.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                cell.CustomMinimumSize = new(width, 0);
            }
            remaining -= width;
        }
        panel.ResetSize();
    }

    private static string Number(long index) => $"[gold]{(ulong)index + 1}[/gold]";

    // Native HoverTip takes a LocString title. Keep the template constant and the names per tip.
    private static LocString CardNames(IEnumerable<string> names)
    {
        const string key = "SEEDLINE_ROOM_CARDS.title";
        var table = LocManager.Instance.GetTable("static_hover_tips");
        if (!table.HasEntry(key)) table.MergeWith(new() { [key] = "{CardNames}" });
        var title = table.GetLocString(key);
        title.Add("CardNames", string.Join(Comparison(", "), names));
        return title;
    }

    private static string SourceLine(string? name) =>
        name == null ? Comparison("Source not recorded.") : Comparison("Source: {0}", name);

    private static string RewardSource(JsonObject offer) => CardSource((string?)offer["source"]) ??
        new LocString("static_hover_tips", "CARD_REWARD.title").GetFormattedText();

    private static string PoolSequence(string sequence, string scope) =>
        scope.Contains('/') ? Comparison("{0} (all characters)", sequence) : sequence;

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
        return Comparison("{0} · Group {1}", PoolSequence(sequence, position.Sequence.Scope), Number(position.Index));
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
                    return (RewardTip(offer, items[slot], draws[slot], first.GetMeta("outcome").AsString()), null);

                var slots = Enumerable.Range(slot, count);
                var names = slots.Select(i => CardModel.FromSerializable(SavedCard(items[i])).Title).ToArray();
                var source = group.Sequence.Scope == "SCROLL_BOXES" ? ModelName("RELIC.SCROLL_BOXES") : RewardSource(offer);
                var replaced = slots.Where(i => draws[i]!.Rug).Select(i => names[i - slot]).ToArray();
                if (replaced.Length > 0)
                {
                    source += " · " + Comparison("Replaced by {0}", ModelName("RELIC.DINGY_RUG"));
                    if (replaced.Length < count) source += " · " + string.Join(Comparison(", "), replaced);
                }
                var note = Comparison("The same group can appear on different floors.");
                return (new HoverTip(CardNames(names), $"{SourceLine(source)}\n{description}\n[color=#{Muted.ToHtml(false)}]{note}[/color]")
                { ShouldOverrideTextOverflow = true }, names);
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
        var source = CardSource((string?)offer["source"]);
        var title = CardNames([card.Title]);
        if (RunComparisonOffer.IsReturnedCard(offer))
            return new(title, SourceLine(Comparison("Stolen card offered back")) + "\n" + Comparison(state));
        if ((string?)offer["kind"] == "transform" && item["original"] is { } original)
        {
            var before = original.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
            return new(title, SourceLine(source) + "\n" + Comparison("Transformed from {0}", CardModel.FromSerializable(before).Title));
        }

        if (draw != null && DrawDescription(offer, card, draw) is { } description)
        {
            source = draw.Source == "SCROLL_BOXES" ? ModelName("RELIC.SCROLL_BOXES") :
                RunComparisonOffer.IsCandy(offer, item) ? ModelName("RELIC.LASTING_CANDY") : RewardSource(offer);
            if (draw.Rug) source += " · " + Comparison("Replaced by {0}", ModelName("RELIC.DINGY_RUG"));
            return new(title, SourceLine(source) + "\n" + description);
        }
        if (card.Id.Entry == "LANTERN_KEY") source = Comparison("Quest card");
        return new(title, SourceLine(source) + "\n" + Comparison(state));
    }

    private static string? DrawDescription(JsonObject offer, CardModel card, RewardCorrespondence.CardDraw draw)
    {
        string Individual(string sequence) => Comparison("{0} · Card {1}", sequence, Number(draw.Index));
        if (draw.Kind == "card offer" && draw.Source == "SCROLL_BOXES")
            return Comparison("Bundle {0} · Card {1}", Number(draw.Index / 3), Number(draw.Index % 3));
        if (draw.Kind == "supplementary card" && draw.Index >= 3 && draw.Source == (string?)offer["address"])
            return Comparison("Extra card {0}", Number(draw.Index - 3));
        if (draw.Kind == "permanent card identity") return Individual(Comparison("Permanent cards"));
        if (draw.Kind is not ("card identity" or "event card")) return null;

        var rarity = card.Rarity.ToLocString().GetFormattedText();
        var type = card.Type.ToLocString().GetFormattedText();
        var category = Comparison("{0} {1}", rarity, type);
        if (draw.Kind == "event card") return Individual(category);
        switch (draw.Source)
        {
            case "extra Rare": return Individual(PoolSequence(Comparison("Extra Rares"), (string)draw.Parts[2]!));
            case "Rug Power": return Individual(Comparison("Colorless {0}", category));
            case "Power": return Individual(PoolSequence(category, (string)draw.Parts[2]!));
            case "colorless": return Individual(Comparison("Colorless {0}", rarity));
            case "other character":
                var character = ModelDb.AllCharacters.FirstOrDefault(c => c.CardPool.Id == card.Pool.Id);
                return Individual(character == null ? rarity : $"{character.Title.GetFormattedText()} · {rarity}");
            default: return null;
        }
    }

    private sealed record ShopCard(JsonNode Item, RunComparisonOffer.ItemOutcome Outcome, string Title)
    {
        public string Status => Outcome.State == "stock" ? Comparison("Not bought") : Comparison(Outcome.State);
        public string? Price => (Outcome.Paid ?? (int?)Item["initial_price"]) is int price ? Comparison("{0} gold", price) : null;
    }

    // The top row is split into three containers to line up with the accessories below.
    // Span their grid cells, including the gaps, without covering the rest of the lower shelf.
    private static void BindShopRow(GridContainer shelves, List<ShopCard> cards, params Control[] bands)
    {
        if (cards.Count == 0) return;
        var occupied = bands.Where(b => b.GetChildCount() > 0).ToArray();
        var owner = WithCardTip(new Control(), () =>
        {
            var first = RewardCorrespondence.ReadCardDraw(cards[0].Item);
            var source = first?.Kind == "shop card" ? Comparison("Shop {0}", Number((long)first.Parts[1]!)) : Comparison("Shop");
            var names = cards.Select(c => c.Title).ToArray();
            return (new HoverTip(CardNames(names), SourceLine(source)), names);
        }, cards);
        shelves.AddChild(owner, false, Node.InternalMode.Back);
        shelves.SortChildren += () =>
        {
            owner.Position = occupied[0].Position;
            owner.Size = occupied[^1].GetRect().End - owner.Position;
        };
    }

    private static HoverTip RestockTip(ShopCard stock)
    {
        var card = CardModel.FromSerializable(SavedCard(stock.Item));
        var draw = RewardCorrespondence.ReadCardDraw(stock.Item);
        var detail = draw?.Kind == "Courier card identity" ? Comparison("Restock · Card {0}", Number(draw.Index)) + "\n" +
            (draw.Source == "colorless" ? Comparison("Colorless {0}", card.Rarity.ToLocString().GetFormattedText()) :
                Comparison("{0} {1}", card.Rarity.ToLocString().GetFormattedText(), card.Type.ToLocString().GetFormattedText())) + "\n" : "";
        var purchase = stock.Price is { } price ? stock.Status + " · " + price : stock.Status;
        return new(CardNames([stock.Title]), SourceLine(ModelName("RELIC.THE_COURIER")) + "\n" + detail + purchase);
    }
}
