using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace Seedline;

internal sealed class CombatCardOccurrence(string address, string key, long creationBatch)
{
    internal string Address { get; } = address;
    internal string Key { get; set; } = key;
    internal long CreationBatch { get; } = creationBatch;
}

internal static class CombatCards
{
    private const int maxControlledDeckSize = 2000;
    private static readonly ConditionalWeakTable<PlayerCombatState, object> vanillaDecks = new();
    internal static bool UseVanilla(Player? player) =>
        CharacterCompatibility.UseVanillaCards(player) ||
        player?.PlayerCombatState is { } state && vanillaDecks.TryGetValue(state, out _);

    internal static void RecordOpeningDeckSize(Player player)
    {
        if (RunScope.Bypasses(player.RunState)) return;
        if (player.Deck.Cards.Count > maxControlledDeckSize)
            vanillaDecks.GetOrCreateValue(player.PlayerCombatState!);
        if (UseVanilla(player))
            DecisionTrace.Record("vanilla-combat-cards", () => new
            {
                character = player.Character.Id.Entry,
                deckSize = player.Deck.Cards.Count,
                reason = CharacterCompatibility.UseVanillaCards(player) ? "modded character" : "large deck"
            });
    }

    private sealed class Grant(string source)
    {
        internal string Source { get; } = source;
        internal long? Ordinal;
        internal long? Creation;
        internal Dictionary<CardModel, int> Indices { get; } = new();
    }

    private static readonly AsyncLocal<Grant?> grant = new();
    internal static bool IsTheSunGrant => grant.Value?.Source == "THE_SUN";
    private static readonly ConditionalWeakTable<CardModel, CombatCardOccurrence> cards = new();
    private static readonly ConditionalWeakTable<CardModel, object> copies = new();
    internal static CombatCardOccurrence? Find(CardModel card) => cards.TryGetValue(card, out var info) ? info : null;
    internal static CombatCardOccurrence Info(CardModel card) => Find(card)
        ?? throw new InvalidOperationException($"Combat card has not entered a pile: {card.Id}.");

    internal static void Reassociate(IReadOnlyList<CardModel> physical, IReadOnlyList<CardModel> logical)
    {
        var records = logical.Select(Info).ToArray();
        for (var i = 0; i < physical.Count; i++)
            cards.AddOrUpdate(physical[i], records[i]);
    }

    private static void Prepare(Grant current, IEnumerable<CardModel> candidates)
    {
        var fresh = candidates.Where(c => Find(c) == null && !current.Indices.ContainsKey(c) &&
            !c.HasBeenRemovedFromState && !c.Owner.Creature.IsDead).ToArray();
        IEnumerable<CardModel> ordered = fresh;
        if (fresh.Length > 1)
        {
            var ranks = new CardOrder.CombatRankBatch();
            ordered = fresh.OrderBy(c => ranks.ShuffleRank(c))
                .ThenBy(c => CardOccurrences.Find(c)?.Address, StringComparer.Ordinal);
        }
        foreach (var card in ordered)
            if (!current.Indices.ContainsKey(card))
                current.Indices.Add(card, current.Indices.Count);
    }

    private static CombatCardOccurrence CreateOccurrence(CardModel card)
    {
        var scope = CombatStateScope.Require((CombatState)card.Owner.Creature.CombatState!);
        var occurrence = CardOccurrences.Find(card);
        if (card.DeckVersion != null && !copies.TryGetValue(card, out _))
        {
            occurrence ??= CardOccurrences.Info(card.DeckVersion);
            return new(occurrence.Address, occurrence.Key, -1);
        }
        var current = grant.Value ?? new Grant("direct grant");
        Prepare(current, [card]);
        current.Creation ??= scope.Random.Advance(scope.For("card creation batch"));
        string address;
        if (occurrence != null && !copies.TryGetValue(card, out _))
            address = occurrence.Address;
        else if (card.Rarity == CardRarity.Token && !copies.TryGetValue(card, out _))
        {
            var counter = scope.For("token occurrence", card.Id.Entry);
            address = counter.At(scope.Random.Advance(counter)).Key;
        }
        else
        {
            var counter = scope.For("card grant", current.Source);
            current.Ordinal ??= scope.Random.Advance(counter);
            address = counter.At(current.Ordinal.Value).At(current.Indices[card]).Key;
        }
        CardOccurrences.Create(card, address);
        copies.Remove(card);
        return new(address, address, current.Creation.Value);
    }

    [HarmonyPatch(typeof(CombatState), nameof(CombatState.CloneCard))]
    private static class Copy
    {
        private static void Postfix(CardModel mutableCard, CardModel __result)
        {
            // PopulateCombatState clones the deck in order, adding each clone to draw before the next.
            var owner = mutableCard.Owner;
            if (owner?.PlayerCombatState is { } combat)
            {
                var index = combat.DrawPile.Cards.Count;
                var deck = owner.Deck.Cards;
                if (index < deck.Count && ReferenceEquals(deck[index], mutableCard))
                    return;
            }
            if (mutableCard.Pile?.Type != PileType.Deck)
                copies.Add(__result, new());
        }
    }

