using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Test;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckShopPolicies()
    {
        await CheckCombinedCharacterShopPools();
        await CheckShopCardKeys();
        string? expected = null;
        foreach (var potionFirst in new[] { false, true })
        {
            RunManager.Instance.CleanUp();
            var run = StartGoldRun();
            var player = run.Players[0];
            run.PushRoom(new MerchantRoom());
            run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
            var vanilla = player.PlayerRng.Shops.ToSerializable();
            var shop = MerchantInventory.CreateForNormalMerchant(player);
            Assert(shop.CardEntries.All(e => CardOccurrences.Info(e.CreationResult!.Card).SourceKey),
                "initial shop cards use generation-entry combat keys");
            var state = RunCheckpoints.Require(run);
            var entries = shop.AllEntries.ToArray();
            var costs = entries.Select(e => e.Cost).ToArray();
            player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
            Assert(entries.Select(e => e.Cost).SequenceEqual(costs.Select(c => (int)(c * 0.8m))),
                "Courier applies its live discount to every shop entry without rerolling prices");
            player.AddRelicInternal(ModelDb.Relic<MembershipCard>().ToMutable());
            Assert(entries.Select(e => e.Cost).SequenceEqual(costs.Select(c => (int)(c * 0.4m))),
                "Membership and Courier discounts compose before integer truncation");

            var attacks = shop.CharacterCardEntries.Where(e => e.CreationResult!.Card.Type == CardType.Attack).ToArray();
            var addresses = attacks.Select(e => RewardEntries.Find(e.CreationResult!.Card)).ToArray();
            player.AddRelicInternal(ModelDb.Relic<MoltenEgg>().ToMutable());
            foreach (var entry in attacks) entry.OnMerchantInventoryUpdated();
            Assert(attacks.All(e => e.CreationResult!.Card.IsUpgraded) &&
                attacks.Select(e => RewardEntries.Find(e.CreationResult!.Card)).SequenceEqual(addresses),
                "merchant modifier updates upgrade displayed attacks without replacing their price addresses");

            var cardEntry = shop.CharacterCardEntries.Single(e => e.IsOnSale);
            var original = cardEntry.CreationResult!.Card;
            var originalColorless = shop.ColorlessCardEntries[0].CreationResult!.Card;
            var potionEntry = shop.PotionEntries[0];
            var originalPotion = potionEntry.Model!;
            if (potionFirst)
                Assert(await potionEntry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "Courier potion purchase succeeds");
            Assert(await cardEntry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "Courier sale-card purchase succeeds");
            var rolled = LastDecisionRecord("shop-card")["data"]!;
            Assert((string?)rolled["source"] == "Courier" && rolled["roll"] != null && (string?)rolled["after"] == "1",
                "rolled Courier restocks identify their rarity consumption");
            if (!potionFirst)
                Assert(await potionEntry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "Courier potion purchase succeeds");
            var rarityPositions = Enum.GetValues<CardType>().Select(t => state.Random.Position(RandomAddress.For("Courier card rarity", t.ToString()))).ToArray();
            Assert(await shop.ColorlessCardEntries[0].OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "Courier colorless purchase succeeds");
            var fixedCard = LastDecisionRecord("shop-card")["data"]!;
            Assert(fixedCard["requested"] != null && fixedCard["roll"] == null && fixedCard["after"] == null,
                "fixed Courier rarity has no consumed rarity roll");
            var restocked = cardEntry.CreationResult!.Card;
            Assert(shop.CardEntries.All(e => CardOccurrences.Info(e.CreationResult!.Card).SourceKey),
                "character and colorless Courier restocks use generation-entry combat keys");
            foreach (var act in new[] { 0, 1 })
            {
                var keys = CombatShuffle.Keys([originalColorless, original], act, false);
                Assert(keys[original] == CardOccurrences.Info(original).Address &&
                    keys[originalColorless] == CardOccurrences.Info(originalColorless).Address,
                    $"act {act + 1}: purchased shop cards retain their generation-entry combat keys");
            }
            Assert(player.Deck.Cards.Any(c => c.Id == original.Id) && player.Potions.Contains(originalPotion) &&
                restocked.Type == original.Type && !cardEntry.IsOnSale && restocked.Id != original.Id &&
                shop.ColorlessCardEntries[0].CreationResult!.Card.Rarity == originalColorless.Rarity,
                "actual purchases acquire items, clear the sale and preserve restock type or fixed rarity");
            Assert(shop.CardEntries.Select(e => e.CreationResult!.Card.Id).Distinct().Count() == 7 &&
                state.Random.Position(RandomAddress.For("Courier card rarity", original.Type.ToString())) == 1 &&
                Enum.GetValues<CardType>().Select(t => state.Random.Position(RandomAddress.For("Courier card rarity", t.ToString()))).SequenceEqual(rarityPositions),
                "Courier card restocks exclude displayed identities and fixed-rarity cards consume no rarity roll");

            AccessTools.Method(typeof(MerchantRelicEntry), "RestockAfterPurchase").Invoke(shop.RelicEntries[2], [shop]);
            Assert(state.Random.Position(RandomAddress.For("relic rarity", "Courier")) == 1 &&
                state.Random.Position(RandomAddress.For("relic rarity", "shop")) == 2 &&
                state.Random.Position(RandomAddress.For("relic rarity", "generic")) == 0 &&
                shop.RelicEntries[2].Model!.Rarity != RelicRarity.Shop &&
                state.Random.Position(RandomAddress.For("shop")) == 1,
                "Courier restocks the Shop slot with ordinary relic rarity without advancing initial-shop or generic sequences");
            Assert(vanilla.Equals(player.PlayerRng.Shops.ToSerializable()), "shop generation, modifiers, purchases and restocks preserve vanilla shop RNG");
            var actual = string.Join("|", shop.CardEntries.Select(e => RewardEntries.Find(e.CreationResult!.Card) + ":" + e.Cost)) +
                RewardEntries.Find(potionEntry.Model!) + ":" + potionEntry.Cost +
                JsonSerializer.Serialize(state.Rewards.Supplies.OrderBy(p => p.Key, StringComparer.Ordinal));
            if (expected == null) expected = actual;
            else Assert(actual == expected, "interleaving Courier card and potion purchases preserves identities, addresses, prices and remaining supplies");
        }

        foreach (var gold in new[] { 199, 200 })
        {
            RunManager.Instance.CleanUp();
            var store = new MockGodotFileIo("wongos");
            var profile = new ProgressSaveManager(1, store, new MigrationManager(store));
            var startingPoints = gold == 199 ? 1967 : 1968;
            profile.Progress.WongoPoints = startingPoints;
            var run = StartGoldRun(unlocks: profile.GenerateUnlockState());
            var player = run.Players[0];
            player.Gold = gold;
            RelicRewards.Initialize(player);
            var state = RunCheckpoints.Require(run);
            var before = JsonSerializer.Serialize(state.Rewards);
            var pool = RelicRewards.Pool(player).ToDictionary(r => r.Id.Entry, StringComparer.Ordinal);
            bool Eligible(SupplyEntry entry) => pool[entry.Identity].IsAllowedInShops && pool[entry.Identity].IsAllowed(run);
            var rareSupply = state.Rewards.Supply(RelicRewards.Address("shop", RelicRarity.Rare));
            var expectedFeatured = rareSupply.Positions.Select(p => p.Entry!).First(Eligible);
            var source = ModelDb.Event<WelcomeToWongos>().ToMutable();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, source.Id);
            await source.BeginEvent(player, null, false);
            var featured = (RelicModel)AccessTools.Property(typeof(WelcomeToWongos), "FeaturedItem").GetValue(source)!;
            if (gold == 199)
                Assert(JsonSerializer.Serialize(state.Rewards) == before, "unaffordable Wongos featured stock consumes no relic entry or marker");
            else
                Assert(featured.Rarity == RelicRarity.Rare && featured.IsAllowedInShops &&
                    RewardEntries.Find(featured) == null && EventRelicDraws.Entry(source, 0, featured) == expectedFeatured && rareSupply.Positions.All(p => p.Entry != null) &&
                    state.Rewards.RetiredRelics.Contains(featured.Id.Entry),
                    "affordable Wongos featured Rare removes the first eligible shop entry without a marker when offered");
            var commonSupply = state.Rewards.Supply(RelicRewards.Address("generic", RelicRarity.Common));
            var common = commonSupply.Positions.Select(p => p.Entry!).First(Eligible);
            await (Task)AccessTools.Method(typeof(WelcomeToWongos), "BuyBargainBin").Invoke(source, [])!;
            Assert(player.Gold == gold - 100 && player.Relics.Any(r => r.Id.Entry == common.Identity) &&
                commonSupply.Positions.All(p => p.Entry != null && p.Entry.Identity != common.Identity) &&
                state.Random.Position(RandomAddress.For("relic rarity", "generic")) == 0 &&
                state.Random.Position(RandomAddress.For("relic rarity", "shop")) == 0,
                "Wongos Common purchase removes the first eligible generic entry without a marker or rarity roll");
            Assert(player.Relics.Any(r => r is WongoCustomerAppreciationBadge) == (startingPoints + 32 == 2000) &&
                player.ExtraFields.WongoPoints == 32, "Bargain Bin awards the badge at 2000 and records only the 32 points earned");
            var snapshot = RunManager.Instance.ToSave(null);
            var loaded = RunCheckpoints.Decode(System.Text.Encoding.UTF8.GetString(RunCheckpoints.Encode(snapshot)), snapshot.SchemaVersion);
            profile.UpdateWithRunData(loaded, victory: false);
            Assert(profile.Progress.WongoPoints == startingPoints + 32, "run completion credits just the saved purchase points to the profile");
        }
        RunManager.Instance.CleanUp();
    }

    private static async Task CheckCombinedCharacterShopPools()
    {
        string? expected = null;
        foreach (var reverse in new[] { false, true })
        {
            RunManager.Instance.CleanUp();
            CharacterModel[] characters = [ModelDb.Character<Ironclad>(), ModelDb.Character<Silent>(), ModelDb.Character<Defect>()];
            var modifiers = characters.Select(c =>
            {
                var modifier = (CharacterCards)ModelDb.Modifier<CharacterCards>().ToMutable();
                modifier.CharacterModel = c.Id;
                return modifier;
            }).ToArray();
            var run = RunState.CreateForNewRun([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)],
                ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(), reverse ? modifiers.Reverse().ToArray() : modifiers,
                GameMode.Standard, true, 7, "COMBINEDCHARACTERSHOP");
            RunManager.Instance.SetUpNewSingleplayer(run, true);
            LocalContext.NetId = RunManager.Instance.NetService.NetId;
            var player = run.Players[0];
            run.PushRoom(new MerchantRoom());
            run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
            var state = RunCheckpoints.Require(run);
            var shop = MerchantInventory.CreateForNormalMerchant(player);
            var characterPool = characters.SelectMany(c => c.CardPool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)).Distinct().ToArray();
            var colorlessPool = ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint).ToArray();
            var displayed = new HashSet<ModelId>();
            foreach (var entry in shop.CardEntries)
            {
                var card = entry.CreationResult!.Card;
                var character = shop.CharacterCardEntries.Contains(entry);
                var eligible = (character ? characterPool : colorlessPool).Where(c => c.Rarity == card.Rarity &&
                    (!character || c.Type == card.Type) && c.IsAllowedInRun(run) && !displayed.Contains(c.Id))
                    .OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToArray();
                var identity = eligible[AddressRandom.IntInclusive(state.Seed,
                    RandomAddress.For("shop card identity").With(RewardEntries.Find(card)!.Address), 0, eligible.Length - 1)];
                Assert(card.Id == identity.Id, "initial shop uses the union of all character pools without duplicating the player's pool or changing colorless slots");
                displayed.Add(card.Id);
            }
            player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
            var predicted = state.Rewards.Copy();
            foreach (var entry in shop.CardEntries.ToArray())
            {
                displayed = shop.CardEntries.Select(e => e.CreationResult!.Card.Id).ToHashSet();
                var character = shop.CharacterCardEntries.Contains(entry);
                Assert(await entry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "combined Character Cards Courier purchase succeeds");
                var card = entry.CreationResult!.Card;
                var pool = (character ? characterPool : colorlessPool).Where(c => c.Rarity == card.Rarity && (!character || c.Type == card.Type)).ToArray();
                var supply = RandomAddress.For("Courier card identity", character ? card.Type.ToString() : "colorless", card.Rarity.ToString());
                var predictedEntry = predicted.Draw(state.Seed, supply, pool.Select(c => c.Id.Entry),
                    pool.Where(c => c.IsAllowedInRun(run) && !displayed.Contains(c.Id)).Select(c => c.Id.Entry));
                Assert(RewardEntries.Find(card) == predictedEntry,
                    "Courier uses the full combined character supply and unchanged colorless supply with displayed-card exclusions");
            }
            var actual = string.Join('|', shop.CardEntries.Select(e => $"{e.CreationResult!.Card.Id}/{RewardEntries.Find(e.CreationResult.Card)}/{e.Cost}"));
            expected ??= actual;
            Assert(actual == expected, "reversing Character Cards modifiers preserves shop/Courier results, addresses and prices");
            RunManager.Instance.CleanUp();
        }
    }
}
