using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    // Check against the public factory surface, not the production wrapper registry. A new
    // non-adjacent consumer needs a decision about where it stores the draw until conversion.
    private static void CheckRewardFactoryCoverage()
    {
        var factories = typeof(RelicFactory).GetMethods().Where(m => m.Name.StartsWith("PullNextRelic", StringComparison.Ordinal))
            .Concat(typeof(PotionFactory).GetMethods().Where(m => m.Name.StartsWith("CreateRandomPotion", StringComparison.Ordinal) &&
                m.Name.EndsWith("OutOfCombat", StringComparison.Ordinal))).ToHashSet();
        var exceptions = new HashSet<MethodBase>
        {
            AccessTools.PropertyGetter(typeof(RelicTrader), "NewRelics"),
            RewardPatches.AsyncMethod(typeof(AlchemicalCoffer), "AfterObtained"),
            RewardPatches.AsyncMethod(typeof(PhialHolster), "AfterObtained")
        };
        var seen = new HashSet<MethodInfo>();
        foreach (var caller in RewardMaterialization.CallersOf(factories))
        {
            var calls = PatchProcessor.GetOriginalInstructions(caller).Where(c => c.operand is MethodInfo method && c.Calls(method) && factories.Contains(method))
                .Select(c => (MethodInfo)c.operand).ToArray();
            seen.UnionWith(calls);
            if (calls.Length == 0 || caller.DeclaringType == typeof(RelicFactory) || caller.DeclaringType == typeof(PotionFactory) || exceptions.Remove(caller))
                continue;
            var rewritten = PatchProcessor.GetCurrentInstructions(caller);
            foreach (var factory in calls.Distinct())
                Assert(!rewritten.Any(c => c.Calls(factory)),
                    $"reward factory coverage: {caller.DeclaringType}.{caller.Name} hands off every {factory.Name} result");
        }
        Assert(seen.SetEquals(factories) && exceptions.Count == 0, "all stock reward factory overloads and separately handled consumers were inspected");

        var draw = AccessTools.Method(typeof(RelicFactory), nameof(RelicFactory.PullNextRelicForRewardFromFront));
        var copy = AccessTools.Method(typeof(RelicModel), nameof(RelicModel.ToMutable));
        var join = new DynamicMethod("reward join", typeof(void), Type.EmptyTypes).GetILGenerator().DefineLabel();
        // The other arm supplies a fixed canonical relic to the very same conversion.
        CodeInstruction[] merged = [new(OpCodes.Br, join), new(OpCodes.Call, draw), new CodeInstruction(OpCodes.Callvirt, copy).WithLabels(join)];
        var safe = RewardMaterialization.Transpiler(merged, draw).ToArray();
        Assert(safe[1].Calls(draw) && safe[2].Calls(copy), "a shared branch target keeps vanilla conversion for both sources");
    }

    private static async Task CheckRewardSupplies()
    {
        CheckRewardFactoryCoverage();
        var previous = TestMode.IsOn;
        TestMode.IsOn = true;
        try
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            RelicRewards.Initialize(player);
            var state = RunCheckpoints.Require(run);
            foreach (var (rarity, counts) in new[]
            {
                (RelicRarity.Common, new[] { 12, 9, 5 }),
                (RelicRarity.Uncommon, new[] { 14, 11, 7 }),
                (RelicRarity.Rare, new[] { 17, 13, 8 })
            })
            {
                var entries = new[] { "generic", "shop", "Courier" }.Select(s => state.Rewards.Supply(RelicRewards.Address(s, rarity)).Positions).ToArray();
                Assert(entries.Select(e => e.Count).SequenceEqual(counts) && entries.SelectMany(e => e).Select(e => e.Entry!.Identity).Distinct().Count() == counts.Sum(),
                    $"{rarity}: fully unlocked allocations have the documented disjoint sizes");
            }
            var allocatedRelics = state.Rewards.Supplies.Values.SelectMany(s => s.Positions).Select(p => p.Entry!)
                .ToDictionary(e => e.Identity);
            bool HasAllocatedEntry(RelicModel relic) => ReferenceEquals(RewardEntries.Find(relic), allocatedRelics[relic.Id.Entry]);
            var beforeShop = state.Random.Position(RandomAddress.For("relic rarity", "generic"));
            var shop = MerchantInventory.CreateForNormalMerchant(player);
            Assert(shop.CardEntries.Select(e => e.CreationResult!.Card.Id).Distinct().Count() == 7 &&
                shop.CharacterCardEntries.Count(e => e.IsOnSale) == 1 && shop.PotionEntries.Select(e => e.Model!.Id).Distinct().Count() == 3,
                "shop generates seven distinct cards, one sale and three distinct potions");
            Assert(state.Random.Position(RandomAddress.For("potion rarity", "shop", "standard")) == 3 &&
                shop.PotionEntries.All(e => RewardEntries.Find(e.Model!) != null), "all three initial shop potions carry addressed draws");
            Assert(state.Random.Position(RandomAddress.For("relic rarity", "generic")) == beforeShop &&
                state.Random.Position(RandomAddress.For("relic rarity", "shop")) == 2,
                "initial shop relic rarity leaves generic rewards unchanged");
            Assert(shop.RelicEntries.All(e => HasAllocatedEntry(e.Model!)),
                "all initial shop relics retain their supply entries after cloning");
            var relicSlot = shop.RelicEntries[0];
            AccessTools.Method(typeof(MerchantRelicEntry), "RestockAfterPurchase").Invoke(relicSlot, [shop]);
            Assert(HasAllocatedEntry(relicSlot.Model!) &&
                state.Random.Position(RandomAddress.For("relic rarity", "Courier")) == 1,
                "Courier relic restock preserves its supply entry and advances Courier rarity once");
            var reward = new RelicReward(player);
            AccessTools.Method(typeof(RelicReward), nameof(RelicReward.Populate)).Invoke(reward, null);
            Assert(HasAllocatedEntry(reward.Relic!) &&
                state.Random.Position(RandomAddress.For("relic rarity", "generic")) == beforeShop + 1,
                "relic reward population preserves its supply entry and advances generic rarity once");
            var unrelatedRelic = reward.Relic!.CanonicalInstance.ToMutable();
            Assert(RewardEntries.Find(unrelatedRelic) == null && RewardEntries.Find(RelicModel.FromSerializable(unrelatedRelic.ToSerializable())) == null,
                "an unrelated or restored relic of the reward's type does not inherit its draw");
            var costs = shop.AllEntries.Select(e => e.Cost).ToArray();
            foreach (var entry in shop.AllEntries.Where(e => e is not MerchantCardRemovalEntry))
                entry.CalcCost();
            Assert(costs.SequenceEqual(shop.AllEntries.Select(e => e.Cost)), "recalculating prices preserves entry-addressed base prices and sale");
            var candidates = PotionFactory.GetPotionOptions(player).ToArray();
            var preview = new PotionRewards.Preview(state);
            var firstOffer = preview.Restock(candidates);
            var secondOffer = preview.Restock(candidates);
            AccessTools.Method(typeof(MerchantPotionEntry), "RestockAfterPurchase").Invoke(shop.PotionEntries[0], [shop]);
            var restocked = shop.PotionEntries[0].Model!;
            Assert(firstOffer == (restocked.CanonicalInstance, shop.PotionEntries[0].Cost) &&
                secondOffer == new PotionRewards.Preview(state).Restock(candidates),
                "private Courier draws match the first restock and a fresh preview after it");
            var firstCourier = RandomAddress.For("potion identity", "Courier", restocked.Rarity.ToString()).At(0);
            var courierPool = candidates.Where(p => p.Rarity == restocked.Rarity).OrderBy(p => p.Id.Entry, StringComparer.Ordinal).ToArray();
            var expectedId = courierPool[AddressRandom.IntInclusive(state.Seed, firstCourier, 0, courierPool.Length - 1)].Id.Entry;
            Assert(restocked.Id.Entry == expectedId && RewardEntries.Find(restocked)?.Address == firstCourier.Key &&
                state.Random.Position(RandomAddress.For("potion rarity", "Courier", "standard")) == 1 &&
                state.Random.Position(RandomAddress.For("potion rarity", "shop", "standard")) == 3,
                "Courier potion restocking has an independent source");
            var shopRng = player.PlayerRng.Shops.ToSerializable();
            var slot = (MerchantPotionEntry)AccessTools.Constructor(typeof(MerchantPotionEntry), [typeof(Player)]).Invoke([player]);
            Assert(slot.Model != null && RewardEntries.Find(slot.Model) != null &&
                state.Random.Position(RandomAddress.For("potion rarity", "Courier", "standard")) == 2 &&
                shopRng.Equals(player.PlayerRng.Shops.ToSerializable()), "a random merchant slot uses the Courier draw outside initial setup");
            Assert(secondOffer == (slot.Model!.CanonicalInstance, slot.Cost), "the next live slot matches the second private draw and price");
            var snapshot = RunManager.Instance.ToSave(null);
            var bytes = RunCheckpoints.Encode(snapshot);
            var vanillaRewards = player.PlayerRng.Rewards.ToSerializable();
            // Enter the prepared wrapper itself; this checking method must not inline a fresh copy.
            var factory = AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionOutOfCombat));
            var direct = (PotionModel)factory.Invoke(null, [player, player.PlayerRng.Rewards, null])!;
            var expected = direct.Id;
            Assert(ReferenceEquals(direct, ModelDb.GetById<PotionModel>(direct.Id)) && RewardEntries.Find(direct) == null &&
                state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard")) == 1 &&
                vanillaRewards.Equals(player.PlayerRng.Rewards.ToSerializable()), "direct single-potion calls consume one generic draw and no vanilla RNG");
            var relic = RelicFactory.PullNextRelicForRewardFromFront(player).Id;
            Assert(RunCheckpoints.Encode(snapshot).SequenceEqual(bytes), "reward supply mutation leaves captured checkpoint isolated");
            var decoded = RunCheckpoints.Decode(Encoding.UTF8.GetString(bytes), snapshot.SchemaVersion);
            RunManager.Instance.CleanUp();
            run = RunState.FromSerializable(decoded);
            await RunManager.Instance.SetUpSavedSingleplayer(run, decoded);
            player = run.Players[0];
            Assert(PotionFactory.CreateRandomPotionOutOfCombat(player, player.PlayerRng.Rewards).Id == expected &&
                RelicFactory.PullNextRelicForRewardFromFront(player).Id == relic,
                "checkpoint restores potion markers and finite relic supplies before subsequent generation");
            state = RunCheckpoints.Require(run);
            var dropAddress = RandomAddress.For("potion drop");
            player.AddRelicInternal(ModelDb.Relic<WhiteBeastStatue>().ToMutable());
            var chance = player.PlayerOdds.PotionReward.CurrentValue;
            var ordinal = state.Random.Position(dropAddress);
            Assert(player.PlayerOdds.PotionReward.Roll(player, MegaCrit.Sts2.Core.Rooms.RoomType.Elite) &&
                player.PlayerOdds.PotionReward.CurrentValue == chance && state.Random.Position(dropAddress) == ordinal,
                "White Beast Statue freezes drop probability and ordinal");
            var forcedDrop = LastDecisionRecord("potion-drop")["data"]!;
            Assert((bool)forcedDrop["forced"]! && (bool)forcedDrop["result"]! &&
                forcedDrop["ordinal"] == null && forcedDrop["roll"] == null &&
                (string?)forcedDrop["baseChance"] == (string?)forcedDrop["nextChance"],
                "forced potion drops report no consumed roll or probability change");
            while (player.HasOpenPotionSlots)
                player.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
            SupplyEntry NextPotion(RewardState rewards, PotionRarity rarity)
            {
                var ids = PotionFactory.GetPotionOptions(player).Where(p => p.Rarity == rarity).Select(p => p.Id.Entry).ToArray();
                return rewards.Draw(state.Seed, RandomAddress.For("potion identity", "generic", rarity.ToString()), ids, ids);
            }
            SupplyEntry[] NextByRarity(RewardState rewards) =>
                new[] { PotionRarity.Common, PotionRarity.Uncommon, PotionRarity.Rare }.Select(r => NextPotion(rewards.Copy(), r)).ToArray();
            var control = state.Rewards.Copy();
            var originalPotions = player.Potions.ToArray();
            var generic = state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard"));
            var holster = ModelDb.Relic<PhialHolster>().ToMutable();
            player.AddRelicInternal(holster);
            await holster.AfterObtained();
            var acquired = player.Potions.Except(originalPotions).Single();
            var acquiredEntry = NextPotion(control, acquired.Rarity);
            var nextEntries = NextByRarity(control);
            Assert(acquired.Id.Entry == acquiredEntry.Identity && RewardEntries.Find(acquired) == acquiredEntry &&
                NextByRarity(state.Rewards).SequenceEqual(nextEntries) &&
                state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard")) == generic + 1 && !player.HasOpenPotionSlots,
                "Phial Holster commits one acquired potion while its failed second grant leaves supplies unchanged");
            player.AddRelicInternal(ModelDb.Relic<Sozu>().ToMutable());
            var failedGrant = state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard"));
            var blocked = ModelDb.Relic<PhialHolster>().ToMutable();
            player.AddRelicInternal(blocked);
            await blocked.AfterObtained();
            Assert(state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard")) == failedGrant &&
                NextByRarity(state.Rewards).SequenceEqual(nextEntries),
                "Sozu-blocked direct potion grants preserve rarity and identity progression");
            var failedId = (string?)LastDecisionRecord("potion-grant-result")["data"]!["identity"];
            var failedType = PotionFactory.GetPotionOptions(player).Single(p => p.Id.Entry == failedId);
            Assert(RewardEntries.Find(failedType.ToMutable()) == null, "a refused grant leaves no provenance for the next clone");

            var fire = ModelDb.Potion<FirePotion>();
            var firstDraw = PotionRewards.Draw(player, "generic", [fire], fire.Rarity);
            var secondDraw = PotionRewards.Draw(player, "generic", [fire], fire.Rarity);
            var ambiguous = RewardDraw<PotionModel>.FromFactory(() => { firstDraw.Publish(); return secondDraw.Publish(); });
            Assert(ambiguous.Model == fire && ambiguous.Entry == null, "a factory returning one of two indistinguishable draws supplies no origin");
            var unrelated = fire.ToMutable();
            var secondBottle = secondDraw.Materialize();
            var firstBottle = firstDraw.Materialize();
            Assert(firstDraw.Entry != null && secondDraw.Entry != null && firstDraw.Entry != secondDraw.Entry &&
                firstDraw.Model == fire && secondDraw.Model == fire && firstBottle != secondBottle &&
                RewardEntries.Find(firstBottle) == firstDraw.Entry && RewardEntries.Find(secondBottle) == secondDraw.Entry &&
                RewardEntries.Find(unrelated) == null && RewardEntries.Find(PotionModel.FromSerializable(unrelated.ToSerializable(0))) == null,
                "two same-ID potion draws materialized in reverse keep their own origins without tagging independent or restored bottles");

            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            state = RunCheckpoints.Require(run);
            var chest = RunManager.Instance.TreasureRoomRelicSynchronizer;
            chest.BeginRelicPicking();
            var offered = chest.CurrentRelics!.Single();
            var chestRarity = state.Random.Position(RandomAddress.For("relic rarity", "generic"));
            Assert(state.Random.Position(RandomAddress.For("chest")) == 1 && chestRarity == 1 && state.Rewards.ChestOffers.Contains(offered.Id.Entry),
                "chest entry generates both rewards and records the offered identity before opening");
            var beforeGold = player.Gold;
            var gold = await (Task<int>)AccessTools.Method(typeof(OneOffSynchronizer), "DoTreasureRoomRewards")
                .Invoke(RunManager.Instance.OneOffSynchronizer, [player])!;
            Assert(gold is >= 31 and <= 39 && player.Gold == beforeGold + gold &&
                state.Random.Position(RandomAddress.For("gold reward", "normal")) == 0,
                "chest gold preserves Poverty rounding and leaves combat-gold progression unchanged");
            chest.OnPicked(player, null, roundIndex: 0);
            chest.OnRoomExited();
            Assert(ChestRewards.RelicAddress(run) == null && ChestRewards.GoldAddress(run) == null,
                "leaving the chest clears its relic and gold addresses");
            Assert(!state.Rewards.RetiredRelics.Contains(offered.Id.Entry) &&
                state.Rewards.Supplies.Values.SelectMany(s => s.Positions).Any(p => p.Carried?.Identity == offered.Id.Entry),
                "skipping the chest relic retains its carried entry for later ordinary rewards");
            player.AddRelicInternal(offered.ToMutable());
            Assert(state.Rewards.Supplies.Values.SelectMany(s => s.Positions).All(p => p.Carried?.Identity != offered.Id.Entry),
                "acquiring a carried chest relic clears that entry while retaining marker advancement");
            var crucible = ModelDb.Relic<SilverCrucible>().ToMutable();
            player.AddRelicInternal(crucible);
            chest.BeginRelicPicking();
            Assert(state.Random.Position(RandomAddress.For("chest")) == 1 &&
                state.Random.Position(RandomAddress.For("relic rarity", "generic")) == chestRarity,
                "Silver Crucible's empty chest consumes neither ordinal nor relic rarity");

            RunManager.Instance.CleanUp();
            run = StartGoldRun();
            player = run.Players[0];
            var identities = new List<ModelId>();
            for (var i = 0; i < 150; i++)
            {
                var drawn = RelicRewards.Draw(player, "generic", RelicRarity.Common);
                if (i == 0)
                    Assert((string?)LastDecisionRecord("relic-reward")["data"]!["advancement"] == "remove",
                        "ordinary relic diagnostics describe actual removal rather than the optional request flag");
                if (drawn.Model is Circlet)
                    break;
                identities.Add(drawn.Model.Id);
            }
            Assert(identities.Count == 96 && identities.Distinct().Count() == 96,
                "generic draws expose every eligible ordinary relic once across borrowing and rarity fallback");
            await CheckRelicCompatibility();
            CheckChestDepletion();
            CheckChestFallbackLifetime();
            CheckChestCommitmentAndCarriedFallback();
            CheckRandomPotionOffers();
            await CheckUniformPotionEvents();
            foreach (var (source, firstDonor, secondDonor) in new[]
                { ("generic", "Courier", "shop"), ("shop", "Courier", "generic"), ("Courier", "generic", "shop") })
            {
                RunManager.Instance.CleanUp();
                run = StartGoldRun();
                player = run.Players[0];
                RelicRewards.Initialize(player);
                var supplies = RunCheckpoints.Require(run).Rewards;
                var allowed = RelicRewards.Pool(player).Where(r => r.IsAllowed(run)).Select(r => r.Id.Entry).ToHashSet();
                var donorTails = new[] { firstDonor, secondDonor }.SelectMany(donor =>
                    supplies.Supply(RelicRewards.Address(donor, RelicRarity.Common)).Positions.AsEnumerable().Reverse()
                        .Select(p => p.Entry!).Where(e => allowed.Contains(e.Identity)).Take(2)).ToArray();
                var wanted = donorTails.Select(e => e.Identity).ToHashSet();
                var borrowed = donorTails.Select(_ => RelicRewards.Draw(player, source, RelicRarity.Common,
                    r => wanted.Contains(r.Id.Entry)).Entry).ToArray();
                Assert(donorTails.Length == 4 && borrowed.SequenceEqual(donorTails),
                    $"{source} borrows eligible tails from {firstDonor} before {secondDonor}, retaining donor entry addresses");
            }
        }
        finally
        {
            RunManager.Instance.CleanUp();
            TestMode.IsOn = previous;
        }
    }

    private static void CheckChestDepletion()
    {
        foreach (var (requested, fallback) in new[]
            { (RelicRarity.Common, RelicRarity.Uncommon), (RelicRarity.Uncommon, RelicRarity.Rare), (RelicRarity.Rare, RelicRarity.None) })
        {
            RunManager.Instance.CleanUp();
            var run = StartGoldRun();
            var player = run.Players[0];
            var count = RelicRewards.Pool(player).Count(r => r.Rarity == requested);
            var consumed = Enumerable.Range(0, count).Select(_ => RelicRewards.Draw(player, "generic", requested).Model).ToArray();
            Assert(consumed.All(r => r.Rarity == requested) && consumed.Select(r => r.Id).Distinct().Count() == count &&
                consumed.All(r => player.Relics.All(owned => owned.Id != r.Id)),
                $"{requested}: depletion fixture consumes every identity while leaving the relics unowned");

            // Production single-player bags preserve depletion; CreateForTest enables refresh.
            var vanilla = run.SharedRelicGrabBag.PullFromFront(requested, run) ?? RelicFactory.FallbackRelic;
            var state = RunCheckpoints.Require(run);
            var rarityAddress = RandomAddress.For("relic rarity", "generic");
            var before = state.Random.Position(rarityAddress);
            var offered = RelicRewards.Draw(player, "generic", requested, chest: true).Model;
            Assert(fallback == RelicRarity.None ? vanilla is Circlet && offered is Circlet :
                vanilla.Rarity == fallback && offered.Rarity == fallback,
                $"{requested}: depleted chests preserve vanilla single-player rarity fallback");
            Assert(!consumed.Any(r => r.Id == offered.Id) && state.Random.Position(rarityAddress) == before,
                $"{requested}: chest fallback preserves consumed identities and uses no additional rarity roll");
        }
    }

    private static void CheckChestFallbackLifetime()
    {
        foreach (var (requested, delivered) in new[]
            { (RelicRarity.Common, RelicRarity.Uncommon), (RelicRarity.Uncommon, RelicRarity.Rare), (RelicRarity.Common, RelicRarity.Rare) })
        {
            string? expected = null;
            for (var branch = 0; branch < 2; branch++)
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun();
                var player = run.Players[0];
                foreach (var rarity in new[] { RelicRarity.Common, RelicRarity.Uncommon }
                    .SkipWhile(r => r != requested).TakeWhile(r => r != delivered))
                    for (var i = 0; i < RelicRewards.Pool(player).Count(r => r.Rarity == rarity); i++)
                        RelicRewards.Draw(player, "generic", rarity);

                var offered = RelicRewards.Draw(player, "generic", branch == 0 ? delivered : requested, chest: true, chestOrdinal: 7);
                var state = RunCheckpoints.Require(run);
                var marker = state.Rewards.Supply(RelicRewards.Address("generic", delivered)).Positions.Single(p => p.Carried?.Identity == offered.Model.Id.Entry);
                Assert(offered.Model.Rarity == delivered && marker.Remaining > 0,
                    $"{requested} to {delivered}: chest fixture has a positive marker lifetime");
                var actual = offered.Entry + JsonSerializer.Serialize(state.Rewards);
                if (branch == 0)
                    expected = actual;
                else
                    Assert(actual == expected, $"{requested} to {delivered}: fallback preserves the direct draw's entry address and marker state");
            }
        }
    }

    private static void CheckChestCommitmentAndCarriedFallback()
    {
        foreach (var acquire in new[] { false, true })
        {
            RunManager.Instance.CleanUp();
            var run = StartGoldRun();
            var player = run.Players[0];
            var chest = RunManager.Instance.TreasureRoomRelicSynchronizer;
            chest.BeginRelicPicking();
            var offered = chest.CurrentRelics!.Single();
            var rewards = RunCheckpoints.Require(run).Rewards;
            var supply = rewards.Supply(RelicRewards.Address("generic", offered.Rarity));
            var marker = supply.Positions.Single(p => p.Carried?.Identity == offered.Id.Entry);
            marker.Remaining = 0;
            var carried = marker.Carried;
            chest.OnPicked(player, null, roundIndex: 0);
            Assert(supply.Positions.Contains(marker) && marker.Carried == carried,
                "re-openable singleplayer Skip preserves an initial zero-lifetime chest marker");
            if (acquire)
                player.AddRelicInternal(offered.ToMutable());
            else
                // Invoke the compiled room exit rather than a fresh inline copy in the check.
                ((Task)AccessTools.Method(typeof(TreasureRoom), nameof(TreasureRoom.Exit)).Invoke(new TreasureRoom(0), [run])!).GetAwaiter().GetResult();
            Assert(!supply.Positions.Contains(marker) && !supply.Positions.Any(p => p.Remaining == 0) &&
                (acquire ? supply.Positions.All(p => p.Entry != carried) : supply.Tail([offered.Id.Entry]) == carried),
                "chest commitment expires zero markers after acquisition retirement or exposes skipped entries to tail borrowing");
        }

        foreach (var rarity in new[] { RelicRarity.Common, RelicRarity.Rare })
            foreach (var mismatched in new[] { false, true })
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun();
                var player = run.Players[0];
                RelicRewards.Initialize(player);
                var rewards = RunCheckpoints.Require(run).Rewards;
                foreach (var supply in rewards.Supplies.Values)
                    supply.Positions.Clear();
                var pool = RelicRewards.Pool(player).Where(r => r.Rarity == rarity && r.IsAllowed(run)).ToArray();
                var eligible = pool.First(r => r.IsAllowedInShops);
                var ineligible = pool.First(r => !r.IsAllowedInShops);
                var carried = new SupplyEntry(eligible.Id.Entry, RandomAddress.For("carried fixture", rarity.ToString()).Key);
                var generic = rewards.Supply(RelicRewards.Address("generic", rarity));
                generic.Positions.Add(new() { Eligible = pool.Select(r => r.Id.Entry).ToArray(), Remaining = 4, Carried = carried });
                var higher = rewards.Supply(RelicRewards.Address("generic", RelicRarity.Uncommon));
                if (rarity == RelicRarity.Common)
                    higher.Positions.Add(new()
                    {
                        Entry = new(RelicRewards.Pool(player).First(r => r.Rarity == RelicRarity.Uncommon && r.IsAllowed(run) && r.IsAllowedInShops).Id.Entry,
                            RandomAddress.For("higher rarity fixture").Key)
                    });
                if (mismatched)
                    rewards.Supply(RelicRewards.Address("shop", rarity)).Positions.Add(new()
                    {
                        Entry = new(ineligible.Id.Entry, RandomAddress.For("shop fixture").Key)
                    });
                var result = RelicRewards.Draw(player, mismatched ? "shop" : "Courier", rarity,
                    mismatched ? r => r.IsAllowedInShops : null, tail: !mismatched);
                Assert(result.Model.Id == eligible.Id && result.Entry == carried && generic.Positions.Count == 0 &&
                    (rarity != RelicRarity.Common || higher.Positions.Count == 1) &&
                    (string?)LastDecisionRecord("relic-reward")["data"]!["advancement"] == "carried fallback",
                    $"{rarity}/{mismatched}: carried fallback claims and removes an eligible chest marker before rarity fallback or Circlet");
            }
    }

    private static async Task<PotionModel> SkipPotionOffer(Func<Task> choose)
    {
        PotionModel? offered = null;
        var previous = RewardsSet.testSelector;
        try
        {
            RewardsSet.testSelector = set =>
            {
                offered = set.Rewards.OfType<PotionReward>().Single().Potion;
                RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                return Task.CompletedTask;
            };
            await choose();
            return offered ?? throw new InvalidOperationException("Expected a potion offer.");
        }
        finally { RewardsSet.testSelector = previous; }
    }

    private static async Task CheckUniformPotionEvents()
    {
        string? expected = null;
        foreach (var (canonical, method) in new (EventModel, string)[]
            { (ModelDb.Event<Wellspring>(), "Bottle"), (ModelDb.Event<WuppyInTrouble>(), "Ignore") })
        {
            RunManager.Instance.CleanUp();
            var run = StartGoldRun();
            var player = run.Players[0];
            if (canonical is WuppyInTrouble)
                for (var i = 0; i < 8; i++) player.PlayerRng.Rewards.NextFloat();
            var vanilla = player.PlayerRng.Rewards.ToSerializable();
            var source = canonical.ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, source.Id);
            await source.BeginEvent(player, null, false);
            var state = RunCheckpoints.Require(run);
            var preview = new PotionRewards.Preview(state);
            var pool = PotionFactory.GetPotionOptions(player).ToArray();
            var offered = await SkipPotionOffer(() => (Task)AccessTools.Method(source.GetType(), method).Invoke(source, [])!);
            Assert(offered.CanonicalInstance == preview.PickUniform(pool) && RewardEntries.Find(offered) != null && !player.Potions.Any() &&
                state.Random.Position(RandomAddress.For("potion rarity", "generic", "uniform")) == 1 &&
                state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard")) == 0 &&
                vanilla.Equals(player.PlayerRng.Rewards.ToSerializable()),
                $"{source.Id.Entry}: a skipped potion offer commits uniform generic generation and preserves vanilla reward RNG");
            var first = RewardEntries.Find(offered);
            var next = PotionRewards.Draw(player, "generic", pool, uniform: true);
            Assert(preview.PickUniform(pool) == next.Model, "private event sequence advances on each offer");
            var actual = first + ":" + next.Entry + JsonSerializer.Serialize(state.Rewards);
            if (expected == null)
                expected = actual;
            else
                Assert(actual == expected, "Wuppy and Wellspring share potion identities, entry addresses and later progression despite unrelated vanilla rolls");
        }
    }
}
