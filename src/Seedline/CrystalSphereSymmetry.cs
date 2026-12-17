using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItems;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;

namespace Seedline;

internal static class CrystalSphereSymmetry
{
    private sealed class State
    {
        // Bits also define the policy's tie order: none, horizontal, vertical, both.
        internal int Reflection;
        internal Dictionary<CrystalSphereItem, NCrystalSphereItem> Nodes = [];
        internal readonly HashSet<CrystalSphereCardReward> Discovered = [];
        internal readonly CardRarity[] Rarities = [CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare];

        internal State(CrystalSphereMinigame game) =>
            RelicRewards.Shuffle(Rarities, game.Owner.RunState.Rng.StringSeed, RandomAddress.For("card rarity discovery", "CRYSTAL_SPHERE"));
    }

    private static readonly ConditionalWeakTable<CrystalSphereMinigame, State> states = new();
    private static State For(CrystalSphereMinigame game) => states.GetValue(game, g => new(g));
    private static readonly AccessTools.FieldRef<CrystalSphereCardReward, CardRarity> rarity =
        AccessTools.FieldRefAccess<CrystalSphereCardReward, CardRarity>("_rarity");
    private static readonly AccessTools.FieldRef<CrystalSphereItem, Vector2I> position =
        AccessTools.FieldRefAccess<CrystalSphereItem, Vector2I>("<Position>k__BackingField");
    private static readonly AccessTools.FieldRef<CrystalSphereCell, CrystalSphereItem?> cellItem =
        AccessTools.FieldRefAccess<CrystalSphereCell, CrystalSphereItem?>("<Item>k__BackingField");
    private static readonly AccessTools.FieldRef<NCrystalSphereItem, CrystalSphereItem> nodeItem =
        AccessTools.FieldRefAccess<NCrystalSphereItem, CrystalSphereItem>("_item");

    internal static Vector2I Reflect(Vector2I point, Vector2I size, int reflection) => new(
        (reflection & 1) == 0 ? point.X : size.X - 1 - point.X,
        (reflection & 2) == 0 ? point.Y : size.Y - 1 - point.Y);

    private static Vector2I ReflectedPosition(CrystalSphereItem item, Vector2I size, int reflection) => new(
        (reflection & 1) == 0 ? item.Position.X : size.X - item.Position.X - item.Size.X,
        (reflection & 2) == 0 ? item.Position.Y : size.Y - item.Position.Y - item.Size.Y);

    internal static bool PreservesInformation(CrystalSphereMinigame game, int reflection)
    {
        var size = game.GridSize;
        foreach (var cell in game.cells)
        {
            var target = new Vector2I(cell.X, cell.Y);
            var source = Reflect(target, size, reflection);
            var incoming = game.cells[source.X, source.Y];
            if (cell.IsHidden != incoming.IsHidden) return false;
            if (cell.IsHidden) continue;
            var currentItem = cell.Item;
            var incomingItem = incoming.Item;
            if (currentItem == null || incomingItem == null)
            {
                if (currentItem != incomingItem) return false;
                continue;
            }
            var offset = target - currentItem.Position;
            if (currentItem.Position != ReflectedPosition(incomingItem, size, reflection)) return false;
            var current = currentItem.ToSerializable();
            var next = incomingItem.ToSerializable();
            if (current.type != next.type || current.isBigGold != next.isBigGold || current.potionRarity != next.potionRarity)
                return false;
            // Card frames share artwork; only the top half carries the rarity banner.
            if (current.type == CrystalSphereItemType.CardReward && offset.Y == 0 && current.cardRarity != next.cardRarity)
                return false;
        }
        return true;
    }

    internal static void BeforeClick(CrystalSphereMinigame game, CrystalSphereCell clicked)
    {
        if (RunScope.Bypasses(game.Owner.RunState)) return;
        var state = For(game);
        var click = new Vector2I(clicked.X, clicked.Y);
        ApplyReflection(game, state, click);
        AssignRarities(game, state, click);
    }

