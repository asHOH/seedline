using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class NeowRelicRandom
{
    // Event visits do not repeat. Neow pickup effects finish before the Ancient completion
    // checkpoint; replaying the entry checkpoint creates a new run and rebuilds the streams.
    private static readonly ConditionalWeakTable<RunState, Dictionary<string, Rng>> runs = new();

    internal static Rng Get(Player player, ModelId relicId)
    {
        var run = (RunState)player.RunState;
        var streams = runs.GetOrCreateValue(run);
        if (!streams.TryGetValue(relicId.Entry, out var rng))
        {
            rng = new Rng(AddressRandom.UInt64(RunCheckpoints.Require(run).Seed, RandomAddress.For("Neow relic", relicId.Entry)));
            streams.Add(relicId.Entry, rng);
        }
        return rng;
    }
}
