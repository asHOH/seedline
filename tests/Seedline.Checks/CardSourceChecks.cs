using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckColorlessRewardOdds()
    {
        const string seed = "COLORLESSODDS";
        var address = RandomAddress.For("card rarity", "colorless", "shared");
        // Both sources start on a roll that is Rare at A6 and Uncommon at A7.
        var positions = Enumerable.Range(0, 10000).Where(i =>
        {
            var roll = AddressRandom.Unit(AddressRandom.UInt64(seed, address.At(i)));
            return roll > 0.0149 && roll < 0.03;
        }).ToArray();
        var starts = new[] { positions[0], positions.First(i => i >= positions[0] + 2) };
        var previous = RewardsSet.testSelector;
        try
        {
            foreach (var ascension in new[] { 6, 7 })
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun(ascension, seed: seed);
                var player = run.Players[0];
                var state = RunCheckpoints.Require(run);
                state.Rewards.Rare.Offset = 0.25;
                state.Rewards.Rare.Luck = 0.5;
                state.Rewards.Rare.Threshold = 1;
                foreach (var rip in new[] { false, true })
                {
                    var position = starts[rip ? 1 : 0];
                    while (state.Random.Position(address) < position) state.Random.Advance(address);
                    CardModel first;
                    if (rip)
                    {
                        CardModel[] offered = [];
                        RewardsSet.testSelector = set =>
                        {
                            offered = set.Rewards.OfType<CardReward>().Single().Cards.ToArray();
                            RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                            return Task.CompletedTask;
                        };
                        var source = ModelDb.Event<BrainLeech>().ToMutable();
                        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, source.Id);
                        await source.BeginEvent(player, null, false);
                        await (Task)AccessTools.Method(typeof(BrainLeech), "Rip").Invoke(source, [])!;
                        Assert(offered.Length == 3 && offered.Select(c => c.Id).Distinct().Count() == 3,
                            $"A{ascension} Brain Leech Rip retains three distinct colorless options");
                        first = offered[0];
                    }
                    else
                    {
                        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<Neow>().Id);
                        var before = player.Deck.Cards.ToArray();
                        var selector = new TestCardSelector();
                        using var selection = CardSelectorStack.SetTestSelector(selector);
                        selector.PrepareToSelect(new[] { 0 });
                        var source = ModelDb.Relic<LeadPaperweight>().ToMutable();
                        player.AddRelicInternal(source);
                        await source.AfterObtained();
                        first = player.Deck.Cards.Except(before).Single();
                    }
                    var name = rip ? "Brain Leech Rip" : "Lead Paperweight";
                    Assert(first.Pool is ColorlessCardPool && first.Rarity == (ascension == 6 ? CardRarity.Rare : CardRarity.Uncommon),
                        $"A{ascension} {name} uses difficulty-specific base Rare odds for the shared colorless roll");
                    Assert(state.Random.Position(address) == position + (rip ? 3 : 2) &&
                        state.Rewards.Rare.Offset == 0.25 && state.Rewards.Rare.Luck == 0.5 && state.Rewards.Rare.Threshold == 1,
                        $"A{ascension} {name} consumes one shared rarity roll per card without changing combat rarity state");
                }
            }
        }
        finally
        {
            RewardsSet.testSelector = previous;
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckCardRewardSources()
    {
        var run = StartGoldRun();
        var player = run.Players[0];
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ModelDb.Event<Neow>().Id);
        var state = RunCheckpoints.Require(run);
        var selector = new TestCardSelector();
        using var selection = CardSelectorStack.SetTestSelector(selector);
        async Task Obtain(RelicModel relic)
        {
            player.AddRelicInternal(relic);
            await relic.AfterObtained();
        }

        void CheckPicker(string source, int count)
        {
            var offer = state.Comparison.Offers.Single(o => (string?)o!["kind"] == "reward" && (string?)o["source"] == source)!.AsObject();
            Assert(offer["items"]!.AsArray().Count == count && (string?)offer["state"] == "closed" &&
                RunComparisonOffer.ForItem(offer, 0).Taken && RunComparisonOffer.ForItem(offer, 1).State == "skipped" &&
                offer["items"]!.AsArray().All(item => RewardCorrespondence.ReadCardDraw(item) != null),
                $"{source} records the full choice and keeps the acquired card bound to it");
        }

        var rareTriples = RandomAddress.For("card triple", player.Character.CardPool.Id.Entry, "Rare");
        var initialCount = player.Deck.Cards.Count;
        await Obtain(ModelDb.Relic<ArcaneScroll>().ToMutable());
        Assert(player.Deck.Cards.Count == initialCount + 1 && state.Random.Position(rareTriples) == 0 &&
            CardOccurrences.Info(player.Deck.Cards.Last()).Address.StartsWith("[\"permanent card identity\",", StringComparison.Ordinal),
            "Arcane Scroll uses the permanent-card supply outside card offers");
        selector.PrepareToSelect(new[] { 0 });
        await Obtain(ModelDb.Relic<HeftyTablet>().ToMutable());
        Assert(player.Deck.Cards.Count == initialCount + 3 && state.Random.Position(rareTriples) == 1,
            "Hefty Tablet source consumes one fixed-Rare offer and preserves its Injury grant");
        CheckPicker("RELIC.HEFTY_TABLET", 3);

        selector.PrepareToSelect(new[] { 0 });
        var before = player.Deck.Cards.ToArray();
        await Obtain(ModelDb.Relic<LeadPaperweight>().ToMutable());
        var paperweight = player.Deck.Cards.Except(before).Single();
        Assert(CardOccurrences.Info(paperweight).Address.StartsWith("[\"card identity\",\"colorless\",", StringComparison.Ordinal),
            "Lead Paperweight source uses colorless offer entries");
        CheckPicker("RELIC.LEAD_PAPERWEIGHT", 2);

        var glass = (SeaGlass)ModelDb.Relic<SeaGlass>().ToMutable();
        glass.CharacterId = ModelDb.Character<Silent>().Id;
        selector.PrepareToSelect(new[] { 0, 5, 10 });
        before = player.Deck.Cards.ToArray();
        await Obtain(glass);
        var glassPicks = player.Deck.Cards.Except(before).ToArray();
        Assert(glassPicks.Length == 3 && glassPicks.Select(c => c.Rarity).Distinct().Count() == 3 &&
            glassPicks.Select(c => CardOffers.Info(c).Offer).Distinct().Count() == 1 &&
            glassPicks.Select(c => CardOccurrences.Info(c).Key).Distinct().Count() == 3,
            "Sea Glass sources all three rarity batches and assigns one offer's distinct acquisition keys");

        foreach (var relic in new RelicModel[] { ModelDb.Relic<HeftyTablet>().ToMutable(), ModelDb.Relic<LeadPaperweight>().ToMutable() })
        {
            selector.PrepareToSelect(Array.Empty<int>());
            await Obtain(relic);
            var skipped = state.Comparison.Offers.Last(o => (string?)o!["kind"] == "reward" && (string?)o["source"] == relic.Id.ToString())!;
            Assert((string?)skipped["state"] == "closed" && skipped["actions"]!.AsArray() is [JsonObject action] &&
                (string?)action["alternative"] == "Skip" && action["items"]!.AsArray().Count == 0,
                $"{relic.Id} records one explicit Skip without a claimed card");
        }

        var pending = selector.SetupForAsyncCardSelection();
        var canceled = Obtain(ModelDb.Relic<LeadPaperweight>().ToMutable());
        pending.SetCanceled();
        try { await canceled; }
        catch (OperationCanceledException) { }
        var interrupted = state.Comparison.Offers.Last(o => (string?)o!["source"] == "RELIC.LEAD_PAPERWEIGHT")!;
        Assert(canceled.IsCanceled && (string?)interrupted["state"] == "unresolved" && interrupted["actions"]!.AsArray().Count == 0,
            "Canceling a picker leaves it unresolved without recording a skip");

        var previous = RewardsSet.testSelector;
        try
        {
            CardModel[] offered = [];
            RewardsSet.testSelector = set =>
            {
                offered = set.Rewards.OfType<CardReward>().SelectMany(r => r.Cards).ToArray();
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                return Task.CompletedTask;
            };
            await Obtain(ModelDb.Relic<Kaleidoscope>().ToMutable());
            Assert(offered.Length == 6 && offered.All(c => CardOccurrences.Info(c).Address
                .StartsWith("[\"card identity\",\"other character\",", StringComparison.Ordinal)),
                "Kaleidoscope single-card calls retain other-character offer supplies");
            before = player.Deck.Cards.ToArray();
            RewardsSet.testSelector = async set =>
            {
                foreach (var reward in set.Rewards.OfType<CardReward>().Take(2).ToArray())
                {
                    selector.PrepareToSelectCardRewardAtIndex(0);
                    await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward);
                }
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
            };
            await RelicCmd.Obtain<Orrery>(player);
            var claims = player.Deck.Cards.Except(before).Select(c => CardOccurrences.Info(c).Acquisition).ToArray();
            Assert(claims.Length == 2 && claims[0] < claims[1], "separate Orrery claims have separate acquisition ordinals");
        }
        finally { RewardsSet.testSelector = previous; }

        foreach (var (model, method, picks, size) in new (EventModel, string, int[], int)[]
        {
            (ModelDb.Event<BrainLeech>(), "ShareKnowledge", [0], 5),
            (ModelDb.Event<RoomFullOfCheese>(), "Gorge", [0, 1], 8)
        })
        {
            var eventModel = model.ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, eventModel.Id);
            await eventModel.BeginEvent(player, null, false);
            selector.PrepareToSelect(picks);
            before = player.Deck.Cards.ToArray();
            await (Task)AccessTools.Method(eventModel.GetType(), method).Invoke(eventModel, [])!;
            var acquired = player.Deck.Cards.Except(before).ToArray();
            Assert(acquired.Length == picks.Length && acquired.All(c => CardOffers.Find(c) is { KeyAssigned: true }) &&
                acquired.Select(c => CardOccurrences.Info(c).Acquisition).Distinct().Count() == 1 &&
                run.CurrentMapPointHistoryEntry!.GetEntry(player.NetId).CardChoices.Count == size - picks.Length,
                $"{eventModel.Id.Entry}: source interception preserves offer size and one acquisition batch for committed grid picks");
        }
        var originals = player.Deck.Cards.Where(c => c.IsTransformable && c.IsUpgradable).Take(2).ToArray();
        CardCmd.Upgrade(originals[0]);
        selector.PrepareToSelect(originals);
        var claws = await RelicCmd.Obtain<Claws>(player);
        var mauls = player.Deck.Cards.OfType<Maul>().OrderBy(c => c.IsUpgraded).ToArray();
        var grant = RandomAddress.For("card occurrence", claws.Id.Entry).At(0);
        Assert(mauls.Length == 2 && !mauls[0].IsUpgraded && mauls[1].IsUpgraded &&
            mauls.Select(c => CardOccurrences.Info(c).Address).SequenceEqual([grant.At(0).Key, grant.At(1).Key]),
            "Claws indexes its fixed replacements by their inherited status even when the upgraded original is first");
        var swoops = new[] { run.CreateCard<ByrdSwoop>(player), run.CreateCard<ByrdSwoop>(player) };
        CardCmd.Upgrade(swoops[0]);
        await CardPileCmd.Add(swoops, PileType.Deck);
        var byrdine = await RelicCmd.Obtain<Byrdine>(player);
        grant = RandomAddress.For("card occurrence", byrdine.Id.Entry).At(0);
        Assert(player.Deck.Cards.OfType<GodByrd>().OrderBy(c => c.IsUpgraded).Select(c => CardOccurrences.Info(c).Address)
            .SequenceEqual([grant.At(0).Key, grant.At(1).Key]), "Byrdine ranks sequential replacements without reordering deck effects");
        RunManager.Instance.CleanUp();
    }
}
