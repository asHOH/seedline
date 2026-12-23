using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItems;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

// Each bit denotes an absolute orientation of the original board. Card IDs are
// ranks by original top-left position. The third rarity follows from the first two.
internal readonly record struct CrystalSphereObservations(int Orientations, int? FirstBanner = null, int? SecondBanner = null)
{
    internal static CrystalSphereObservations Empty => new(0b1111);
    internal bool Allows(int orientation) => (Orientations & (1 << orientation)) != 0;
}

internal sealed class CrystalSphereSymmetry
{
    private readonly CrystalSphereMinigame game;
    private readonly CrystalSphereCardReward[] cards;
    private readonly CardRarity[] rarities = [CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare];
    private Dictionary<CrystalSphereItem, NCrystalSphereItem> nodes = [];
    private int orientation;
    internal CrystalSphereObservations Observations { get; private set; }

    internal CrystalSphereSymmetry(CrystalSphereMinigame game, CrystalSphereObservations observations)
    {
        this.game = game;
        cards = game.Items.OfType<CrystalSphereCardReward>().OrderBy(c => c.Position.X).ThenBy(c => c.Position.Y).ToArray();
        RelicRewards.Shuffle(rarities, game.Owner.RunState.Rng.StringSeed, RandomAddress.For("card rarity discovery", "CRYSTAL_SPHERE"));
        Observations = observations;
        if (observations.FirstBanner is int first) Assign(first, rarities[0]);
        if (observations.SecondBanner is int second) Assign(second, rarities[1]);
        ApplyReflection(Enumerable.Range(0, 4).First(observations.Allows));
    }

    private static readonly ConditionalWeakTable<CrystalSphereMinigame, CrystalSphereSymmetry> states = new();
    private static CheckpointStore.Entry? Entry(CrystalSphereMinigame game) =>
        game.Owner.RunState is RunState run ? RunCheckpoints.CurrentEntry(run) : null;

    internal static CrystalSphereSymmetry For(CrystalSphereMinigame game) =>
        states.GetValue(game, g => new(g, Entry(g)?.CrystalSphere ?? CrystalSphereObservations.Empty));

    internal static Action<NCrystalSphereScreen, CrystalSphereMinigame, Action>? WatchClairvoyance;

    private void ObserveBoard()
    {
        if (Observations.SecondBanner != null) return;
        // Encode the displayed permutation using the same original card ranks as an ordinary retry.
        int Holder(CardRarity value) => Array.FindIndex(cards, card => rarity(card) == value);
        Observations = new(1 << orientation, Holder(rarities[0]), Holder(rarities[1]));
        Entry(game)?.Record(Observations);
    }

    private static readonly AccessTools.FieldRef<CrystalSphereCardReward, CardRarity> rarity =
        AccessTools.FieldRefAccess<CrystalSphereCardReward, CardRarity>("_rarity");
    private static readonly AccessTools.FieldRef<CrystalSphereItem, Vector2I> position =
        AccessTools.FieldRefAccess<CrystalSphereItem, Vector2I>("<Position>k__BackingField");
    private static readonly AccessTools.FieldRef<CrystalSphereCell, CrystalSphereItem?> cellItem =
        AccessTools.FieldRefAccess<CrystalSphereCell, CrystalSphereItem?>("<Item>k__BackingField");
    private static readonly AccessTools.FieldRef<NCrystalSphereItem, CrystalSphereItem> nodeItem =
        AccessTools.FieldRefAccess<NCrystalSphereItem, CrystalSphereItem>("_item");

    private static Vector2I Reflect(Vector2I point, Vector2I size, int reflection) => new(
        (reflection & 1) == 0 ? point.X : size.X - 1 - point.X,
        (reflection & 2) == 0 ? point.Y : size.Y - 1 - point.Y);

    private static Vector2I ReflectedPosition(CrystalSphereItem item, Vector2I size, int reflection) => new(
        (reflection & 1) == 0 ? item.Position.X : size.X - item.Position.X - item.Size.X,
        (reflection & 2) == 0 ? item.Position.Y : size.Y - item.Position.Y - item.Size.Y);

    private static bool SameClue(CrystalSphereCell cell, CrystalSphereCell incoming, Vector2I size, int reflection)
    {
        var item = cell.Item;
        var other = incoming.Item;
        if (item == null || other == null) return item == other;
        if (item.Position != ReflectedPosition(other, size, reflection)) return false;
        var current = item.ToSerializable();
        var next = other.ToSerializable();
        if (current.type != next.type || current.isBigGold != next.isBigGold || current.potionRarity != next.potionRarity)
            return false;
        // Card frames share artwork. Only the top half carries the rarity banner.
        return current.type != CrystalSphereItemType.CardReward || cell.Y != item.Position.Y || current.cardRarity == next.cardRarity;
    }

    internal static bool PreservesInformation(CrystalSphereMinigame game, int reflection)
    {
        var size = game.GridSize;
        foreach (var cell in game.cells)
        {
            var source = Reflect(new(cell.X, cell.Y), size, reflection);
            var incoming = game.cells[source.X, source.Y];
            if (cell.IsHidden != incoming.IsHidden || !cell.IsHidden && !SameClue(cell, incoming, size, reflection)) return false;
        }
        return true;
    }

