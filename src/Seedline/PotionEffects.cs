using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class PotionEffects
{
    private sealed record Opportunity(long Ordinal, int? Step);
    private sealed record Generation(PotionModel Potion, RewardState Supply)
    {
        internal (List<CardModel> Cards, JsonArray Records)? Offer;
    }
    private static readonly AsyncLocal<Generation?> generating = new();
    private static readonly string[] generators =
    ["Potions.AttackPotion", "Potions.SkillPotion", "Potions.PowerPotion",
        "Potions.ColorlessPotion", "Potions.CosmicConcoction", "Potions.OrobicAcid", "Potions.BottledSong"];
    private static readonly HashSet<string> trackedIds =
    ["ATTACK_POTION", "SKILL_POTION", "POWER_POTION", "COLORLESS_POTION",
        "COSMIC_CONCOCTION", "OROBIC_ACID", "BOTTLED_SONG", "SNECKO_OIL"];
    private static readonly ConditionalWeakTable<PotionModel, Opportunity> committed = new();
    private static readonly ConditionalWeakTable<PotionReward, object> cauldronRewards = new();
    private static readonly ConditionalWeakTable<PotionReward, object> skippedRewards = new();

    internal static RandomAddress Counter(string type) => RandomAddress.For("potion effect", type);
    private static Opportunity Effect(PotionModel potion) => committed.TryGetValue(potion, out var opportunity)
        ? opportunity : throw new InvalidOperationException("Potion effect has not committed.");
    internal static long EffectOrdinal(PotionModel potion) => Effect(potion).Ordinal;

    private static List<CardModel> Generate(Player player, Generation generation, IEnumerable<CardModel> cards, int count)
    {
        var potion = generation.Potion;
        var options = CardFactory.FilterForCombat(cards).Where(c => c.IsAllowedInRun(player.RunState)).ToArray();
        var pool = potion.Id.Entry switch
        {
            "OROBIC_ACID" => CombatGeneration.Pool(player, player.Character.CardPool),
            "BOTTLED_SONG" => player.UnlockState.CharacterCardPools.SelectMany(p => CombatGeneration.Pool(player, p))
                .Where(c => c.Tags.Any(t => t is CardTag.Wah or CardTag.Cho or CardTag.Ki)),
            _ => options
        };
        var identities = pool.ToArray();
        var effect = Effect(potion);
        var address = RandomAddress.For("potion card generation", potion.Id.Entry).At(effect.Ordinal);
        var state = RunCheckpoints.Require((RunState)player.RunState);
        var result = new List<CardModel>();
        for (var i = 0; i < Math.Min(count, options.Length); i++)
        {
            var entry = generation.Supply.Draw(state.Seed, address, identities.Select(c => c.Id.Entry),
                options.Where(c => result.All(r => r.Id != c.Id)).Select(c => c.Id.Entry));
            var card = player.Creature.CombatState!.CreateCard(identities.First(c => c.Id.Entry == entry.Identity), player);
            CardOccurrences.Create(card, entry.Address);
            result.Add(card);
        }
        if (effect.Step is int step && result.Count > 0)
        {
            var records = state.Comparison.RecordPotionCards(step, result.Select(c => c.Id.ToString()));
            if (result.Count == 3) generation.Offer = (result, records);
        }
        return result;
    }

    internal static Task<CardModel?> ObserveChoice(Task<CardModel?> task, IReadOnlyList<CardModel> cards)
    {
        if (generating.Value?.Offer is not { } offer || !offer.Cards.SequenceEqual(cards)) return task;
        return RecordChoice(task, offer.Cards, offer.Records);
    }

    private static async Task<CardModel?> RecordChoice(Task<CardModel?> task, List<CardModel> cards, JsonArray records)
    {
        var selected = await task;
        if (selected != null) records[cards.IndexOf(selected)]!["chosen"] = true;
        return selected;
    }

    [HarmonyPatch]
    internal static class Sources
    {
        internal static IEnumerable<MethodBase> TargetMethods() => generators.Select(t => GameModels.Method(t, "OnUse")).OfType<MethodBase>();
        private static void Prefix(PotionModel __instance, out Generation? __state)
        {
            __state = generating.Value;
            generating.Value = new(__instance, new());
        }
        private static void Finalizer(Generation? __state) => generating.Value = __state;
    }

    [HarmonyPatch]
    private static class Factory
    {
        private static IEnumerable<MethodBase> TargetMethods() => generators.Select(t => GameModels.Method(t, "OnUse", async: true)).OfType<MethodBase>();
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(CardFactory) && m.Name == nameof(CardFactory.GetDistinctForCombat),
                AccessTools.Method(typeof(Factory), nameof(Create)), __originalMethod.DeclaringType!.DeclaringType!.Name == "OrobicAcid" ? 3 : 1);
        private static IEnumerable<CardModel> Create(Player player, IEnumerable<CardModel> cards, int count, Rng rng)
        {
            if (CharacterCompatibility.UseVanillaCards(player))
                return CardFactory.GetDistinctForCombat(player, cards, count, rng);
            var generation = generating.Value ?? throw new InvalidOperationException("Missing potion generation source.");
            return Generate(player, generation, cards, count);
        }
    }

    private static Opportunity Consume(Player player, string type, string action)
    {
        var run = (RunState)player.RunState;
        var state = RunCheckpoints.Require(run);
        var random = state.Random;
        var counter = Counter(type);
        var ordinal = random.Position(counter);
        var granted = RandomAddress.For("Cauldron exemption", type);
        var consumed = RandomAddress.For("Cauldron exemption consumed", type);
        var exemptions = random.Position(granted) - random.Position(consumed);
        if (exemptions > 0)
            random.Advance(consumed);
        else
            random.Advance(counter);
        var reason = exemptions > 0 ? "exempt" : "advanced";
        var step = state.Comparison.RecordStep(run.TotalFloor, counter, ordinal, random.Position(counter), action, reason);
        DecisionTrace.Record("potion-effect", () => new
        {
            type,
            action,
            reason,
            address = counter.Key,
            before = ordinal,
            after = random.Position(counter),
            exemptionsBefore = exemptions,
            exemptionsAfter = random.Position(granted) - random.Position(consumed)
        });
        return new(ordinal, step);
    }

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.RemoveBeforeUse))]
    private static class UsingPotion
    {
        [ThreadStatic] internal static PotionModel? Current;
        private static void Prefix(PotionModel __instance, out PotionModel? __state)
        {
            __state = Current;
            Current = __instance;
        }
        private static void Finalizer(PotionModel? __state) => Current = __state;
    }

    [HarmonyPatch(typeof(Player), "RemovePotionInternal")]
    private static class Removed
    {
        private static void Postfix(Player __instance, PotionModel potion)
        {
            if (!CharacterCompatibility.UseVanillaCards(__instance) && trackedIds.Contains(potion.Id.Entry))
                committed.AddOrUpdate(potion, Consume(__instance, potion.Id.Entry,
                    UsingPotion.Current == potion ? "use" : "discard-or-trade"));
        }
    }

    [HarmonyPatch(typeof(PotionReward), nameof(PotionReward.OnSkipped))]
    private static class Skipped
    {
        private static void Postfix(PotionReward __instance, bool ____wasTaken)
        {
            if (CharacterCompatibility.UseVanillaCards(__instance.Player) ||
                ____wasTaken || __instance.Potion is not { } potion || !trackedIds.Contains(potion.Id.Entry) ||
                skippedRewards.TryGetValue(__instance, out _))
                return;
            Consume(__instance.Player, potion.Id.Entry, "skip");
            skippedRewards.Add(__instance, new());
        }
    }

    [HarmonyPatch]
    private static class BlockedReward
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(PotionReward), "OnSelect");
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(PotionCmd) && m.Name == nameof(PotionCmd.TryToProcure),
                AccessTools.Method(typeof(BlockedReward), nameof(Procure)));
        private static async Task<PotionProcureResult> Procure(PotionModel potion, Player player, int slotIndex)
        {
            var result = await PotionCmd.TryToProcure(potion, player, slotIndex);
            // Vanilla dismisses blocked rewards as taken, so OnSkipped will not consume them.
            if (result.failureReason == PotionProcureFailureReason.NotAllowed &&
                !CharacterCompatibility.UseVanillaCards(player) && trackedIds.Contains(potion.Id.Entry))
                Consume(player, potion.Id.Entry, "blocked");
            return result;
        }
    }

    [ModelPatch("Relics.Cauldron", "GenerateRewards")]
    private static class CauldronOffers
    {
        private static void Postfix(List<Reward> __result)
        {
            foreach (var reward in __result.OfType<PotionReward>())
                cauldronRewards.Add(reward, new());
        }
    }

    [HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeginRewardsSet))]
    private static class Offered
    {
        private static void Prefix(RewardsSet set)
        {
            if (CharacterCompatibility.UseVanillaCards(set.Player)) return;
            foreach (var reward in set.Rewards.OfType<PotionReward>())
                if (cauldronRewards.Remove(reward) && reward.Potion is { } potion && trackedIds.Contains(potion.Id.Entry))
                {
                    var run = (RunState)set.Player.RunState;
                    var state = RunCheckpoints.Require(run);
                    var random = state.Random;
                    var type = potion.Id.Entry;
                    var granted = RandomAddress.For("Cauldron exemption", type);
                    var before = random.Advance(granted);
                    state.Comparison.RecordStep(run.TotalFloor, granted, before, before + 1, "grant", type);
                    DecisionTrace.Record("cauldron-exemption", () => new
                    {
                        type,
                        action = "grant",
                        address = granted.Key,
                        before,
                        after = before + 1,
                        available = before + 1 - random.Position(RandomAddress.For("Cauldron exemption consumed", type))
                    });
                }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeRoomEntered))]
    private static class ExpireExemptions
    {
        private static void Prefix(IRunState runState)
        {
            if (RunScope.Bypasses(runState) || CharacterCompatibility.IsModdedRun) return;
            var run = (RunState)runState;
            var state = RunCheckpoints.Require(run);
            var random = state.Random;
            foreach (var id in trackedIds)
            {
                var granted = random.Position(RandomAddress.For("Cauldron exemption", id));
                var consumed = RandomAddress.For("Cauldron exemption consumed", id);
                var before = random.Position(consumed);
                while (random.Position(consumed) < granted)
                    random.Advance(consumed);
                if (before < granted)
                {
                    state.Comparison.RecordStep(run.TotalFloor, consumed, before, granted, "expire", id);
                    DecisionTrace.Record("cauldron-exemption", () => new
                    {
                        type = id,
                        action = "expire",
                        address = consumed.Key,
                        before,
                        after = granted,
                        available = 0
                    });
                }
            }
        }
    }
}
