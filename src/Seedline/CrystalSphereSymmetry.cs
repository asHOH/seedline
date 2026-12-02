using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;

namespace Seedline;

internal static class CrystalSphereSymmetry
{
    // Bits also define the policy's tie order: none, horizontal, vertical, both.
    private sealed class State
    {
        internal int Reflection;
        internal Dictionary<CrystalSphereItem, NCrystalSphereItem> Nodes = [];
    }

    private static readonly ConditionalWeakTable<CrystalSphereMinigame, State> states = new();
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
        var state = states.GetOrCreateValue(game);
        var click = new Vector2I(clicked.X, clicked.Y);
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

    private static void Bind(CrystalSphereMinigame game, IEnumerable<NCrystalSphereItem> nodes) =>
        states.GetOrCreateValue(game).Nodes = nodes.ToDictionary(node => nodeItem(node));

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
                Bind(____entity, ____itemsContainer.GetChildren().OfType<NCrystalSphereItem>());
        }
    }
}
