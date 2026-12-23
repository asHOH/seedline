using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace Seedline;

internal static class CombatGeneration
{
    private const string Ordinary = "ordinary costs";
    private const string FreeThisTurn = "free this turn";
    private const string FreeThisCombat = "free this combat";
    private static readonly AsyncLocal<Type?> source = new();
    private static readonly Type? metamorphosis;
    internal static bool IsMetamorphosis => source.Value is { } active && active == metamorphosis;
    internal static IReadOnlyDictionary<Type, string> CostGroups { get; }

    static CombatGeneration()
    {
        var groups = new Dictionary<Type, string>();
        Type? Register(string model, string group)
        {
            var type = GameModels.Type(model);
            if (type != null) groups.Add(type, group);
            return type;
        }

        Register("Cards.Stoke", Ordinary);
        Register("Powers.CallOfTheVoidPower", Ordinary);
        Register("Relics.ChoicesParadox", Ordinary);
        Register("Powers.CalamityPower", Ordinary);
        Register("Powers.CreativeAiPower", Ordinary);
        Register("Powers.HelloWorldPower", Ordinary);
        Register("Cards.Jackpot", Ordinary);
        Register("Relics.BigHat", Ordinary);
        Register("Cards.BundleOfJoy", Ordinary);
        Register("Cards.JackOfAllTrades", Ordinary);
        Register("Cards.ManifestAuthority", Ordinary);
        Register("Cards.Quasar", Ordinary);
        Register("Powers.SpectrumShiftPower", Ordinary);
        Register("Relics.OrangeDough", Ordinary);
        Register("Relics.Toolbox", Ordinary);
        Register("Cards.TheHierophant", Ordinary);
        Register("Cards.TheLovers", Ordinary);
        Register("Relics.Ocarina", Ordinary);

        Register("Cards.Discovery", FreeThisTurn);
        Register("Cards.MadScience", FreeThisTurn);
        Register("Relics.VexingPuzzlebox", FreeThisTurn);
        Register("Cards.InfernalBlade", FreeThisTurn);
        Register("Relics.Crossbow", FreeThisTurn);
        Register("Cards.Distraction", FreeThisTurn);
        Register("Cards.Abundance", FreeThisTurn);
        Register("Cards.WhiteNoise", FreeThisTurn);
        Register("Cards.BlotOutTheSky", FreeThisTurn);
        Register("Cards.Splash", FreeThisTurn);

        metamorphosis = Register("Cards.Metamorphosis", FreeThisCombat);
        CostGroups = groups;
    }

    private static CardModel Draw(Player player, string group, (string Id, IReadOnlyList<CardModel> Cards) pool,
        IEnumerable<CardModel> eligible)
    {
        var combat = (CombatState)player.Creature.CombatState!;
        var scope = CombatStateScope.Require(combat);
        var entry = scope.Cards.Draw(scope.Seed, scope.For("card generation", group, pool.Id),
            pool.Cards.Select(c => c.Id.Entry), eligible.Select(c => c.Id.Entry));
        var card = combat.CreateCard(pool.Cards.First(c => c.Id.Entry == entry.Identity), player);
        CardOccurrences.Create(card, entry.Address);
        return card;
    }

    internal static IEnumerable<CardModel> Pool(Player player, CardPoolModel pool) => CardFactory.FilterForCombat(
        pool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint));

    private static (string Id, IReadOnlyList<CardModel> Cards) SequencePool(Player player, string group, CardPoolModel requested)
    {
        var own = player.Character.CardPool;
        var other = requested != own && player.UnlockState.CharacterCardPools.Contains(requested);
        var cards = other
            ? player.UnlockState.CharacterCardPools.Where(p => p != own).SelectMany(p => Pool(player, p))
            : Pool(player, requested);
        if (group == FreeThisCombat || (other && group == FreeThisTurn))
            cards = cards.Where(c => c.Type == CardType.Attack);
        return (other ? "other characters" : requested.Id.Entry, cards.ToArray());
    }

    internal static CardModel DrawTransformation(Player player, CardModel[] eligible) =>
        Draw(player, Ordinary, SequencePool(player, Ordinary, eligible[0].Pool), eligible);

    internal static List<CardModel> Generate(Player player, IEnumerable<CardModel> cards, int count, bool distinct, Type generator)
    {
        var eligible = CardFactory.FilterForCombat(cards).Where(c => c.IsAllowedInRun(player.RunState)).ToArray();
        var result = new List<CardModel>();
        if (count <= 0 || (distinct && eligible.Length == 0))
            return result;
        if (eligible.Length == 0)
            throw new InvalidOperationException("No eligible combat card generation.");
        var group = CostGroups[generator];
        // Even mixed-character requests (The Lovers and Splash) draw from a single sharing pool.
        var pool = SequencePool(player, group, eligible[0].Pool);
        for (var i = 0; i < (distinct ? Math.Min(count, eligible.Length) : count); i++)
        {
            var allowed = distinct ? eligible.Where(c => result.All(r => r.Id != c.Id)) : eligible;
            result.Add(Draw(player, group, pool, allowed));
        }
        return result;
    }

    [HarmonyPatch]
    internal static class Sources
    {
        internal static IEnumerable<MethodBase> TargetMethods() => GameModels.DeclaredAsyncMethods(CostGroups.Keys);
        private static void Prefix(object __instance, out Type? __state)
        {
            __state = source.Value;
            source.Value = __instance.GetType();
        }
        private static void Finalizer(Type? __state) => source.Value = __state;
    }

    [HarmonyPatch]
    private static class Factories
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [AccessTools.Method(typeof(CardFactory), nameof(CardFactory.GetDistinctForCombat)),
            AccessTools.Method(typeof(CardFactory), nameof(CardFactory.GetForCombat))];
        private static bool Prefix(Player player, IEnumerable<CardModel> cards, int count, MethodBase __originalMethod,
            ref IEnumerable<CardModel> __result)
        {
            if (CharacterCompatibility.UseVanillaCards(player) || source.Value is not { } generator)
                return true;
            __result = Generate(player, cards, count, __originalMethod.Name == nameof(CardFactory.GetDistinctForCombat), generator);
            return false;
        }
    }

    [ModelPatch("Powers.MythicFormPower", "BeforeHandDraw", Async = true)]
    private static class MythicForm
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            instructions = RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Rng) && m.Name == nameof(Rng.NextItem),
                AccessTools.Method(typeof(MythicForm), nameof(Choose)));
            return RewardPatches.Replace(instructions, m => m.Name == "CreateCard" && !m.IsGenericMethod,
                AccessTools.Method(typeof(MythicForm), nameof(Created)));
        }
        private static CardModel Choose(Rng rng, IEnumerable<CardModel> cards)
        {
            var player = CombatManager.Instance.DebugOnlyGetState()!.Players[0];
            if (CharacterCompatibility.UseVanillaCards(player)) return rng.NextItem(cards)!;
            return Draw(player, Ordinary, ("Tarot", TarotCards.All), cards);
        }
        private static CardModel Created(ICombatState combat, CardModel card, Player player) =>
            CharacterCompatibility.UseVanillaCards(player) ? combat.CreateCard(card, player) : card;
    }
}
