using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.Context;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckCardRewards()
    {
        var previous = TestMode.IsOn;
        TestMode.IsOn = true;
        try
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            var state = RunCheckpoints.Require(run);
            CheckCardOrdering(player);
            Assert(player.Deck.Cards.All(c => CardOccurrences.Find(c) != null) &&
                player.Deck.Cards.Select(c => CardOccurrences.Info(c).Address).Distinct().Count() == player.Deck.Cards.Count,
                "starting deck and Ascender's Bane have distinct permanent occurrences");
            CheckCardAssociations(player);
            var start = RunManager.Instance.ToSave(null);
            var bytes = RunCheckpoints.Encode(start);
            CardModel[] Offer(RoomType room)
            {
                var reward = new CardReward(CardCreationOptions.ForRoom(player, room), 3, player);
                reward.Populate();
                return reward.Cards.ToArray();
            }
            var normal = Offer(RoomType.Monster);
            Assert(normal.Length == 3 && normal.All(c => c.Rarity != CardRarity.Rare) && normal.Select(c => c.Id).Distinct().Count() == 3,
                "first Scarcity normal reward is a distinct non-Rare triple");
            var slots = DecisionRecords("card-slot").TakeLast(3).Select(r => r["data"]!).ToArray();
            var rewardPool = CardCreationOptions.ForRoom(player, RoomType.Monster).GetPossibleCards(player)
                .Where(card => card.IsAllowedInRun(run)).ToArray();
            Assert(slots.Length == 3 && slots.Select((slot, i) =>
            {
                var eligible = slot["eligible"]!.AsArray().Select(id => (string)id!).ToHashSet();
                var expected = rewardPool.Where(card => card.Rarity == normal[i].Rarity)
                    .Select(card => card.Id.Entry).Except(normal.Take(i).Select(card => card.Id.Entry));
                return (string?)slot["entry"] == CardOccurrences.Info(normal[i]).Address &&
                    (string?)slot["identity"] == normal[i].Id.Entry && eligible.SetEquals(expected);
            }).All(valid => valid), "slot traces match the offered cards and the full rarity pool minus earlier picks");
            var modifierCopy = run.CloneCard(normal[0]);
            CardOffers.AssignKeys([modifierCopy]);
            Assert(CardOccurrences.Info(modifierCopy).Address == CardOccurrences.Info(normal[0]).Address &&
                CardOccurrences.Info(modifierCopy).Key != CardOccurrences.Info(normal[0]).Key &&
                !CardOffers.Info(normal[0]).KeyAssigned,
                "recreated reward cards preserve provenance while key assignment and offer state stay independent");
            var next = Offer(RoomType.Monster);
            Assert(next.All(c => c.Rarity != CardRarity.Rare) && state.Rewards.Rare.NonRareTriples == 2,
                "opening two triples preserve zero Rare chance and shared progression");
            var chosen = normal[1];
            var chosenEntry = CardOccurrences.Info(chosen).Address;
            await CardPileCmd.Add(chosen, PileType.Deck, skipVisuals: true);
            Assert(CardOccurrences.Info(chosen).Address == chosenEntry && CardOccurrences.Info(chosen).Key != chosenEntry,
                "reward acquisition keeps its entry occurrence and assigns an offer key before deck hooks");
            var clone = (CardModel)AccessTools.Method(typeof(AbstractModel), nameof(AbstractModel.ClonePreservingMutability)).Invoke(chosen, null)!;
            Assert(CardOccurrences.Info(clone).Address == chosenEntry && CardOccurrences.Info(clone).Key == CardOccurrences.Info(chosen).Key,
                "cloning a mutable card preserves its occurrence address and selection key");
            var savedCard = chosen.ToSerializable();
            var recreated = CardModel.FromSerializable(savedCard);
            Assert(CardOccurrences.Info(recreated).Address == chosenEntry && CardOccurrences.Info(recreated).Key == CardOccurrences.Info(chosen).Key,
                "serialized physical recreation preserves occurrence and card key");
            var copy = run.CloneCard(chosen);
            await CardPileCmd.Add(copy, PileType.Deck, skipVisuals: true);
            Assert(CardOccurrences.Info(copy).Address != chosenEntry && CardOccurrences.Info(copy).Key != CardOccurrences.Info(chosen).Key &&
                CardOffers.Find(copy) == null && RewardEntries.Find(copy)!.Address == CardOccurrences.Info(copy).Address,
                "a permanent copy starts a distinct occurrence and selection key");
            var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
            player.AddRelicInternal(tooth);
            tooth.DebugAddCard(((CardModel)chosen.MutableClone()).ToSerializable());
            await CardPileCmd.RemoveFromDeck(chosen);
            var snapshot = RunManager.Instance.ToSave(null);
            var storedBytes = RunCheckpoints.Encode(snapshot);
            var expected = Offer(RoomType.Elite).Select(c => (c.Id, CardOccurrences.Info(c).Address)).ToArray();
            Assert(storedBytes.SequenceEqual(RunCheckpoints.Encode(snapshot)), "card generation leaves a captured checkpoint unchanged");
            var restored = RunCheckpoints.Decode(Encoding.UTF8.GetString(storedBytes), snapshot.SchemaVersion);
            RunManager.Instance.CleanUp();
            run = RunState.FromSerializable(restored);
            await RunManager.Instance.SetUpSavedSingleplayer(run, restored);
            player = run.Players[0];
            Assert(expected.SequenceEqual(Offer(RoomType.Elite).Select(c => (c.Id, CardOccurrences.Info(c).Address))),
                "reload restores Rare timing and triple identities before reward regeneration");
            var returned = CardModel.FromSerializable(player.Relics.OfType<PaelsTooth>().Single().SerializableCards.Single());
            run.AddCard(returned, player);
            await CardPileCmd.Add(returned, PileType.Deck, skipVisuals: true);
            Assert(CardOccurrences.Info(returned).Address == chosenEntry && CardOccurrences.Info(returned).Key == CardOccurrences.Info(chosen).Key,
                "Pael's Tooth storage survives checkpoint reload and retains identity on return");

            restored = RunCheckpoints.Decode(Encoding.UTF8.GetString(bytes), start.SchemaVersion);
            RunManager.Instance.CleanUp();
            run = RunState.FromSerializable(restored);
            await RunManager.Instance.SetUpSavedSingleplayer(run, restored);
            player = run.Players[0];
            state = RunCheckpoints.Require(run);
            var baseOffer = CardRewards.Generate(player, 5, CardCreationOptions.ForNonCombatWithDefaultOdds([player.Character.CardPool]),
                CardOfferKind.OwnCharacter).Select(c => c.Card).ToArray();
            var shared = baseOffer.Where(c => !CardOffers.Info(c).Supplementary).OrderBy(c => CardOffers.Info(c).EntryOrder).ToArray();
            Assert(normal.Select(c => c.Id).SequenceEqual(shared.Select(c => c.Id)), "Brain Leech shares the same first non-Rare triple across offer sizes");
            Assert(baseOffer.Select(c => c.Id).Distinct().Count() == 5, "supplementary event cards exclude triple and earlier identities");
            var fixedOptions = CardCreationOptions.ForNonCombatWithUniformOdds([player.Character.CardPool], c => c.Rarity == CardRarity.Common);
            var fixedCards = CardRewards.Generate(player, 3, fixedOptions, CardOfferKind.OwnCharacter).Select(c => c.Card).ToArray();
            var bundles = SpecialCardRewards.GenerateBundles(player);
            Assert(bundles.SelectMany(b => b).Select(c => c.Id).Distinct().Count() == 6 && bundles.All(b => b.Count == 3 && b[2].Rarity == CardRarity.Uncommon),
                "Scroll Boxes produces two distinct Common/Common/Uncommon bundles");
            var commonCounter = RandomAddress.For("card triple", player.Character.CardPool.Id.Entry, "Common");
            Assert(state.Random.Position(commonCounter) == 2, "Scroll Boxes consumes exactly one Common triple");
            CardOffers.AssignKeys(bundles[0]);
            var mapping = bundles[0].ToDictionary(c => c, c => CardOccurrences.Info(c).Key);
            CardOffers.AssignKeys(bundles[0].Reverse());
            Assert(bundles[0].All(c => mapping[c] == CardOccurrences.Info(c).Key), "pair priorities preserve each card's key under reordered picks");
            var wing = ModelDb.Relic<WingCharm>().ToMutable();
            player.AddRelicInternal(wing);
            var wingRng = player.PlayerRng.Rewards.ToSerializable();
            var wingOffer = Offer(RoomType.Monster);
            var expectedWing = wingOffer.MinBy(c => CardRewards.Unit(state, "Wing Charm", CardOffers.Info(c).WingAddress));
            Assert(wingOffer.Single(c => c.Enchantment is Swift) == expectedWing && wingOffer.All(c => CardOccurrences.Find(c) != null) &&
                wingRng.Equals(player.PlayerRng.Rewards.ToSerializable()),
                "Wing Charm enchants the lowest-priority shared entry without advancing vanilla reward RNG");
            var gem = ModelDb.Relic<PrismaticGem>().ToMutable();
            player.AddRelicInternal(gem);
            var reward = new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player);
            reward.Populate();
            var before = state.Rewards.Rare.NonRareTriples;
            state.Rewards.Rare.Threshold = 1000;
            var options = (CardCreationOptions)AccessTools.Property(typeof(CardReward), "RerollOptions").GetValue(reward)!;
            var reroll = CardRewards.Generate(player, 3, options, CardOfferKind.OwnCharacter).ToArray();
            Assert(reroll.Length == 3 && state.Rewards.Rare.NonRareTriples == before + 1 && options.CardPools.Count == 1,
                "expanded-pool rerolls retain own-character offer classification and opening progression");
            var candy = (LastingCandy)ModelDb.Relic<LastingCandy>().ToMutable();
            player.AddRelicInternal(candy);
            candy.CombatRewardsSeen = 1;
            var candyOffer = CardRewards.Generate(player, 3, CardCreationOptions.ForRoom(player, RoomType.Monster)
                .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.IsFromCombat), CardOfferKind.OwnCharacter).ToArray();
            Assert(candyOffer.Length == 4 && candyOffer[^1].Card.Type == CardType.Power &&
                CardOffers.Info(candyOffer[^1].Card).Candy && CardOffers.Info(candyOffer[^1].Card).Offer == CardOffers.Info(candyOffer[0].Card).Offer,
                "Lasting Candy inherits expanded Power supply and parent offer address");
            var expectedCandyWing = CardRewards.Unit(state, "Wing Charm", CardOccurrences.Info(candyOffer[^1].Card).Address) < 0.25
                ? candyOffer[^1] : candyOffer.Take(3).MinBy(c => CardRewards.Unit(state, "Wing Charm", CardOffers.Info(c.Card).WingAddress));
            Assert(candyOffer.Single(c => c.Card.Enchantment is Swift) == expectedCandyWing,
                "Wing Charm uses the Candy Power's entry roll to choose between the actual added Power and parent triple");
            var otherOptions = CardCreationOptions.ForNonCombatWithUniformOdds([ModelDb.Character<Silent>().CardPool], c => c.Rarity == CardRarity.Rare)
                .WithFlags(CardCreationFlags.NoCardPoolModifications);
            var otherCards = CardRewards.Generate(player, 5, otherOptions, CardOfferKind.OtherCharacter).ToArray();
            Assert(otherCards.Length == 5 && otherCards.Select(c => c.Card.Id).Distinct().Count() == 5 && otherCards.All(c => c.Card.Rarity == CardRarity.Rare),
                "other-character rewards consume distinct individual fixed-rarity entries");

            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            var same = player.Deck.Cards.Where(c => c.Id.Entry == "STRIKE_IRONCLAD").Take(2).ToArray();
            tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
            player.AddRelicInternal(tooth);
            foreach (var card in same)
            {
                tooth.DebugAddCard(card.ToSerializable());
                await CardPileCmd.RemoveFromDeck(card);
            }
            ulong secondCopySeed = 0;
            while (new Rng(secondCopySeed).NextInt(2) != 1)
                secondCopySeed++;
            player.PlayerRng.Rewards.LoadFromSerializable(new Rng(secondCopySeed).ToSerializable());
            await tooth.AfterCombatEnd(null!);
            var active = player.Deck.Cards.Select(c => CardOccurrences.Info(c).Address)
                .Concat(tooth.SerializableCards.Select(c => CardOccurrences.Info(CardModel.FromSerializable(c)).Address)).ToArray();
            Assert(tooth.SerializableCards.Count == 1 && active.Distinct().Count() == active.Length,
                "Pael's Tooth returns exactly one stored occurrence even when serialized cards compare equal");
            var freshSnapshot = RunManager.Instance.ToSave(null);
            var validBytes = RunCheckpoints.Encode(freshSnapshot);
            var invalid = System.Text.Json.Nodes.JsonNode.Parse(validBytes)!.AsObject();
            Assert(invalid["players"]![0]!["deck"]![0]!["props"]!.AsObject().Remove("seedline_occurrence"),
                "the checkpoint stores card occurrences outside the game's named properties");
            try
            {
                RunCheckpoints.Decode(invalid.ToJsonString(), freshSnapshot.SchemaVersion);
                throw new InvalidOperationException("Missing card metadata was accepted.");
            }
            catch (InvalidDataException)
            {
                Assert(validBytes.SequenceEqual(RunCheckpoints.Encode(freshSnapshot)), "invalid card metadata is rejected without changing the checkpoint");
            }
            foreach (var character in ModelDb.AllCharacters)
            {
                foreach (var ascension in new[] { 0, 7 })
                {
                    RunManager.Instance.CleanUp();
                    player = Player.CreateForNewRun(character, UnlockState.all, 1);
                    run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(), [],
                        GameMode.Standard, false, ascension, "CARDCHARACTERS");
                    RunManager.Instance.SetUpNewSingleplayer(run, true);
                    LocalContext.NetId = RunManager.Instance.NetService.NetId;
                    RelicRewards.Initialize(player);
                    var offers = new[] { RoomType.Monster, RoomType.Elite, RoomType.Boss }.Select(Offer).ToArray();
                    Assert(offers.All(o => o.Length == 3 && o.Select(c => c.Id).Distinct().Count() == 3) &&
                        offers[2].All(c => c.Rarity == CardRarity.Rare) && RunCheckpoints.Require(run).Rewards.Rare.Offset == -0.05,
                        $"{character.Id.Entry} A{ascension}: relic allocation and all three combat card offer categories generate successfully");
                    if (character is Defect && ascension == 7)
                    {
                        ulong clawSeed = 0;
                        var commonPool = player.Character.CardPool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
                            .Where(c => c.IsAllowedInRun(run) && c.Rarity == CardRarity.Common).ToArray();
                        for (; clawSeed < 1000000; clawSeed++)
                        {
                            var probe = new Rng(clawSeed);
                            if (probe.NextInt(100) == 0 && probe.NextInt(100) > 0 && commonPool[probe.NextInt(commonPool.Length)] is Claw)
                                break;
                        }
                        Assert(clawSeed < 1000000, "found a deterministic substituted-and-ordinary Claw fixture");
                        NeowRelicRandom.Get(player, ModelDb.GetId<ScrollBoxes>())
                            .LoadFromSerializable(new Rng(clawSeed).ToSerializable());
                        var clawBundles = SpecialCardRewards.GenerateBundles(player);
                        Assert(clawBundles[0].All(c => c is Claw) &&
                            RunCheckpoints.Require(run).Random.Position(RandomAddress.For("card triple", player.Character.CardPool.Id.Entry, "Common")) == 0,
                            "Defect's triple-Claw substitution consumes no Common triple");
                        Assert(clawBundles[1][0] is Claw && clawBundles[1].Select(c => c.Id).Distinct().Count() == 3,
                            "a substituted Claw bundle preserves Claw eligibility in the ordinary bundle");
                        CardOffers.AssignKeys(clawBundles[0]);
                        var claws = clawBundles[0];
                        var keys = claws.Select(c => CardOccurrences.Info(c).Key).ToArray();
                        var grid = clawBundles.SelectMany(b => b).Reverse().Select(c => new CardCreationResult(c)).ToList();
                        var selector = new TestCardSelector();
                        selector.PrepareToSelect(new[] { 3, 4, 5 });
                        using (CardSelectorStack.SetTestSelector(selector))
                            await CardSelectCmd.FromSimpleGridForRewards(new BlockingPlayerChoiceContext(),
                                grid, player, new(CardSelectorPrefs.TransformSelectionPrompt, 3));
                        Assert(keys.Distinct().Count() == 3 && claws.Select(c => CardOffers.Info(c).CopyNumber).SequenceEqual([1, 2, 3]) &&
                            claws.Select(c => CardOccurrences.Info(c).Key).SequenceEqual(keys),
                            "duplicate copies keep their original offer numbers and individual keys after reversing display and pick order");
                    }
                }
            }
            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            var originals = player.Deck.Cards.ToArray();
            var copyGrant = RandomAddress.For("card copy", "REFLECTIONS").At(0);
            var expectedCopyAddress = originals.OrderBy(c => c, CardOrder.Permanent)
                .Select((card, index) => (card, address: copyGrant.At(index).Key)).ToDictionary(p => p.card, p => p.address);
            var reflections = ModelDb.Event<Reflections>().ToMutable();
            await reflections.BeginEvent(player, null, false);
            await (Task)AccessTools.Method(typeof(Reflections), "Shatter").Invoke(reflections, [])!;
            Assert(player.Deck.Cards.Count == originals.Length * 2 + 1 && player.Deck.Cards
                .Select(c => CardOccurrences.Info(c).Address).Distinct().Count() == player.Deck.Cards.Count,
                "asynchronous Reflections copies create distinct source-addressed occurrences across the entire batch");
            var copyAddresses = player.Deck.Cards.Skip(originals.Length).Where(c => c is not BadLuck)
                .Select(c => CardOccurrences.Info(c).Address);
            Assert(copyAddresses.SequenceEqual(originals.Select(card => expectedCopyAddress[card])),
                "each Reflections copy keeps its original's permanent-order index within the shared grant");
            RunManager.Instance.CleanUp();
            await CheckTransformationReload();
            RunManager.Instance.CleanUp();
            await CheckCardRewardSources();
            await CheckColorlessRewardOdds();
            CheckCardOfferPolicies();
            await CheckRugRewards();
            CheckWingCharmPolicies();
            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            var fallbackPool = new[] { ModelDb.GetId<Anger>(), ModelDb.GetId<ShrugItOff>(), ModelDb.GetId<Inflame>() };
            var fallbackCards = CardRewards.Generate(player, 3,
                CardCreationOptions.ForRoom(player, RoomType.Boss).WithFilter(c => fallbackPool.Contains(c.Id)), CardOfferKind.OwnCharacter);
            Assert(fallbackCards.Select(c => c.Card.Rarity).SequenceEqual([CardRarity.Common, CardRarity.Common, CardRarity.Uncommon]) &&
                fallbackCards.Select(c => c.Card.Id).Distinct().Count() == 3,
                "missing reward rarities fall through in vanilla order without repeating cards");
        }
        finally
        {
            RunManager.Instance.CleanUp();
            TestMode.IsOn = previous;
        }
    }

    private static void CheckCardAssociations(Player player)
    {
        var copies = player.Deck.Cards.Where(c => c.Id.Entry == "STRIKE_IRONCLAD").Take(3).ToArray();
        var before = copies.Select(CardOccurrences.Info).ToArray();
        var saved = copies.Select(c => c.ToSerializable()).ToArray();
        CardOccurrences.Reassociate(copies, [copies[1], copies[2], copies[0]]);
        Assert(copies.Select(CardOccurrences.Info).SequenceEqual([before[1], before[2], before[0]]) &&
            copies.Select(c => RewardEntries.Find(c)!.Address).SequenceEqual([before[1].Address, before[2].Address, before[0].Address]),
            "batch reassociation moves complete occurrence records and entry addresses without sequential overwrite");
        CardOccurrences.Reassociate(copies, [copies[2], copies[0], copies[1]]);
        Assert(copies.Select(CardOccurrences.Info).SequenceEqual(before) &&
            saved.Select(c => CardOccurrences.Info(CardModel.FromSerializable(c))).SequenceEqual(before),
            "reassociation preserves captured card snapshots and can restore the original bindings");
    }

    private static async Task CheckTransformationReload()
    {
        var run = StartGoldRun();
        var player = run.Players[0];
        var originals = player.Deck.Cards.Where(c => c.IsTransformable).Take(3).ToArray();
        var retired = originals.Select(c => CardOccurrences.Info(c).Address).ToHashSet();
        var random = player.PlayerRng.Transformations;
        var before = random.ToSerializable().counter;
        var replacements = (await CardCmd.Transform(originals.Take(2).Select(c => new CardTransformation(c)), random,
            CardPreviewStyle.None)).Select(r => r.cardAdded).ToArray();
        player.AddRelicInternal(ModelDb.Relic<MoltenEgg>().ToMutable());
        var fixedCard = run.CreateCard<Bash>(player);
        var fixedResult = (await CardCmd.Transform(originals[2], fixedCard, CardPreviewStyle.None))!.Value.cardAdded;
        Assert(replacements.Length == 2 && random.ToSerializable().counter == before &&
            fixedResult is Bash && fixedResult.IsUpgraded && !ReferenceEquals(fixedCard, fixedResult),
            "random transformations use the permanent supply and fixed transformations retain egg modifiers");
        Assert(replacements.Append(fixedResult).All(c => CardOccurrences.Find(c) is { } info &&
            info.Address == info.Key && !retired.Contains(info.Address)) &&
            CardOccurrences.Info(fixedCard).Address == CardOccurrences.Info(fixedResult).Address,
            "random and fixed transformation replacements receive fresh occurrence metadata before modifier cloning");
        var expected = player.Deck.Cards.Select(c => (c.Id, c.CurrentUpgradeLevel,
            CardOccurrences.Info(c).Address, CardOccurrences.Info(c).Key)).ToArray();
        Assert(expected.Select(c => c.Address).Distinct().Count() == expected.Length &&
            expected.All(c => !retired.Contains(c.Address)), "transformed originals are retired from the live deck");

        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var loaded = SaveManager.Instance.LoadRunSave();
        Assert(loaded.Success && loaded.SaveData != null, "transformed deck passes checkpoint write and validation");
        RunManager.Instance.CleanUp();
        run = RunState.FromSerializable(loaded.SaveData!);
        await RunManager.Instance.SetUpSavedSingleplayer(run, loaded.SaveData!);
        player = run.Players[0];
        Assert(expected.SequenceEqual(player.Deck.Cards.Select(c => (c.Id, c.CurrentUpgradeLevel,
            CardOccurrences.Info(c).Address, CardOccurrences.Info(c).Key))),
            "reload preserves transformed identities, upgrades, deck order, occurrences and keys");
        await CardCmd.TransformToRandom(player.Deck.Cards.First(c => c.IsTransformable), player.PlayerRng.Transformations,
            CardPreviewStyle.None);
        Assert(RunCheckpoints.Encode(RunManager.Instance.ToSave(null)).Length > 0,
            "transformation after reload allocates a distinct occurrence and remains saveable");
    }
}