    internal void BeforeClick(CrystalSphereCell clicked)
    {
        var click = new Vector2I(clicked.X, clicked.Y);
        ApplyReflection(SelectReflection(click));

        // Vanilla clears cells sequentially. Observe the whole divination before the first reveal.
        var radius = game.CrystalSphereTool == CrystalSphereMinigame.CrystalSphereToolType.Big ? 1 : 0;
        bool Covers(Vector2I p) => Math.Abs(p.X - click.X) <= radius && Math.Abs(p.Y - click.Y) <= radius;
        bool Clear(Vector2I p) => Covers(p) || !game.cells[p.X, p.Y].IsHidden;
        bool Complete(Vector2I p) => Clear(p) && Clear(p + Vector2I.Right) && Clear(p + Vector2I.Down) && Clear(p + Vector2I.One);

        // Stable ordering retains original card rank when completion ties.
        var banners = Enumerable.Range(0, cards.Length)
            .Where(i => Covers(cards[i].Position) || Covers(cards[i].Position + Vector2I.Right))
            .OrderByDescending(i => Complete(cards[i].Position));
        foreach (var id in banners)
        {
            if (Observations.SecondBanner != null) break;
            if (id == Observations.FirstBanner) continue;
            if (Observations.FirstBanner == null)
            {
                Assign(id, rarities[0]);
                Observations = Observations with { FirstBanner = id };
            }
            else
            {
                Assign(id, rarities[1]);
                Observations = Observations with { SecondBanner = id };
            }
        }

        // Prior attempts constrain contents at these coordinates, never the new fog mask.
        var size = game.GridSize;
        var mask = Observations.Orientations;
        for (var total = 0; total < 4; total++)
        {
            if (total == orientation || !Observations.Allows(total)) continue;
            var reflection = total ^ orientation;
            foreach (var cell in game.cells)
            {
                var target = new Vector2I(cell.X, cell.Y);
                if (!Covers(target)) continue;
                var source = Reflect(target, size, reflection);
                if (SameClue(cell, game.cells[source.X, source.Y], size, reflection)) continue;
                mask &= ~(1 << total);
                break;
            }
        }
        Observations = Observations with { Orientations = mask };
    }

    private int SelectReflection(Vector2I click)
    {
        var size = game.GridSize;
        var selected = orientation;
        var first = Reflect(click, size, selected);
        for (var total = 0; total < 4; total++)
        {
            if (!Observations.Allows(total)) continue;
            var source = Reflect(click, size, total);
            var better = source.X < first.X
                || source.X == first.X && (source.Y < first.Y || source.Y == first.Y && total < selected);
            if (better && PreservesInformation(game, orientation ^ total))
            {
                selected = total;
                first = source;
            }
        }
        return orientation ^ selected;
    }

    private void ApplyReflection(int selected)
    {
        if (selected == 0) return;
        var size = game.GridSize;
        var items = new CrystalSphereItem?[size.X, size.Y];
        foreach (var cell in game.cells)
        {
            var target = Reflect(new(cell.X, cell.Y), size, selected);
            items[target.X, target.Y] = cell.Item;
        }
        foreach (var item in game.Items)
        {
            var previous = item.Position;
            var next = ReflectedPosition(item, size, selected);
            position(item) = next;
            if (nodes.TryGetValue(item, out var node))
            {
                var delta = next - previous;
                node.Position += new Vector2(delta.X * node.Size.X / item.Size.X, delta.Y * node.Size.Y / item.Size.Y);
            }
        }
        foreach (var cell in game.cells)
            cellItem(cell) = items[cell.X, cell.Y];
        orientation ^= selected;
    }

    private void Assign(int id, CardRarity next)
    {
        var card = cards[id];
        if (rarity(card) == next) return;
        // Swap with the still-hidden holder so every rarity stays unique for reflection checks.
        var other = cards.Single(c => rarity(c) == next);
        SetRarity(other, rarity(card));
        SetRarity(card, next);

        void SetRarity(CrystalSphereCardReward target, CardRarity value)
        {
            rarity(target) = value;
            if (nodes.TryGetValue(target, out var node))
                node.GetNode<TextureRect>("%CardBanner").Material = target.BannerMaterial;
        }
    }

    [HarmonyPatch(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.CellClicked))]
    private static class Click
    {
        private static void Prefix(CrystalSphereMinigame __instance, CrystalSphereCell clickedCell)
        {
            if (RunScope.Bypasses(__instance.Owner.RunState)) return;
            var board = For(__instance);
            board.BeforeClick(clickedCell);
            Entry(__instance)?.Record(board.Observations);
        }
    }

    [HarmonyPatch(typeof(NCrystalSphereScreen), nameof(NCrystalSphereScreen._Ready))]
    private static class Screen
    {
        // Vanilla creates item nodes from the model's current positions and banner materials.
        private static void Prefix(CrystalSphereMinigame ____entity, out CrystalSphereSymmetry? __state) =>
            __state = RunScope.Bypasses(____entity.Owner.RunState) ? null : For(____entity);

        private static void Postfix(NCrystalSphereScreen __instance, CrystalSphereSymmetry? __state, Control ____itemsContainer)
        {
            if (__state == null) return;
            __state.nodes = ____itemsContainer.GetChildren().OfType<NCrystalSphereItem>().ToDictionary(node => nodeItem(node));
            WatchClairvoyance?.Invoke(__instance, __state.game, __state.ObserveBoard);
        }
    }
}
