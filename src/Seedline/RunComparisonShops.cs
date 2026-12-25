using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Runs.History;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using ShopItem = Seedline.DecisionComparison.ShopItem;
using Difference = Seedline.DecisionComparison.Difference;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    // Room details and decisions share slot positions. Room tips span whole card bands,
    // while decisions fit individual named choices into the available width.
    private sealed class ShopShelves
    {
        internal const int CharacterSlots = 5;
        internal readonly GridContainer Grid = new() { Name = "ShopShelves", Columns = 3 };
        internal readonly HBoxContainer FirstPair = Row(3), SecondPair = Row(3), Fifth = Row(3), Colorless = Row(3);
        internal readonly HBoxContainer Potions = Row(2);
        private readonly HBoxContainer relics = Row(2);
        private readonly VBoxContainer removal = Column(0);

        internal ShopShelves(bool decisions = false)
        {
            Grid.AddThemeConstantOverride("h_separation", 3);
            Grid.AddThemeConstantOverride("v_separation", 5);
            var accessories = Column(2);
            accessories.AddChild(relics);
            accessories.AddChild(Potions);
            Grid.AddChild(FirstPair);
            Grid.AddChild(SecondPair);
            Grid.AddChild(Fifth);
            Grid.AddChild(Colorless);
            Grid.AddChild(accessories);
            Grid.AddChild(removal);
            if (!decisions) return;
            foreach (var band in new Container[] { Grid, FirstPair, SecondPair, Fifth, Colorless, accessories, relics, Potions, removal })
            {
                band.MouseFilter = Control.MouseFilterEnum.Ignore;
                if (band != Fifth && band != removal) band.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                if (band == Colorless || band == removal || band == accessories) band.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            }
            // A name can wrap, unlike a room card face. Reserve one slot for the last
            // column and let the two pairs split the remaining space.
            Grid.Resized += () => Fifth.CustomMinimumSize = new(Grid.Size.X / CharacterSlots, 0);
        }

        internal Container Add(string type, int? slot, Control cell)
        {
            Container band = type switch
            {
                "card" => slot switch { < 2 => FirstPair, < 4 => SecondPair, 4 => Fifth, _ => Colorless },
                "relic" => relics,
                "potion" => Potions,
                _ => removal
            };
            if (band == relics || band == Potions)
            {
                var center = new CenterContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = band.MouseFilter };
                center.AddChild(cell);
                band.AddChild(center);
            }
            else band.AddChild(cell);
            return band;
        }
    }

    private const string CourierId = "RELIC.THE_COURIER";

    private static void ShopRelic(Container stack, string id, bool left, DecisionTargets? targets)
    {
        var icon = DecisionItem(new JsonObject { ["id"] = id }, left, targets, false);
        icon.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        stack.AddChild(icon);
    }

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
            if (id == CourierId && side.Shop.Items.Any(i => i.Restock)) continue;
            ShopRelic(stack, id, left, targets);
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
        var shelves = new ShopShelves(decisions: true);
        initial.AddChild(shelves.Grid);

        // Align by the recorded slot, not by localized item name, payment or purchase order.
        var slots = (a?.Items ?? []).Select(item => (Item: item, Left: true))
            .Concat((b?.Items ?? []).Select(item => (Item: item, Left: false)))
            .Where(pair => !pair.Item.Restock).GroupBy(pair => (pair.Item.Type, pair.Item.Slot))
            .OrderBy(group => group.Key.Slot).ToArray();
        foreach (var slot in slots)
        {
            var left = slot.FirstOrDefault(p => p.Left).Item;
            var right = slot.FirstOrDefault(p => !p.Left).Item;
            Control cell;
            // An unused removal has no card face. Only two distinct faces need separate cells.
            if (left?.Value != null && right?.Value != null && !DecisionComparison.SameFace(left.Value, right.Value))
            {
                var versions = Column(3);
                versions.MouseFilter = Control.MouseFilterEnum.Ignore;
                versions.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                versions.AddChild(ShopCell(left, null, targets));
                versions.AddChild(ShopCell(null, right, targets));
                cell = versions;
            }
            else cell = ShopCell(left, right, targets);
            shelves.Add(slot.Key.Type, slot.Key.Slot, cell);
        }
        if (slots.Length == 0) initial.AddChild(Text(Comparison("Unknown"), 19, Muted));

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

        void Restocks(DecisionComparison.ShopVisit? visit, bool left)
        {
            if (visit?.Items.Where(i => i.Restock).ToArray() is not { Length: > 0 } items) return;
            body.AddChild(new ColorRect
            {
                Color = new Color("344250"),
                CustomMinimumSize = new(0, 1),
                MouseFilter = Control.MouseFilterEnum.Ignore
            });
            var row = Row(8);
            row.MouseFilter = Control.MouseFilterEnum.Ignore;
            body.AddChild(row);
            row.Name = left ? "ShopRestocksLeft" : "ShopRestocksRight";
            // The Courier occupies its owner's floor column. Leave the other column empty.
            var courier = Column(0);
            courier.MouseFilter = Control.MouseFilterEnum.Ignore;
            courier.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            ShopRelic(courier, CourierId, left, targets);
            var blank = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            courier.CustomMinimumSize = blank.CustomMinimumSize = new(FloorNumberWidth, 0);
            row.AddChild(left ? courier : blank);
            row.AddChild(left ? blank : courier);
            var grid = DecisionGrid(Math.Min(items.Length, ShopShelves.CharacterSlots));
            row.AddChild(grid);
            foreach (var item in items) grid.AddChild(ShopCell(left ? item : null, left ? null : item, targets));
        }
        Restocks(a, true);
        Restocks(b, false);
    }

    private static string ShopSides(string a, string b) =>
        string.Join("\n", new[] { (a, Gold), (b, Blue) }.Where(p => p.Item1.Length > 0)
            .Select(p => $"[color=#{p.Item2.ToHtml(false)}]{p.Item1}[/color]"));

    private static Control ShopCell(ShopItem? a, ShopItem? b, DecisionTargets? targets)
    {
        var type = (a ?? b!).Type;
        var value = a?.Value ?? b?.Value;
        var left = a?.Value != null;
        var picked = a?.Bought == true || b?.Bought == true;
        var outline = PickOutline(a?.Bought == true, b?.Bought == true);
        var cell = Column(0);
        cell.Name = "ShopItem";
        cell.MouseFilter = Control.MouseFilterEnum.Ignore;
        cell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        if (type != "card") cell.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (value != null && type is "card" or "removal")
            cell.AddChild(DecisionItem(value, left, targets, !picked, outline, lost: type == "removal"));
        else
        {
            Control visual;
            if (value == null)
            {
                visual = RemovalIcon(DecisionItemSize);
                visual.MouseFilter = Control.MouseFilterEnum.Ignore;
                visual.Modulate = Unchosen;
                targets?.Marks.Add(visual, "Removal");
            }
            else visual = DecisionItem(value, left, targets, a?.Outcome.Taken != true && b?.Outcome.Taken != true);
            var frame = DecisionChoiceFrame(visual, picked ? outline : null, "ShopChoice", padding: 2);
            frame.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
            cell.AddChild(frame);
        }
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
