using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static CardModel[] neowRelicBundles = [];

    private static void CaptureNeowRelicBundles(IReadOnlyList<IReadOnlyList<CardModel>> bundles) =>
        neowRelicBundles = bundles.SelectMany(b => b).ToArray();

    private static Rng NeowRelicProbe(string seed, ModelId relic) =>
        new(AddressRandom.UInt64(seed, RandomAddress.For("Neow relic", relic.Entry)));

    private static RunState StartNeowRelicRun(CharacterModel character, int ascension, string seed, GameMode mode = GameMode.Standard)
    {
        var player = Player.CreateForNewRun(character, UnlockState.all, 1);
        var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(), [], mode, false, ascension, seed);
        RunManager.Instance.SetUpNewSingleplayer(run, true);
        LocalContext.NetId = RunManager.Instance.NetService.NetId;
        return run;
    }

    private static JsonNode NeowRelicCards(IEnumerable<CardModel> cards) => JsonSerializer.SerializeToNode(cards.Select(c => new
    {
        id = c.Id.Entry,
        pool = c.Pool.Id.Entry,
        c.Rarity,
        c.CurrentUpgradeLevel,
        enchantment = c.Enchantment?.Id.Entry,
        amount = c.Enchantment?.Amount,
        occurrence = CardOccurrences.Find(c)?.Address,
        key = CardOccurrences.Find(c)?.Key,
        offer = CardOffers.Find(c)?.Offer
    }))!;

    private static async Task CheckNeowRelicRandom()
    {
        var capture = new Harmony("Seedline.Checks.NeowRelicBundles");
        capture.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseABundleScreen)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureNeowRelicBundles)));
        var previous = RewardsSet.testSelector;
        try
        {
            var run = StartGoldRun();
            var candidates = ((IEnumerable<RelicModel>)AccessTools.Method(typeof(NeowsBones), "GetValidRelics")
                .Invoke(null, [run.Players[0]])!).ToArray();
            var pairSeed = Enumerable.Range(0, 10000).Select(i => $"NEOWPAIR{i}").First(seed =>
            {
                var pair = candidates.ToList().UnstableShuffle(NeowRelicProbe(seed, ModelDb.GetId<NeowsBones>())).Take(2).ToArray();
                return pair.Any(r => r is ScrollBoxes) && pair.Any(r => r is Kaleidoscope);
            });
            RunManager.Instance.CleanUp();
            await CheckNeowRelicOrder(ModelDb.Character<Ironclad>(), 7, pairSeed, 0, bones: true);

            // Also cover Defect's single-bundle Claw substitution and A6 Kaleidoscope odds.
            var (clawSeed, clawMask) = Enumerable.Range(0, 10000).Select(i =>
            {
                var seed = $"NEOWRELIC{i}";
                var rng = NeowRelicProbe(seed, ModelDb.GetId<ScrollBoxes>());
                return (seed, mask: (rng.NextInt(100) == 0 ? 1 : 0) | (rng.NextInt(100) == 0 ? 2 : 0));
            }).First(x => x.mask is 1 or 2);
            await CheckNeowRelicOrder(ModelDb.Character<Defect>(), 6, clawSeed, clawMask, bones: false);

            await CheckNeowRelicBypass();
        }
        finally
        {
            RewardsSet.testSelector = previous;
            capture.UnpatchAll(capture.Id);
            neowRelicBundles = [];
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckNeowRelicOrder(CharacterModel character, int ascension, string seed, int clawMask, bool bones)
    {
        var run = StartNeowRelicRun(character, ascension, seed);
        var snapshot = RunManager.Instance.ToSave(null);
        var bytes = RunCheckpoints.Encode(snapshot);
        var label = $"{character.Id.Entry} A{ascension}, Claw mask={clawMask}, Bones={bones}";
        JsonNode? expected = null;
        foreach (var reverse in new[] { false, true })
        {
            RunManager.Instance.CleanUp();
            var save = RunCheckpoints.Decode(Encoding.UTF8.GetString(bytes), snapshot.SchemaVersion);
            run = RunState.FromSerializable(save);
            await RunManager.Instance.SetUpSavedSingleplayer(run, save);
            LocalContext.NetId = RunManager.Instance.NetService.NetId;
            var player = run.Players[0];
            run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, ModelDb.GetId<Neow>());
            run.PushRoom(new EventRoom(ModelDb.Event<Neow>()));
            RunManager.Instance.EventSynchronizer.BeginEvent(ModelDb.Event<Neow>());
            var neow = CardRewards.EventRng(player);
            var neowBefore = neow.ToSerializable();
            var generationBefore = player.PlayerRng.NonCombatGeneration.ToSerializable();
            var rewardsBefore = player.PlayerRng.Rewards.ToSerializable();
            var deckBefore = player.Deck.Cards.ToArray();
            var state = RunCheckpoints.Require(run);
            var rareBefore = JsonSerializer.Serialize(state.Rewards.Rare);
            var selector = new TestCardSelector();
            selector.PrepareToSelectCardRewardAtIndex(0);
            using var selection = CardSelectorStack.SetTestSelector(selector);
            CardModel[] kaleidoscopeCards = [];
            string[] relicOffer = [];
            neowRelicBundles = [];
            RewardsSet.testSelector = async set =>
            {
                var rewards = set.Rewards.ToArray();
                if (rewards.All(r => r is RelicReward))
                {
                    relicOffer = rewards.Cast<RelicReward>().Select(r => r.Relic!.Id.Entry).ToArray();
                    Assert(rewards.Length == 2 && rewards.Cast<RelicReward>().Any(r => r.Relic is ScrollBoxes) &&
                        rewards.Cast<RelicReward>().Any(r => r.Relic is Kaleidoscope), $"{label}: reward batch contains both Neow relics");
                    rewards = rewards.OrderBy(r => ((RelicReward)r).Relic is ScrollBoxes ? 0 : 1).ToArray();
                    if (reverse) Array.Reverse(rewards);
                }
                else
                    kaleidoscopeCards = rewards.Cast<CardReward>().SelectMany(r => r.Cards).ToArray();
                foreach (var reward in rewards)
                    await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward);
            };
            if (bones)
                await RelicCmd.Obtain<NeowsBones>(player);
            else
                await new RewardsSet(player).WithCustomRewards([
                    new RelicReward(ModelDb.Relic<ScrollBoxes>().ToMutable(), player),
                    new RelicReward(ModelDb.Relic<Kaleidoscope>().ToMutable(), player)
                ]).WithSkippingDisallowed().Offer();

            Assert(neowRelicBundles.Length == 6 && kaleidoscopeCards.Length == 6 &&
                player.Deck.Cards.Count - deckBefore.Length == (bones ? 6 : 5), $"{label}: preserves bundle sizes, picks and Bones' curse");
            for (var bundle = 0; bundle < 2; bundle++)
            {
                var cards = neowRelicBundles.Skip(bundle * 3).Take(3).ToArray();
                Assert((clawMask & (1 << bundle)) != 0 ? cards.All(c => c is Claw) : cards.Select(c => c.Id).Distinct().Count() == 3,
                    $"{label}: Scroll Boxes bundle {bundle} follows its derived substitution branch");
            }
            Assert(state.Random.Position(RandomAddress.For("card triple", player.Character.CardPool.Id.Entry, "Common")) == (clawMask == 0 ? 1 : 0),
                $"{label}: only the no-substitution branch consumes one Common triple");

            var probe = NeowRelicProbe(seed, ModelDb.GetId<Kaleidoscope>());
            var predicted = new List<(ModelId Pool, CardRarity Rarity)>();
            for (var offer = 0; offer < 2; offer++)
                foreach (var pool in player.UnlockState.CharacterCardPools.Where(p => p != player.Character.CardPool).ToList().StableShuffle(probe).Take(3))
                {
                    var roll = probe.NextFloat();
                    var rareChance = CardGeneration.RegularRareChance(ascension >= 7);
                    predicted.Add((pool.Id, roll < rareChance ? CardRarity.Rare : roll < rareChance + 0.37 ? CardRarity.Uncommon : CardRarity.Common));
                }
            Assert(kaleidoscopeCards.Select(c => (c.Pool.Id, c.Rarity)).SequenceEqual(predicted) &&
                NeowRelicRandom.Get(player, ModelDb.GetId<Kaleidoscope>()).ToSerializable().Equals(probe.ToSerializable()),
                $"{label}: both character shuffles and all rarity rolls continue one Kaleidoscope stream");
            Assert(JsonSerializer.Serialize(state.Rewards.Rare) == rareBefore &&
                neow.ToSerializable().Equals(neowBefore) && player.PlayerRng.NonCombatGeneration.ToSerializable().Equals(generationBefore) &&
                player.PlayerRng.Rewards.ToSerializable().Equals(rewardsBefore),
                $"{label}: relic generation leaves Neow, combat rarity and vanilla player RNGs unchanged");

            var acquired = player.Deck.Cards.Except(deckBefore).OrderBy(c => CardOccurrences.Info(c).Address, StringComparer.Ordinal).ToArray();
            var actual = new JsonObject
            {
                ["relicOffer"] = JsonSerializer.SerializeToNode(relicOffer),
                ["bundles"] = NeowRelicCards(neowRelicBundles),
                ["kaleidoscope"] = NeowRelicCards(kaleidoscopeCards),
                ["acquired"] = NeowRelicCards(acquired),
                ["supplies"] = JsonSerializer.SerializeToNode(state.Rewards.Supplies),
                ["selection"] = JsonSerializer.SerializeToNode(state.Selection),
                ["streams"] = JsonSerializer.SerializeToNode(new[] { ModelDb.GetId<ScrollBoxes>(), ModelDb.GetId<Kaleidoscope>(), ModelDb.GetId<NeowsBones>() }
                    .Select(id => NeowRelicRandom.Get(player, id).ToSerializable().ToString()))
            };
            using (var stream = new MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    state.Random.Write(writer);
                    writer.WriteEndObject();
                }
                actual["random"] = JsonNode.Parse(stream.ToArray());
            }
            if (expected == null) expected = actual;
            else Assert(JsonNode.DeepEquals(expected, actual), $"{label}: reversed claims and checkpoint reload preserve offers, addresses and state");
        }
        RunManager.Instance.CleanUp();
    }

    private static async Task CheckNeowRelicBypass()
    {
        var run = StartNeowRelicRun(ModelDb.Character<Ironclad>(), 7, "NEOWRELICBYPASS", GameMode.Daily);
        var player = run.Players[0];
        run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, ModelDb.GetId<Neow>());
        var generation = player.PlayerRng.NonCombatGeneration.ToSerializable();
        CardModel[] offeredCards = [];
        RewardsSet.testSelector = set =>
        {
            offeredCards = set.Rewards.OfType<CardReward>().SelectMany(r => r.Cards).ToArray();
            RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
            return Task.CompletedTask;
        };
        await RelicCmd.Obtain<Kaleidoscope>(player);
        Assert(offeredCards.Length == 6 && offeredCards.All(c => CardOccurrences.Find(c) == null) &&
            !player.PlayerRng.NonCombatGeneration.ToSerializable().Equals(generation) && RunCheckpoints.Find(run) == null,
            "bypassed Kaleidoscope retains vanilla generation without requiring Neow-relic state");

        var probe = new Rng(player.PlayerRng.NonCombatGeneration.ToSerializable());
        var expectedRelics = ((IEnumerable<RelicModel>)AccessTools.Method(typeof(NeowsBones), "GetValidRelics").Invoke(null, [player])!)
            .ToList().UnstableShuffle(probe).Take(2).Select(r => r.Id).ToArray();
        ModelId[] offeredRelics = [];
        RewardsSet.testSelector = set =>
        {
            offeredRelics = set.Rewards.OfType<RelicReward>().Select(r => r.Relic!.Id).ToArray();
            RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
            return Task.CompletedTask;
        };
        await RelicCmd.Obtain<NeowsBones>(player);
        Assert(offeredRelics.SequenceEqual(expectedRelics) && RunCheckpoints.Find(run) == null,
            "bypassed Neow's Bones retains vanilla NonCombatGeneration shuffle without creating checkpoint state");
        RunManager.Instance.CleanUp();
    }
}
