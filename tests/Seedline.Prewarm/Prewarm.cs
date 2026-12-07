using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline.Prewarm;

[ModInitializer(nameof(Initialize))]
public static class Prewarm
{
    private static MethodInfo MoveNext(MethodInfo method) =>
        AccessTools.Method(method.GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType, "MoveNext");

    public static void Initialize()
    {
        if (Harmony.HasAnyPatches("Seedline"))
            throw new InvalidOperationException("Vanilla callers must compile before Seedline loads.");
        MethodBase[] callers =
        [
            AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionOutOfCombat)),
            AccessTools.Method(typeof(PotionReward), nameof(PotionReward.Populate)),
            AccessTools.Method(typeof(MerchantInventory), "GetDefaultPotionEntries"),
            AccessTools.Method(typeof(MerchantInventory), nameof(MerchantInventory.CreateForNormalMerchant)),
            AccessTools.Method(typeof(MerchantPotionEntry), "FillSlot"),
            AccessTools.Constructor(typeof(MerchantPotionEntry), [typeof(Player)]),
            AccessTools.Method(typeof(MerchantPotionEntry), "RestockAfterPurchase"),
            AccessTools.Method(typeof(Player), nameof(Player.PopulateCombatState)),
            AccessTools.Method(typeof(TreasureRoom), nameof(TreasureRoom.Exit)),
            AccessTools.Method(typeof(RelicReward), nameof(RelicReward.Populate)),
            AccessTools.Method(typeof(MerchantInventory), "GetDefaultRelicEntries"),
            AccessTools.Constructor(typeof(MerchantRelicEntry), [typeof(RelicRarity), typeof(Player)]),
            AccessTools.Method(typeof(MerchantRelicEntry), "FillSlot"),
            AccessTools.Method(typeof(MerchantRelicEntry), "RestockAfterPurchase"),
            AccessTools.Method(typeof(CardModel), nameof(CardModel.ToMutable)),
            AccessTools.Method(typeof(PotionModel), nameof(PotionModel.ToMutable)),
            AccessTools.Method(typeof(RelicModel), nameof(RelicModel.ToMutable)),
            AccessTools.Method(typeof(AbstractModel), nameof(AbstractModel.ClonePreservingMutability)),
            AccessTools.Method(typeof(RunManager), nameof(RunManager.CleanUp)),
            AccessTools.Method(typeof(CombatRoom), nameof(CombatRoom.Exit)),
            MoveNext(AccessTools.Method(typeof(MerchantPotionEntry), "OnTryPurchaseInternal")),
            MoveNext(AccessTools.Method(typeof(MerchantEntry), nameof(MerchantEntry.OnTryPurchaseUnsynchronized))),
            MoveNext(AccessTools.GetDeclaredMethods(typeof(CombatManager)).Single(m => m.Name == "EndCombatInternal" && m.GetParameters().Length == 1)),
            MoveNext(AccessTools.GetDeclaredMethods(typeof(CreatureCmd)).Single(m => m.Name == nameof(CreatureCmd.Damage) &&
                m.GetParameters() is [_, { ParameterType: var target }, { ParameterType: var amount }, _, _, _, _] &&
                target == typeof(Creature) && amount == typeof(decimal))),
            MoveNext(AccessTools.Method(typeof(ThornsPower), nameof(ThornsPower.BeforeDamageReceived))),
            MoveNext(AccessTools.Method(typeof(PoisonPower), nameof(PoisonPower.Trigger))),
            MoveNext(AccessTools.Method(typeof(TheHunt), "OnPlay")),
            MoveNext(AccessTools.Method(typeof(PaperCutsPower), nameof(PaperCutsPower.AfterDamageGiven))),
            MoveNext(AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.LoseMaxHp))),
            MoveNext(AccessTools.Method(typeof(DoomPower), nameof(DoomPower.DoomKill))),
            MoveNext(AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Kill), [typeof(Creature), typeof(CardModel), typeof(bool)])),
            AccessTools.Method(typeof(BlackStar), nameof(BlackStar.TryModifyRewards)),
            MoveNext(AccessTools.Method(typeof(SmallCapsule), nameof(SmallCapsule.AfterObtained))),
            MoveNext(AccessTools.Method(typeof(RewardsCmd), nameof(RewardsCmd.OfferCustom))),
            MoveNext(AccessTools.Method(typeof(RewardsSet), nameof(RewardsSet.Offer))),
            AccessTools.Method(typeof(RoyaltiesPower), nameof(RoyaltiesPower.AfterCombatEnd)),
            AccessTools.Method(typeof(HeistPower), nameof(HeistPower.BeforeDeath)),
            AccessTools.Method(typeof(SwipePower), nameof(SwipePower.BeforeDeath))
        ];
        foreach (var caller in callers)
            RuntimeHelpers.PrepareMethod(caller.MethodHandle);
        Log.Info("Seedline.Prewarm: vanilla callers compiled before Seedline.");
    }
}
