using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static void WithForeseerOption(string name, bool value, Action check)
    {
        var settings = AccessTools.Property(ForeseerType("Data.ModData"), "Settings").GetValue(null)!;
        var property = AccessTools.Property(settings.GetType(), name);
        var previous = property.GetValue(settings);
        try
        {
            property.SetValue(settings, value);
            check();
        }
        finally { property.SetValue(settings, previous); }
    }

    private static void CheckForeseerCardSettings(SwordBoomerang card)
    {
        var hover = AccessTools.Method(ForeseerType("InCombat.CombatCardPrediction"), "GetHoverTips");
        IReadOnlyList<IHoverTip> Tips() => (IReadOnlyList<IHoverTip>)hover.Invoke(null, [card])!;
        var attempts = Attempts;
        foreach (var setting in new[] { "SingleplayerPredictionEnabled", "CardPlayPredictionEnabled" })
            WithForeseerOption(setting, false, () => Assert(Tips().Count == 0 && Attempts == attempts, $"{setting} gates card previews"));
        WithForeseerOption("RandomTargetPredictionEnabled", false, () =>
        {
            Tips();
            Assert(Attempts == attempts, "disabled random targets skip the provider");
        });
        var pcs = card.Owner.PlayerCombatState!;
        pcs.Energy = 0;
        WithForeseerOption("PredictAllCombatCards", false, () =>
        {
            Assert(Tips().Count == 0 && Attempts == attempts, "Fair Mode blocks an unaffordable card");
            WithForeseerOption("FairModeEnabled", false, () =>
            {
                Tips();
                Assert(Attempts > attempts, "the same card reaches the provider with Fair Mode off");
            });
        });
        pcs.Energy = 3;
        attempts = Attempts;
        Tips();
        Assert(Attempts > attempts, "an affordable card reaches the provider with Fair Mode on");
    }

    private static void CheckForeseerShopOptOut()
    {
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        SeededRunOptOut.SetMarker(player, true);
        var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            [], GameMode.Standard, true, 7, "FORESEER");
        RunManager.Instance.SetUpNewSingleplayer(run, true);
        LocalContext.NetId = RunManager.Instance.NetService.NetId;
        run.PushRoom(new MerchantRoom());
        player.Gold = 1000;
        player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
        var sync = RunManager.Instance.MerchantSynchronizer;
        sync.OnMerchantEntered();
        var entry = sync.GetInventoryFor(player).PotionEntries[0];
        var attempts = Attempts;
        Assert(RunScope.IsBypassed && RunCheckpoints.Find(run) == null && InstalledRun(run) == null &&
            ForeseerTips(entry).Count == 2 && Attempts == attempts,
            "an opted-out run without a Seedline checkpoint leaves RF in charge");
        Assert(Installed(new CombatState(ModelDb.Encounter<SlimesWeak>().ToMutable(), run)) == null,
            "opted-out combat skips the provider before reading any combat state");
        RunManager.Instance.CleanUp();
    }

    private static void CheckForeseerModdedCharacter()
    {
        ModelDb.Inject(typeof(CompatibilityCharacter));
        var player = Player.CreateForNewRun<CompatibilityCharacter>(UnlockState.all, 1);
        var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            [], GameMode.Standard, false, 7, "FORESEER");
        RunManager.Instance.SetUpNewSingleplayer(run, true);
        Assert(!RunScope.IsBypassed && CharacterCompatibility.IsModdedRun &&
            Installed(new CombatState(ModelDb.Encounter<SlimesWeak>().ToMutable(), run)) == null,
            "a modded character leaves enemy targeting and random orbs to RF");
        Assert(InstalledRun(run) != null, "Seedline still manages Courier and event potions for modded characters");
        RunManager.Instance.CleanUp();
    }

    private static IReadOnlyList<IHoverTip> ForeseerTips(MerchantPotionEntry entry)
    {
        var merchant = AccessTools.Method(ForeseerType("OutOfCombat.MerchantRestockPrediction"), "GetHoverTips");
        return (IReadOnlyList<IHoverTip>)merchant.Invoke(null, [entry])!;
    }

    private static void CheckForeseerShopSwitches(MerchantPotionEntry entry)
    {
        var attempts = Attempts;
        foreach (var setting in new[] { "SingleplayerPredictionEnabled", "MerchantRestockPredictionEnabled" })
            WithForeseerOption(setting, false, () => Assert(ForeseerTips(entry).Count == 0 && Attempts == attempts, $"{setting} gates shop previews"));
    }

    private static SerializableRun ForeseerSave()
    {
        var checkpoint = RunManager.Instance.ToSave(null);
        return RunCheckpoints.Decode(System.Text.Encoding.UTF8.GetString(RunCheckpoints.Encode(checkpoint)), checkpoint.SchemaVersion);
    }

    private static async Task<RunState> ReloadForeseerRun(RunState run)
    {
        var manager = RunManager.Instance;
        var decoded = ForeseerSave();
        var id = RunCheckpoints.Require(run).RunId;
        manager.CleanUp();
        var restored = RunState.FromSerializable(decoded);
        await manager.SetUpSavedSingleplayer(restored, decoded);
        var state = RunCheckpoints.Require(restored);
        Assert(state.RunId == id && state.Random.Position(RandomAddress.For("potion rarity", "Courier", "standard")) == 1,
            "checkpoint restored the first Courier draw before forecasting the second");
        return restored;
    }
}
