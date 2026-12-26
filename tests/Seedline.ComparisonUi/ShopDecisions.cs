using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using Seedline;

public static partial class Probe
{
    private static async Task CheckShopDecisions(Control screen)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        async Task Press(string name)
        {
            Click(At(name).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await Delay(.4);
        }
        await Press("DecisionTabRooms");
        async Task<Control> Visit(int index, string shot)
        {
            var list = (ScrollContainer)At("DecisionScrollRooms");
            var shops = Descendants(list).OfType<Control>().Where(c => c.Name == "ShopVisit").ToArray();
            Check(shops.Length == 3, "each shop visit appears once");
            var shop = shops[index];
            list.ScrollVertical += Mathf.RoundToInt(shop.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
            await Screenshot(shot);
            Check(list.GetGlobalRect().Encloses(shop.GetGlobalRect()), "the complete test shelf fits inside the viewport");
            var row = shop.GetParent().GetParent<PanelContainer>().GetGlobalRect();
            Check(shop.GlobalPosition.Y - row.Position.Y >= 10 && row.End.Y - shop.GetGlobalRect().End.Y >= 10,
                "each shop leaves space above its stock and below its last price or restock");
            return shop;
        }
        static PanelContainer Choice(Node node) =>
            (PanelContainer)(node.FindChild("DecisionCardFrame", true, false) ?? node.FindChild("ShopChoice", true, false))!;
        static StyleBoxFlat Outline(Node node) => (StyleBoxFlat)Choice(node).GetThemeStylebox("panel");
        static bool Picked(Node node, Color color) => Outline(node) is { BorderWidthLeft: > 0 } s && s.BorderColor == color;
        static Control[] Items(Node node) => Descendants(node).OfType<Control>().Where(c => c.Name == "ShopPrice")
            .Select(c => c.GetParent<Control>()).ToArray();
        static string? Card(Node node) => (node.FindChild("CardOption", true, false) as Label)?.Text;
        static string Title(string id) => RunComparisonScreen.DecisionName("CARD." + id);
        static bool Fits(Control item)
        {
            var frame = Choice(item).GetGlobalRect();
            return item.GetGlobalRect().Grow(1).Encloses(frame) &&
                item.FindChild("DecisionCardIcon", true, false) is TextureRect icon && frame.Encloses(icon.GetGlobalRect()) &&
                item.FindChild("CardOption", true, false) is Label title && title.Size.X > 0 && frame.Encloses(title.GetGlobalRect());
        }
        static string[] Prices(Node node) => node.FindChild("ShopPrice", true, false)!.GetChildren().OfType<Label>()
            .Select(l => l.Text).ToArray();
        static bool Verdict(Node shop, string mark, string kind) =>
            shop.FindChild(mark, true, false) is TextureRect t && t.AccessibilityName == NoticeText.Comparison(kind);
        static Control TipPanel() => Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
            .Single(t => t.IsVisibleInTree()).GetNode("textHoverTipContainer").GetChild<Control>(0);

        foreach (var swapped in new[] { false, true })
        {
            if (swapped)
            {
                await Press("SwapRuns");
                await WaitForComparison(screen);
            }
            var courier = swapped ? RightPick : LeftPick;
            var other = swapped ? LeftPick : RightPick;
            var middle = await Visit(1, swapped ? "shop-removal-left" : "shop-removal-right");
            var items = Items(middle);
            var strike = items.Single(i => Card(i) == Title("STRIKE_IRONCLAD"));
            var fee = strike.GetNode<Control>("ShopPrice");
            Check(items.Length == 14 && Picked(strike, other) && strike.FindChild("TrashMark", true, false) is TextureRect trash &&
                trash.Texture == ComparisonUi.Marks.Trash && trash.SelfModulate == ComparisonUi.Muted &&
                Prices(strike) is ["50"] && fee.GetChild<Label>(0).GetThemeColor("font_color") == Colors.White,
                "floors 20 and 21 share one removal slot with the buyer's outline and one common fee");
            var icons = Descendants(middle).OfType<PanelContainer>().Where(c => c.Name == "ShopChoice").ToArray();
            Check(icons.Length == 6 && icons.All(f => f.Size.X == f.Size.Y && f.Size.X > 0),
                "all three relics and potions have square frames");
            Move(fee.GetGlobalRect().GetCenter());
            await Delay(.3);
            var offered = NoticeText.Comparison("Offered for {0}", 50);
            var paid = offered + " · " + NoticeText.Comparison("Paid {0}", 50);
            Check(TipPanel().GetNode<RichTextLabel>("%Description").GetParsedText() ==
                (swapped ? $"{paid}\n{offered}" : $"{offered}\n{paid}"),
                "the combined fee explains which run paid and which only saw the offer");
            Move(new(20, 20));
            var shop = await Visit(2, swapped ? "shop-courier-right" : "shop-courier-left");
            var shelf = shop.FindChild("ShopShelves", true, false)!;
            var stock = Items(shelf);
            var restocks = shop.FindChild(swapped ? "ShopRestocksRight" : "ShopRestocksLeft", true, false)!;
            var revealed = Items(restocks);
            Check(stock.Length == 15 && stock.Count(i => Card(i) != null) == 9 &&
                Verdict(shop, "DecisionMark", "Offer") && Verdict(shop, "ShopPurchaseMark", "Partial"),
                "one full shelf with two removals and independent stock and purchase verdicts");
            var all = Items(shop);
            Check(!Descendants(shop).OfType<NCard>().Any() && all.Where(i => Card(i) != null).All(Fits),
                "initial, removed and restocked cards use fitted decision names and icons without card art");
            Check(all.Select(Outline).All(s => s.BorderWidthLeft == s.BorderWidthRight &&
                s.BorderWidthLeft == s.BorderWidthTop && s.BorderWidthLeft == s.BorderWidthBottom),
                "all purchases use a uniform stroke on all four sides");
            var badge = (TextureRect)restocks.FindChild("DecisionRelicIcon", true, false)!;
            var floor = (Label)shop.FindChild(swapped ? "DecisionFloorRight" : "DecisionFloorLeft", true, false)!;
            Check(badge.AccessibilityName == RunComparisonScreen.DecisionName("RELIC.THE_COURIER") &&
                Math.Abs(badge.GetGlobalRect().End.X - floor.GetGlobalRect().End.X) <= 1 &&
                !Descendants(restocks).OfType<Label>().Any(l => !revealed.Any(item => item.IsAncestorOf(l))),
                "only the Courier icon marks its run's floor column after swapping");
            Check(revealed.Select(Card).SequenceEqual(new[] { "ARMAMENTS", "TRUE_GRIT", "FLAME_BARRIER", "HEADBUTT" }.Select(Title)) &&
                revealed.Take(2).All(i => Picked(i, courier)) &&
                revealed.Skip(2).All(i => Outline(i).BorderWidthLeft == 0),
                "repeated and separate restocks stay in reveal order and only purchases have outlines");
            var clumsy = stock.Single(i => Card(i) == Title("CLUMSY"));
            var injury = stock.Single(i => Card(i) == Title("INJURY"));
            Check(Picked(clumsy, courier) && Picked(injury, other) &&
                Prices(clumsy) is ["40"] && Prices(injury) is ["75"] &&
                new[] { clumsy, injury }.All(c => c.FindChild("TrashMark", true, false) != null),
                "different removals retain their card, trash icon, price and buyer");
            var anger = stock.Single(i => Card(i) == Title("ANGER"));
            Check(Picked(anger, courier) && Prices(anger).SequenceEqual(swapped ? ["24", "19"] : new[] { "19", "24" }) &&
                Picked(stock.Single(i => Card(i) == Title("SHRUG_IT_OFF")), SharedPickOutline),
                "different prices follow the run order and a shared purchase has a silver outline");
            if (swapped) continue;
            Move(Choice(clumsy).GetGlobalRect().GetCenter());
            await Delay(.25);
            Check(Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NCard>().Single(c => c.IsVisibleInTree())
                .Model?.Id.Entry == "CLUMSY", "the muted removed card still previews its saved face");
            Click(Choice(revealed[1]).GetGlobalRect().GetCenter());
            await Delay(.4);
            var inspector = NGame.Instance!.GetInspectCardScreen();
            Check(inspector.IsVisibleInTree() && Descendants(inspector).OfType<NCard>().First(c => c.IsVisibleInTree())
                .Model?.Id.Entry == "TRUE_GRIT", "clicking a restock name opens that card in the native inspector");
            inspector.Close();
            await Delay(.5);
            var purchase = (Control)shop.FindChild("ShopPurchaseMark", true, false)!;
            Move(purchase.GetGlobalRect().GetCenter());
            await Screenshot("shop-purchases");
            var panel = TipPanel();
            var receipt = panel.GetNode<RichTextLabel>("%Description").GetParsedText();
            var order = new[] { "SHRUG_IT_OFF", "ARMAMENTS", "TRUE_GRIT", "ANGER", "CLUMSY" }
                .Select(id => receipt.IndexOf(Title(id), StringComparison.Ordinal)).ToArray();
            Check(order[0] >= 0 && order.SequenceEqual(order.Order()) && screen.GetGlobalRect().Encloses(panel.GetGlobalRect()),
                "the native purchase tip includes shared picks and restocks in order with removal last");
            string Paid(string id, int amount) => $"{Title(id)} ({amount})";
            Check(receipt.Contains(Paid("CLUMSY", 40)) && receipt.Contains(Paid("INJURY", 75)) &&
                receipt.Contains(Paid("SHRUG_IT_OFF", 20)) && receipt.Contains(Paid("SHRUG_IT_OFF", 25)),
                "both receipts show the shared purchase and each player's own removal fee");
            Move(new(20, 20));
        }
        await Press("DecisionFilter");
        Check(((Button)At("DecisionFilter")).ButtonPressed, "shop differences filter is active");
        var split = await Visit(0, "shop-different-stock-filtered");
        var splitItems = Items(split);
        Check(Verdict(split, "DecisionMark", "Offer") && Verdict(split, "ShopPurchaseMark", "Match") &&
            splitItems.Length == 15 && splitItems.Count(i => Picked(i, SharedPickOutline)) == 2,
            "filtering keeps the two versions of an unsold relic and the matching purchase check together");
        Check(splitItems.All(i => OpacityWithin(Descendants(Choice(i)).OfType<TextureRect>().First(), i) ==
                (Picked(i, SharedPickOutline) ? 1f : .6f)),
            "both purchases stay opaque while unsold stock and the unused removal service fade once to 60%");
        var sword = splitItems.Single(i => Card(i) == Title("SWORD_BOOMERANG"));
        var name = (Label)sword.FindChild("CardOption", true, false)!;
        var width = name.GetThemeFont("font").GetStringSize(name.Text, fontSize: name.GetThemeFontSize("font_size")).X;
        Check(Fits(sword) && name.Size.Y >= name.GetMinimumSize().Y && (name.GetLineCount() > 1 || width <= name.Size.X + 1),
            "the complete Sword Boomerang title fits within its slot");

        // Exercise a second row of replacements and the other player's strip in one visit.
        var chain = new[] { "ANGER", "HEADBUTT", "SETUP_STRIKE", "POMMEL_STRIKE", "TWIN_STRIKE", "BODY_SLAM", "SWORD_BOOMERANG" };
        DecisionComparison.Detail Restocks(int count) => new(0)
        {
            Shop = new(chain.Take(count + 1).Select((id, i) => new DecisionComparison.ShopItem("card", 0,
                new JsonObject { ["id"] = "CARD." + id }, 40, i < count ? new("bought", i, 40) : new("stock", null, null),
                Restock: i > 0)).ToArray(), [], "", false)
        };
        var line = new DecisionComparison.Line(DecisionComparison.Section.Shops, DecisionComparison.Difference.Offer,
            37, "", 36, "", Restocks(6), Restocks(1));
        var runs = LocalHistories().Take(2).ToArray();
        var both = RunComparisonScreen.DecisionRow(line, 0, [], [], new(runs[0], runs[1], line));
        both.Size = new(split.Size.X, 0);
        screen.AddChild(both);
        await Delay(.2);
        var first = Items(both.FindChild("ShopRestocksLeft", true, false)!);
        var second = Items(both.FindChild("ShopRestocksRight", true, false)!).Single();
        var bounds = new Rect2(both.GlobalPosition, new Vector2(split.Size.X, both.Size.Y));
        Check(first.Length == 6 && first.Append(second).All(i => Fits(i) && bounds.Encloses(i.GetGlobalRect())) &&
            first[5].GlobalPosition.Y >= first[0].GetGlobalRect().End.Y &&
            second.GlobalPosition.Y >= first.Max(i => i.GetGlobalRect().End.Y),
            "wrapped restocks stay within the column and clear the other player's row");
        both.QueueFree();

        var unused = new DecisionComparison.ShopItem("removal", 13, null, 75, new("stock", null, null), false);
        var removed = new DecisionComparison.ShopItem("removal", 13, new JsonObject { ["id"] = "CARD.STRIKE_IRONCLAD" },
            50, new("bought", 1, 50), false);
        var service = new DecisionComparison.Line(DecisionComparison.Section.Shops, DecisionComparison.Difference.Choice,
            20, "", 21, "", new(0) { Shop = new([unused], [], "", false) }, new(0) { Shop = new([removed], [], "", false) });
        var targets = new RunComparisonScreen.DecisionTargets(runs[0], runs[1], service);
        var single = RunComparisonScreen.DecisionRow(service, 0, [], [], targets);
        Check(Items(single) is [var removal] && Prices(removal) is ["75", "50"] && Picked(removal, RightPick) &&
            targets.Cells is [var target] && target.Model is CardModel card && card.Owner == runs[1].Previews.Owner,
            "different fees stay in run order under one removal with the buyer's outline and card preview");
        single.Free();

        // Fake Merchant offers six relics. The same slot can be bought or claimed after combat.
        DecisionComparison.Detail FakeMerchant(bool fight)
        {
            var ids = new[] { "ANCHOR", "BLOOD_VIAL", "HAPPY_FLOWER", "MANGO", "ORICHALCUM", "SNECKO_EYE" };
            var items = ids.Select((id, slot) => new DecisionComparison.ShopItem("relic", slot,
                new JsonObject { ["id"] = "RELIC.FAKE_" + id }, 50,
                fight ? new("combat_reward", slot, null) : new("bought", slot, 50), false)).ToArray();
            return new(0) { Shop = new(items, null, "", false) };
        }
        var fake = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Shops, DecisionComparison.Difference.Choice,
            7, "", 8, "", FakeMerchant(true), FakeMerchant(false)), 0, [], []);
        Check(fake.GetCombinedMinimumSize().X <= split.Size.X && Items(fake).Length == 6 &&
            Items(fake).All(i => Prices(i) is [var loot, "50"] && loot == NoticeText.Comparison("Loot") &&
                Picked(i, RightPick)), "six combat rewards fit beside purchases without purchase outlines for loot");
        fake.Free();
    }
}
