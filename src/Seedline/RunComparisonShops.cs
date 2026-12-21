using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Runs.History;
using static Seedline.NoticeText;
using ShopItem = Seedline.DecisionComparison.ShopItem;
using Difference = Seedline.DecisionComparison.Difference;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static void ShopFloor(Container row, int? floor, DecisionComparison.Detail side, DecisionComparison.Detail other,
        MapPointHistoryEntry[] floors, bool left, DecisionTargets? targets)
    {
        var stack = Column(3);
        stack.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(stack);
        DecisionFloor(stack, floor, side, floors, left, targets, withIcon: false);
        if (side.Shop is { Incomplete: true }) stack.AddChild(Text("?", 18, left ? Gold : Blue));
        if (side.Shop?.Discounts is not { } active || other.Shop?.Discounts is not { } opposite) return;
        foreach (var id in active.Except(opposite))
        {
            var icon = DecisionItem(new JsonObject { ["id"] = id }, left, targets, false);
            icon.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
            stack.AddChild(icon);
        }
    }

    private static void ShopDecision(HBoxContainer cells, DecisionComparison.Line line, MapPointHistoryEntry[] leftFloors,
        MapPointHistoryEntry[] rightFloors, DecisionTargets? targets)
    {
        var a = line.LeftDetail.Shop;
        var b = line.RightDetail.Shop;
        var body = Column(6);
        body.Name = "ShopVisit";
        body.MouseFilter = Control.MouseFilterEnum.Ignore;
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        cells.AddChild(body);
        var initial = Row(8);
        initial.MouseFilter = Control.MouseFilterEnum.Ignore;
        body.AddChild(initial);
        DecisionVisits(initial, line, leftFloors, rightFloors, targets);
        var shelves = Column(5);
        shelves.Name = "ShopShelves";
        shelves.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        shelves.MouseFilter = Control.MouseFilterEnum.Ignore;
        initial.AddChild(shelves);

        // Align by the recorded slot, not by localized item name, payment or purchase order.
        var slots = (a?.Items ?? []).Select(item => (Item: item, Left: true))
            .Concat((b?.Items ?? []).Select(item => (Item: item, Left: false)))
            .Where(pair => !pair.Item.Restock).GroupBy(pair => (pair.Item.Type, pair.Item.Slot))
            .OrderBy(group => group.Key.Slot).ToArray();
        HBoxContainer Band(Container parent)
        {
            var band = Row(4);
            band.MouseFilter = Control.MouseFilterEnum.Ignore;
            band.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            band.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            parent.AddChild(band);
            return band;
        }
        var character = Band(shelves);
        var lower = Band(shelves);
        var colorless = Band(lower);
        var accessories = Column(2);
        accessories.MouseFilter = Control.MouseFilterEnum.Ignore;
        accessories.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        accessories.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        lower.AddChild(accessories);
        var relics = Band(accessories);
        var potions = Band(accessories);
        var removal = Band(lower);
        foreach (var slot in slots)
        {
            var band = slot.Key.Type switch
            {
                "card" => slot.Key.Slot < 5 ? character : colorless,
                "relic" => relics,
                "potion" => potions,
                _ => removal
            };
            var left = slot.FirstOrDefault(p => p.Left).Item;
            var right = slot.FirstOrDefault(p => !p.Left).Item;
            var center = new CenterContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            band.AddChild(center);
            if (left != null && right != null && !DecisionComparison.SameFace(left.Value, right.Value))
            {
                // Keep both versions in their slot. Removal targets fit side by side.
                BoxContainer versions = band == removal ? Row(5) : Column(3);
                versions.MouseFilter = Control.MouseFilterEnum.Ignore;
                versions.AddChild(ShopCell(left, null, targets));
                versions.AddChild(ShopCell(null, right, targets));
                center.AddChild(versions);
            }
            else center.AddChild(ShopCell(left, right, targets));
        }
        if (slots.Length == 0) shelves.AddChild(Text(Comparison("Unknown"), 19, Muted));

        var marks = Column(12);
        marks.MouseFilter = Control.MouseFilterEnum.Ignore;
        marks.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        initial.AddChild(marks);
        void Verdict(DecisionComparison.Line result, bool secondary)
        {
            var mark = DecisionMark(result, targets);
            if (secondary) mark.Name = "ShopPurchaseMark";
            marks.AddChild(mark);
            if (targets == null) return;
            if (result.Difference == Difference.Offer)
            {
                targets.Marks[mark] = "Stock, prices or discounts differ.";
                return;
            }
            if (a?.Receipt is not { Length: > 0 } && b?.Receipt is not { Length: > 0 }) return;
            string Receipt(DecisionComparison.ShopVisit? visit) => visit == null ? "" :
                visit.Receipt.Length > 0 ? visit.Receipt : Comparison(visit.Incomplete ? "Unknown" : "None");
            var receipt = DecisionComparison.SharedActivity(result) ? Receipt(a) :
                ShopSides(Receipt(a), Receipt(b));
            targets.Marks[mark] = Comparison(targets.Marks[mark]) + "\n" + receipt;
        }
        Verdict(line, false);
        if (line.ShopPurchases != null) Verdict(line.ShopPurchases, true);

        void Restocks(DecisionComparison.ShopVisit? visit, int? floor, bool left)
        {
            if (visit == null || !visit.Items.Any(i => i.Restock)) return;
            body.AddChild(new ColorRect { Color = new Color("344250"), CustomMinimumSize = new(0, 1),
                MouseFilter = Control.MouseFilterEnum.Ignore });
            var row = Band(body);
            row.Name = left ? "ShopRestocksLeft" : "ShopRestocksRight";
            var label = Text(Comparison("Floor {0}", floor!) + "\n" + Comparison("Restocks"), 17, left ? Gold : Blue);
            label.CustomMinimumSize = new(2 * FloorNumberWidth + 16, 0);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(label);
            var flow = DecisionFlow(10);
            row.AddChild(flow);
            foreach (var item in visit.Items.Where(i => i.Restock))
                flow.AddChild(ShopCell(left ? item : null, left ? null : item, targets));
        }
        Restocks(a, line.LeftFloor, true);
        Restocks(b, line.RightFloor, false);
    }

    private static string ShopSides(string a, string b) =>
        string.Join("\n", new[] { (a, Gold), (b, Blue) }.Where(p => p.Item1.Length > 0)
            .Select(p => $"[color=#{p.Item2.ToHtml(false)}]{p.Item1}[/color]"));

    private static Control ShopCell(ShopItem? a, ShopItem? b, DecisionTargets? targets)
    {
        var item = a ?? b!;
        var left = a != null;
        var picked = a?.Bought == true || b?.Bought == true;
        Color? edge = picked ? PickColor(a?.Bought == true, b?.Bought == true) : null;
        var cell = Column(0);
        cell.Name = "ShopItem";
        cell.MouseFilter = Control.MouseFilterEnum.Ignore;
        cell.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        const int width = 79;
        Control visual;
        if (item.Value == null)
        {
            visual = RemovalIcon(width);
            visual.MouseFilter = Control.MouseFilterEnum.Ignore;
            targets?.Marks.Add(visual, "Removal");
        }
        else if (item.Type is "card" or "removal")
        {
            var card = targets?.ReadCard(item.Value, left) ?? HistoryCards.Read(item.Value);
            visual = MiniCard(card, Colors.White, width);
            if (item.Type == "removal")
            {
                visual.Modulate = new Color(.8f, .8f, .8f, .84f);
                visual = InsetCard(visual, 10);
                MarkTrash(visual, DecisionTrash("Removed from deck"));
            }
            targets?.Cells.Add(new(visual, null, () => card));
        }
        else visual = DecisionItem(item.Value, left, targets, false, iconSize: 40);
        if (a?.Outcome.Taken != true && b?.Outcome.Taken != true) visual.Modulate = new Color(1, 1, 1, .65f);
        var frame = DecisionChoiceFrame(visual, edge, "ShopChoice", 5);
        frame.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        var style = (StyleBoxFlat)frame.GetThemeStylebox("panel");
        if (a?.Bought == true && b?.Bought != true) style.BorderWidthLeft = 4;
        if (b?.Bought == true && a?.Bought != true) style.BorderWidthRight = 4;
        cell.AddChild(frame);
        var price = Row(7);
        price.Name = "ShopPrice";
        price.MouseFilter = Control.MouseFilterEnum.Ignore;
        price.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        price.AccessibilityName = Comparison("Price");
        cell.AddChild(price);
        static string Amount(int? value) => value?.ToString() ?? "?";
        static string Caption(ShopItem product) => product.Outcome.State == "combat_reward"
            ? Comparison("Loot") : Amount(product.Price);
        static string Explain(ShopItem? product) => product == null ? "" :
            Comparison("Offered for {0}", Amount(product.InitialPrice)) +
            (product.Bought ? " · " + Comparison("Paid {0}", Amount(product.Outcome.Paid)) :
                product.Outcome.State == "combat_reward" ? " · " + Comparison(product.Outcome.Caption) : "");
        if (a != null && b != null && Caption(a) == Caption(b)) price.AddChild(Text(Caption(a), 17, Colors.White));
        else
        {
            if (a != null) price.AddChild(Text(Caption(a), 17, Gold));
            if (b != null) price.AddChild(Text(Caption(b), 17, Blue));
        }
        var x = Explain(a);
        var y = Explain(b);
        targets?.Marks.Add(price, x == y ? x : ShopSides(x, y));
        return cell;
    }
}
