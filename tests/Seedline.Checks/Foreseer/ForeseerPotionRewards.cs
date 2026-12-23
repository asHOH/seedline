using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerPotionRewards()
    {
        var run = StartGoldRun(seed: "FORESEERPOTIONS");
        var player = run.Players[0];
        player.Gold = 200;
        player.AddRelicInternal(ModelDb.Relic<TinyMailbox>().ToMutable());
        var pool = PotionFactory.GetPotionOptions(player).ToArray();
        // With both rarity sequences in progress, the last two Cauldron offers repeat.
        for (var i = 0; i < 9; i++) PotionRewards.Draw(player, "generic", pool);
        PotionRewards.Draw(player, "generic", pool, uniform: true);

        var hollow = ModelDb.Event<WhisperingHollow>().ToMutable();
        var repy = ModelDb.Event<WarHistorianRepy>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, hollow.Id);
        await repy.BeginEvent(player, null, false);
        await hollow.BeginEvent(player, null, false);
        var gold = hollow.CurrentOptions.Single(o => o.TextKey.EndsWith(".GOLD", StringComparison.Ordinal));
        var chest = repy.CurrentOptions.Single(o => o.TextKey.EndsWith(".UNLOCK_CHEST", StringComparison.Ordinal));
        var before = ForeseerState(run);
        var rng = player.PlayerRng.Rewards.ToSerializable();
        IReadOnlyList<IHoverTip> Relic(RelicModel relic) =>
            (IReadOnlyList<IHoverTip>)AccessTools.Method(ForeseerType("OutOfCombat.RelicPickupPrediction"), "GetHoverTips")
                .Invoke(null, [player, relic])!;
        IReadOnlyList<IHoverTip> CauldronTips() => Relic(ModelDb.Relic<Cauldron>());
        CheckForeseerSwitches("RelicPickupPredictionEnabled", CauldronTips);
        var start = RewardPotions.Count;
        var tips = CauldronTips();
        var page = RewardPotions.Skip(start).Select(p => p.Potion).ToArray();
        Assert(page.Length == 5 && page[3] == page[4] && RewardPotions.Skip(start).All(p => p.Copied && p.Attempt == Attempts) &&
            tips.OfType<HoverTip>().Select(t => t.Title).SequenceEqual(page.Select(p => p.Title.GetFormattedText())),
            "Cauldron shows five offers including duplicates from one prediction copy");

        var retry = new Harmony("Seedline.Checks.ForeseerRewardRetry");
        retry.Patch(AccessTools.Method(ForeseerType("OutOfCombat.Runtime.RuntimeRelicPickupPrediction"), "TryPredict"),
            postfix: new HarmonyMethod(typeof(Checks), nameof(RequestForeseerRetry)));
        try
        {
            var count = RewardPotions.Count;
            CauldronTips();
            var draws = RewardPotions.Skip(count).ToArray();
            Assert(draws.Length == 10 && draws.Take(5).All(p => p.Copied) && draws.Skip(5).All(p => !p.Copied) &&
                draws[0].Attempt != draws[5].Attempt && draws.Select(p => p.Potion).SequenceEqual(page.Concat(page)),
                "Cauldron fallback restarts the same page after the runtime already drew it");
        }
        finally { retry.UnpatchAll(retry.Id); }

        void Check(string setting, int count, Func<IReadOnlyList<IHoverTip>> predict)
        {
            CheckForeseerSwitches(setting, predict);
            var previous = RewardPotions.Count;
            var expected = page.Take(count).Select(p => p.Title.GetFormattedText()).ToArray();
            var titles = predict().OfType<HoverTip>().Select(t => t.Title).Where(expected.Contains);
            Assert(RewardPotions.Skip(previous).Select(p => p.Potion).SequenceEqual(page.Take(count)) &&
                titles.SequenceEqual(expected), $"{setting} shows ordinary potion rewards in order");
        }
        Check("AncientRelicPickupPredictionEnabled", 1, () => Relic(ModelDb.Relic<LostCoffer>()));
        Check("RestSitePredictionEnabled", 2, () => ForeseerTips("OutOfCombat.RestSitePrediction", new HealRestSiteOption(player)));
        Check("EventOptionPredictionEnabled", 2, () => ForeseerTips("OutOfCombat.EventOptionPrediction", chest));
        Check("EventOptionPredictionEnabled", 2, () => ForeseerTips("OutOfCombat.EventOptionPrediction", gold));
        Assert(before.SequenceEqual(ForeseerState(run)) && rng.Equals(player.PlayerRng.Rewards.ToSerializable()),
            "reward previews leave live supplies, random positions and trace untouched");

        var previous = RewardsSet.testSelector;
        try
        {
            RewardsSet.testSelector = set =>
            {
                Assert(set.Rewards.OfType<PotionReward>().Select(r => r.Potion!.CanonicalInstance).SequenceEqual(page.Take(2)),
                    "Whispering Hollow offers the predicted pair");
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                return Task.CompletedTask;
            };
            await gold.Chosen();
        }
        finally { RewardsSet.testSelector = previous; }
        foreach (var expected in page.Skip(2))
        {
            var reward = new PotionReward(player);
            reward.Populate();
            Assert(reward.Potion!.CanonicalInstance == expected, "skipped offers advance the next ordinary potion");
        }

        var mixed = new PotionRewards.Preview(RunCheckpoints.Require(run));
        var standard = mixed.PickReward(pool)!;
        var fixedPool = pool.Where(p => p.Rarity == standard.Rarity).ToArray();
        var fixedDraw = mixed.PickUniform(fixedPool);
        Assert(standard == PotionRewards.Draw(player, "generic", pool).Model && fixedDraw != standard &&
            fixedDraw == PotionRewards.Draw(player, "generic", fixedPool, standard.Rarity, uniform: true).Model &&
            mixed.PickUniform(pool) == PotionRewards.Draw(player, "generic", pool, uniform: true).Model &&
            mixed.PickReward(pool) == PotionRewards.Draw(player, "generic", pool).Model,
            "ordinary and uniform draws share same-rarity identities but use separate rarity positions");
        RunManager.Instance.CleanUp();
    }
}
