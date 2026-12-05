using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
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
                await RelicCmd.Obtain(ComparisonChests.AcquisitionCopy(canonical), player);
                var offer = state.Comparison.Offers.Single()!;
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
}
