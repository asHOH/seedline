using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using Seedline;

public static partial class Probe
{
    private static async Task CheckShopDecisions(Control screen)
    {
        await WaitForComparison(screen);
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        async Task Press(string name)
        {
            Click(At(name).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await Delay(.4);
        }
        await Press("DecisionToggle");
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
            return shop;
        }
        static StyleBoxFlat Outline(Node node) =>
            (StyleBoxFlat)((PanelContainer)node.FindChild("ShopChoice", true, false)!).GetThemeStylebox("panel");
        static Control[] Items(Node node) => Descendants(node).OfType<Control>().Where(c => c.Name == "ShopChoice")
            .Select(c => c.GetParent<Control>()).ToArray();
        static string? Card(Node node) => Descendants(node).OfType<NCard>().SingleOrDefault()?.Model?.Id.Entry;
        static string[] Prices(Node node) => node.FindChild("ShopPrice", true, false)!.GetChildren().OfType<Label>()
            .Select(l => l.Text).ToArray();
        static bool Verdict(Node shop, string mark, string kind) =>
            shop.FindChild(mark, true, false) is TextureRect t && t.AccessibilityName == NoticeText.Comparison(kind);

        foreach (var swapped in new[] { false, true })
        {
            if (swapped)
            {
                await Press("SwapRuns");
                await WaitForComparison(screen);
            }
            var shop = await Visit(2, swapped ? "shop-courier-right" : "shop-courier-left");
            var shelf = shop.FindChild("ShopShelves", true, false)!;
            var stock = Items(shelf);
            var courier = swapped ? new Color("36baff") : new Color("ff9d32");
            var other = swapped ? new Color("ff9d32") : new Color("36baff");
            var restocks = shop.FindChild(swapped ? "ShopRestocksRight" : "ShopRestocksLeft", true, false)!;
            var revealed = Items(restocks);
            Check(stock.Length == 15 && stock.Count(i => Card(i) != null) == 9 &&
                Verdict(shop, "DecisionMark", "Offer") && Verdict(shop, "ShopPurchaseMark", "Partial"),
                "one full shelf with two removals and independent stock and purchase verdicts");
            Check(revealed.Select(Card).SequenceEqual(["ARMAMENTS", "TRUE_GRIT", "FLAME_BARRIER", "HEADBUTT"]) &&
                revealed.Take(2).All(i => Outline(i).BorderColor == courier) &&
                revealed.Skip(2).All(i => Outline(i).BorderWidthLeft == 0),
                "repeated and separate restocks stay in reveal order and only purchases have outlines");
            var clumsy = stock.Single(i => Card(i) == "CLUMSY");
            var injury = stock.Single(i => Card(i) == "INJURY");
            Check(Outline(clumsy).BorderColor == courier && Outline(injury).BorderColor == other &&
                Prices(clumsy) is ["40"] && Prices(injury) is ["75"] &&
                new[] { clumsy, injury }.All(c => c.FindChild("TrashMark", true, false) != null),
                "different removals retain their card, trash icon, price and buyer");
            var anger = stock.Single(i => Card(i) == "ANGER");
            Check(Outline(anger).BorderColor == courier && Prices(anger).SequenceEqual(swapped ? ["24", "19"] : new[] { "19", "24" }) &&
                Outline(stock.Single(i => Card(i) == "SHRUG_IT_OFF")).BorderColor == Colors.White,
                "different prices follow the run order and a shared purchase has a white outline");
            if (swapped) continue;
            var purchase = (Control)shop.FindChild("ShopPurchaseMark", true, false)!;
            Move(purchase.GetGlobalRect().GetCenter());
            await Screenshot("shop-purchases");
            var panel = Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>().Single(t => t.IsVisibleInTree())
                .GetNode("textHoverTipContainer").GetChild<Control>(0);
            var receipt = panel.GetNode<RichTextLabel>("%Description").GetParsedText();
            var order = new[] { "SHRUG_IT_OFF", "ARMAMENTS", "TRUE_GRIT", "ANGER", "CLUMSY" }
                .Select(id => receipt.IndexOf(RunComparisonScreen.DecisionName("CARD." + id), StringComparison.Ordinal)).ToArray();
            Check(order[0] >= 0 && order.SequenceEqual(order.Order()) && screen.GetGlobalRect().Encloses(panel.GetGlobalRect()),
                "the native purchase tip includes shared picks and restocks in order with removal last");
            string Paid(string id, int amount) => $"{RunComparisonScreen.DecisionName("CARD." + id)} ({amount})";
            Check(receipt.Contains(Paid("CLUMSY", 40)) && receipt.Contains(Paid("INJURY", 75)) &&
                receipt.Contains(Paid("SHRUG_IT_OFF", 20)) && receipt.Contains(Paid("SHRUG_IT_OFF", 25)),
                "both receipts show the shared purchase and each player's own removal fee");
            Move(new(20, 20));
        }
        await Press("DecisionFilter");
        var split = await Visit(0, "shop-different-stock-filtered");
        Check(Verdict(split, "DecisionMark", "Offer") && Verdict(split, "ShopPurchaseMark", "Match") &&
            Items(split).Length == 15 && Items(split).Count(i => Outline(i).BorderColor == Colors.White) == 2,
            "filtering keeps the two versions of an unsold relic and the matching purchase check together");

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
                Outline(i).BorderColor == new Color("36baff")), "six combat rewards fit beside purchases without purchase outlines for loot");
        fake.Free();
    }
}