    [HarmonyPatch(typeof(CardPile), nameof(CardPile.AddInternal))]
    private static class Entered
    {
        private static void Prefix(CardPile __instance, CardModel card, out bool __state) =>
            __state = __instance.Type == PileType.Hand && Find(card) == null;

        private static void Postfix(CardPile __instance, CardModel card, bool __state)
        {
            if (CharacterCompatibility.UseVanillaCards(card.Owner) ||
                !__instance.IsCombatPile || card.Owner.Creature.CombatState is not CombatState combat)
                return;
            var occurrence = cards.GetValue(card, CreateOccurrence);
            if (__instance.Type == PileType.Hand)
                HandEntries.Record(combat, card, occurrence, firstAdmission: __state);
        }
    }

    [HarmonyPatch]
    private static class Batches
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [AccessTools.Method(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardsToCombat)),
            AccessTools.Method(typeof(CardPileCmd), nameof(CardPileCmd.Add),
                [typeof(IEnumerable<CardModel>), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool)]),
            AccessTools.Method(typeof(CardPileCmd), nameof(CardPileCmd.Add),
                [typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool)])];
        private static void Prefix(ref IEnumerable<CardModel> cards, object __1, out (Grant?, HandEntries.Batch?) __state)
        {
            __state = (grant.Value, HandEntries.CurrentBatch);
            var pileType = __1 is CardPile pile ? pile.Type : (PileType)__1;
            if (!pileType.IsCombatPile() || RunScope.IsBypassed || CharacterCompatibility.IsModdedRun)
                return;

            // Enumerating a factory can create cards. Track the same instances the command will add.
            var candidates = cards as CardModel[] ?? cards.ToArray();
            cards = candidates;
            Prepare(grant.Value ??= new("direct grant"), candidates);
            if (pileType == PileType.Hand)
                HandEntries.PrepareBatch(candidates);
        }
        private static void Finalizer((Grant?, HandEntries.Batch?) __state) =>
            (grant.Value, HandEntries.CurrentBatch) = __state;
    }

    [HarmonyPatch]
    private static class Sources
    {
        private static readonly string[] fixedSources =
        [
            "Cards.Anger", "Cards.AdaptiveStrike", "Cards.DualWield", "Cards.HeirloomHammer", "Cards.Undeath",
            "Powers.NightmarePower", "Powers.JugglingPower", "Powers.MythicFormPower", "Powers.EntropyPower",
            "Relics.BurningSticks", "Relics.MusicBox", "Relics.HistoryCourse",
            "Cards.Begone", "Cards.BoostAway", "Cards.BrightenUp", "Cards.CollisionCourse", "Cards.Compact",
            "Cards.CrashLanding", "Cards.FightThrough", "Cards.Florescence", "Cards.Growth", "Cards.Guards", "Cards.GunkUp",
            "Cards.Jest", "Cards.MightyShield", "Cards.MightyWeapon", "Cards.MourningBlow", "Cards.Overclock",
            "Cards.PrimalForce", "Cards.PunchOfJoy", "Cards.Rummage", "Cards.SelfDeprecate", "Cards.SorrowfulStrike",
            "Cards.Turbo", "Cards.Vitriol", "Powers.EcstasyPower", "Powers.EnnuiPower", "Powers.SentryModePower",
            "Powers.AeonglassDominionPower", "Powers.PersonalHivePower", "Relics.BiiigHug", "Relics.BizarreLamp",
            "Relics.BlessedAntler", "Relics.FuneraryMask", "Relics.RadiantPearl", "Relics.TeaOfDiscourtesy", "Relics.Byrdine",
            "Monsters.Noisebot", "Monsters.SoulFysh", "Monsters.TheInsatiable", "Monsters.Aeonglass", "Monsters.Myte", "Monsters.MechaKnight",
            "Monsters.HauntedShip", "Monsters.EyeWithTeeth", "Monsters.LeafSlimeS", "Monsters.LeafSlimeM", "Monsters.Wriggler",
            "Monsters.Vantom", "Monsters.TwigSlimeM", "Monsters.TestSubject", "Monsters.SlimedBerserker", "Monsters.PhrogParasite",
            "Monsters.Chomper", "Dread.Dominions.SoulFyshDominion", "Powers.PainfulStabsPower", "Powers.WitheringPresencePower", "Cards.TheSun",
            "Potions.CrystallineEuphoria"
        ];

        private static IEnumerable<MethodBase> TargetMethods() => CombatGeneration.Sources.TargetMethods()
            .Concat(PotionEffects.Sources.TargetMethods())
            .Concat(GameModels.DeclaredAsyncMethods(fixedSources)).Distinct();
        private static void Prefix(AbstractModel __instance, out Grant? __state)
        {
            __state = grant.Value;
            grant.Value = new(__instance.Id.Entry);
        }
        private static void Finalizer(Grant? __state) => grant.Value = __state;
    }
}
