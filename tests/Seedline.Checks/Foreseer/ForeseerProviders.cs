using System.Diagnostics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;

namespace Seedline.Checks;

// Wrap the installed factories so checks exercise the providers embedded in Seedline.
internal static class ForeseerProviders
{
    internal enum Answer { Seedline, Forced, Pass, Omit }
    internal static Answer Mode { get; set; }
    internal static bool Enabled { get; private set; }
    internal static Func<CombatState, CombatDecisionProvider?> Installed { get; private set; } = null!;
    internal static Func<IRunState, RunDecisionProvider?> InstalledRun { get; private set; } = null!;
    internal static List<(int Attempt, ModelId Id)> Grants { get; } = [];
    internal static List<(int Attempts, ModelId?[] Slots, RunDecisionProvider Provider)> Batches { get; } = [];
    internal static int DropRolls { get; private set; }
    internal static int Attempts { get; private set; }
    internal sealed record Hit(int Attempt, string Source, int Candidates, uint? Target);
    internal sealed record Offer(int Attempt, string Id, int Price, bool Copied);
    internal static List<Hit> Hits { get; } = [];
    internal static List<Offer> Offers { get; } = [];
    internal static List<PotionModel> EventPotions { get; } = [];
    internal static List<(int Attempt, PotionModel Potion, bool Copied)> RewardPotions { get; } = [];
    internal static List<(string Source, ModelId Id)> OrbPicks { get; } = [];
    internal static List<ModelId> Channels { get; } = [];

    private static List<Func<CombatState, CombatDecisionProvider?>> Factories =>
        (List<Func<CombatState, CombatDecisionProvider?>>)AccessTools.Field(typeof(PredictionApi), "CombatFactories").GetValue(null)!;

    internal static void Register(bool baseline)
    {
        var factories = Factories;
        var runs = (List<Func<IRunState, RunDecisionProvider?>>)AccessTools.Field(typeof(PredictionApi), "RunFactories").GetValue(null)!;
        Installed = factories.Single();
        InstalledRun = runs.Single();
        if (baseline)
        {
            factories.Clear();
            runs.Clear();
            return;
        }
        factories[0] = combat => Installed(combat) is { } provider ? new RecordingCombat(++Attempts, provider) : null;
        runs[0] = run => InstalledRun(run) is { } provider ? new RecordingPotions(++Attempts, provider) : null;
        Enabled = true;
    }

    // Measure the unwrapped provider on the same combat, alternating order after warmup.
    internal static void MeasureTargets(Func<object?> predict)
    {
        var factories = Factories;
        var recording = factories.Single();
        const int count = 16;
        (double Us, long Bytes) Sample(bool enabled)
        {
            factories.Clear();
            if (enabled) factories.Add(Installed);
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < count; i++)
                if (predict() == null) throw new InvalidOperationException("Missing combat forecast.");
            return (Stopwatch.GetElapsedTime(start).TotalMicroseconds / count, (GC.GetAllocatedBytesForCurrentThread() - bytes) / count);
        }
        try
        {
            Sample(false);
            Sample(true);
            for (var i = 0; i < 8; i++)
            {
                var first = Sample(i % 2 == 0);
                var second = Sample(i % 2 != 0);
                var (off, on) = i % 2 == 0 ? (second, first) : (first, second);
                GD.Print($"RF targeting per forecast: off {off.Us:F1} us {off.Bytes} B, on {on.Us:F1} us {on.Bytes} B");
            }
        }
        finally
        {
            factories.Clear();
            factories.Add(recording);
        }
    }

    private sealed class RecordingCombat(int attempt, CombatDecisionProvider provider) : CombatDecisionProvider
    {
        public override Decision<Creature> PickTarget(RandomTargetContext context)
        {
            if (Mode == Answer.Forced) return Decision.Handled(context.Candidates[0]);
            var result = provider.PickTarget(context);
            if (result.Kind == DecisionKind.Handled)
                Hits.Add(new(attempt, context.Source.Id.Entry, context.Candidates.Count, result.Value.CombatId));
            return result;
        }

        public override Decision<OrbModel> PickOrb(RandomOrbContext context)
        {
            var result = provider.PickOrb(context);
            if (result.Kind == DecisionKind.Handled) OrbPicks.Add((context.Source.Id.Entry, result.Value.Id));
            return result;
        }

        public override void OnRandomOrbChanneled(RandomOrbContext context, OrbModel orb)
        {
            Channels.Add(orb.Id);
            provider.OnRandomOrbChanneled(context, orb);
        }
    }

    private sealed class RecordingPotions(int attempt, RunDecisionProvider provider) : RunDecisionProvider
    {
        public override RunDecisionProvider? Fork() =>
            provider.Fork() is { } branch ? new RecordingPotions(++Attempts, branch) : null;

        public override Decision<PotionModel> PickRandomPotion(RandomPotionContext context) =>
            provider.PickRandomPotion(context);

        public override void OnRandomPotionProcured(RandomPotionContext context, PotionModel potion)
        {
            Grants.Add((attempt, potion.Id));
            provider.OnRandomPotionProcured(context, potion);
        }

        public override Decision<RandomPotionBatchHandler> ProcureRandomPotions(RandomPotionBatchContext context)
        {
            var decision = provider.ProcureRandomPotions(context);
            if (decision.Kind != DecisionKind.Handled) return decision;
            return Decision<RandomPotionBatchHandler>.Handled(batch =>
            {
                decision.Value(batch);
                // RF catches handler exceptions and keeps partial grants. Record only completed batches.
                var attempts = (int)AccessTools.Field(typeof(RandomPotionBatch), "_index").GetValue(batch)!;
                Batches.Add((attempts, context.Player.PotionSlots.Select(p => p?.Id).ToArray(), provider));
            });
        }

        public override Decision<bool> RollPotionReward(PotionRewardRollContext context)
        {
            var result = provider.RollPotionReward(context);
            if (result.Kind == DecisionKind.Handled) DropRolls++;
            return result;
        }

        public override Decision<PotionModel> PickPotionReward(PotionRewardContext context)
        {
            var result = provider.PickPotionReward(context);
            if (result.Kind == DecisionKind.Handled)
                RewardPotions.Add((attempt, result.Value, context.Player.RunState != RunManager.Instance.DebugOnlyGetState()));
            return result;
        }

        public override Decision<PotionModel> PickUniformPotion(UniformPotionContext context)
        {
            var result = provider.PickUniformPotion(context);
            if (result.Kind == DecisionKind.Handled) EventPotions.Add(result.Value);
            return result;
        }

        public override Decision<PotionRestockResult> RestockPotion(PotionRestockContext context)
        {
            if (Mode == Answer.Pass) return Decision<PotionRestockResult>.NotHandled;
            if (Mode == Answer.Omit) return Decision<PotionRestockResult>.Unsupported;
            if (Mode == Answer.Forced) return Decision.Handled(new PotionRestockResult(context.Candidates[0], 250));

            var result = provider.RestockPotion(context);
            if (result.Kind == DecisionKind.Handled)
                Offers.Add(new(attempt, result.Value.Potion.Id.Entry, result.Value.PriceBeforeModifiers,
                    context.Entry.Player.RunState != RunManager.Instance.DebugOnlyGetState()));
            return result;
        }
    }
}
