using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Rewards;

namespace Seedline.Prewarm;

[ModInitializer(nameof(Initialize))]
public static class Prewarm
{
    public static void Initialize()
    {
        if (Harmony.HasAnyPatches("Seedline"))
            throw new InvalidOperationException("Potion callers must compile before Seedline loads.");
        MethodBase[] callers =
        [
            AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionOutOfCombat)),
            AccessTools.Method(typeof(PotionReward), nameof(PotionReward.Populate)),
            AccessTools.Method(typeof(MerchantInventory), "GetDefaultPotionEntries"),
            AccessTools.Method(typeof(MerchantInventory), nameof(MerchantInventory.CreateForNormalMerchant)),
            AccessTools.Method(typeof(MerchantPotionEntry), "FillSlot"),
            AccessTools.Constructor(typeof(MerchantPotionEntry), [typeof(Player)]),
            AccessTools.Method(typeof(MerchantPotionEntry), "RestockAfterPurchase")
        ];
        foreach (var caller in callers)
            RuntimeHelpers.PrepareMethod(caller.MethodHandle);
        Log.Info("Seedline.Prewarm: vanilla potion callers compiled before Seedline.");
    }
}
