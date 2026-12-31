using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerPotionBatches()
    {
        await Check(ModelDb.Relic<AlchemicalCoffer>(), 4);
        await Check(ModelDb.Relic<PhialHolster>(), 2);
        await Check(ModelDb.Relic<PhialHolster>(), 1);
        await Check(ModelDb.Relic<AlchemicalCoffer>(), 0);

        static async Task Check(RelicModel relic, int expected)
        {
            var run = StartGoldRun(seed: "FORESEERPOTIONS");
            var player = run.Players[0];
            if (expected == 0) player.AddRelicInternal(ModelDb.Relic<Sozu>().ToMutable());
            if (expected == 1)
                while (player.HasOpenPotionSlots) player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
            var pool = PotionFactory.GetPotionOptions(player).ToArray();
            // Start at the repeated pair from the Cauldron fixture.
            for (var i = 0; i < 9; i++) PotionRewards.Draw(player, "generic", pool);
            PotionRewards.Draw(player, "generic", pool, uniform: true);
            for (var i = 0; i < 3; i++) PotionRewards.Draw(player, "generic", pool);

            var original = player.PotionSlots.ToArray();
            var before = ForeseerState(run);
            var batches = Batches.Count;
            string?[] tips = [];
            WithForeseerOption("FairModeEnabled", false, () =>
            {
                var result = ForeseerTips("OutOfCombat.RelicPickupPrediction", player, relic);
                tips = result.OfType<HoverTip>().Select(t => t.Title).ToArray();
            });
            Assert(Batches.Count == batches + 1 && Batches[^1].Attempts == (relic is AlchemicalCoffer ? 4 : 2),
                $"{relic.Id} completes every acquisition attempt, including rejected grants");
            var batch = Batches[^1];
            Assert(tips.Length == expected && before.SequenceEqual(ForeseerState(run)) && player.PotionSlots.SequenceEqual(original),
                $"{relic.Id} previews {expected} grants without changing live state");

            var preview = new PotionRewards.Preview(RunCheckpoints.Require(run));
            var unfiltered = preview.Copy();
            var first = unfiltered.PickReward(pool);
            Assert(first == unfiltered.PickReward(pool) && first != unfiltered.PickReward(pool),
                "the next two ordinary rewards repeat and the third differs");
            var attempts = new List<PotionModel>();
            // Reject the first attempt, then accept exactly the grants that gameplay will allow.
            preview.ProcureBatch(pool, expected + 2, potion =>
            {
                attempts.Add(potion);
                return attempts.Count > 1 && attempts.Count <= expected + 1;
            });
            Assert(attempts.Count == expected + 2 && attempts[0] == attempts[1] &&
                attempts.Skip(1).Take(expected).Distinct().Count() == expected,
                "failures consume attempts, only successful grants exclude duplicates");

            var pickup = relic.ToMutable();
            player.AddRelicInternal(pickup);
            await pickup.AfterObtained();
            var actual = player.Potions.Where(p => !original.Contains(p)).ToArray();
            Assert(batch.Slots.SequenceEqual(player.PotionSlots.Select(p => p?.Id)) &&
                actual.Select(p => p.CanonicalInstance).SequenceEqual(attempts.Skip(1).Take(expected)) &&
                tips.SequenceEqual(actual.Select(p => p.Title.GetFormattedText())),
                $"{relic.Id} grants the predicted potions in order and in the predicted slots");
            var reward = (PotionRewardContext)AccessTools.Constructor(typeof(PotionRewardContext),
                [typeof(Player), typeof(IReadOnlyList<PotionModel>)]).Invoke([player, pool]);
            var next = PotionRewards.Draw(player, "generic", pool).Model;
            Assert(batch.Provider.PickPotionReward(reward).Value == next && preview.PickReward(pool) == next,
                $"{relic.Id} continues the ordinary reward sequence after {expected} grants");
            // Look past the repeated pair without consuming the next uniform reward's supply.
            Assert(batch.Provider.PickPotionReward(reward).Value == preview.Copy().PickReward(pool),
                "the second ordinary draw distinguishes a blocked batch from a single success");
            Assert(preview.PickUniform(pool) == PotionRewards.Draw(player, "generic", pool, uniform: true).Model,
                "the next uniform reward matches gameplay after the batch");
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckForeseerPotionGrants()
    {
        var run = StartGoldRun(seed: "FORESEERGRANTS301");
        var player = run.Players[0];
        if (player.MaxPotionCount < 3) player.AddToMaxPotionCount(3 - player.MaxPotionCount);
        var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<SlimesWeak>());
        RunManager.Instance.ActionExecutor.Pause();
        await CombatFixture.StartTurn();
        var card = combat.CreateCard<Alchemize>(player);
        player.PlayerCombatState!.Hand.AddInternal(card);
        var brew = ModelDb.Potion<EntropicBrew>().ToMutable();
        player.AddPotionInternal(brew);
        var pool = PotionFactory.GetPotionOptions(player).ToArray();
        var ctor = AccessTools.Constructor(typeof(RandomPotionContext),
            [typeof(AbstractModel), typeof(Player), typeof(IReadOnlyList<PotionModel>)]);
        var alchemy = (RandomPotionContext)ctor.Invoke([card, player, pool.Where(p => p.CanBeGeneratedInCombat).ToArray()]);
        var fill = (RandomPotionContext)ctor.Invoke([brew, player, pool]);
        var provider = InstalledRun(run)!;
        var unrestricted = provider.PickRandomPotion(fill).Value;
        var first = provider.PickRandomPotion(alchemy).Value;
        Assert(unrestricted is RegenPotion && first is GamblersBrew,
            "Alchemize skips Regen Potion in the full supply and draws Gambler's Brew");
        Assert(provider.PickRandomPotion(alchemy).Value == first,
            "a failed Alchemize grant consumes nothing");
        provider.OnRandomPotionProcured(alchemy, first.ToMutable());

        var granted = Grants.Count;
        ForeseerTips("InCombat.CombatCardPrediction", card);
        Assert(Grants.Count == granted + 1 && Grants[^1].Id == first.Id,
            "RF predicts the combat-filtered Alchemize grant");
        var context = new ThrowingPlayerChoiceContext();
        await (Task)AccessTools.Method(typeof(Alchemize), "OnPlay").Invoke(card, [context, null])!;
        Assert(player.Potions.Single(p => p != brew).Id == first.Id, "Alchemize grants the predicted combat potion");
        while (player.HasOpenPotionSlots) player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
        var before = ForeseerState(run, combat);
        var start = Grants.Count;
        ForeseerTips("InCombat.CombatPotionPrediction", brew);
        var grants = Grants.Skip(start).ToArray();
        Assert(grants.Length == player.MaxPotionCount && grants[0].Attempt != grants[1].Attempt &&
            grants.Skip(1).All(g => g.Attempt == grants[1].Attempt) && before.SequenceEqual(ForeseerState(run, combat)),
            "Brew fills one real slot and notifies one independent branch for the remaining slots");

        var next = provider.PickRandomPotion(fill).Value;
        provider.OnRandomPotionProcured(fill, next.ToMutable());
        var branch = provider.Fork()!;
        Assert(next == unrestricted && next.Id == grants[0].Id, "Entropic Brew receives the skipped Regen Potion");
        foreach (var path in new[] { branch, provider })
            foreach (var grant in grants.Skip(1))
            {
                var potion = path.PickRandomPotion(fill).Value;
                Assert(potion.Id == grant.Id, "both paths continue independently from the same grant");
                path.OnRandomPotionProcured(fill, potion.ToMutable());
            }

        brew.RemoveBeforeUse();
        foreach (var potion in player.Potions.ToArray()) potion.Discard();
        await (Task)AccessTools.Method(typeof(EntropicBrew), "OnUse").Invoke(brew, [context, player.Creature])!;
        Assert(player.Potions.Select(p => p.Id).SequenceEqual(grants.Select(g => g.Id)),
            "freeing all slots gives the predicted Brew potions in order");
        RunManager.Instance.CleanUp();
    }
}
