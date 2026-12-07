using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Rewards;

namespace Seedline.Prewarm;

[ModInitializer(nameof(Initialize))]
public static class Prewarm
{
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
            AccessTools.Method(typeof(AbstractModel), nameof(AbstractModel.ClonePreservingMutability))
        ];
        foreach (var caller in callers)
            RuntimeHelpers.PrepareMethod(caller.MethodHandle);
        Log.Info("Seedline.Prewarm: vanilla callers compiled before Seedline.");
    }
}
