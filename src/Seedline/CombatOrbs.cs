using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace Seedline;

internal static class CombatOrbs
{
    private static readonly ConditionalWeakTable<OrbModel, CombatStateScope> pending = new();
    private static readonly string[] orbIds = ["LIGHTNING_ORB", "FROST_ORB", "DARK_ORB", "PLASMA_ORB", "GLASS_ORB"];

    private static ModelId OrbAt(string seed, RandomAddress address, long index) =>
        new("ORB", orbIds[AddressRandom.IntInclusive(seed, address.At(index), 0, orbIds.Length - 1)]);

    internal static Func<int, ModelId> Preview(CombatState combat)
    {
        var scope = CombatStateScope.Require(combat);
        var seed = scope.Seed;
        var address = scope.For("orb type");
        var start = scope.Random.Position(address);
        return channeled => OrbAt(seed, address, start + channeled);
    }

    private static OrbModel Choose(Rng rng)
    {
        if (RunScope.IsBypassed || CharacterCompatibility.IsModdedRun) return OrbModel.GetRandomOrb(rng);
        var scope = CombatStateScope.Require(CombatManager.Instance.DebugOnlyGetState()!);
        var address = scope.For("orb type");
        var before = scope.Random.Position(address);
        var orb = ModelDb.GetById<OrbModel>(OrbAt(scope.Seed, address, before));
        DecisionTrace.Record("orb-type", () => new { address = address.Key, before, after = before, preview = true, identity = orb.Id.Entry });
        return orb;
    }

    private static Task Channel(PlayerChoiceContext context, OrbModel orb, Player player)
    {
        if (!CharacterCompatibility.UseVanillaCards(player))
            pending.Add(orb, CombatStateScope.Require((CombatState)player.Creature.CombatState!));
        return OrbCmd.Channel(context, orb, player);
    }

    [HarmonyPatch]
    private static class Sources
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            GameModels.AsyncMethods(
                ("Cards.Chaos", "OnPlay"),
                ("Cards.TheMagician", "OnPlay"),
                ("Powers.TrashToTreasurePower", "AfterCardGeneratedForCombat"));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            instructions = RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(OrbModel) && m.Name == nameof(OrbModel.GetRandomOrb),
                AccessTools.Method(typeof(CombatOrbs), nameof(Choose)));
            return RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(OrbCmd) && m.Name == nameof(OrbCmd.Channel),
                AccessTools.Method(typeof(CombatOrbs), nameof(Channel)));
        }
    }

    [HarmonyPatch(typeof(CombatHistory), nameof(CombatHistory.OrbChanneled))]
    private static class Commit
    {
        private static void Prefix(OrbModel orb)
        {
            // Commit before channel hooks can generate the next random orb.
            if (pending.TryGetValue(orb, out var scope))
            {
                var address = scope.For("orb type");
                var before = scope.Random.Advance(address);
                pending.Remove(orb);
                DecisionTrace.Record("orb-type", () => new { address = address.Key, before, after = scope.Random.Position(address), preview = false, identity = orb.Id.Entry });
            }
        }
    }
}