    private static void ApplyReflection(CrystalSphereMinigame game, State state, Vector2I click)
    {
        var size = game.GridSize;
        var selected = 0;
        var selectedTotal = state.Reflection;
        var first = Reflect(click, size, selectedTotal);
        for (var candidate = 1; candidate < 4; candidate++)
        {
            var total = state.Reflection ^ candidate;
            var source = Reflect(click, size, total);
            var better = source.X < first.X
                || source.X == first.X && (source.Y < first.Y || source.Y == first.Y && total < selectedTotal);
            if (better && PreservesInformation(game, candidate))
            {
                selected = candidate;
                selectedTotal = total;
                first = source;
            }
        }
        if (selected == 0) return;

        var items = new CrystalSphereItem?[size.X, size.Y];
        foreach (var cell in game.cells)
        {
            var target = Reflect(new Vector2I(cell.X, cell.Y), size, selected);
            items[target.X, target.Y] = cell.Item;
        }
        foreach (var item in game.Items)
        {
            var previous = item.Position;
            var next = ReflectedPosition(item, size, selected);
            position(item) = next;
            if (state.Nodes.TryGetValue(item, out var node))
            {
                var delta = next - previous;
                node.Position += new Vector2(delta.X * node.Size.X / item.Size.X, delta.Y * node.Size.Y / item.Size.Y);
            }
        }
        foreach (var cell in game.cells)
            cellItem(cell) = items[cell.X, cell.Y];
        state.Reflection ^= selected;
    }

    private static void AssignRarities(CrystalSphereMinigame game, State state, Vector2I click)
    {
        // Vanilla clears cells sequentially. Rank new banners by the whole divination instead.
        var radius = game.CrystalSphereTool == CrystalSphereMinigame.CrystalSphereToolType.Big ? 1 : 0;
        bool Covers(Vector2I p) => Math.Abs(p.X - click.X) <= radius && Math.Abs(p.Y - click.Y) <= radius;
        bool Clear(Vector2I p) => Covers(p) || !game.cells[p.X, p.Y].IsHidden;
        bool Complete(Vector2I p) => Clear(p) && Clear(p + Vector2I.Right) && Clear(p + Vector2I.Down) && Clear(p + Vector2I.One);

        var cards = game.Items.OfType<CrystalSphereCardReward>().ToArray();
        var banners = cards.Where(c => !state.Discovered.Contains(c) && (Covers(c.Position) || Covers(c.Position + Vector2I.Right)))
            .OrderByDescending(c => Complete(c.Position))
            .ThenBy(c => ReflectedPosition(c, game.GridSize, state.Reflection).X)
            .ThenBy(c => ReflectedPosition(c, game.GridSize, state.Reflection).Y);
        foreach (var card in banners)
        {
            var next = state.Rarities[state.Discovered.Count];
            state.Discovered.Add(card);
            if (rarity(card) == next) continue;

            // Swap with the still-hidden holder so every rarity stays unique for reflection checks.
            var other = cards.Single(c => rarity(c) == next);
            SetRarity(other, rarity(card));
            SetRarity(card, next);
        }

        void SetRarity(CrystalSphereCardReward card, CardRarity value)
        {
            rarity(card) = value;
            if (state.Nodes.TryGetValue(card, out var node))
                node.GetNode<TextureRect>("%CardBanner").Material = card.BannerMaterial;
        }
    }

    [HarmonyPatch(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.CellClicked))]
    private static class Click
    {
        private static void Prefix(CrystalSphereMinigame __instance, CrystalSphereCell clickedCell) => BeforeClick(__instance, clickedCell);
    }

    [HarmonyPatch(typeof(NCrystalSphereScreen), nameof(NCrystalSphereScreen._Ready))]
    private static class Screen
    {
        private static void Postfix(CrystalSphereMinigame ____entity, Control ____itemsContainer)
        {
            if (!RunScope.Bypasses(____entity.Owner.RunState))
                For(____entity).Nodes = ____itemsContainer.GetChildren().OfType<NCrystalSphereItem>().ToDictionary(node => nodeItem(node));
        }
    }
}
