using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;

namespace Seedline.Checks;

// Pilot only. Neither assembly nor registration is part of a normal Seedline build.
internal static class ForeseerProviders
{
    internal enum Answer { Seedline, Forced, Pass, Omit }
    internal static Answer Mode { get; set; }
    internal static bool Enabled { get; private set; }
    internal static int Attempts { get; private set; }
    internal sealed record Hit(int Attempt, string Source, int Candidates, uint? Target, long Position);
    internal sealed record Offer(int Attempt, string Id, int Price, bool Copied);
    internal static List<Hit> Hits { get; } = [];
    internal static List<Offer> Offers { get; } = [];

    internal static void Register()
    {
        if (ModEntry.GameBuild == "") return;
        PredictionApi.RegisterCombatProvider(combat =>
            RunScope.Bypasses(combat.RunState) || CharacterCompatibility.IsModdedRun
                ? null : new Targets(++Attempts, combat, CombatStateScope.Require(combat)));
        PredictionApi.RegisterRunProvider(run =>
            RunScope.Bypasses(run) ? null : new Potions(++Attempts, RunCheckpoints.Require((RunState)run)));
        Enabled = true;
    }

    private sealed class Targets(int attempt, CombatState combat, CombatStateScope scope) : CombatDecisionProvider
    {
        private readonly RandomState random = scope.Random.Copy();
        private readonly RandomAddress sequence = scope.For("targeting", "Direct damage");
        private readonly string seed = scope.Seed;
        private readonly Dictionary<uint, string> keys = combat.Enemies.Where(e => e.CombatId.HasValue)
            .ToDictionary(e => e.CombatId!.Value, e => EnemyOccurrences.Info(e).Address.Key);

        public override Decision<Creature> PickTarget(RandomTargetContext context)
        {
            if (context.Source is not (SwordBoomerang or ParryingShield) || !context.Candidates[0].IsEnemy)
                return Decision<Creature>.NotHandled;
            var candidates = context.Candidates;
            Creature chosen;
            if (Mode == Answer.Forced || candidates.Count == 1)
                chosen = candidates[0];
            else
            {
                if (candidates.Any(e => e.CombatId is not { } id || !keys.ContainsKey(id)))
                    return Decision<Creature>.Unsupported;
                var opportunity = sequence.At(random.Advance(sequence));
                chosen = candidates.OrderBy(e => AddressRandom.UInt64(seed, opportunity.With(keys[e.CombatId!.Value])))
                    .ThenBy(e => keys[e.CombatId!.Value], StringComparer.Ordinal).First();
            }
            Hits.Add(new(attempt, context.Source.Id.Entry, candidates.Count, chosen.CombatId, random.Position(sequence)));
            return Decision.Handled(chosen);
        }
    }

    private sealed class Potions(int attempt, CheckpointState state) : RunDecisionProvider
    {
        private readonly string seed = state.Seed;
        private readonly RandomState random = state.Random.Copy();
        private readonly RewardState rewards = state.Rewards.Copy();

        public override Decision<PotionRestockResult> RestockPotion(PotionRestockContext context)
        {
            if (Mode == Answer.Pass) return Decision<PotionRestockResult>.NotHandled;
            if (Mode == Answer.Omit) return Decision<PotionRestockResult>.Unsupported;
            if (Mode == Answer.Forced) return Decision.Handled(new PotionRestockResult(context.Candidates[0], 250));

            // Courier has no blacklist. Use the copied supply directly because RewardState.Draw emits a live trace.
            var roll = random.NextUnit(RandomAddress.For("potion rarity", "Courier", "standard"));
            var rarity = roll < 0.1 ? PotionRarity.Rare : roll < 0.35 ? PotionRarity.Uncommon : PotionRarity.Common;
            var pool = context.Candidates.Where(p => p.Rarity == rarity).ToDictionary(p => p.Id.Entry, StringComparer.Ordinal);
            if (pool.Count == 0) return Decision<PotionRestockResult>.Unsupported;
            var ids = pool.Keys.Order(StringComparer.Ordinal).ToArray();
            var address = RandomAddress.For("potion identity", "Courier", rarity.ToString());
            var draw = rewards.Supply(address).Draw(ids.ToHashSet(StringComparer.Ordinal), index =>
            {
                var slot = address.At(index);
                return new(ids[AddressRandom.IntInclusive(seed, slot, 0, ids.Length - 1)], slot.Key);
            }, remove: true)!;
            var unit = AddressRandom.Unit(AddressRandom.UInt64(seed, RandomAddress.For("base price").With(draw.Address)));
            int baseCost = rarity switch { PotionRarity.Rare => 100, PotionRarity.Uncommon => 75, _ => 50 };
            var price = Mathf.RoundToInt(baseCost * (float)(0.95 + 0.10 * unit));
            Offers.Add(new(attempt, draw.Identity, price, context.Entry.Player.RunState != RunManager.Instance.DebugOnlyGetState()));
            return Decision.Handled(new PotionRestockResult(pool[draw.Identity], price));
        }
    }
}
