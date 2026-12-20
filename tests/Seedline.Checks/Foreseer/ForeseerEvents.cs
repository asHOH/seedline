using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerEvents()
    {
        // This seed opens Endless Conveyor on Suspicious Condiment.
        var run = StartGoldRun(seed: "FORESEEREVENT47");
        var player = run.Players[0];
        player.Gold = 200;
        var state = RunCheckpoints.Require(run);
        var pool = PotionFactory.GetPotionOptions(player).ToArray();
        var uniform = RandomAddress.For("potion rarity", "generic", "uniform");
        var standard = RandomAddress.For("potion rarity", "generic", "standard");
        var first = PotionRewards.Draw(player, "generic", pool).Model.Rarity;
        var identities = new Dictionary<PotionRarity, int> { [first] = 1 };
        var sequence = new PotionRewards.Preview(state);
        var hover = AccessTools.Method(ForeseerType("OutOfCombat.EventOptionPrediction"), "GetHoverTips");
        foreach (var (model, key) in new (EventModel, string)[]
        {
            (ModelDb.Event<Wellspring>(), "BOTTLE"),
            (ModelDb.Event<PotionCourier>(), "RANSACK"),
            (ModelDb.Event<WuppyInTrouble>(), "IGNORE"),
            (ModelDb.Event<EndlessConveyor>(), "SUSPICIOUS_CONDIMENT"),
            (ModelDb.Event<TheLegendsWereTrue>(), "SLOWLY_FIND_AN_EXIT"),
            (ModelDb.Event<BattlewornDummy>(), "SETTING_1")
        })
        {
            var source = model.ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, source.Id);
            await source.BeginEvent(player, null, false);
            var option = source.CurrentOptions.Single(o => o.TextKey.EndsWith("." + key, StringComparison.Ordinal));
            IReadOnlyList<IHoverTip> Tips() => (IReadOnlyList<IHoverTip>)hover.Invoke(null, [option])!;
            var before = ForeseerState(run);
            var rewards = player.PlayerRng.Rewards.ToSerializable();
            var rng = source.Rng.ToSerializable();
            var attempts = Attempts;
            var count = EventPotions.Count;
            if (source is Wellspring)
                foreach (var setting in new[] { "SingleplayerPredictionEnabled", "EventOptionPredictionEnabled" })
                    WithForeseerOption(setting, false, () => Assert(Tips().Count == 0 && Attempts == attempts, $"{setting} gates events"));
            if (source is BattlewornDummy)
                Assert(Tips().Count == 0 && Attempts == attempts, "Fair Mode hides the post-fight potion");
            WithForeseerOption("FairModeEnabled", source is not BattlewornDummy, () =>
            {
                for (var i = 1; i <= 2; i++)
                    Assert(Tips() is [HoverTip tip] && Attempts == attempts + i && EventPotions.Count == count + i &&
                        tip.Title == EventPotions[^1].Title.GetFormattedText(), $"{key} shows the provider's potion");
            });
            var fixedRarity = source is PotionCourier;
            var expected = sequence.PickUniform(fixedRarity ? pool.Where(p => p.Rarity == PotionRarity.Uncommon).ToArray() : pool);
            Assert(EventPotions[^1] == expected && EventPotions[^2] == expected &&
                before.SequenceEqual(ForeseerState(run)) && rewards.Equals(player.PlayerRng.Rewards.ToSerializable()) &&
                rng.Equals(source.Rng.ToSerializable()), $"{key} repeats without consuming real state");

            var ordinal = state.Random.Position(uniform);
            var offered = await SkipPotionOffer(source is BattlewornDummy dummy
                ? () => dummy.Resume(new CombatRoom(ModelDb.Encounter<BattlewornDummyEventV1Encounter>().ToMutable(), run))
                : option.Chosen);
            var index = identities.GetValueOrDefault(offered.Rarity);
            var address = RandomAddress.For("potion identity", "generic", offered.Rarity.ToString()).At(index);
            Assert(RewardEntries.Find(offered)?.Address == address.Key, $"{key} takes generic {offered.Rarity} entry {index}");
            identities[offered.Rarity] = index + 1;
            Assert(offered.CanonicalInstance == expected && !player.Potions.Any() &&
                state.Random.Position(uniform) == ordinal + (fixedRarity ? 0 : 1) && state.Random.Position(standard) == 1,
                $"{key} forecast matches the skipped offer and its rarity consumption");
        }
        Assert(identities.Count == 3 && identities[first] > 1, "events cover every rarity and continue the standard reward's supply");
        Assert(sequence.PickUniform(pool) == PotionRewards.Draw(player, "generic", pool, uniform: true).Model,
            "the next uniform draw still matches after all six skipped offers");
        RunManager.Instance.CleanUp();
    }
}
