using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace Seedline;

[HarmonyPatch]
internal static class RewardMaterialization
{
    private static readonly MethodInfo relicCopy = AccessTools.Method(typeof(RelicModel), nameof(RelicModel.ToMutable));
    private static readonly MethodInfo potionCopy = AccessTools.Method(typeof(PotionModel), nameof(PotionModel.ToMutable));
    private static readonly MethodInfo bulk = AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionsOutOfCombat));
    private static readonly MethodInfo initialStock = AccessTools.Method(typeof(MerchantInventory), "GetDefaultPotionEntries");
    private static readonly Dictionary<(MethodInfo Producer, MethodInfo Consumer), MethodInfo> conversions = Conversions();

    private static Dictionary<(MethodInfo, MethodInfo), MethodInfo> Conversions()
    {
        var pairs = new Dictionary<(MethodInfo, MethodInfo), MethodInfo>();
        foreach (var type in new[] { typeof(RelicFactory), typeof(PotionFactory) })
            foreach (var factory in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (typeof(RewardMaterialization).GetMethod(factory.Name, BindingFlags.NonPublic | BindingFlags.Static,
                    factory.GetParameters().Select(p => p.ParameterType).ToArray()) is { } wrapper)
                    pairs.Add((factory, type == typeof(RelicFactory) ? relicCopy : potionCopy), wrapper);

        if (GameModels.Method("Events.WelcomeToWongos", "set_FeaturedItem") is { } setFeatured &&
            GameModels.Method("Events.WelcomeToWongos", "get_FeaturedItem") is { } getFeatured)
        {
            var filtered = AccessTools.Method(typeof(RelicFactory), nameof(RelicFactory.PullNextRelicFromFront),
                [typeof(Player), typeof(RelicRarity), typeof(Func<RelicModel, bool>)]);
            pairs.Add((filtered, setFeatured), AccessTools.Method(typeof(EventRelicDraws), nameof(EventRelicDraws.GenerateFeatured)));
            pairs.Add((getFeatured, relicCopy), AccessTools.Method(typeof(EventRelicDraws), nameof(EventRelicDraws.TakeFeatured)));
        }
        pairs.Add((AccessTools.PropertyGetter(typeof(IReadOnlyList<RelicModel>), "Item"), relicCopy),
            AccessTools.Method(typeof(EventRelicDraws), nameof(EventRelicDraws.TakeTrade)));
        return pairs;
    }

    // Search the installed game's own call tokens first. Decode only candidate bodies with Harmony
    // so an operand that happens to contain the same bytes is never mistaken for an instruction.
    internal static IEnumerable<MethodBase> CallersOf(IEnumerable<MethodInfo> factories)
    {
        var module = typeof(RelicFactory).Module;
        using var pe = new PEReader(File.Open(module.FullyQualifiedName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
        var metadata = pe.GetMetadataReader();
        var calls = factories.Distinct().Select(m => (byte[])[(byte)OpCodes.Call.Value, .. BitConverter.GetBytes(m.MetadataToken)]).ToArray();
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0 || (method.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL) continue;
            var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILContent();
            foreach (var call in calls)
            {
                if (il.AsSpan().IndexOf(call) < 0) continue;
                yield return module.ResolveMethod(MetadataTokens.GetToken(handle))!;
                break;
            }
        }
    }

    private static IEnumerable<(int Source, int Consumer, MethodInfo Wrapper)> Matches(List<CodeInstruction> il, MethodBase caller)
    {
        static bool Call(CodeInstruction op) => op.opcode == OpCodes.Call || op.opcode == OpCodes.Callvirt;
        for (var i = 0; i + 1 < il.Count; i++)
        {
            if (!Call(il[i]) || il[i].operand is not MethodInfo source) continue;
            // Initial stock converts in a loop; all other producers pass directly to their consumer.
            var next = source == bulk && caller == initialStock ? il.FindIndex(i + 1, c => c.Calls(potionCopy)) : i + 1;
            // A branch into the consumer may have put a different template on the stack.
            if (next >= 0 && il[next].labels.Count == 0 && il[next].blocks.Count == 0 && Call(il[next]) &&
                il[next].operand is MethodInfo consumer && conversions.TryGetValue((source, consumer), out var wrapper))
                yield return (i, next, wrapper);
        }
    }

    private static IEnumerable<MethodBase> TargetMethods() => CallersOf(conversions.Keys.Select(p => p.Producer).Where(m => m.IsStatic))
        .Where(m => Matches(PatchProcessor.GetOriginalInstructions(m), m).Any())
        .Concat(GameModels.AsyncMethods(("Events.WelcomeToWongos", "BuyFeaturedItem"), ("Events.RelicTrader", "Trade"))).Distinct();

    internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var il = instructions.ToList();
        foreach (var (i, next, wrapper) in Matches(il, __originalMethod))
        {
            il[i].opcode = OpCodes.Call;
            il[i].operand = wrapper;
            il[next].opcode = OpCodes.Nop;
            il[next].operand = null;
        }
        return il;
    }

    private static RelicModel PullNextRelicForRewardFromFront(Player player) =>
        RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicForRewardFromFront(player)).Materialize();
    private static RelicModel PullNextRelicFromFront(Player player, Rng rng) =>
        RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicFromFront(player, rng)).Materialize();
    private static RelicModel PullNextRelicFromFront(Player player, RelicRarity rarity) =>
        RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicFromFront(player, rarity)).Materialize();
    private static RelicModel PullNextRelicFromFront(Player player, RelicRarity rarity, Func<RelicModel, bool> filter) =>
        RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicFromFront(player, rarity, filter)).Materialize();
    private static RelicModel PullNextRelicFromBack(Player player, RelicRarity rarity, Func<RelicModel, bool> filter) =>
        RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicFromBack(player, rarity, filter)).Materialize();
    private static PotionModel CreateRandomPotionOutOfCombat(Player player, Rng rng, IEnumerable<PotionModel>? blacklist) =>
        RewardDraw<PotionModel>.FromFactory(() => PotionFactory.CreateRandomPotionOutOfCombat(player, rng, blacklist)).Materialize();

    private static IEnumerable<PotionModel> CreateRandomPotionsOutOfCombat(Player player, int count, Rng rng, IEnumerable<PotionModel>? blacklist)
    {
        var stock = RewardDraw<PotionModel>.Capture(() => PotionFactory.CreateRandomPotionsOutOfCombat(player, count, rng, blacklist).ToList(), out var entries);
        foreach (var group in stock.GroupBy(p => p).Where(g => g.Count() > 1)) entries.Remove(group.Key);
        return stock.Select(p => new RewardDraw<PotionModel>(p, entries.GetValueOrDefault(p)).Materialize());
    }
}
