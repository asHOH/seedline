using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class SpoilsMaps
{
    // Only these two map-local RNGs opt in. Ordinary map generation needs no ambient state.
    private sealed class ReferenceRng(ulong seed) : Rng(seed, "act_2_map")
    {
        internal readonly List<MapCoord[]> Passes = [];
    }

    private sealed class PathRng(ulong seed, string stringSeed, List<MapCoord[]> passes) : Rng(seed, "act_2_map")
    {
        private int pass;
        internal Rng Cleanup() => new(AddressRandom.UInt64(stringSeed, RandomAddress.For("map cleanup").At(2)));

        internal void Order(List<MapPoint> nodes)
        {
            OrderPass(nodes, pass < passes.Count ? passes[pass] : [], stringSeed, pass);
            pass++;
        }
    }

    internal static void OrderPass(List<MapPoint> nodes, IReadOnlyList<MapCoord> reference, string seed, int pass)
    {
        var remaining = nodes.ToDictionary(p => p.coord);
        var matching = new List<MapPoint>();
        foreach (var coord in reference)
            if (remaining.Remove(coord, out var point))
                matching.Add(point);
        var extra = remaining.Values.ToList();
        extra.StableShuffle(new Rng(AddressRandom.UInt64(seed, RandomAddress.For("extra node order").At(2).At(pass))));
        var address = RandomAddress.For("map room interleaving").At(2).At(pass);
        var order = SortedInterleaving.Merge(seed, matching, address.With("matching"), extra, address.With("extra"),
            Comparer<MapPoint>.Default);
        nodes.Clear();
        nodes.AddRange(order);
    }

    [HarmonyPatch(typeof(SpoilsActMap), MethodType.Constructor, typeof(IRunState), typeof(MapPointTypeCounts))]
    private static class Generation
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var ctor = AccessTools.Constructor(typeof(Rng), [typeof(ulong), typeof(string)]);
            var matcher = new CodeMatcher(instructions)
                .MatchStartForward(new CodeMatch(OpCodes.Newobj, ctor))
                .ThrowIfInvalid("Expected the Spoils map RNG constructor.");
            matcher.SetAndAdvance(OpCodes.Ldarg_1, null).Insert(
                new CodeInstruction(OpCodes.Ldarg_2), CodeInstruction.Call(typeof(Generation), nameof(CreateRng)));
            return RewardPatches.Replace(matcher.InstructionEnumeration(),
                m => m.DeclaringType == typeof(MapPathPruning) && m.Name == nameof(MapPathPruning.PruneAndRepair),
                AccessTools.Method(typeof(Generation), nameof(PruneAndRepair)));
        }

        private static Rng CreateRng(ulong seed, string vanillaName, IRunState run, MapPointTypeCounts? counts)
        {
            if (run.CurrentActIndex != 1 || RunScope.Bypasses(run))
                return new Rng(seed, vanillaName);
            var reference = new ReferenceRng(seed);
            // History supplies its own Ascension counts. Both generators must still consume their count rolls.
            if (counts is HistoryMapCounts) run.Act.GetMapPointTypes(reference);
            _ = new StandardActMap(reference, run.Act, false, false, mapPointTypeCountsOverride: counts, enablePruning: false);
            var path = new PathRng(seed, run.Rng.StringSeed, reference.Passes);
            if (counts is HistoryMapCounts) run.Act.GetMapPointTypes(path);
            return path;
        }

        private static void PruneAndRepair(MapPoint?[,] grid, HashSet<MapPoint> starts, ActMap map, MapPointTypeCounts counts,
            Rng rng, Func<MapPointType, MapPoint, bool> isValid) =>
            MapPathPruning.PruneAndRepair(grid, starts, map, counts, rng is PathRng path ? path.Cleanup() : rng, isValid);
    }

    [HarmonyPatch(typeof(SpoilsActMap), "BuildCenteredPriorityList")]
    private static class CenteredStep
    {
        private static void Prefix(Rng ____rng)
        {
            if (____rng is PathRng)
                ____rng.NextUnsignedLong();
        }
    }

    [HarmonyPatch]
    private static class Assignment
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(StandardActMap), "AssignRemainingTypesToRandomPoints"),
            AccessTools.Method(typeof(SpoilsActMap), "AssignRemainingTypesToRandomPoints")
        ];

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(ListExtensions) && m.Name == nameof(ListExtensions.StableShuffle),
                AccessTools.Method(typeof(Assignment), nameof(Shuffle)));

        private static List<MapPoint> Shuffle(List<MapPoint> nodes, Rng rng)
        {
            if (rng is PathRng path)
                path.Order(nodes);
            else
            {
                nodes.StableShuffle(rng);
                if (rng is ReferenceRng reference)
                    reference.Passes.Add(nodes.Select(p => p.coord).ToArray());
            }
            return nodes;
        }
    }
}
