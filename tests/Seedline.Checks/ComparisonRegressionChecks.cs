using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckComparisonRegressions()
    {
        var previous = RewardsSet.testSelector;
        var selector = new TestCardSelector();
        using var selection = CardSelectorStack.SetTestSelector(selector);
        try
        {
            CheckDepartedOffers();
            await CheckWingedBootsFloors();
            await CheckComparisonSourceEdges(selector);
            foreach (var reroll in new[] { false, true })
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun();
                var player = run.Players[0];
                run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
                player.AddRelicInternal(ModelDb.Relic<Driftwood>().ToMutable());
                var reward = new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player);
                var set = new RewardsSet(player).WithCustomRewards([reward]);
                await set.GenerateWithoutOffering();
                var random = RandomJson(RunCheckpoints.Require(run).Random);
                var vanillaRandom = player.PlayerRng.Rewards.ToSerializable();
                var state = RunCheckpoints.Require(run).Comparison;
                RewardsSet.testSelector = async offered =>
                {
                    Assert(state.Offers.Single()!["alternatives"]!.AsArray().Any(a => a!.GetValue<string>() == "REROLL"),
                        "comparison captures Driftwood reroll availability before opening the card reward");
                    Assert(random == RandomJson(RunCheckpoints.Require(run).Random) && vanillaRandom.Equals(player.PlayerRng.Rewards.ToSerializable()),
                        "comparison observes final Driftwood alternatives without advancing generation");
                    if (!reroll) RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                    else
                    {
                        var choices = 0;
                        selector.PrepareToSelectCardReward((cards, alternatives) => choices++ == 0
                            ? new CardRewardSelection { alternative = alternatives.Single(a => a.OptionId == "REROLL") }
                            : new CardRewardSelection { card = cards[0].Card });
                        await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward);
                    }
                };
                await set.Offer();
                Assert(state.Offers[0]!["alternatives"]!.AsArray().Any(a => a!.GetValue<string>() == "REROLL"),
                    "comparison retains original Driftwood alternatives after skipping or rerolling");
                if (reroll)
                    Assert(state.Offers.Count == 2 && state.Offers[0]!["state"]!.GetValue<string>() == "rerolled" &&
                        state.Offers[0]!["actions"]![0]!["alternative"]!.GetValue<string>() == "REROLL" &&
                        state.Offers[1]!["alternatives"]!.AsArray().All(a => a!.GetValue<string>() != "REROLL"),
                        "comparison keeps the reroll action on its original offer and removes reroll only from its replacement");

                var plain = player.Deck.Cards.OfType<StrikeIronclad>().First();
                var cardType = JsonSerializationUtility.GetTypeInfo<MegaCrit.Sts2.Core.Saves.Runs.SerializableCard>();
                var before = JsonSerializer.Serialize(plain.ToSerializable(), cardType);
                Assert(ComparisonRecorder.Snapshot(plain)["props"] == null && before == JsonSerializer.Serialize(plain.ToSerializable(), cardType),
                    "comparison removes empty card property containers without changing vanilla saves or occurrence metadata");
                var genetic = (GeneticAlgorithm)run.CreateCard<GeneticAlgorithm>(player);
                CardOccurrences.Create(genetic, RandomAddress.For("comparison snapshot").At(0).Key);
                genetic.CurrentBlock = 17;
                var snapshot = ComparisonRecorder.Snapshot(genetic);
                Assert(snapshot["props"]?["strings"] == null && snapshot["props"]?["ints"]?.AsArray().Any(p =>
                    p!["name"]!.GetValue<string>() == nameof(GeneticAlgorithm.CurrentBlock) && p["value"]!.GetValue<int>() == 17) == true,
                    "comparison retains real saved card properties while removing empty occurrence strings");
            }

            foreach (var fallback in new[] { false, true })
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun();
                var player = run.Players[0];
                var state = RunCheckpoints.Require(run);
                if (fallback)
                {
                    RelicRewards.Initialize(player);
                    foreach (var supply in state.Rewards.Supplies.Values) supply.Positions.Clear();
                }
                run.AppendToMapPointHistory(MapPointType.Treasure, RoomType.Treasure, null);
                var room = new TreasureRoom(run.CurrentActIndex);
                run.PushRoom(room);
                var chest = RunManager.Instance.TreasureRoomRelicSynchronizer;
                chest.BeginRelicPicking();
                var canonical = chest.CurrentRelics![0];
                Assert(!fallback || canonical is Circlet && RewardEntries.Find(canonical) == null,
                    "comparison chest fallback fixture has no supply entry");
                chest.OnPicked(player, 0, 0);
                // The UI's patched AnimateRelicAwards calls this exact acquisition-copy seam.
                var acquired = ComparisonChests.AcquisitionCopy(canonical);
                await RelicCmd.Obtain(acquired, player);
                var offer = state.Comparison.Offers.Single()!;
                Assert(RewardEntries.Find(canonical) == null && (RewardEntries.Find(acquired) == null) == fallback &&
                    (string?)offer["items"]![0]!["entry"] == RewardEntries.Find(acquired)?.Address,
                    "the chest offer and its pickup share only the selected slot's draw");
                Assert(offer["actions"]!.AsArray().Count == 1 && offer["actions"]![0]!["result"]!.GetValue<string>() == "success",
                    $"comparison records {(fallback ? "fallback" : "ordinary")} chest pickup on the original offer without a duplicate grant");
                if (fallback)
                {
                    await RelicCmd.Obtain(ModelDb.Relic<Circlet>().ToMutable(), player);
                    Assert(state.Comparison.Offers.Count == 2 && state.Comparison.Offers[1]!["kind"]!.GetValue<string>() == "grant",
                        "comparison keeps a separate same-ID relic grant distinct from the chest pickup");
                }
                ComparisonRecorder.CloseRoom(run, room);
            }
        }
        finally
        {
            RewardsSet.testSelector = previous;
            RunManager.Instance.CleanUp();
        }
    }

    private static void CheckDepartedOffers()
    {
        RunManager.Instance.CleanUp();
        var run = StartGoldRun();
        var delayed = ModelDb.Potion<BlockPotion>().ToMutable();
        var (room, skipped, closed) = Depart(run, delayed);
        GC.Collect();
        Assert(!room.IsAlive && !skipped.IsAlive && !closed.IsAlive,
            "the recorder releases the departed room, unclaimed model and finished offer during the run");
        var item = ComparisonRecorder.Acquisition(run.Players[0], delayed)!;
        var offers = RunCheckpoints.Require(run).Comparison.Offers;
        Assert(offers.Count == 2 && (string?)offers[0]!["state"] == "rerolled" &&
            (string?)offers[1]!["state"] == "closed" && item.Offer.Index == 1 && item.Index == 0,
            "a delayed acquisition still resolves to the original closed offer after room exit");

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (WeakReference, WeakReference, WeakReference) Depart(RunState run, PotionModel delayed)
        {
            var player = run.Players[0];
            var room = new MerchantRoom();
            run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
            run.PushRoom(room);
            var skipped = ModelDb.Potion<StrengthPotion>().ToMutable();
            var first = ComparisonRecorder.Begin(player, "reward", "test", [skipped])!;
            first.Close("rerolled");
            ComparisonRecorder.Begin(player, "reward", "test", [delayed], parent: first);
            run.PopCurrentRoom();
            ComparisonRecorder.CloseRoom(run, room);
            return (new(room), new(skipped), new(first));
        }
    }

    private static async Task CheckWingedBootsFloors()
    {
        RunManager.Instance.CleanUp();
        var run = StartGoldRun();
        var boots = (WingedBoots)ModelDb.Relic<WingedBoots>().ToMutable();
        run.Players[0].AddRelicInternal(boots);
        var records = RunCheckpoints.Require(run).Comparison;
        var map = new MockCraftedActMap(1, 4, new MapPoint(0, 0), new MapPoint(0, 4));
        map.Put(0, 1);
        map.Put(0, 2);
        map.Put(0, 3);
        map.StartingMapPoint.AddChildPoint(map.GetPoint(0, 1)!);
        run.Map = map;
        var room = new RestSiteRoom();
        run.PushRoom(room);
        for (var act = 0; act < 2; act++)
        {
            run.CurrentActIndex = act;
            for (var row = 0; row < 4; row++)
            {
                run.AddVisitedMapCoord(new MapCoord(0, row));
                run.AppendToMapPointHistory(MapPointType.RestSite, RoomType.RestSite, null);
                await boots.AfterRoomEntered(room);
                if (act == 0 && row == 1)
                    Assert(!records.ToJson().ContainsKey("winged_boots_floors"), "connected travel records no Boots use");
            }
            var nested = new RestSiteRoom();
            run.PushRoom(nested);
            await boots.AfterRoomEntered(nested);
            run.PopCurrentRoom();
        }
        Assert(boots.IsUsedUp && records.ToJson()["winged_boots_floors"]!.ToJsonString() == "[3,4,7]",
            "Winged Boots records charged floors across acts but not a fourth disconnected move after exhaustion");
    }

    private static async Task CheckComparisonSourceEdges(TestCardSelector selector)
    {
        RunManager.Instance.CleanUp();
        var run = StartGoldRun();
        var player = run.Players[0];
        var state = RunCheckpoints.Require(run).Comparison;
        run.AppendToMapPointHistory(MapPointType.Elite, RoomType.Elite, null);
        var elite = new CombatRoom(ModelDb.Encounter<ByrdonisElite>().ToMutable(), run);
        run.PushRoom(elite);
        player.AddRelicInternal(ModelDb.Relic<BlackStar>().ToMutable());
        RewardsSet.testSelector = _ =>
        {
            RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
            return Task.CompletedTask;
        };
        await new RewardsSet(player).WithRewardsFromRoom(elite).Offer();
        var relicSources = state.Offers.Where(o => (string?)o!["items"]?[0]?["type"] == "relic").Select(o => (string?)o!["source"]).ToArray();
        Assert(relicSources.Length == 2 && relicSources.Contains(ModelDb.GetId<BlackStar>().ToString()) &&
            relicSources.Contains("RelicReward.OnSelect"), "comparison distinguishes Black Star's relic from the default elite relic");

        var capsule = ModelDb.Relic<SmallCapsule>().ToMutable();
        player.AddRelicInternal(capsule);
        await capsule.AfterObtained();
        Assert((string?)state.Offers.Last()!["source"] == capsule.Id.ToString(), "custom relic reward retains its model source");

        RunManager.Instance.CleanUp();
        run = StartGoldRun();
        player = run.Players[0];
        state = RunCheckpoints.Require(run).Comparison;
        RewardsSet.testSelector = null;
        var deckCount = player.Deck.Cards.Count;
        await RelicCmd.Obtain<ScrollBoxes>(player);
        var bundle = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "reward")!;
        Assert(bundle["source"]!.GetValue<string>() == ModelDb.GetId<ScrollBoxes>().ToString() &&
            bundle["items"]!.AsArray().Count == 6 && bundle["bundles"]!.ToJsonString() == "[[0,1,2],[3,4,5]]",
            "comparison Scroll Boxes retains all six cards and both displayed bundles");
        Assert(player.Deck.Cards.Count == deckCount + 3 && bundle["state"]!.GetValue<string>() == "closed" &&
            bundle["actions"]!.AsArray().Count == 3 && bundle["actions"]!.AsArray().All(a => a!["result"]!.GetValue<string>() == "success") &&
            bundle["actions"]!.AsArray().SelectMany(a => a!["items"]!.AsArray()).Select(i => i!.GetValue<int>()).SequenceEqual([0, 1, 2]) &&
            state.Offers.Count == 2,
            "comparison Scroll Boxes records only the selected bundle acquisitions without duplicate card grants");

        RunManager.Instance.CleanUp();
        run = StartGoldRun();
        player = run.Players[0];
        state = RunCheckpoints.Require(run).Comparison;
        run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
        player.AddRelicInternal(ModelDb.Relic<PaelsWing>().ToMutable());
        selector.PrepareToSelectCardReward((_, alternatives) => new CardRewardSelection
        {
            alternative = alternatives.Single(a => a.OptionId == "SACRIFICE")
        });
        RewardsSet.testSelector = async set =>
        {
            var offer = state.Offers.Last()!;
            Assert(offer["alternatives"]!.AsArray().Any(a => a!.GetValue<string>() == "SACRIFICE"),
                "comparison captures Pael's Wing SACRIFICE before selection");
            await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(set.Rewards.Single());
        };
        for (var i = 0; i < 2; i++)
            await new RewardsSet(player).WithCustomRewards([new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player)]).Offer();
        var sacrificed = state.Offers.Where(o => o!["kind"]!.GetValue<string>() == "reward").ToArray();
        Assert(sacrificed.Length == 2 && sacrificed.All(o => o!["state"]!.GetValue<string>() == "closed" &&
            o["actions"]!.AsArray().Count == 1 && o["actions"]![0]!["alternative"]!.GetValue<string>() == "SACRIFICE" &&
            o["actions"]![0]!["items"]!.AsArray().Count == 0),
            "comparison keeps SACRIFICE on each original card offer with no selected card");
        var grant = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "grant")!;
        Assert(grant["source"]!.GetValue<string>() == ModelDb.GetId<PaelsWing>().ToString() &&
            grant["items"]!.AsArray().Count == 1 && grant["actions"]![0]!["result"]!.GetValue<string>() == "success" &&
            grant["actions"]![0]!["order"]!.GetValue<int>() > sacrificed[1]!["actions"]![0]!["order"]!.GetValue<int>(),
            "comparison records the second sacrifice's relic once, after its originating action");

        RunManager.Instance.CleanUp();
        run = StartGoldRun();
        player = run.Players[0];
        state = RunCheckpoints.Require(run).Comparison;
        var combat = CombatFixture.CreateActiveCombat(run);
        var room = new CombatRoom(combat);
        run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, room.ModelId);
        run.PushRoom(room);
        player.AddRelicInternal(ModelDb.Relic<PrayerWheel>().ToMutable());
        var royalties = (await PowerCmd.Apply<RoyaltiesPower>(new ThrowingPlayerChoiceContext(), player.Creature, 5, player.Creature, null))!;
        await (Task)AccessTools.Method(typeof(RoyaltiesPower), nameof(RoyaltiesPower.AfterCombatEnd)).Invoke(royalties, [room])!;
        var hunt = combat.CreateCard<TheHunt>(player);
        player.PlayerCombatState!.PlayPile.AddInternal(hunt);
        combat.Enemies[0].SetCurrentHpInternal(1);
        await (Task)AccessTools.Method(typeof(TheHunt), "OnPlay").Invoke(hunt,
            [new ThrowingPlayerChoiceContext(), new CardPlay
            {
                Card = hunt, Player = player, Target = combat.Enemies[0], ResultPile = PileType.Discard,
                Resources = new() { EnergySpent = 0, EnergyValue = 0, StarsSpent = 0, StarValue = 0 },
                IsAutoPlay = false, PlayIndex = 0, PlayCount = 1
            }])!;
        Assert(room.ExtraRewards[player].OfType<CardReward>().Count() == 1, "comparison fixture produces The Hunt reward through its fatal hit");
        CombatFixture.SetInProgress(false);
        selector.PrepareToSelectCardRewardAtIndex(0);
        RewardsSet.testSelector = async set =>
        {
            foreach (var reward in set.Rewards) await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward);
        };
        await new RewardsSet(player).WithRewardsFromRoom(room).Offer();
        Assert(state.Offers.Any(o => (string?)o!["source"] == royalties.Id.ToString() && (string?)o["items"]![0]!["type"] == "gold"),
            $"deferred combat gold retains its power source when offered after combat: {string.Join(", ", state.Offers.Select(o => o!["source"]))}");
        var cards = state.Offers.Where(o => o!["kind"]!.GetValue<string>() == "reward" &&
            o["items"]![0]!["type"]!.GetValue<string>() == "card").ToArray();
        Assert(cards.Length == 3 && cards.Select(o => o!["address"]!.GetValue<string>()).Distinct().Count() == 3 &&
            cards.All(o => o!["items"]!.AsArray().Count == 3 && o["actions"]!.AsArray().Count == 1 &&
                o["actions"]![0]!["result"]!.GetValue<string>() == "success" && o["state"]!.GetValue<string>() == "closed"),
            "comparison keeps normal, Prayer Wheel and The Hunt card rewards as three independently acquired offers");
        Assert(cards.Count(o => o!["source"]!.GetValue<string>() == ModelDb.GetId<PrayerWheel>().ToString()) == 1 &&
            cards.Count(o => o!["source"]!.GetValue<string>() == ModelDb.GetId<TheHunt>().ToString()) == 1,
            "comparison retains Prayer Wheel and The Hunt as distinct extra-reward sources");
    }
}
