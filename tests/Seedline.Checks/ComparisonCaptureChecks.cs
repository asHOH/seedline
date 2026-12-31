using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    private static IReadOnlyList<Reward>? comparisonEventRewards;
    private static bool CaptureComparisonEventCombat(IReadOnlyList<Reward> extraRewards)
    {
        comparisonEventRewards = extraRewards;
        return false;
    }

    private static async Task CheckComparisonCapture()
    {
        RunManager.Instance.CleanUp();
        var run = StartGoldRun();
        var player = run.Players[0];
        var state = RunCheckpoints.Require(run).Comparison;
        var selector = new TestCardSelector();
        using var selection = CardSelectorStack.SetTestSelector(selector);
        var previous = RewardsSet.testSelector;
        var measurements = new List<object>();
        try
        {
            run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
            var card = new CardReward([run.CreateCard<Anger>(player), run.CreateCard<ShrugItOff>(player)], CardCreationSource.Encounter, player,
                CardCreationOptions.ForRoom(player, RoomType.Monster));
            var potion = new PotionReward(ModelDb.Potion<BlockPotion>().ToMutable(), player);
            var gold = new GoldReward(12, player);
            RewardsSet.testSelector = async set =>
            {
                selector.PrepareToSelectCardRewardAtIndex(0);
                foreach (var reward in set.Rewards) await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward);
            };
            await new RewardsSet(player).WithCustomRewards([card, potion, gold]).Offer();
            Assert(state.Offers.Count == 3 && state.Offers.All(o => o!["state"]!.GetValue<string>() == "closed") &&
                state.Offers.Sum(o => o!["actions"]!.AsArray().Count) == 3,
                "comparison captures card/potion/gold choices once, with completed acquisitions and final closure");
            Assert(state.Offers.Single(o => o!["items"]![0]!["type"]!.GetValue<string>() == "card")!["items"]!.AsArray().Count == 2,
                "comparison retains unchosen cards alongside the selected card");

            player.AddRelicInternal(ModelDb.Relic<Sozu>().ToMutable());
            var denied = new PotionReward(ModelDb.Potion<StrengthPotion>().ToMutable(), player);
            await new RewardsSet(player).WithCustomRewards([denied]).Offer();
            Assert(state.Offers.Last()!["actions"]!.AsArray().Single()!["result"]!.GetValue<string>() == "failed",
                "comparison uses actual potion acquisition failure despite PotionReward returning success under Sozu");
            player.RemoveRelicInternal(player.Relics.OfType<Sozu>().Single());

            var reroll = new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player) { CanReroll = true };
            RewardsSet.testSelector = set =>
            {
                var index = state.Offers.Count - 1;
                reroll.Reroll();
                Assert(state.Offers[index]!["state"]!.GetValue<string>() == "rerolled" &&
                    state.Offers.Last()!["parent"]!["offer"]!.GetValue<int>() == index,
                    "comparison rerolls link the new offer to the immediately previous offer");
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                return Task.CompletedTask;
            };
            await new RewardsSet(player).WithCustomRewards([reroll]).Offer();

            var alternativeReward = new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player);
            var earlyAlternatives = MegaCrit.Sts2.Core.Entities.CardRewardAlternatives.CardRewardAlternative.Generate(alternativeReward);
            RewardsSet.testSelector = async set =>
            {
                await earlyAlternatives.Single(a => a.OptionId == "Skip").OnSelect();
                var offer = state.Offers.Last()!;
                Assert(offer["actions"]![0]!["alternative"]!.GetValue<string>() == "Skip" &&
                    offer["state"]!.GetValue<string>() == "unresolved",
                    "comparison records exact alternative IDs generated before observation without treating dismissal as final skipping");
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
            };
            await new RewardsSet(player).WithCustomRewards([alternativeReward]).Offer();
            var specialReward = new SpecialCardReward(run.CreateCard<Anger>(player), player);
            RewardsSet.testSelector = set =>
            {
                var offer = state.Offers.Last()!;
                Assert(offer["items"]![0]!["value"]!["id"]!.GetValue<string>() == ModelDb.GetId<Anger>().ToString(),
                    "comparison records fixed special-card offers before acquisition");
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                Assert(offer["state"]!.GetValue<string>() == "closed" && offer["actions"]!.AsArray().Count == 0,
                    "comparison retains unclaimed special-card offers");
                return Task.CompletedTask;
            };
            await new RewardsSet(player).WithCustomRewards([specialReward]).Offer();

            var room = new MerchantRoom();
            run.PushRoom(room);
            run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
            player.Gold = 0;
            var shop = MerchantInventory.CreateForNormalMerchant(player);
            var stock = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "shop")!;
            Assert((string?)stock["address"] == """["shop",0]""", "normal shop stock records its generated address");
            var entry = shop.CharacterCardEntries[0];
            Assert((int?)stock["items"]![0]!["slot"] == entry.Id && entry.Id.HasValue,
                "live shop shelves can read a newly recorded card slot before saving");
            await entry.OnTryPurchaseUnsynchronized(shop);
            Assert(stock["actions"]!.AsArray().Count == 0, "comparison ignores unaffordable shop clicks");
            player.Gold = 5000;
            player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
            player.AddRelicInternal(ModelDb.Relic<MembershipCard>().ToMutable());
            var price = entry.Cost;
            var originalIndex = state.Offers.IndexOf(stock);
            await entry.OnTryPurchaseUnsynchronized(shop);
            var firstRestock = state.Offers.Count - 1;
            Assert(stock["actions"]![0]!["paid"]!.GetValue<int>() == price &&
                state.Offers[firstRestock]!["parent"]!["offer"]!.GetValue<int>() == originalIndex &&
                state.Offers[firstRestock]!["items"]![0]!["initial_price"]!.GetValue<int>() == entry.Cost,
                "comparison records discounted payment and first displayed restock price");
            await entry.OnTryPurchaseUnsynchronized(shop);
            Assert(state.Offers.Last()!["parent"]!["offer"]!.GetValue<int>() == firstRestock &&
                state.Offers.Last()!["parent"]!["item"]!.GetValue<int>() == 0,
                "comparison Courier restocks form a chain rather than pointing repeatedly to original stock");
            while (player.HasOpenPotionSlots) player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
            var beforeFailedPurchase = stock["actions"]!.AsArray().Count;
            await shop.PotionEntries[0].OnTryPurchaseUnsynchronized(shop);
            Assert(stock["actions"]!.AsArray().Count == beforeFailedPurchase + 1 &&
                stock["actions"]!.AsArray().Last()!["result"]!.GetValue<string>() == "failed",
                "comparison records actual shop acquisition failure when potion slots are full");

            var refused = new PotionReward(ModelDb.Potion<StrengthPotion>().ToMutable(), player);
            var retry = new PotionReward(ModelDb.Potion<StrengthPotion>().ToMutable(), player);
            RewardsSet.testSelector = async set =>
            {
                var sync = RunManager.Instance.RewardsSetSynchronizer;
                await sync.SelectLocalReward(refused);
                await sync.SelectLocalReward(retry);
                await PotionCmd.Discard(player.PotionSlots[0]!);
                await sync.SelectLocalReward(retry);
                sync.SkipLocalRewardsSet();
            };
            await new RewardsSet(player).WithCustomRewards([refused, retry]).Offer();
            var attempts = state.Offers.TakeLast(2).Select(o => o!["actions"]!.AsArray().Select(a => (string?)a!["result"]).ToArray()).ToArray();
            Assert(attempts is [["failed", "skipped"], ["failed", "success"]],
                "After a full belt, only the untaken copy is declined on departure");

            var attacks = shop.CharacterCardEntries.Where(e => e.CreationResult!.Card.Type == CardType.Attack).ToArray();
            player.AddRelicInternal(ModelDb.Relic<MoltenEgg>().ToMutable());
            foreach (var attack in attacks)
            {
                attack.OnMerchantInventoryUpdated();
                var item = ComparisonRecorder.Find(player, attack.CreationResult!.Card)!;
                Assert(JsonNode.DeepEquals(item.Data["value"], ComparisonRecorder.Snapshot(attack.CreationResult.Card)),
                    "comparison refreshes still-available cards after mid-shop Egg changes");
            }
            selector.PrepareToSelect(player.Deck.Cards.Take(1));
            await shop.CardRemovalEntry!.OnTryPurchaseUnsynchronized(shop);
            var removal = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "shop_removal")!;
            Assert(removal["items"]![0]!["value"] is JsonObject && removal["actions"]![0]!["paid"]!.GetValue<int>() > 0,
                "comparison records selected removal card and actual payment");
            ComparisonRecorder.CloseRoom(run, room);
            Assert(stock["state"]!.GetValue<string>() == "closed", "comparison closes untouched shop stock on final room departure");
            run.PopCurrentRoom();

            var parentRoom = new EventRoom(ModelDb.Event<BattlewornDummy>());
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, parentRoom.ModelId);
            run.PushRoom(parentRoom);
            var parentOffer = ComparisonRecorder.Begin(player, "reward", "EventModel.EnterCombatWithoutExitingEvent", [])!;
            var combatRoom = new CombatRoom(ModelDb.Encounter<FakeMerchantEventEncounter>().ToMutable(), run);
            run.CurrentMapPointHistoryEntry!.Rooms.Add(new MegaCrit.Sts2.Core.Runs.History.MapPointRoomHistoryEntry { RoomType = RoomType.Monster });
            run.PushRoom(combatRoom);
            var childOffer = ComparisonRecorder.Begin(player, "reward", "RewardsSet.Offer", [])!;
            run.PopCurrentRoom();
            ComparisonRecorder.CloseRoom(run, combatRoom);
            Assert(parentOffer.Open && !childOffer.Open && ComparisonLifecycle.Location(run)![2]!.GetValue<int>() == 0,
                "comparison closes only the popped combat subroom and keeps parent-event location and offers");
            ComparisonRecorder.CloseRoom(run, parentRoom);
            run.PopCurrentRoom();

            var transformInput = player.Deck.Cards.First(c => c.IsTransformable);
            var inputAddress = CardOccurrences.Info(transformInput).Address;
            var generated = run.CreateCard<Anger>(player);
            var received = (await CardCmd.Transform(transformInput, generated, CardPreviewStyle.None))!.Value.cardAdded;
            var transform = state.Offers.Last(o => o!["kind"]!.GetValue<string>() == "transform")!;
            Assert(generated.CurrentUpgradeLevel == 0 && received.CurrentUpgradeLevel == 1 && player.Deck.Cards.Contains(received) &&
                JsonNode.DeepEquals(transform["items"]![0]!["value"], ComparisonRecorder.Snapshot(received)),
                "comparison shows the transform result upgraded by Molten Egg on entering the deck");
            Assert(transform["items"]![0]!["original_entry"]!.GetValue<string>() == inputAddress &&
                transform["items"]![0]!["original"] is JsonObject && transform["actions"]!.AsArray().Count == 1,
                "comparison transforms retain paired snapshots and the original occurrence address");
            var beforeBatch = state.Offers.Count;
            await CardCmd.Transform(player.Deck.Cards.Where(c => c.IsTransformable).Take(2).Select(c => new CardTransformation(c)),
                player.PlayerRng.Transformations, CardPreviewStyle.None);
            var transformed = state.Offers.Skip(beforeBatch).Where(o => o!["kind"]!.GetValue<string>() == "transform").ToArray();
            Assert(transformed.Length == 2 && transformed.Select(o => o!["actions"]![0]!["order"]!.GetValue<int>()).Distinct().Count() == 1,
                "comparison keeps one action order across a transformation batch");

            var glass = (SeaGlass)ModelDb.Relic<SeaGlass>().ToMutable();
            glass.CharacterId = ModelDb.Character<Silent>().Id;
            var pendingPicks = selector.SetupForAsyncIndexSelection();
            var acquiring = RelicCmd.Obtain(glass, player);
            var glassGrant = state.Offers.Single(o => (string?)o!["kind"] == "grant" &&
                (string?)o["items"]![0]!["value"]?["id"] == glass.Id.ToString())!.AsObject();
            Assert(!acquiring.IsCompleted && RunComparisonOffer.ForItem(glassGrant, 0).Taken,
                "A directly granted relic is owned before its picker returns");
            pendingPicks.SetResult([0, 5, 10]);
            await acquiring;
            var glassOffer = state.Offers.Last(o => o!["source"]!.GetValue<string>() == glass.Id.ToString() && o["kind"]!.GetValue<string>() == "reward")!;
            Assert(glassOffer["items"]!.AsArray().Count == 15 && glassOffer["actions"]!.AsArray().Count == 3,
                "comparison Sea Glass grid retains its full offer and three distinct acquisitions");

            run.AppendToMapPointHistory(MapPointType.Treasure, RoomType.Treasure, null);
            var chestRoom = new TreasureRoom(run.CurrentActIndex);
            run.PushRoom(chestRoom);
            var chest = RunManager.Instance.TreasureRoomRelicSynchronizer;
            chest.BeginRelicPicking();
            var chestOffer = state.Offers.Last()!;
            var chestGold = await (Task<int>)AccessTools.Method(typeof(OneOffSynchronizer), "DoTreasureRoomRewards")
                .Invoke(RunManager.Instance.OneOffSynchronizer, [player])!;
            var goldGrant = state.Offers.Last()!;
            Assert((string?)chestOffer["address"] == """["chest",0]""" && (string?)goldGrant["address"] == """["chest gold",0]""",
                "chest relics and gold record distinct addresses for the same chest");
            chest.OnPicked(player, null, 0);
            Assert(chestOffer["state"]!.GetValue<string>() == "unresolved",
                "comparison keeps a dismissed chest offer unresolved until final room departure");
            ComparisonRecorder.CloseRoom(run, chestRoom);
            run.PopCurrentRoom();
            Assert(chestOffer["state"]!.GetValue<string>() == "closed" && chestOffer["actions"]!.AsArray().Count == 0 &&
                goldGrant["kind"]!.GetValue<string>() == "grant" && goldGrant["items"]![0]!["value"]!.GetValue<int>() == chestGold &&
                goldGrant["actions"]![0]!["result"]!.GetValue<string>() == "success",
                "comparison separates automatic chest gold from a skipped chest relic");

            await MeasureComparisonFixture("rewards-shop-transform-grid", run, measurements);
            var beforeSetup = state.Offers.Count;
            new MerchantInventory(player).Setup();
            var customStock = state.Offers.Skip(beforeSetup).Single(o => (string?)o!["kind"] == "shop")!;
            Assert((string?)JsonNode.Parse((string)customStock["address"]!)![0] == "history",
                "inventory set up outside normal shop generation records an observation address, not the previous shop address");
            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            player.Gold = 100;
            var lockedWongos = ModelDb.Event<WelcomeToWongos>().ToMutable();
            await lockedWongos.BeginEvent(player, null, false);
            var lockedOption = RunCheckpoints.Require(run).Comparison.Offers.Single()!["items"]!.AsArray()
                .Single(i => i!["value"]!["option_id"]!.GetValue<string>().Contains("FEATURED_ITEM", StringComparison.Ordinal))!;
            Assert(lockedOption["value"]!["relic"] == null,
                "comparison omits Wongos' ungenerated locked featured-item placeholder");
            foreach (var optionSuffix in new[] { "BARGAIN_BIN", "FEATURED_ITEM", "MYSTERY_BOX", "LEAVE" })
            {
                RunManager.Instance.CleanUp();
                run = StartGoldRun();
                player = run.Players[0];
                player.Gold = 1000;
                var source = ModelDb.Event<WelcomeToWongos>().ToMutable();
                run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, source.Id);
                await source.BeginEvent(player, null, false);
                state = RunCheckpoints.Require(run).Comparison;
                var offer = state.Offers.Single()!;
                await source.CurrentOptions.Single(o => o.TextKey.EndsWith("." + optionSuffix, StringComparison.Ordinal)).Chosen();
                var children = state.Offers.Where(o => o!["parent"]?["offer"]?.GetValue<int>() == 0).ToArray();
                Assert(offer["actions"]!.AsArray().Count == 1 && children.Length == (optionSuffix == "LEAVE" ? 0 : 1),
                    $"comparison Wongos {optionSuffix} records its option and exactly one purchased child grant");
                if (children.Length == 1)
                    Assert(children[0]!["items"]!.AsArray().Count == 1 && children[0]!["actions"]!.AsArray().Count == 1,
                        $"comparison Wongos {optionSuffix} acquisition is not duplicated");
                if (optionSuffix == "FEATURED_ITEM")
                {
                    var featured = offer["items"]!.AsArray().Single(i => ((string?)i!["value"]!["option_id"])!.EndsWith(".FEATURED_ITEM", StringComparison.Ordinal));
                    Assert((string?)featured!["entry"] is { } address && (string?)children.Single()!["items"]![0]!["entry"] == address,
                        "Wongos preserves the featured slot's supply entry from offer through purchase");
                }
                await MeasureComparisonFixture("wongos-" + optionSuffix.ToLowerInvariant(), run, measurements);
            }

            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            player.Gold = 10000;
            var fake = ModelDb.Event<FakeMerchant>().ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, fake.Id);
            await fake.BeginEvent(player, null, false);
            state = RunCheckpoints.Require(run).Comparison;
            var fakeStock = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "fake_merchant")!;
            var fakeInventory = ((FakeMerchant)fake).Inventory;
            var bought = fakeInventory.RelicEntries[0];
            await bought.OnTryPurchaseUnsynchronized(fakeInventory);
            var actionsBeforeMisclick = fakeStock["actions"]!.AsArray().Count;
            await bought.OnTryPurchaseUnsynchronized(fakeInventory);
            Assert(fakeStock["actions"]!.AsArray().Count == actionsBeforeMisclick,
                "comparison ignores out-of-stock shop clicks");
            var combatProbe = new Harmony("Seedline.Checks.ComparisonFakeCombat");
            combatProbe.Patch(AccessTools.Method(typeof(EventModel), "EnterCombatWithoutExitingEvent",
                [typeof(EncounterModel), typeof(IReadOnlyList<Reward>), typeof(bool)]),
                prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureComparisonEventCombat)));
            try { await ((FakeMerchant)fake).FoulPotionThrown((FoulPotion)ModelDb.Potion<FoulPotion>().ToMutable()); }
            finally { combatProbe.UnpatchAll(combatProbe.Id); }
            var savedRewards = comparisonEventRewards!.Select(r => r.ToSerializable()).ToArray();
            var fakeSnapshot = RunManager.Instance.ToSave(null);
            var fakeCheckpoint = RunCheckpoints.Decode(Encoding.UTF8.GetString(RunCheckpoints.Encode(fakeSnapshot)), fakeSnapshot.SchemaVersion);
            RunManager.Instance.CleanUp();
            run = RunState.FromSerializable(fakeCheckpoint);
            await RunManager.Instance.SetUpSavedSingleplayer(run, fakeCheckpoint);
            MegaCrit.Sts2.Core.Context.LocalContext.NetId = RunManager.Instance.NetService.NetId;
            player = run.Players[0];
            state = RunCheckpoints.Require(run).Comparison;
            fakeStock = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "fake_merchant")!;
            RewardsSet.testSelector = async set =>
            {
                foreach (var reward in set.Rewards) await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(reward);
            };
            await new RewardsSet(player).WithCustomRewards(savedRewards.Select(r => Reward.FromSerializable(r, player)).ToList()).Offer();
            Assert(fakeStock["items"]!.AsArray().Count == 6 && fakeStock["actions"]!.AsArray().Count(a => a!["result"]!.GetValue<string>() == "bought") == 1 &&
                fakeStock["actions"]!.AsArray().Count(a => a!["result"]!.GetValue<string>() == "combat_reward") == 5 &&
                state.Offers.Count(o => o!["kind"]!.GetValue<string>() == "fake_merchant") == 1,
                "comparison Fake Merchant retains one stock record across purchase, Foul Potion conversion and checkpoint reload");
            Assert(state.Offers.Where(o => o != fakeStock).SelectMany(o => o!["items"]!.AsArray()).Count(i =>
                i!["value"]?["id"]?.GetValue<string>() == ModelDb.GetId<FakeMerchantsRug>().ToString()) == 1,
                "comparison records Fake Merchant's Rug separately exactly once");
            await MeasureComparisonFixture("fake-merchant-purchase-and-loot", run, measurements);

            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            var neowRoom = new EventRoom(ModelDb.AncientEvent<Neow>())
            {
                OnStart = e => ((AncientEventModel)e).DebugOption = "LARGE_CAPSULE"
            };
            run.AddVisitedMapCoord(new MapCoord(0, 0));
            run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, neowRoom.ModelId);
            await RunManager.Instance.EnterRoom(neowRoom);
            var beforeCapsule = player.Relics.ToArray();
            await neowRoom.LocalMutableEvent.CurrentOptions.First(o => o.Relic is LargeCapsule).Chosen();
            var capsuleGrants = RunCheckpoints.Require(run).Comparison.Offers.Where(o => (string?)o!["kind"] == "grant" &&
                (string?)o["source"] == "RELIC.LARGE_CAPSULE" && (string?)o["items"]?[0]?["type"] == "relic").ToArray();
            Assert(capsuleGrants.Length == 2 && capsuleGrants.All(o => (string?)o!["actions"]?[0]?["result"] == "success") &&
                capsuleGrants.Select(o => (string?)o!["items"]![0]!["entry"]).SequenceEqual(
                    player.Relics.Except(beforeCapsule).Where(r => r is not LargeCapsule).Select(r => RewardEntries.Find(r)!.Address)),
                $"Large Capsule records both granted relics with their draw addresses (found {capsuleGrants.Length})");

            // A queued Orobas save would still expose Neow's task through CurrentRunSaveTask.
            if (SaveManager.Instance.CurrentRunSaveTask is { } neowSave) await neowSave;
            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            var ancientRoom = new EventRoom(ModelDb.AncientEvent<Orobas>())
            {
                OnStart = e => ((AncientEventModel)e).DebugOption = "SEA_GLASS"
            };
            run.AddVisitedMapCoord(new MapCoord(0, 0));
            run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, ancientRoom.ModelId);
            await RunManager.Instance.EnterRoom(ancientRoom);
            state = RunCheckpoints.Require(run).Comparison;
            var glassOption = ancientRoom.LocalMutableEvent.CurrentOptions.First(o => o.Relic is SeaGlass);
            static JsonObject AncientOffer(ComparisonState comparison) =>
                comparison.Offers.OfType<JsonObject>().Single(o => (string?)o["kind"] == "ancient");
            var ancientOffer = AncientOffer(state);
            var items = ancientOffer["items"]!.AsArray();
            var optionRecord = items.Single(i => (string?)i!["value"]!["option_id"] == glassOption.TextKey)!;
            Assert(JsonNode.DeepEquals(optionRecord["value"]!["relic"], ComparisonRecorder.Snapshot(glassOption.Relic!)),
                "comparison unchosen Ancient relic options retain their saved properties, including Sea Glass character");
            await MeasureComparisonFixture("ancient-with-sea-glass", run, measurements);

            var archaic = (ArchaicTooth)ModelDb.Relic<ArchaicTooth>().ToMutable();
            Assert(archaic.SetupForPlayer(player), "Orobas can offer Archaic Tooth for the starter deck");
            var snapshotCards = ComparisonRecorder.Snapshot(archaic)["props"]!["cards"]!.AsArray();
            var starter = snapshotCards.Single(c => (string?)c!["name"] == nameof(archaic.StarterCard))!["value"]!;
            Assert((string?)starter["id"] == archaic.StarterCard!.Id!.ToString() &&
                !snapshotCards.ToJsonString().Contains(CardOccurrences.SavedName, StringComparison.Ordinal) &&
                archaic.StarterCard.Props!.strings!.Any(s => s.name == CardOccurrences.SavedName),
                "Archaic Tooth's offer omits card occurrences without altering the playable relic");

            var storedCard = player.Deck.Cards[0];
            var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
            player.AddRelicInternal(tooth);
            tooth.DebugAddCard(storedCard.ToSerializable());
            await CardPileCmd.RemoveFromDeck(storedCard);
            player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable(), player.MaxPotionCount - 1);
            var expectedSlots = new JsonArray(player.PotionSlots.Select(p => (JsonNode?)p?.Id.ToString()).ToArray());
            state.Clock = new ComparisonClock(45678, new ManualClock());
            var selectionPending = selector.SetupForAsyncCardSelection();
            var chosen = glassOption.Chosen();
            var pendingGrid = state.Offers.Last(o => (string?)o!["source"] == "RELIC.SEA_GLASS" && (string?)o["kind"] == "reward")!;
            Assert(!chosen.IsCompleted && (string?)ancientOffer["state"] == "closed" && ancientOffer["actions"]!.AsArray().Count == 1 &&
                RunComparisonOffer.ForItem(ancientOffer, items.IndexOf(optionRecord)).Taken &&
                (string?)pendingGrid["state"] == "unresolved" && pendingGrid["actions"]!.AsArray().Count == 0,
                "The Ancient relic is acquired while the Sea Glass picker remains unresolved");
            selectionPending.SetResult([]);
            await chosen;
            Assert((string?)pendingGrid["state"] == "closed" && pendingGrid["actions"]!.AsArray() is [JsonObject empty] &&
                (string?)empty["result"] == "success" && empty["items"]!.AsArray().Count == 0 && empty["alternative"] == null,
                "Sea Glass confirms zero cards without a Skip button");
            if (SaveManager.Instance.CurrentRunSaveTask is { } saving) await saving;
            var ancientSave = SaveManager.Instance.LoadRunSave().SaveData!;
            Assert((string?)ancientOffer["state"] == "closed" && ancientOffer["actions"]!.AsArray() is [JsonObject action] &&
                (string?)action["result"] == "success" && action["items"]!.AsArray() is [var index] && (int?)index == items.IndexOf(optionRecord) &&
                ancientSave.Players[0].Relics.Any(r => r.Id == glassOption.Relic!.Id) &&
                JsonNode.DeepEquals(ancientOffer, AncientOffer(RunCheckpoints.Require(ancientSave).Comparison)),
                "Ancient completion checkpoint contains the same single successful choice and acquired relic as uninterrupted play");
            var inventory = CheckpointInventories.ReadHistory(RunCheckpoints.Require(ancientSave).Comparison.ToJson()).Single();
            var displayTooth = inventory.Relics.Single(r => (string?)r["id"] == tooth.Id.ToString());
            var displayCard = displayTooth["props"]!["card_arrays"]![0]!["value"]![0]!;
            Assert(inventory.Kind == "ancient" && inventory.Deck.Length == player.Deck.Cards.Count &&
                (string?)displayCard["id"] == storedCard.Id.ToString() && (int?)displayCard["floor_added_to_deck"] == storedCard.FloorAddedToDeck &&
                !displayCard.ToJsonString().Contains(CardOccurrences.SavedName, StringComparison.Ordinal) &&
                ancientSave.Players[0].Relics.Single(r => r.Id == tooth.Id).Props!.cardArrays!.Single().value.Single()
                    .Props!.strings!.Any(s => s.name == CardOccurrences.SavedName),
                "Ancient inventory retains the stored card only inside Tooth, without stripping its playable occurrence");
            var ancientBelts = RunCheckpoints.Require(ancientSave).Comparison.ToJson()["potion_belts"];
            Assert(JsonNode.DeepEquals(ancientBelts, new JsonArray(new JsonArray(1, "ancient", expectedSlots))) &&
                JsonNode.DeepEquals(ancientBelts, state.ToJson()["potion_belts"]),
                "Ancient completion saves the belt in slot order in both checkpoint and live history");
            RunManager.Instance.CleanUp();
            run = RunState.FromSerializable(ancientSave);
            await RunManager.Instance.SetUpSavedSingleplayer(run, ancientSave);
            var resumedAncient = RunCheckpoints.Require(run).Comparison;
            Assert(resumedAncient.Clock!.Milliseconds >= 45678 && !resumedAncient.ToJson().ContainsKey("floor_times_ms") &&
                RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).Comparison.CheckpointMilliseconds == 45678,
                "Ancient completion restores precise elapsed time without adding a floor timing");
            Assert(RunCheckpoints.Require(run).Comparison.ToJson()["reload_locations"]!.ToJsonString() == """[[1,"ancient",1]]""",
                "resuming the completed Ancient counts the visited floor, not the next floor");
            Assert(JsonNode.DeepEquals(ancientBelts, RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).Comparison.ToJson()["potion_belts"]),
                "rewriting a resumed Ancient checkpoint does not append a second belt");
            await RunManager.Instance.EnterRoom(new EventRoom(ancientSave.PreFinishedRoom!));
            await RunManager.Instance.EnterRoom(new MapRoom());
            Assert(JsonNode.DeepEquals(ancientOffer, AncientOffer(resumedAncient)),
                "leaving a restored Ancient preserves the chosen option without recording it twice");
            RunManager.Instance.CleanUp();
            var legacy = JsonNode.Parse(RunCheckpoints.Encode(ancientSave))!.AsObject();
            legacy["seedline"]!["comparison"]!.AsObject().Remove("elapsed_ms");
            legacy["run_time"] = 73;
            var secondsOnly = RunCheckpoints.Decode(legacy.ToJsonString(), ancientSave.SchemaVersion);
            run = RunState.FromSerializable(secondsOnly);
            var beforeLoad = TimeProvider.System.GetTimestamp();
            await RunManager.Instance.SetUpSavedSingleplayer(run, secondsOnly);
            var elapsed = RunCheckpoints.Require(run).Comparison.Clock!.Milliseconds;
            Assert(elapsed >= 73000 && elapsed <= 73000 + TimeProvider.System.GetElapsedTime(beforeLoad).TotalMilliseconds,
                "a released checkpoint without a millisecond clock resumes at its vanilla elapsed time");
            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            foreach (var relic in new RelicModel[] { ModelDb.Relic<Vajra>(), ModelDb.Relic<MoltenEgg>(), ModelDb.Relic<ToxicEgg>(), ModelDb.Relic<FrozenEgg>(), ModelDb.Relic<MembershipCard>() })
                player.AddRelicInternal(relic.ToMutable());
            var trader = ModelDb.Event<RelicTrader>().ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, trader.Id);
            await trader.BeginEvent(player, null, false);
            state = RunCheckpoints.Require(run).Comparison;
            var trade = state.Offers.Single(o => o!["kind"]!.GetValue<string>() == "trade")!;
            await trader.CurrentOptions[0].Chosen();
            Assert(trade["items"]!.AsArray().Count == 3 && trade["items"]!.AsArray().All(i => i!["original"] is JsonObject) &&
                trade["actions"]!.AsArray().Count == 1 && trade["state"]!.GetValue<string>() == "closed",
                "comparison Relic Trader retains paired original/result snapshots and one selected trade");
            await MeasureComparisonFixture("relic-trader", run, measurements);
            var root = System.Environment.GetEnvironmentVariable("SEEDLINE_CHECK_ROOT")!;
            await System.IO.File.WriteAllTextAsync(Path.Combine(root, "comparison-size.json"), JsonSerializer.Serialize(new
            {
                game_build = ModEntry.GameBuild,
                source = "in-engine recorder fixtures, not complete-run estimates",
                fixtures = measurements
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            RewardsSet.testSelector = previous;
            RunManager.Instance.CleanUp();
        }
    }

    private static Task MeasureComparisonFixture(string name, RunState run, List<object> measurements)
    {
        var save = RunManager.Instance.ToSave(null);
        var probe = new Harmony("Seedline.Checks.ComparisonSize");
        probe.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureHistory)));
        try
        {
            RunHistoryUtilities.CreateRunHistoryEntry(save, false, true, 0, default);
            var json = JsonNode.Parse(JsonSerializationUtility.ToJson(recordedHistory!))!.AsObject();
            var comparison = json[RunHistoryLabels.ComparisonName]!;
            var compact = Encoding.UTF8.GetByteCount(json.ToJsonString());
            var added = Encoding.UTF8.GetByteCount(comparison.ToJsonString());
            json.Remove(RunHistoryLabels.ComparisonName);
            var checkpointBytes = RunCheckpoints.Encode(save);
            var checkpoint = JsonNode.Parse(checkpointBytes)!;
            checkpoint["seedline"]!.AsObject().Remove("comparison");
            measurements.Add(new
            {
                name,
                offers = RunCheckpoints.Require(run).Comparison.Offers.Count,
                comparison_bytes = added,
                history_compact_bytes = compact,
                history_without_comparison_compact_bytes = Encoding.UTF8.GetByteCount(json.ToJsonString()),
                checkpoint_bytes = checkpointBytes.Length,
                checkpoint_without_comparison_bytes = Encoding.UTF8.GetByteCount(checkpoint.ToJsonString())
            });
            return Task.CompletedTask;
        }
        finally { probe.UnpatchAll(probe.Id); }
    }
}
