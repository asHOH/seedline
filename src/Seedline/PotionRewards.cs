using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItems;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class PotionRewards
{
    private const string Courier = "Courier";
    private readonly record struct PotionSupply(string Seed, RandomState Random, RewardState Rewards)
    {
        internal PotionSupply Copy() => new(Seed, Random.Copy(), Rewards.Copy());
    }
    private sealed record Pending(PotionSupply Preview, string Source, string? Origin);
    private static readonly ConditionalWeakTable<PotionModel, Pending> pending = new();
    internal static string? GrantOrigin(PotionModel potion) => pending.TryGetValue(potion, out var grant) ? grant.Origin : null;

    private static RandomAddress RarityAddress(string source, bool uniform = false) =>
        RandomAddress.For("potion rarity", source, uniform ? "uniform" : "standard");

    private static RandomAddress IdentityAddress(string source, PotionRarity rarity) =>
        RandomAddress.For("potion identity", source, rarity.ToString());

    private static PotionSupply CopySupply(CheckpointState state, string source, bool includeUniform = false)
    {
        var random = new RandomState(state.Seed);
        random.Commit(RarityAddress(source), state.Random);
        if (includeUniform) random.Commit(RarityAddress(source, uniform: true), state.Random);
        var rewards = new RewardState();
        foreach (var rarity in new[] { PotionRarity.Common, PotionRarity.Uncommon, PotionRarity.Rare })
        {
            var key = IdentityAddress(source, rarity).Key;
            if (state.Rewards.Supplies.TryGetValue(key, out var supply))
                rewards.Supplies.Add(key, supply.Copy());
        }
        return new(state.Seed, random, rewards);
    }

    internal static RewardDraw<PotionModel> Draw(Player player, string source, IEnumerable<PotionModel> eligible,
        PotionRarity? fixedRarity = null, bool uniform = false)
    {
        var state = RunCheckpoints.Require((RunState)player.RunState);
        return DrawFrom(new(state.Seed, state.Random, state.Rewards), source, eligible.ToArray(),
            PotionFactory.GetPotionOptions(player), DrawMode.Live, fixedRarity, uniform)!.Value;
    }

    private static RewardDraw<PotionModel>? DrawFrom(PotionSupply state, string source, IReadOnlyList<PotionModel> options,
        IEnumerable<PotionModel> all, DrawMode mode, PotionRarity? fixedRarity = null, bool uniform = false)
    {
        if (options.Count == 0 && mode != DrawMode.Forecast)
            throw new InvalidOperationException("Cannot generate a potion from an empty pool.");
        var rarity = fixedRarity;
        var rarityAddress = RarityAddress(source, uniform);
        var before = state.Random.Position(rarityAddress);
        double? rarityRoll = null;
        if (rarity == null)
        {
            var roll = state.Random.NextUnit(rarityAddress);
            rarityRoll = roll;
            if (uniform)
            {
                var index = (int)(roll * options.Count);
                rarity = options.OrderBy(p => p.Rarity).ElementAt(index).Rarity;
            }
            else
                rarity = roll < 0.1 ? PotionRarity.Rare : roll < 0.35 ? PotionRarity.Uncommon : PotionRarity.Common;
        }
        var pool = all.Where(p => p.Rarity == rarity).ToArray();
        if (mode == DrawMode.Forecast && pool.Length == 0) return null;
        var entry = state.Rewards.Draw(state.Seed, IdentityAddress(source, rarity.Value),
            pool.Select(p => p.Id.Entry), options.Where(p => p.Rarity == rarity).Select(p => p.Id.Entry), mode);
        var potion = pool.Single(p => p.Id.Entry == entry.Identity);
        if (mode == DrawMode.Forecast) return new(potion, entry);
        DecisionTrace.Record("potion-generation", () => new
        {
            seed = state.Seed,
            source,
            preview = mode == DrawMode.PendingGrant,
            rarity = rarity.ToString(),
            fixedRarity = fixedRarity?.ToString(),
            rarityAddress = rarityAddress.Key,
            roll = rarityRoll,
            before,
            after = state.Random.Position(rarityAddress),
            eligible = options.Select(p => p.Id.Entry),
            entry.Identity,
            entry.Address
        });
        return new(potion, entry);
    }

    private static PotionRarity? FixedRarity(IReadOnlyList<PotionModel> options) =>
        options.All(p => p.Rarity == options[0].Rarity) ? options[0].Rarity : null;

    private static readonly RandomAddress DropAddress = RandomAddress.For("potion drop");

    internal sealed class Preview
    {
        private readonly PotionSupply courier;
        private PotionSupply generic;
        private readonly PotionSupply effects;

        internal Preview(CheckpointState state)
        {
            courier = CopySupply(state, Courier);
            generic = CopySupply(state, "generic", includeUniform: true);
            effects = CopySupply(state, "effects");
            generic.Random.Commit(DropAddress, state.Random);
        }

        private Preview(Preview other)
        {
            courier = other.courier.Copy();
            generic = other.generic.Copy();
            effects = other.effects.Copy();
        }

        internal Preview Copy() => new(this);

        // Failed grants have no notification. Replay the draw on the private supply only after success.
        internal PotionModel? DrawEffect(Player player, IReadOnlyList<PotionModel> candidates, bool acquired) =>
            DrawFrom(acquired ? effects : effects.Copy(), "effects", candidates, PotionFactory.GetPotionOptions(player),
                DrawMode.Forecast)?.Model;

        internal void ProcureBatch(IReadOnlyList<PotionModel> pool, int count, Func<PotionModel, bool> tryProcure)
        {
            var eligible = pool.ToList();
            for (var i = 0; i < count; i++)
            {
                var next = generic.Copy();
                if (DrawFrom(next, "generic", eligible, pool, DrawMode.Forecast) is not { } draw) return;
                if (!tryProcure(draw.Model)) continue;
                generic = next;
                eligible.RemoveAll(p => p.Id == draw.Model.Id);
            }
        }

        internal bool RollDrop(float chance) => generic.Random.NextUnit(DropAddress) < chance;

        internal (PotionModel Potion, int Price)? Restock(IReadOnlyList<PotionModel> candidates)
        {
            // RestockAfterPurchase passes an empty blacklist, so the candidates are the full pool.
            if (DrawFrom(courier, Courier, candidates, candidates, DrawMode.Forecast) is not { } draw) return null;
            return (draw.Model, ShopRewards.PotionPrice(draw.Model.Rarity, ShopRewards.PriceRoll(courier.Seed, draw.Entry!)));
        }

        internal PotionModel? PickReward(IReadOnlyList<PotionModel> candidates) =>
            DrawFrom(generic, "generic", candidates, candidates, DrawMode.Forecast)?.Model;

        // The six events pass the full pool or all potions of one rarity.
        internal PotionModel? PickUniform(IReadOnlyList<PotionModel> candidates) =>
            DrawFrom(generic, "generic", candidates, candidates, DrawMode.Forecast, FixedRarity(candidates), uniform: true)?.Model;
    }

    private static async Task<PotionProcureResult> Grant(Player player, string source, bool combat,
        HashSet<string>? excluded = null, int slot = -1, string? origin = null)
    {
        var state = RunCheckpoints.Require((RunState)player.RunState);
        var preview = CopySupply(state, source);
        var all = PotionFactory.GetPotionOptions(player);
        var eligible = all.Where(p => (!combat || p.CanBeGeneratedInCombat) &&
            (excluded == null || !excluded.Contains(p.Id.Entry))).ToArray();
        var potion = DrawFrom(preview, source, eligible, all, DrawMode.PendingGrant)!.Value.Materialize();
        pending.Add(potion, new(preview, source, origin));
        try
        {
            var result = await PotionCmd.TryToProcure(potion, player, slot);
            DecisionTrace.Record("potion-grant-result", () => new { seed = state.Seed, source, identity = potion.Id.Entry, acquired = result.success });
            if (result.success)
                excluded?.Add(potion.Id.Entry);
            return result;
        }
        finally { pending.Remove(potion); }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.AddPotionInternal))]
    private static class CommitGrant
    {
        private static void Postfix(Player __instance, PotionModel potion, PotionProcureResult __result)
        {
            if (!__result.success || !pending.TryGetValue(potion, out var grant))
                return;
            var live = RunCheckpoints.Require((RunState)__instance.RunState);
            live.Random.Commit(RarityAddress(grant.Source), grant.Preview.Random);
            var key = IdentityAddress(grant.Source, potion.Rarity).Key;
            live.Rewards.Supplies[key] = grant.Preview.Rewards.Supplies[key];
            DecisionTrace.Record("potion-grant-commit", () => new
            {
                seed = live.Seed,
                source = grant.Source,
                identity = potion.Id.Entry,
                rarityPosition = live.Random.Position(RarityAddress(grant.Source)),
                supply = key
            });
        }
    }

    [HarmonyPatch(typeof(PotionReward), nameof(PotionReward.Populate))]
    private static class Populate
    {
        private sealed class Offer(Offer? previous, Player? player)
        {
            internal readonly Offer? Previous = previous;
            internal readonly Player? Player = player;
            internal SupplyEntry? FirstDraw;
            internal int Count;
        }

        [ThreadStatic] private static Offer? current;

        [HarmonyPriority(Priority.First)]
        private static void Prefix(PotionReward __instance, out Offer __state)
        {
            var player = __instance.Player;
            current = __state = new(current, __instance.IsPopulated || RunScope.Bypasses(player.RunState) ? null : player);
        }

        internal static void RecordDraw(Player player, SupplyEntry? entry)
        {
            if (current?.Player != player) return;
            current.FirstDraw ??= entry;
            current.Count++;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(PotionReward __instance, Offer? __state, Exception? __exception)
        {
            if (__state == null) return;
            current = __state.Previous;
            if (__exception != null || __state.Player == null) return;
            var potion = __instance.Potion;
            var observed = potion == null ? null : RewardEntries.Find(potion);
            var draw = __state.FirstDraw;
            if (__state.Count == 1 && draw != null && ReferenceEquals(draw, observed)) return;
            DecisionTrace.Record(__state.Count == 0 ? "potion-reward-populate-bypassed" : "potion-reward-mismatch", () => new
            {
                drawCount = __state.Count,
                expected = draw?.Identity,
                address = draw?.Address,
                identity = potion?.Id.Entry,
                observedAddress = observed?.Address
            });
        }
    }

    private static bool GenerateOutOfCombat(Player player, int count, Rng rng, IEnumerable<PotionModel>? blacklist,
        ref IEnumerable<PotionModel> __result)
    {
        if (RunScope.Bypasses(player.RunState)) return true;
        var source = ReferenceEquals(rng, player.PlayerRng.Shops) ? (ShopRewards.IsInitial ? "shop" : Courier) : "generic";
        var options = PotionFactory.GetPotionOptions(player).Except(blacklist ?? []).ToList();
        var result = new List<PotionModel>();
        for (var i = 0; i < count; i++)
        {
            var draw = Draw(player, source, options);
            Populate.RecordDraw(player, draw.Entry);
            var potion = draw.Publish();
            result.Add(potion);
            options.Remove(potion);
        }
        __result = result;
        return false;
    }

    // Install from the factory outwards, before patches compile the outer merchant and reward methods.
    internal static void PatchFactory(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionsOutOfCombat)),
            prefix: new HarmonyMethod(typeof(PotionRewards), nameof(GenerateOutOfCombat)));
        PrecompiledCallers.Refresh(harmony,
            AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionOutOfCombat)),
            AccessTools.Method(typeof(MerchantPotionEntry), "FillSlot"),
            AccessTools.Constructor(typeof(MerchantPotionEntry), [typeof(Player)]),
            AccessTools.Method(typeof(MerchantInventory), "GetDefaultPotionEntries"));
    }

    private static void Bypassed(Player player, AbstractRoom room, string reason)
    {
        if (room is not CombatRoom combat || RunScope.Bypasses(player.RunState)) return;
        DecisionTrace.Record("potion-drop-bypassed", () => new
        {
            encounter = combat.ModelId.Entry,
            roomType = combat.RoomType.ToString(),
            reason
        });
    }

    // Observe the return values used by WithRewardsFromRoom. Never repeat a reward hook.
    [HarmonyPatch(typeof(Hook), nameof(Hook.TryReplaceDefaultRoomRewards))]
    private static class DefaultRewards
    {
        private static void Postfix(Player player, AbstractRoom room, bool __result)
        {
            if (__result) Bypassed(player, room, "replaced");
            else if (room.RoomType == RoomType.Boss && player.RunState.CurrentActIndex == player.RunState.Acts.Count - 1)
                Bypassed(player, room, "last-act-boss");
        }
    }

    [HarmonyPatch(typeof(RewardsSet), "TryGenerateTutorialRewards")]
    private static class TutorialRewards
    {
        private static void Postfix(Player player, AbstractRoom room, bool __result)
        {
            if (__result) Bypassed(player, room, "tutorial");
        }
    }

    [HarmonyPatch(typeof(RewardsSet), nameof(RewardsSet.EmptyForRoom))]
    private static class EmptyRoomRewards
    {
        private static void Postfix(RewardsSet __instance, AbstractRoom room) =>
            Bypassed(__instance.Player, room, "empty-room-rewards");
    }

    // Both fresh and restored victories can go straight to the map without creating a RewardsSet.
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCombatUi), nameof(MegaCrit.Sts2.Core.Nodes.Combat.NCombatUi.ProceedWithoutRewards))]
    private static class NoRewards
    {
        private static void Prefix()
        {
            if (RunManager.Instance.DebugOnlyGetState() is { CurrentRoom: CombatRoom room, Players.Count: 1 } run)
                Bypassed(run.Players[0], room, "proceed-without-rewards");
        }
    }

    [HarmonyPatch(typeof(PotionRewardOdds), nameof(PotionRewardOdds.Roll))]
    private static class Drops
    {
        private static bool Prefix(PotionRewardOdds __instance, Player player, RoomType roomType, ref bool __result)
        {
            if (RunScope.Bypasses(player.RunState)) return true;
            var forced = Hook.ShouldForcePotionReward(player.RunState, player, roomType);
            var baseChance = __instance.CurrentValue;
            var bonus = roomType == RoomType.Elite ? 0.125f : 0f;
            long? ordinal = null;
            long? after = null;
            double? roll = null;
            var result = true;
            if (!forced)
            {
                var random = RunCheckpoints.Require((RunState)player.RunState).Random;
                var address = DropAddress;
                ordinal = random.Position(address);
                roll = random.NextUnit(address);
                after = random.Position(address);
                result = roll.Value < baseChance + bonus;
                __instance.OverrideCurrentValue(baseChance + (result ? -0.1f : 0.1f));
            }
            __result = result;
            if (player.RunState is RunState { CurrentRoom: CombatRoom room } run &&
                RunCheckpoints.Find(run) is { } state && ComparisonLifecycle.Location(run, room) is { } at)
                state.Comparison.RecordPotionDrop(at, ordinal, result);
            DecisionTrace.Record("potion-drop", () => new
            {
                address = DropAddress.Key,
                before = ordinal,
                after,
                encounter = (player.RunState.CurrentRoom as CombatRoom)?.ModelId.Entry,
                roomType = roomType.ToString(),
                forced,
                ordinal,
                roll,
                baseChance,
                bonus = forced ? 0f : bonus,
                result,
                nextChance = __instance.CurrentValue
            });
            return false;
        }
    }

    [ModelPatch("Cards.Alchemize", "OnPlay")]
    private static class AlchemizeGrant
    {
        private static bool Prefix(CardModel __instance, ref Task __result)
        {
            if (RunScope.Bypasses(__instance.Owner.RunState)) return true;
            __result = Play(__instance);
            return false;
        }
        private static async Task Play(CardModel source)
        {
            var player = source.Owner;
            await CreatureCmd.TriggerAnim(player.Creature, "Cast", player.Character.CastAnimDelay);
            await Grant(player, "effects", true, origin: source.Id.ToString());
        }
    }

    private static async Task Fill(Player player, string origin)
    {
        while (player.HasOpenPotionSlots)
            if (!(await Grant(player, "effects", false, origin: origin)).success)
                break;
    }

    [ModelPatch("Potions.EntropicBrew", "OnUse")]
    private static class BrewGrant
    {
        private static bool Prefix(PotionModel __instance, Creature? target, ref Task __result)
        {
            if (RunScope.IsBypassed) return true;
            ArgumentNullException.ThrowIfNull(target);
            __result = Fill(target!.Player!, __instance.Id.ToString());
            return false;
        }
    }

    [ModelPatch("Relics.DelicateFrond", "BeforeCombatStart")]
    private static class FrondGrant
    {
        private static bool Prefix(RelicModel __instance, ref Task __result)
        {
            if (RunScope.Bypasses(__instance.Owner.RunState)) return true;
            __instance.Flash();
            __result = Fill(__instance.Owner, __instance.Id.ToString());
            return false;
        }
    }

    [HarmonyPatch]
    private static class PickupGrant
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            GameModels.Methods(("Relics.AlchemicalCoffer", "AfterObtained"), ("Relics.PhialHolster", "AfterObtained"));
        private static bool Prefix(RelicModel __instance, ref Task __result)
        {
            if (RunScope.Bypasses(__instance.Owner.RunState)) return true;
            __result = Pickup(__instance);
            return false;
        }
        private static async Task Pickup(RelicModel relic)
        {
            var player = relic.Owner;
            var originalSlots = player.MaxPotionCount;
            await PlayerCmd.GainMaxPotionCount(relic.DynamicVars["PotionSlots"].IntValue, player);
            var coffer = relic.Id.Entry == "ALCHEMICAL_COFFER";
            var count = relic.DynamicVars[coffer ? "PotionSlots" : "Potions"].IntValue;
            var excluded = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
                await Grant(player, "generic", false, excluded, coffer ? originalSlots + i : -1, relic.Id.ToString());
        }
    }

    [HarmonyPatch]
    private static class EventPotions
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            GameModels.AsyncMethods(
                ("Events.Wellspring", "Bottle"),
                ("Events.WuppyInTrouble", "Ignore"),
                ("Events.TheLegendsWereTrue", "SlowlyFindAnExit"),
                ("Events.BattlewornDummy", "Resume"),
                ("Events.EndlessConveyor", "SuspiciousCondiment"),
                ("Events.PotionCourier", "Ransack"))
            .Append(AccessTools.Method(typeof(CrystalSpherePotion), "ToReward"));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var chosen = RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Rng) && m.Name == "NextItem" &&
                m.IsGenericMethod && m.GetGenericArguments()[0] == typeof(PotionModel), AccessTools.Method(typeof(EventPotions), nameof(Choose)));
            return RewardPatches.Replace(chosen, m => m.DeclaringType == typeof(PotionModel) && m.Name == nameof(PotionModel.ToMutable),
                AccessTools.Method(typeof(EventPotions), nameof(Offered)));
        }

        private static PotionModel Offered(PotionModel model) => model.IsMutable ? model : model.ToMutable();

        private static PotionModel? Choose(Rng rng, IEnumerable<PotionModel> candidates)
        {
            if (RunScope.IsBypassed) return rng.NextItem(candidates);
            var options = candidates.ToArray();
            if (options.Length == 0)
                return null;
            var player = RunManager.Instance.DebugOnlyGetState()!.Players[0];
            return Draw(player, "generic", options, FixedRarity(options), uniform: true).Materialize();
        }
    }
}
