using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace Seedline;

internal static class CombatSelection
{
    private sealed class SelectionSource(AbstractModel model)
    {
        internal AbstractModel Model { get; } = model;
        internal int PowerCellTaken;
        internal int PowerCellTier;
    }
    private static readonly AsyncLocal<SelectionSource?> source = new();
    private static readonly (string Type, string Method)[] methodSpecs =
    [
        ("Cards.Cinder", "OnPlay"), ("Cards.TrueGrit", "OnPlay"),
        ("Cards.Thrash", "OnPlay"), ("Cards.HiddenGem", "OnPlay"),
        ("Relics.MummifiedHand", "AfterCardPlayed"),
        ("Relics.Bookmark", "AfterFlush"),
        ("Relics.JeweledMask", "BeforeHandDraw"),
        ("Powers.SimpletonPower", "AfterAutoPostPlayPhaseEntered"),
        ("Powers.StampedePower", "AfterAutoPostPlayPhaseEntered"),
        ("Cards.BeatDown", "OnPlay"), ("Cards.Uproar", "OnPlay"),
        ("Cards.Catastrophe", "OnPlay"), ("Cards.DrainPower", "OnPlay"),
        ("Relics.StoneCracker", "AfterRoomEntered"),
        ("Powers.AggressionPower", "BeforeSideTurnStart"),
        ("Powers.EcstasyPower", "AfterPlayerTurnStart"),
        ("Cards.PunchOfJoy", "OnPlay"), ("Cards.SeekerStrike", "OnPlay"),
        ("Cards.Growth", "OnPlay"),
        ("Cards.TheFool", "OnPlay"), ("Relics.PowerCell", "BeforeSideTurnStart"),
        ("Cards.Anointed", "OnPlay"), ("Cards.TheWorld", "OnPlay")
    ];

    internal static string Group(AbstractModel model) => model.Id.Entry switch
    {
        "CINDER" or "TRUE_GRIT" => "exhaust",
        "DRAIN_POWER" or "STONE_CRACKER" => "upgrade",
        "ANOINTED" or "JEWELED_MASK" or "POWER_CELL" or "THE_WORLD" => "return",
        "BEAT_DOWN" or "UPROAR" or "STAMPEDE_POWER" or "SIMPLETON_POWER" or "THE_FOOL" => "auto-play",
        "PUNCH_OF_JOY" or "ECSTASY_POWER" or "GROWTH" => "Sadness conversion",
        _ => model.Id.Entry
    };

    internal static List<CardModel> Select(IEnumerable<CardModel> candidates, int count, string group,
        bool preserveWhole = false, bool incidental = true)
    {
        var eligible = candidates.ToArray();
        count = Math.Clamp(count, 0, eligible.Length);
        DecisionTrace.Record("combat-selection", () => new
        {
            group,
            count,
            rule = count == 0 ? "empty" : eligible.Length == 1 ? "singleton" : preserveWhole && count == eligible.Length ? "whole set" : "clocks",
            candidates = eligible.Select(c => new { identity = c.Id.Entry, occurrence = CombatCards.Find(c)?.Address, key = CombatCards.Find(c)?.Key }),
            incidental = preserveWhole && count == eligible.Length && eligible.Length > 1 && incidental
        });
        if (count == 0)
            return [];
        if (eligible.Length == 1)
            return [eligible[0]];
        var scope = CombatStateScope.Require((CombatState)eligible[0].Owner.Creature.CombatState!);
        if (preserveWhole && count == eligible.Length)
            return incidental ? Incidental(eligible, scope) : eligible.ToList();
        var address = scope.For("combat card selection", group);
        var keys = scope.Selection.Select(scope.Seed, address, eligible.Select(c => CombatCards.Info(c).Key), count);
        var selected = keys.Select(k => eligible.Single(c => CombatCards.Info(c).Key == k)).ToList();
        foreach (var key in keys)
            scope.Selection.Renew(scope.Seed, address, key);
        return selected;
    }

    private static List<CardModel> Incidental(IEnumerable<CardModel> cards, CombatStateScope scope)
    {
        var result = cards.OrderBy(c => CombatCards.Info(c).Address, StringComparer.Ordinal).ToList();
        var address = scope.For("incidental shuffle");
        for (var i = result.Count - 1; i > 0; i--)
        {
            var j = scope.Random.NextIntInclusive(address, 0, i);
            (result[i], result[j]) = (result[j], result[i]);
        }
        DecisionTrace.Record("incidental-order", () => new { seed = scope.Seed, address = address.Key, after = scope.Random.Position(address), order = result.Select(c => CombatCards.Info(c).Address) });
        return result;
    }

    private static List<CardModel> Choose(IEnumerable<CardModel> candidates, int count)
    {
        var current = source.Value ?? throw new InvalidOperationException("Missing combat selection source.");
        var model = current.Model;
        var id = model.Id.Entry;
        var eligible = candidates.ToArray();
        var whole = id is "ANOINTED" or "DRAIN_POWER" or "STONE_CRACKER" or "SEEKER_STRIKE" or "AGGRESSION_POWER" or "POWER_CELL" or "THE_WORLD" or "ECSTASY_POWER" or "PUNCH_OF_JOY";
        if (id is "ANOINTED" or "AGGRESSION_POWER" or "POWER_CELL" or "THE_WORLD" && eligible.Length > 0)
            whole &= CardPile.MaxCardsInHand - eligible[0].Owner.PlayerCombatState!.Hand.Cards.Count >= Math.Min(count, eligible.Length);
        return Select(eligible, count, Group(model), whole, id != "SEEKER_STRIKE");
    }

