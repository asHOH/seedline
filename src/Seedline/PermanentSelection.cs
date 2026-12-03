using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class PermanentSelection
{
    internal static readonly RandomAddress Upgrade = RandomAddress.For("permanent upgrade");
    internal static readonly RandomAddress Downgrade = RandomAddress.For("permanent downgrade");
    internal static readonly RandomAddress Bridge = RandomAddress.For("Slippery Bridge");
    internal static CheckpointState State(CardModel card) => RunCheckpoints.Require((RunState)card.Owner.RunState);
    internal static string Key(CardModel card) => CardOccurrences.Info(card).Key;

    internal static CardModel[] Select(IEnumerable<CardModel> eligible, int count, RandomAddress scope, bool preserveForced = false)
    {
        var cards = eligible.ToArray();
        if (cards.Length == 0 || count <= 0)
            return [];
        var state = State(cards[0]);
        DecisionTrace.Record("permanent-selection", () => new
        {
            seed = state.Seed,
            scope = scope.Key,
            count,
            candidates = cards.Select(c => new { identity = c.Id.Entry, key = Key(c), occurrence = CardOccurrences.Info(c).Address })
        });
        if (preserveForced && cards.Length <= count)
            return cards.OrderBy(c => CardOccurrences.Info(c).Address, StringComparer.Ordinal).ToArray();
        var byKey = cards.ToDictionary(Key, StringComparer.Ordinal);
        return state.Selection.Select(state.Seed, scope, byKey.Keys, count).Select(key => byKey[key]).ToArray();
    }

    internal static IEnumerable<CardModel> UpgradeBatch(IEnumerable<CardModel> cards, int count)
    {
        if (RunScope.IsBypassed || CharacterCompatibility.IsModdedRun) return cards.Take(count);
        var eligible = cards.ToArray();
        var selected = Select(eligible, count, Upgrade, preserveForced: true);
        if (eligible.Length > count)
            foreach (var card in selected.OfType<DingyDagger>())
                RefillUpgrade(card);
        return selected;
    }

    internal static CardModel? UpgradeOne(Rng rng, IEnumerable<CardModel> cards) => RunScope.IsBypassed || CharacterCompatibility.IsModdedRun
        ? rng.NextItem(cards) : UpgradeBatch(cards, 1).FirstOrDefault();

    private static void RefillUpgrade(CardModel card)
    {
        var state = State(card);
        var clock = state.Selection.Get(state.Seed, Upgrade, Key(card));
        if (clock.Remaining == 0)
        {
            clock.Remaining = -Math.Log(state.Random.NextOpenUnit(RandomAddress.For("upgrade refill")));
            DecisionTrace.Record("selection-refill", () => new { seed = state.Seed, scope = Upgrade.Key, key = Key(card), after = clock.Remaining, source = "upgrade refill" });
        }
    }

    internal static CardModel? DowngradeOne(Rng rng, IEnumerable<CardModel> cards) =>
        RunScope.IsBypassed || CharacterCompatibility.IsModdedRun ? rng.NextItem(cards) : RefillDowngrade(rng, Select(cards, 1, Downgrade, preserveForced: true).FirstOrDefault());

    internal static CardModel? RefillDowngrade(Rng rng, CardModel? card)
    {
        if (card == null)
            return null;
        RefillUpgrade(card);
        var state = State(card);
        if (state.Selection.Clocks.TryGetValue(Downgrade.With(Key(card)).Key, out var clock) && clock.Remaining == 0)
        {
            // Midpoints keep the retained event RNG's exponential draw strictly inside (0, 1).
            clock.Remaining = -Math.Log(AddressRandom.OpenUnit(rng.NextUnsignedLong()));
            DecisionTrace.Record("selection-refill", () => new { seed = state.Seed, scope = Downgrade.Key, key = Key(card), after = clock.Remaining, source = "event RNG" });
        }
        return card;
    }

    internal static CardModel[] Fixed(IEnumerable<CardModel> eligible, int count, string purpose)
    {
        var cards = eligible.ToArray();
        if (cards.Length == 0)
            return [];
        var seed = State(cards[0]).Seed;
        var selected = cards.OrderBy(c => AddressRandom.UInt64(seed, RandomAddress.For(purpose, Key(c))))
            .ThenBy(Key, StringComparer.Ordinal).Take(count).ToArray();
        DecisionTrace.Record("fixed-selection", () => new
        {
            seed,
            purpose,
            count,
            candidates = cards.Select(c => new { identity = c.Id.Entry, key = Key(c) }),
            selected = selected.Select(Key)
        });
        return selected;
    }

    internal static void Route(IReadOnlyList<CardModel> eligible, IReadOnlyCollection<CardModel> clicked, string operation)
    {
        if (clicked.Count == 0 || CharacterCompatibility.UseVanillaCards(clicked.First().Owner))
            return;
        var state = State(clicked.First());
        // Removal retires its inputs; Tooth uses upgrade routing because its stored cards return.
        CardRouting.Commit(eligible.GroupBy(CardOrder.Equivalence), clicked.ToHashSet(), state.Selection, state.Seed,
            id => RandomAddress.For("deck routing", operation, id), operation != "removal",
            Key, c => CardOccurrences.Info(c).Address, CardOccurrences.Reassociate);
    }

    internal static PotionModel? Sacrifice(IEnumerable<PotionModel> inventory)
    {
        var potions = inventory.ToArray();
        if (potions.Length <= 1)
            return potions.FirstOrDefault();
        var state = RunCheckpoints.Require((RunState)potions[0].Owner.RunState);
        var scope = RandomAddress.For("potion sacrifice");
        var types = potions.GroupBy(p => p.Id.Entry).Select(g => new
        {
            Key = g.Key,
            Copies = g.ToArray(),
            Clock = state.Selection.Get(state.Seed, scope, g.Key)
        }).OrderBy(g => g.Clock.Remaining / g.Copies.Length).ThenBy(g => g.Key, StringComparer.Ordinal).ToArray();
        var winner = types[0];
        var minimum = winner.Clock.Remaining / winner.Copies.Length;
        DecisionTrace.Record("potion-sacrifice", () => new
        {
            seed = state.Seed,
            scope = scope.Key,
            selected = winner.Key,
            subtract = minimum,
            candidates = types.Select(t => new { identity = t.Key, count = t.Copies.Length, before = t.Clock.Remaining, t.Clock.Renewals })
        });
        foreach (var other in types.Skip(1))
            other.Clock.Remaining = Math.Max(0, other.Clock.Remaining - other.Copies.Length * minimum);
        var copy = AddressRandom.IntInclusive(state.Seed,
            RandomAddress.For("potion sacrifice copy", winner.Key).At(winner.Clock.Renewals), 0, winner.Copies.Length - 1);
        state.Selection.Renew(state.Seed, scope, winner.Key);
        return winner.Copies[copy];
    }
}
