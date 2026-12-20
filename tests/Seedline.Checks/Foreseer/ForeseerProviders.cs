using System.Diagnostics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;

namespace Seedline.Checks;

// Observe the installed combat provider. The Courier experiment still lives only in checks.
internal static class ForeseerProviders
{
    internal enum Answer { Seedline, Forced, Pass, Omit }
    internal static Answer Mode { get; set; }
    internal static bool Enabled { get; private set; }
    internal static Func<CombatState, CombatDecisionProvider?> Installed { get; private set; } = null!;
    internal static int Attempts { get; private set; }
    internal sealed record Hit(int Attempt, string Source, int Candidates, uint? Target);
    internal sealed record Offer(int Attempt, string Id, int Price, bool Copied);
    internal static List<Hit> Hits { get; } = [];
    internal static List<Offer> Offers { get; } = [];

    private static List<Func<CombatState, CombatDecisionProvider?>> Factories =>
        (List<Func<CombatState, CombatDecisionProvider?>>)AccessTools.Field(typeof(PredictionApi), "CombatFactories").GetValue(null)!;

    internal static void Register(bool baseline)
    {
        var factories = Factories;
        Installed = factories.Single();
        if (baseline)
        {
            factories.Clear();
            return;
        }
        factories[0] = combat => Installed(combat) is { } provider ? new RecordingTargets(++Attempts, provider) : null;
        PredictionApi.RegisterRunProvider(run =>
            RunScope.Bypasses(run) ? null : new Potions(++Attempts, RunCheckpoints.Require((RunState)run)));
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

    private sealed class RecordingTargets(int attempt, CombatDecisionProvider provider) : CombatDecisionProvider
    {
        public override Decision<Creature> PickTarget(RandomTargetContext context)
        {
            if (Mode == Answer.Forced) return Decision.Handled(context.Candidates[0]);
            var result = provider.PickTarget(context);
            if (result.Kind == DecisionKind.Handled)
                Hits.Add(new(attempt, context.Source.Id.Entry, context.Candidates.Count, result.Value.CombatId));
            return result;
        }
    }

    private sealed class Potions(int attempt, CheckpointState state) : RunDecisionProvider
    {
        private readonly PotionRewards.CourierPreview preview = new(state);

        public override Decision<PotionRestockResult> RestockPotion(PotionRestockContext context)
        {
            if (Mode == Answer.Pass) return Decision<PotionRestockResult>.NotHandled;
            if (Mode == Answer.Omit) return Decision<PotionRestockResult>.Unsupported;
            if (Mode == Answer.Forced) return Decision.Handled(new PotionRestockResult(context.Candidates[0], 250));

            if (preview.Restock(context.Candidates) is not { } offer) return Decision<PotionRestockResult>.Unsupported;
            Offers.Add(new(attempt, offer.Potion.Id.Entry, offer.Price, context.Entry.Player.RunState != RunManager.Instance.DebugOnlyGetState()));
            return Decision.Handled(new PotionRestockResult(offer.Potion, offer.Price));
        }
    }
}
