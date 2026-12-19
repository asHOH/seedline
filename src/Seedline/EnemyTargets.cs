using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace Seedline;

internal static class EnemyTargets
{
    internal const string DamageGroup = "Direct damage";
    internal const string LightningGroup = "Lightning";
    internal const string RelicGroup = "Forgotten Soul / Obsidian Vice";
    internal const string OtherGroup = "Other";

    internal static string CardGroup(CardModel card) => card.Type == CardType.Attack ||
        card.Id.Entry is "BUBBLE_BUBBLE" or "CAPTURE_SPIRIT" or "DEADLY_POISON" or "JUDGEMENT" or "KNIFE_TRAP" or "SNAKEBITE"
        ? DamageGroup : OtherGroup;

    internal static Creature? Select(IEnumerable<Creature> candidates, string group)
    {
        var eligible = candidates.ToArray();
        if (eligible.Length < 2)
            return eligible.FirstOrDefault();
        var scope = CombatStateScope.Require((CombatState)eligible[0].CombatState!);
        return Roll(eligible, scope.Seed, scope.Random, scope.For("targeting", group), c => EnemyOccurrences.Info(c).Address.Key);
    }

    internal static Creature Roll(IReadOnlyList<Creature> eligible, string seed, RandomState random, RandomAddress sequence,
        Func<Creature, string> key)
    {
        var opportunity = sequence.At(random.Advance(sequence));
        return eligible.OrderBy(c => AddressRandom.UInt64(seed, opportunity.With(key(c))))
            .ThenBy(key, StringComparer.Ordinal).First();
    }

    private static Creature? Choose(Rng rng, IEnumerable<Creature> candidates, string group) =>
        RunScope.IsBypassed || CharacterCompatibility.IsModdedRun ? rng.NextItem(candidates) : Select(candidates, group);
    private static Creature? Damage(Rng rng, IEnumerable<Creature> candidates) => Choose(rng, candidates, DamageGroup);
    private static Creature? Lightning(Rng rng, IEnumerable<Creature> candidates) => Choose(rng, candidates, LightningGroup);
    private static Creature? Relics(Rng rng, IEnumerable<Creature> candidates) => Choose(rng, candidates, RelicGroup);
    private static Creature? Other(Rng rng, IEnumerable<Creature> candidates) => Choose(rng, candidates, OtherGroup);
    private static Creature? AutoTarget(Rng rng, IEnumerable<Creature> candidates, CardModel card)
    {
        // Ally targeting is outside the enemy-target policy.
        return card.TargetType == TargetType.AnyAlly ? rng.NextItem(candidates) : Choose(rng, candidates, CardGroup(card));
    }

    private static bool IsTargetRoll(MethodInfo method) => method.DeclaringType == typeof(Rng) && method.Name == nameof(Rng.NextItem) &&
        method.GetGenericArguments().SequenceEqual([typeof(Creature)]);

    private static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions, string method) =>
        RewardPatches.Replace(instructions, IsTargetRoll, AccessTools.Method(typeof(EnemyTargets), method));

    [HarmonyPatch]
    private static class DamageSources
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            GameModels.AsyncMethods(
                ("Cards.BeatDown", "OnPlay"),
                ("Cards.BouncingFlask", "OnPlay"),
                ("Powers.CacophonyPower", "AfterCardDrawn"),
                ("Powers.HauntPower", "AfterCardPlayed"),
                ("Powers.ViolentChordPower", "AfterCardPlayed"),
                ("Powers.JuggernautPower", "AfterBlockGained"),
                ("Powers.SerpentFormPower", "AfterCardPlayed"),
                ("Relics.Tingsha", "AfterCardDiscarded"),
                ("Relics.Kusarigama", "AfterCardPlayed"),
                ("Relics.ParryingShield", "AfterSideTurnEnd"))
            .Prepend(RewardPatches.AsyncMethod(typeof(AttackCommand), "ExecuteInternal"));
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => Replace(instructions, nameof(Damage));
    }

    [ModelPatch("Orbs.LightningOrb", "ApplyLightningDamage", Async = true)]
    private static class LightningSource
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => Replace(instructions, nameof(Lightning));
    }

    [HarmonyPatch]
    private static class RelicSources
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            GameModels.AsyncMethods(
                ("Relics.ForgottenSoul", "AfterCardExhausted"),
                ("Relics.ObsidianVice", "BeforeSideTurnEnd"));
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => Replace(instructions, nameof(Relics));
    }

    [ModelPatch("Powers.CountdownPower", "AfterSideTurnStart", Async = true)]
    private static class Countdown
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => Replace(instructions, nameof(Other));
    }

    [HarmonyPatch]
    private static class AutoPlayTargets
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(CardCmd), nameof(CardCmd.AutoPlay));
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            // Read the operation's card even when callers inline the AutoPlay async entry point.
            var card = AccessTools.Field(__originalMethod.DeclaringType, "card");
            return RewardPatches.Replace(instructions, IsTargetRoll, AccessTools.Method(typeof(EnemyTargets), nameof(AutoTarget)),
                expected: 2, loadArguments: () => [new(OpCodes.Ldarg_0), new(OpCodes.Ldfld, card)]);
        }
    }
}
