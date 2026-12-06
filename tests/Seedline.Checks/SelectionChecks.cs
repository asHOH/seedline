using System.Text;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    private static Task<IEnumerable<CardModel>>? observedDeckSelection;
    private static int observedDeckSelectionCalls;

    private static void ObserveDeckSelection(Task<IEnumerable<CardModel>> __result)
    {
        observedDeckSelection = __result;
        observedDeckSelectionCalls++;
    }

    private static async Task CheckLateDeckSelectionHook()
    {
        // Install after Seedline has rewritten the callers, like a later-loaded advisor mod.
        var observer = new Harmony("Seedline.Checks.LateDeckSelection");
        observer.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckGeneric)),
            postfix: new HarmonyMethod(typeof(Checks), nameof(ObserveDeckSelection)));
        try
        {
            foreach (var source in new[] { "Torus", "Bird", "PaelsTooth" })
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun();
                var player = run.Players[0];
                var selector = new TestCardSelector();
                using var selection = CardSelectorStack.SetTestSelector(selector);
                var pending = selector.SetupForAsyncCardSelection();
                observedDeckSelection = null;
                observedDeckSelectionCalls = 0;
                Task action;
                if (source == "PaelsTooth")
                {
                    var tooth = ModelDb.Relic<PaelsTooth>().ToMutable();
                    player.AddRelicInternal(tooth);
                    action = tooth.AfterObtained();
                }
                else
                {
                    var carvings = ModelDb.Event<WoodCarvings>().ToMutable();
                    run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, carvings.Id);
                    await carvings.BeginEvent(player, null, false);
                    action = (Task)AccessTools.Method(typeof(WoodCarvings), source).Invoke(carvings, [])!;
                }
                var observed = observedDeckSelection;
                var sawPending = observed is { IsCompleted: false } && !action.IsCompleted;
                pending.SetResult(player.Deck.Cards.OfType<StrikeIronclad>().Take(source == "PaelsTooth" ? 5 : 1).ToArray());
                await action.WaitAsync(TimeSpan.FromSeconds(10));
                Assert(sawPending && observedDeckSelectionCalls == 1 && observed!.IsCompletedSuccessfully,
                    $"late deck-selection hook observes {source} exactly once from prompt to completion");
            }
        }
        finally
        {
            observer.UnpatchAll(observer.Id);
            observedDeckSelection = null;
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckPermanentSelection()
    {
        await CheckLateDeckSelectionHook();
        var run = StartGoldRun();
        var player = run.Players[0];
        var snapshot = RunManager.Instance.ToSave(null);
        var bytes = RunCheckpoints.Encode(snapshot);
        async Task Reset()
        {
            RunManager.Instance.CleanUp();
            var save = RunCheckpoints.Decode(Encoding.UTF8.GetString(bytes), snapshot.SchemaVersion);
            run = RunState.FromSerializable(save);
            await RunManager.Instance.SetUpSavedSingleplayer(run, save);
            player = run.Players[0];
        }
        static string Clocks(CheckpointState state) => JsonSerializer.Serialize(state.Selection);
        async Task<(string Key, string Clocks)> PickUpgrade(int index)
        {
            await Reset();
            var selector = new TestCardSelector();
            using var selection = CardSelectorStack.SetTestSelector(selector);
            var strikes = player.Deck.Cards.OfType<StrikeIronclad>().ToArray();
            selector.PrepareToSelect(new[] { strikes[index] });
            var chosen = (await CardSelectCmd.FromDeckForUpgrade(player, new(CardSelectorPrefs.UpgradeSelectionPrompt, 1))).Single();
            Assert(ReferenceEquals(chosen, strikes[index]), "deck routing preserves the clicked physical copy");
            CardCmd.Upgrade(chosen);
            return (PermanentSelection.Key(chosen), Clocks(RunCheckpoints.Require(run)));
        }
        var first = await PickUpgrade(0);
        var other = await PickUpgrade(3);
        Assert(first == other, "equivalent upgrade clicks select the same logical occurrence and clock state");
        Assert(bytes.SequenceEqual(RunCheckpoints.Encode(snapshot)), "selection mutations leave captured checkpoints frozen");

        async Task<string> RemoveCopy(int index)
        {
            await Reset();
            var removalSelector = new TestCardSelector();
            using var selection = CardSelectorStack.SetTestSelector(removalSelector);
            removalSelector.PrepareToSelect(new[] { player.Deck.Cards.OfType<StrikeIronclad>().ElementAt(index) });
            var removed = (await CardSelectCmd.FromDeckForRemoval(player, new(CardSelectorPrefs.RemoveSelectionPrompt, 1))).Single();
            await CardPileCmd.RemoveFromDeck(removed);
            return string.Join("|", player.Deck.Cards.Select(PermanentSelection.Key).Order(StringComparer.Ordinal)) +
                Clocks(RunCheckpoints.Require(run));
        }
        Assert(await RemoveCopy(0) == await RemoveCopy(3), "equivalent removal clicks leave matching survivors and retirement clocks");

        await Reset();
        var state = RunCheckpoints.Require(run);
        var selector = new TestCardSelector();
        using (CardSelectorStack.SetTestSelector(selector))
        {
            var pending = selector.SetupForAsyncCardSelection();
            var task = CardSelectCmd.FromDeckForUpgrade(player, new(CardSelectorPrefs.UpgradeSelectionPrompt, 1));
            Assert(state.Selection.Clocks.Count == 0 && !task.IsCompleted, "opening a player choice leaves clocks untouched");
            pending.SetResult([]);
            await task;
            Assert(state.Selection.Clocks.Count == 0, "cancelled deck choices leave selection state untouched");
        }

        var strikes = player.Deck.Cards.OfType<StrikeIronclad>().ToArray();
        var scope = RandomAddress.For("deck routing", "enchant", strikes[0].Id.Entry);
        var expectedKeys = state.Selection.Copy().Select(state.Seed, scope, strikes.Select(PermanentSelection.Key), 2);
        using (CardSelectorStack.SetTestSelector(selector))
        {
            selector.PrepareToSelect(new[] { strikes[3], strikes[0] });
            var picks = (await CardSelectCmd.FromDeckForEnchantment(strikes, ModelDb.Enchantment<Swift>(), 2,
                new(CardSelectorPrefs.UpgradeSelectionPrompt, 2))).ToArray();
            Assert(picks.SequenceEqual(new[] { strikes[3], strikes[0] }) &&
                PermanentSelection.Key(strikes[0]) == expectedKeys[0] && PermanentSelection.Key(strikes[3]) == expectedKeys[1],
                "batch routing assigns by presentation order while preserving returned click order");
            foreach (var card in picks)
                CardCmd.Enchant<Swift>(card, 2);
        }
        Assert(expectedKeys.All(k => state.Selection.Get(state.Seed, scope, k).Renewals == 1),
            "selected enchantment routing clocks renew exactly once");

        var saveAfterRouting = RunManager.Instance.ToSave(null);
        var encoded = RunCheckpoints.Encode(saveAfterRouting);
        var expected = PermanentSelection.UpgradeBatch(player.Deck.Cards.Where(c => c.IsUpgradable), 2).Select(PermanentSelection.Key).ToArray();
        var afterRandom = Clocks(state);
        RunManager.Instance.CleanUp();
        var restoredSave = RunCheckpoints.Decode(Encoding.UTF8.GetString(encoded), saveAfterRouting.SchemaVersion);
        run = RunState.FromSerializable(restoredSave);
        await RunManager.Instance.SetUpSavedSingleplayer(run, restoredSave);
        player = run.Players[0];
        state = RunCheckpoints.Require(run);
        Assert(expected.SequenceEqual(PermanentSelection.UpgradeBatch(player.Deck.Cards.Where(c => c.IsUpgradable), 2).Select(PermanentSelection.Key)) &&
            afterRandom == Clocks(state), "checkpoint reload restores reassociation and subsequent random selection exactly");
        await Reset();
        state = RunCheckpoints.Require(run);
        var expectedWhetstone = state.Selection.Copy().Select(state.Seed, PermanentSelection.Upgrade,
            player.Deck.Cards.Where(c => c.Type == CardType.Attack && c.IsUpgradable).Select(PermanentSelection.Key), 2);
        var rngCounter = player.PlayerRng.NonCombatGeneration.ToSerializable().counter;
        var whetstone = ModelDb.Relic<Whetstone>().ToMutable();
        player.AddRelicInternal(whetstone);
        await whetstone.AfterObtained();
        Assert(player.Deck.Cards.Where(c => c.IsUpgraded).Select(PermanentSelection.Key).Order().SequenceEqual(expectedWhetstone.Order()) &&
            player.PlayerRng.NonCombatGeneration.ToSerializable().counter == rngCounter, "Whetstone uses persistent upgrade clocks and isolates the vanilla RNG");
        var upgraded = player.Deck.Cards.First(c => c.IsUpgraded);
        var refill = RandomAddress.For("upgrade refill");
        var eventRng = new Rng(13);
        var beforeRefill = state.Random.Position(refill);
        PermanentSelection.DowngradeOne(eventRng, [upgraded]);
        CardCmd.Downgrade(upgraded);
        Assert(state.Random.Position(refill) == beforeRefill + 1 && state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(upgraded)).Remaining > 0 &&
            eventRng.ToSerializable().counter == 0 && !state.Selection.Clocks.ContainsKey(PermanentSelection.Downgrade.With(PermanentSelection.Key(upgraded)).Key),
            "forced downgrade refills a consumed upgrade clock without creating a downgrade clock or consuming event RNG");
        var retained = state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(upgraded)).Remaining;
        CardCmd.Upgrade(upgraded);
        PermanentSelection.DowngradeOne(eventRng, [upgraded]);
        CardCmd.Downgrade(upgraded);
        Assert(state.Random.Position(refill) == beforeRefill + 1 &&
            state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(upgraded)).Remaining == retained,
            "random downgrade retains an unconsumed upgrade clock");
        var dagger = run.CreateCard<DingyDagger>(player);
        await CardPileCmd.Add(dagger, PileType.Deck, skipVisuals: true);
        var beforeForced = Clocks(state);
        PermanentSelection.UpgradeBatch([dagger], 1).ToArray();
        Assert(Clocks(state) == beforeForced && state.Random.Position(refill) == beforeRefill + 1,
            "forced Dingy Dagger upgrade preserves clocks and skips upgrade refill");
        state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(dagger)).Remaining = 0;
        beforeForced = Clocks(state);
        PermanentSelection.UpgradeBatch([dagger, upgraded], 2).ToArray();
        Assert(Clocks(state) == beforeForced && state.Random.Position(refill) == beforeRefill + 1,
            "whole-set Dingy Dagger upgrade preserves its zero clock without refilling");
        PermanentSelection.UpgradeBatch([dagger, upgraded], 1).ToArray();
        Assert(state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(dagger)).Remaining > 0 &&
            state.Random.Position(refill) == beforeRefill + 2, "Dingy Dagger refills its consumed random-upgrade clock");

        await Reset();
        state = RunCheckpoints.Require(run);
        var wongoCard = player.Deck.Cards.First(c => c.IsUpgradable);
        CardCmd.Upgrade(wongoCard);
        state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(wongoCard)).Remaining = 0;
        var wongos = ModelDb.Event<WelcomeToWongos>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, wongos.Id);
        await wongos.BeginEvent(player, null, false);
        var wongoRng = wongos.Rng.ToSerializable();
        await (Task)AccessTools.Method(typeof(WelcomeToWongos), "Leave").Invoke(wongos, [])!;
        Assert(!wongoCard.IsUpgraded && wongos.Rng.ToSerializable().Equals(wongoRng) && state.Random.Position(refill) == 1 &&
            !state.Selection.Clocks.ContainsKey(PermanentSelection.Downgrade.With(PermanentSelection.Key(wongoCard)).Key),
            "Wongos forced downgrade refills the consumed upgrade clock without creating a downgrade clock or consuming event RNG");

        foreach (var size in new[] { 1, 2 })
        {
            await Reset();
            state = RunCheckpoints.Require(run);
            var forced = player.Deck.Cards.Take(size).ToArray();
            var ordered = forced.OrderBy(c => CardOccurrences.Info(c).Address, StringComparer.Ordinal).ToArray();
            var previousTrace = LastDecisionRecord("permanent-selection")["sequence"]!.ToJsonString();
            Assert(PermanentSelection.UpgradeBatch(forced.Reverse(), size).SequenceEqual(ordered) && state.Selection.Clocks.Count == 0,
                "forced upgrades use occurrence order without materializing selection clocks");
            var forcedTrace = LastDecisionRecord("permanent-selection");
            Assert(forcedTrace["sequence"]!.ToJsonString() != previousTrace &&
                (string?)forcedTrace["data"]!["scope"] == PermanentSelection.Upgrade.Key &&
                forcedTrace["data"]!["candidates"]!.AsArray().Select(c => (string?)c!["occurrence"])
                    .SequenceEqual(forced.Reverse().Select(c => CardOccurrences.Info(c).Address)),
                "forced upgrades record the current selection's scope and candidates without materializing clocks");
            foreach (var card in forced)
                state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(card)).Remaining = 0;
            var unchangedClocks = Clocks(state);
            Assert(PermanentSelection.UpgradeBatch(forced.Reverse(), size).SequenceEqual(ordered) && Clocks(state) == unchangedClocks &&
                state.Random.Position(refill) == 0, "forced upgrades preserve already-consumed clocks and refill progression");

            foreach (var card in forced)
                CardCmd.Upgrade(card);
            // Reverse deck order and clock priority relative to occurrence order.
            foreach (var card in forced) card.RemoveFromCurrentPile();
            foreach (var card in ordered.Reverse()) player.Deck.AddInternal(card);
            for (var i = 0; i < ordered.Length; i++)
                state.Selection.Get(state.Seed, PermanentSelection.Downgrade, PermanentSelection.Key(ordered[i])).Remaining = size - i;
            var preview = state.Selection.Copy();
            var previewRandom = state.Random.Copy();
            foreach (var card in ordered)
                preview.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(card)).Remaining = -Math.Log(previewRandom.NextOpenUnit(refill));
            var expectedUp = preview.Select(state.Seed, PermanentSelection.Upgrade,
                player.Deck.Cards.Where(c => c.IsUpgradable || forced.Contains(c)).Select(PermanentSelection.Key), 4);
            var mirrors = ModelDb.Event<Reflections>().ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, mirrors.Id);
            await mirrors.BeginEvent(player, null, false);
            var beforeRng = mirrors.Rng.ToSerializable();
            await (Task)AccessTools.Method(typeof(Reflections), "TouchAMirror").Invoke(mirrors, [])!;
            Assert(Clocks(state) == JsonSerializer.Serialize(preview) && mirrors.Rng.ToSerializable().Equals(beforeRng) &&
                state.Random.Position(refill) == size &&
                player.Deck.Cards.Where(c => c.IsUpgraded).Select(PermanentSelection.Key).ToHashSet().SetEquals(expectedUp),
                $"Reflections with {size} upgraded cards preserves downgrade clocks and refills upgrades in occurrence order before selection");
        }

        await Reset();
        state = RunCheckpoints.Require(run);
        var mirrorOriginals = player.Deck.Cards.Where(c => c.IsUpgradable).Take(3).ToArray();
        for (var i = 0; i < mirrorOriginals.Length; i++)
        {
            CardCmd.Upgrade(mirrorOriginals[i]);
            state.Selection.Get(state.Seed, PermanentSelection.Downgrade, PermanentSelection.Key(mirrorOriginals[i])).Remaining = (3 - i) * 0.1;
            if (i > 0)
                state.Selection.Get(state.Seed, PermanentSelection.Upgrade, PermanentSelection.Key(mirrorOriginals[i])).Remaining = 0;
        }
        var preMirror = state.Selection.Copy();
        var expectedDown = preMirror.Select(state.Seed, PermanentSelection.Downgrade,
            player.Deck.Cards.Where(c => c.IsUpgraded).Select(PermanentSelection.Key), 2);
        var reflections = ModelDb.Event<Reflections>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, reflections.Id);
        await reflections.BeginEvent(player, null, false);
        var mirrorRng = new Rng(reflections.Rng.ToSerializable());
        var mirrorRandom = state.Random.Copy();
        foreach (var key in expectedDown)
        {
            preMirror.Get(state.Seed, PermanentSelection.Upgrade, key).Remaining = -Math.Log(mirrorRandom.NextOpenUnit(refill));
            preMirror.Get(state.Seed, PermanentSelection.Downgrade, key).Remaining = -Math.Log(AddressRandom.OpenUnit(mirrorRng.NextUnsignedLong()));
        }
        var expectedMirrorUp = preMirror.Select(state.Seed, PermanentSelection.Upgrade,
            player.Deck.Cards.Where(c => c.IsUpgradable || expectedDown.Contains(PermanentSelection.Key(c))).Select(PermanentSelection.Key), 4);
        await (Task)AccessTools.Method(typeof(Reflections), "TouchAMirror").Invoke(reflections, [])!;
        Assert(player.Deck.Cards.Where(c => c.IsUpgraded).Select(PermanentSelection.Key).ToHashSet().SetEquals(
            expectedMirrorUp.Concat(mirrorOriginals.Select(PermanentSelection.Key).Except(expectedDown))) &&
            Clocks(state) == JsonSerializer.Serialize(preMirror) && reflections.Rng.ToSerializable().Equals(mirrorRng.ToSerializable()) &&
            state.Random.Position(refill) == mirrorRandom.Position(refill),
            "Reflections refills in pre-selection downgrade-clock order before selecting its exact four upgrade targets");

        await Reset();
        state = RunCheckpoints.Require(run);
        var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
        player.AddRelicInternal(tooth);
        using (CardSelectorStack.SetTestSelector(selector))
        {
            selector.PrepareToSelect(player.Deck.Cards.Where(c => c.IsRemovable && c.IsUpgradable).Take(5).Reverse());
            await tooth.AfterObtained();
        }
        Assert(tooth.SerializableCards.Count == 5 && state.Selection.Clocks.Keys.Any(k => k.StartsWith("[\"deck routing\",\"upgrade\",", StringComparison.Ordinal)) &&
            !state.Selection.Clocks.Keys.Any(k => k.StartsWith("[\"deck routing\",\"removal\",", StringComparison.Ordinal)),
            "Pael's Tooth initial storage uses upgrade routing and retains five occurrences");
        var stored = tooth.SerializableCards.Select(c => CardModel.FromSerializable(c)).ToArray();
        foreach (var card in stored)
            run.AddCard(card, player);
        var expectedReturn = stored.OrderBy(c => AddressRandom.UInt64(state.Seed,
            RandomAddress.For("Pael's Tooth return", PermanentSelection.Key(c)))).ThenBy(PermanentSelection.Key, StringComparer.Ordinal).First();
        var beforeReturn = player.PlayerRng.Rewards.ToSerializable().counter;
        await tooth.AfterCombatEnd(null!);
        Assert(player.Deck.Cards.Any(c => PermanentSelection.Key(c) == PermanentSelection.Key(expectedReturn) && c.IsUpgraded) &&
            tooth.SerializableCards.Count == 4 && player.PlayerRng.Rewards.ToSerializable().counter == beforeReturn,
            "Tooth returns the fixed-priority stored occurrence upgraded without consuming reward RNG");

        await Reset();
        state = RunCheckpoints.Require(run);
        var bracelet = ModelDb.Relic<BeautifulBracelet>().ToMutable();
        player.AddRelicInternal(bracelet);
        var expectedSwift = player.Deck.Cards.Where(c => ModelDb.Enchantment<Swift>().CanEnchant(c))
            .OrderBy(c => AddressRandom.UInt64(state.Seed, RandomAddress.For("Beautiful Bracelet", PermanentSelection.Key(c))))
            .ThenBy(PermanentSelection.Key, StringComparer.Ordinal).Take(4).ToArray();
        await bracelet.AfterObtained();
        Assert(player.Deck.Cards.Where(c => c.Enchantment is Swift).ToHashSet().SetEquals(expectedSwift) && state.Selection.Clocks.Count == 0,
            "Beautiful Bracelet uses fixed priorities and bypasses player routing");

        var bridge = ModelDb.Event<SlipperyBridge>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, bridge.Id);
        await bridge.BeginEvent(player, null, false);
        var offered = (CardModel)AccessTools.Field(typeof(SlipperyBridge), "_randomCardToLose").GetValue(bridge)!;
        var offeredKey = PermanentSelection.Key(offered);
        Assert(state.Selection.Get(state.Seed, PermanentSelection.Bridge, offeredKey).Remaining == 0,
            "Slippery Bridge commits its offered target's clock");
        await bridge.CurrentOptions[1].Chosen();
        var next = (CardModel)AccessTools.Field(typeof(SlipperyBridge), "_randomCardToLose").GetValue(bridge)!;
        Assert(state.Selection.Get(state.Seed, PermanentSelection.Bridge, offeredKey).Renewals == 1 && next.Id != offered.Id,
            "Bridge renews the declined occurrence once and preserves vanilla identity exclusions");
        var bridgeMenus = state.Comparison.ToJson()["event_menus"]!.AsArray();
        Assert(bridgeMenus.Count == 2 && bridgeMenus[0]!["chosen"]!.GetValue<int>() == 1 &&
            bridgeMenus[0]!["options"]![0]![1]!.GetValue<string>() == offered.Id.ToString() &&
            bridgeMenus[1]!["options"]![0]![0]!.GetValue<string>() == bridge.CurrentOptions[0].TextKey &&
            bridgeMenus[1]!["options"]![0]![1]!.GetValue<string>() == next.Id.ToString(),
            "Slippery Bridge records the declined card and the different card displayed after Hold On");

        await Reset();
        state = RunCheckpoints.Require(run);
        var bridgeCopies = player.Deck.Cards.OfType<StrikeIronclad>().Take(2).ToArray();
        foreach (var card in player.Deck.Cards.Except(bridgeCopies).ToArray())
            await CardPileCmd.RemoveFromDeck(card);
        bridge = ModelDb.Event<SlipperyBridge>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, bridge.Id);
        var bridgePreview = state.Selection.Copy();
        var initialBridgeKey = bridgePreview.Select(state.Seed, PermanentSelection.Bridge, bridgeCopies.Select(PermanentSelection.Key), 1).Single();
        await bridge.BeginEvent(player, null, false);
        Assert(PermanentSelection.Key((CardModel)AccessTools.Field(typeof(SlipperyBridge), "_randomCardToLose").GetValue(bridge)!) == initialBridgeKey &&
            Clocks(state) == JsonSerializer.Serialize(bridgePreview), "Bridge's initial fallback selects from an all-Basic deck and commits once");
        bridgePreview.Renew(state.Seed, PermanentSelection.Bridge, initialBridgeKey);
        var fallbackKey = bridgePreview.Select(state.Seed, PermanentSelection.Bridge, bridgeCopies.Select(PermanentSelection.Key), 1).Single();
        var bridgeHp = player.Creature.CurrentHp;
        await bridge.CurrentOptions[1].Chosen();
        var fallbackCard = (CardModel)AccessTools.Field(typeof(SlipperyBridge), "_randomCardToLose").GetValue(bridge)!;
        Assert(PermanentSelection.Key(fallbackCard) == fallbackKey && Clocks(state) == JsonSerializer.Serialize(bridgePreview) &&
            player.Creature.CurrentHp == bridgeHp - 3,
            "Bridge's Hold On renews once before exhausted identity exclusions fall back to all removable copies");
        await bridge.CurrentOptions[0].Chosen();
        Assert(bridge.IsFinished && !player.Deck.Cards.Contains(fallbackCard) && player.Deck.Cards.Count == 1 &&
            Clocks(state) == JsonSerializer.Serialize(bridgePreview), "accepting Bridge's displayed removal neither reroutes nor renews another clock");

        await Reset();
        state = RunCheckpoints.Require(run);
        player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
        Assert(ReferenceEquals(PermanentSelection.Sacrifice(player.Potions), player.Potions.Single()) && state.Selection.Clocks.Count == 0,
            "singleton potion sacrifice preserves clocks");
        player.AddToMaxPotionCount(1);
        player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
        player.AddPotionInternal(ModelDb.Potion<StrengthPotion>().ToMutable());
        var sacrificeScope = RandomAddress.For("potion sacrifice");
        state.Selection.Get(state.Seed, sacrificeScope, ModelDb.Potion<BlockPotion>().Id.Entry).Remaining = 0.6;
        state.Selection.Get(state.Seed, sacrificeScope, ModelDb.Potion<StrengthPotion>().Id.Entry).Remaining = 0.5;
        var blockCopies = player.Potions.OfType<BlockPotion>().ToArray();
        var expectedPotionCopy = blockCopies[AddressRandom.IntInclusive(state.Seed,
            RandomAddress.For("potion sacrifice copy", ModelDb.Potion<BlockPotion>().Id.Entry).At(0), 0, blockCopies.Length - 1)];
        var stone = ModelDb.Event<StoneOfAllTime>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, stone.Id);
        await stone.BeginEvent(player, null, false);
        var sacrifice = (PotionModel)AccessTools.Field(typeof(StoneOfAllTime), "_drinkAndLiftPotion").GetValue(stone)!;
        var stoneOptions = state.Comparison.ToJson()["event_menus"]!.AsArray().Last()!["options"]!;
        Assert(stoneOptions[0]![1]!.GetValue<string>() == sacrifice.Id.ToString() &&
            stoneOptions[1]!.GetValue<string>() == stone.CurrentOptions[1].TextKey,
            "Stone of All Time records the LIFT potion but not the fixed PUSH enchantment");
        Assert(ReferenceEquals(sacrifice, expectedPotionCopy) && state.Selection.Get(state.Seed, sacrificeScope, sacrifice.Id.Entry).Renewals == 1 &&
            Math.Abs(state.Selection.Get(state.Seed, sacrificeScope, ModelDb.Potion<StrengthPotion>().Id.Entry).Remaining - 0.2) < 1e-12,
            "Stone weights types by owned count, chooses the slot copy with its pre-renewal count, and corrects survivors");
        var offeredPotionClocks = Clocks(state);
        await stone.CurrentOptions[0].Chosen();
        Assert(!player.Potions.Contains(expectedPotionCopy) && player.Potions.Count() == 2 && Clocks(state) == offeredPotionClocks,
            "Stone sacrifices its displayed copy without advancing sacrifice clocks again on choice");
        var expectedRanwid = player.Potions.OrderBy(p => state.Selection.Get(state.Seed, sacrificeScope, p.Id.Entry).Remaining)
            .ThenBy(p => p.Id.Entry, StringComparer.Ordinal).First();
        var potionPreview = state.Selection.Copy();
        potionPreview.Select(state.Seed, sacrificeScope, player.Potions.Select(p => p.Id.Entry), 1);
        potionPreview.Renew(state.Seed, sacrificeScope, expectedRanwid.Id.Entry);
        var ranwid = ModelDb.Event<RanwidTheElder>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, ranwid.Id);
        await ranwid.BeginEvent(player, null, false);
        Assert(Clocks(state) == JsonSerializer.Serialize(potionPreview), "Ranwid's offer continues Stone's shared sacrifice clocks after inventory changes");
        string PotionClocks() => JsonSerializer.Serialize(state.Selection.Clocks.Where(p => p.Key.StartsWith(sacrificeScope.Key[..^1] + ",", StringComparison.Ordinal)));
        offeredPotionClocks = PotionClocks();
        using (CardSelectorStack.SetTestSelector(new TestCardSelector()))
            await ranwid.CurrentOptions[0].Chosen();
        Assert(!player.Potions.Contains(expectedRanwid) && player.Potions.Count() == 1 && PotionClocks() == offeredPotionClocks,
            "Ranwid sacrifices the continued-clock target without renewing again on choice");
        Assert(ReferenceEquals(PermanentSelection.Sacrifice(player.Potions), player.Potions.Single()) && PotionClocks() == offeredPotionClocks,
            "a later singleton sacrifice preserves existing clocks and renewal history for owned and absent types");
        RunManager.Instance.CleanUp();
    }
}