    private static CardModel? One(Rng rng, IEnumerable<CardModel> cards) =>
        source.Value == null ? rng.NextItem(cards) : Choose(cards, 1).FirstOrDefault();
    private static IEnumerable<CardModel> Batch(IEnumerable<CardModel> cards, int count, Rng rng) =>
        source.Value == null ? cards.TakeRandom(count, rng) : Choose(cards, count);
    private static List<T> Stable<T>(List<T> cards, Rng rng) where T : CardModel =>
        source.Value == null ? cards.StableShuffle(rng) : Ordered(cards);
    private static List<T> Unstable<T>(List<T> cards, Rng rng) where T : CardModel =>
        source.Value == null ? cards.UnstableShuffle(rng) : Ordered(cards);

    private static List<T> Ordered<T>(List<T> cards) where T : CardModel
    {
        var current = source.Value ?? throw new InvalidOperationException("Missing combat selection source.");
        var id = current.Model.Id.Entry;
        var count = current.Model switch
        {
            CardModel card when id is "BEAT_DOWN" or "SEEKER_STRIKE" or "PUNCH_OF_JOY" => card.DynamicVars.Cards.IntValue,
            RelicModel relic when id == "STONE_CRACKER" => relic.DynamicVars.Cards.IntValue,
            RelicModel relic when id == "POWER_CELL" => Math.Max(0, relic.DynamicVars.Cards.IntValue - current.PowerCellTaken),
            PowerModel power when id is "AGGRESSION_POWER" or "ECSTASY_POWER" => power.Amount,
            _ => 1
        };
        if (count <= 0)
            return cards;
        List<CardModel> selected;
        if (id == "POWER_CELL" && current.PowerCellTier++ > 0)
        {
            // Innate fallback orders the entire tier without consuming its return clocks.
            selected = cards.Count < 2 ? cards.Cast<CardModel>().ToList() :
                Incidental(cards, CombatStateScope.Require((CombatState)cards[0].Owner.Creature.CombatState!));
        }
        else
            selected = Choose(cards, count);
        if (id == "POWER_CELL")
            current.PowerCellTaken += Math.Min(count, cards.Count);
        var remainder = cards.Where(c => !selected.Contains(c)).ToArray();
        cards.Clear();
        cards.AddRange(selected.Cast<T>());
        cards.AddRange(remainder);
        return cards;
    }

    [HarmonyPatch]
    private static class Context
    {
        private static IEnumerable<MethodBase> TargetMethods() => GameModels.Methods(methodSpecs);
        private static void Prefix(AbstractModel __instance, out SelectionSource? __state)
        {
            __state = source.Value;
            var player = HookPlayerChoiceContext.GetOwner(__instance, null);
            source.Value = CombatCards.UseVanilla(player) ? null : new(__instance);
        }
        private static void Finalizer(SelectionSource? __state) => source.Value = __state;
    }

    [HarmonyPatch]
    private static class Selectors
    {
        private static IEnumerable<MethodBase> TargetMethods() => GameModels.Methods(methodSpecs).Select(m =>
            m.GetCustomAttribute<AsyncStateMachineAttribute>() is { } async
                ? AccessTools.Method(async.StateMachineType, "MoveNext") : m);
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var count = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.operand is MethodInfo method && method.IsGenericMethod &&
                    (instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt))
                {
                    MethodInfo? replacement = null;
                    if (method.DeclaringType == typeof(Rng) && method.Name == nameof(Rng.NextItem) && method.GetGenericArguments()[0] == typeof(CardModel))
                        replacement = AccessTools.Method(typeof(CombatSelection), nameof(One));
                    else if (method.DeclaringType == typeof(IEnumerableExtensions) && method.Name == nameof(IEnumerableExtensions.TakeRandom))
                        replacement = AccessTools.Method(typeof(CombatSelection), nameof(Batch));
                    else if (method.DeclaringType == typeof(ListExtensions) && method.Name is nameof(ListExtensions.StableShuffle) or nameof(ListExtensions.UnstableShuffle))
                        replacement = AccessTools.Method(typeof(CombatSelection),
                            method.Name == nameof(ListExtensions.StableShuffle) ? nameof(Stable) : nameof(Unstable)).MakeGenericMethod(method.GetGenericArguments());
                    if (replacement != null)
                    {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = replacement;
                        count++;
                    }
                }
                yield return instruction;
            }
            var type = __originalMethod.DeclaringType!;
            if (type.DeclaringType != null)
                type = type.DeclaringType;
            var expected = type.Name switch
            {
                "MummifiedHand" => 4,
                "Uproar" or "Catastrophe" or "PowerCell" => 2,
                _ => 1
            };
            if (count != expected)
                throw new InvalidOperationException($"Expected {expected} combat selection calls in {type.Name}, found {count}.");
        }
    }

    [ModelPatch("Monsters.ThievingHopper", "ThieveryMove", Async = true)]
    private static class Hopper
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Rng) && m.Name == nameof(Rng.NextItem),
                AccessTools.Method(typeof(Hopper), nameof(Choose)));
        private static CardModel? Choose(Rng rng, IEnumerable<CardModel> cards)
        {
            var eligible = cards.ToArray();
            if (eligible.Length == 0)
                return null;
            if (CombatCards.UseVanilla(eligible[0].Owner))
                return rng.NextItem(eligible);
            var scope = CombatStateScope.Require((CombatState)eligible[0].Owner.Creature.CombatState!);
            return eligible.OrderBy(c => AddressRandom.UInt64(scope.Seed,
                RandomAddress.For("Thieving Hopper").With(CardOccurrences.Info(c.DeckVersion!).Key)))
                .ThenBy(c => CardOccurrences.Info(c.DeckVersion!).Key, StringComparer.Ordinal).First();
        }
    }
}
