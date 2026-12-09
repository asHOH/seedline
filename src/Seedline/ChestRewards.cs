using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class ChestRewards
{
    private sealed record Chest(long Ordinal, int Gold)
    {
        internal RewardDraw<RelicModel>? Relic;
    }
    private static readonly RandomAddress chests = RandomAddress.For("chest");
    private static readonly RandomAddress gold = RandomAddress.For("chest gold");
    private static readonly ConditionalWeakTable<RunState, Chest> current = new();
    internal static string? RelicAddress(RunState run) => current.TryGetValue(run, out var chest) ? chests.At(chest.Ordinal).Key : null;
    internal static string? GoldAddress(RunState run) => current.TryGetValue(run, out var chest) ? gold.At(chest.Ordinal).Key : null;
    internal static SupplyEntry? Entry(RunState run, RelicModel relic) =>
        current.TryGetValue(run, out var chest) && chest.Relic is { } draw && draw.Model == relic ? draw.Entry : null;
    private static Chest Current(RunState run) => current.TryGetValue(run, out var chest) ? chest
        : throw new InvalidOperationException("Chest rewards have not been generated.");

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
    private static class Generate
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var rarity = RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(RelicFactory) && m.Name == "RollRarity",
                AccessTools.Method(typeof(Generate), nameof(Roll)), 2);
            return RewardPatches.Replace(rarity, m => m.DeclaringType == typeof(RelicGrabBag) && m.Name == "PullFromFront",
                AccessTools.Method(typeof(Generate), nameof(Draw)), 2);
        }

        private static RelicRarity Roll(Rng rng)
        {
            if (RunScope.IsBypassed) return RelicFactory.RollRarity(rng);
            var run = RunManager.Instance.DebugOnlyGetState()!;
            var state = RunCheckpoints.Require(run);
            var ordinal = state.Random.Advance(chests);
            current.Remove(run);
            current.Add(run, new(ordinal, AddressRandom.IntInclusive(state.Seed, gold.At(ordinal), 42, 52)));
            return RelicRewards.Roll(run.Players[0], "generic");
        }

        private static RelicModel? Draw(RelicGrabBag bag, RelicRarity rarity, IRunState run)
        {
            if (RunScope.Bypasses(run)) return bag.PullFromFront(rarity, run);
            var chest = Current((RunState)run);
            var draw = RelicRewards.Draw(run.Players[0], "generic", rarity, chest: true, chestOrdinal: chest.Ordinal);
            chest.Relic = draw;
            return draw.Model;
        }
    }

    [HarmonyPatch]
    private static class Gold
    {
        private static System.Reflection.MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(OneOffSynchronizer), "DoTreasureRoomRewards");
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Rng) && m.Name == "NextInt",
                AccessTools.Method(typeof(Gold), nameof(Amount)));
        private static int Amount(Rng rng, int minimum, int maximum) => RunScope.IsBypassed ? rng.NextInt(minimum, maximum)
            : Current(RunManager.Instance.DebugOnlyGetState()!).Gold;
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnRoomExited))]
    private static class Exit
    {
        private static void Postfix(IRunState ____runState)
        {
            if (____runState is RunState run && RunCheckpoints.Find(run) is { } state)
            {
                current.Remove(run);
                RelicRewards.ExpireZero(state.Rewards);
            }
        }
    }
}
