using System.Text;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static (RunState Run, MerchantInventory Shop) StartShopKeyRun(int copies)
    {
        RunManager.Instance.CleanUp();
        var run = RunState.CreateForNewRun([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)],
            ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            (copies & 2) != 0 ? [ModelDb.Modifier<Hoarder>().ToMutable()] : [],
            GameMode.Standard, copies != 0, 7, "SHOPORDERPROBE");
        RunManager.Instance.SetUpNewSingleplayer(run, true);
        LocalContext.NetId = RunManager.Instance.NetService.NetId;
        var player = run.Players[0];
        if ((copies & 1) != 0) player.AddRelicInternal(ModelDb.Relic<BingBong>().ToMutable());
        run.PushRoom(new MerchantRoom());
        run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
        return (run, MerchantInventory.CreateForNormalMerchant(player));
    }

    private static async Task CheckShopCardKeys()
    {
        foreach (var copies in new[] { 0, 1, 2, 3 })
            foreach (var courier in new[] { false, true })
                foreach (var act in new[] { 0, 1, 2 })
                {
                    string? expected = null;
                    foreach (var reverse in new[] { false, true })
                    {
                        var (run, shop) = StartShopKeyRun(copies);
                        var player = run.Players[0];
                        MerchantCardEntry[] entries = [shop.CharacterCardEntries[0], shop.ColorlessCardEntries[0]];
                        if (courier)
                        {
                            player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
                            foreach (var entry in entries)
                                Assert(await entry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "prepare matching Courier entries");
                        }
                        var bought = new List<CardModel>();
                        foreach (var entry in reverse ? entries.Reverse() : entries)
                        {
                            var address = CardOccurrences.Info(entry.CreationResult!.Card).Address;
                            var before = player.Deck.Cards.ToArray();
                            Assert(await entry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "shop key fixture purchase succeeds");
                            var added = player.Deck.Cards.Except(before).ToArray();
                            var count = 1 + (copies & 1) + (copies & 2);
                            Assert(added.Length == count && added.All(c => CardOccurrences.Info(c) is { SourceKey: true } info && info.Key == info.Address) &&
                                added.Select(c => CardOccurrences.Info(c).Acquisition).Distinct().Count() == 1 &&
                                added.Count(c => CardOccurrences.Info(c).Address == address) == 1,
                                $"copies={copies}: purchase and immediate copies retain distinct source keys in one acquisition batch");
                            bought.AddRange(added);
                        }
                        Assert(bought.Select(c => CardOccurrences.Info(c).Key).Distinct().Count() == bought.Count,
                            "shop originals and copies never share a source key");
                        // A singleton must keep its key even when other purchases are absent.
                        foreach (var card in bought)
                            Assert(CombatShuffle.Keys([card], 0, false)[card] == CardOccurrences.Info(card).Key,
                                "buying another card cannot shift an existing purchase's source key");

                        var stock = shop.CardEntries.Where(e => e.IsStocked).Select(e => new
                        {
                            entry = RewardEntries.Find(e.CreationResult!.Card),
                            e.Cost
                        }).ToArray();
                        var supplies = JsonSerializer.Serialize(RunCheckpoints.Require(run).Rewards);
                        run.CurrentActIndex = act;
                        var vanilla = run.Rng.Shuffle.ToSerializable();
                        var combat = CombatFixture.CreateActiveCombat(run);
                        var scope = CombatStateScope.Require(combat);
                        var pcs = player.PlayerCombatState!;
                        string[] Order() => pcs.DrawPile.Cards.Select(c => $"{c.Id}/{CombatCards.Info(c).Address}").ToArray();
                        var opening = Order();
                        var keys = pcs.DrawPile.Cards.ToDictionary(c => CombatCards.Info(c).Address, c => CombatCards.Info(c).Key);
                        if (act < 2)
                            Assert(pcs.DrawPile.Cards.Where(c => bought.Contains(c.DeckVersion!))
                                .All(c => CombatCards.Info(c).Key == CardOccurrences.Info(c.DeckVersion!).Key),
                                "shop originals and copies initialize combat selection from their source keys");
                        var selected = CombatCards.Info(CombatSelection.Select(pcs.DrawPile.Cards, 1, "exhaust").Single()).Address;
                        foreach (var card in pcs.DrawPile.Cards.ToArray())
                        {
                            card.RemoveFromCurrentPile();
                            pcs.DiscardPile.AddInternal(card);
                        }
                        await CardPileCmd.Shuffle(new ThrowingPlayerChoiceContext(), player);
                        Assert(pcs.DrawPile.Cards.All(c => CombatCards.Info(c).Key == keys[CombatCards.Info(c).Address]) &&
                            vanilla.Equals(run.Rng.Shuffle.ToSerializable()), "shop reshuffles preserve selection keys and vanilla RNG");
                        var actual = JsonSerializer.Serialize(new
                        {
                            stock,
                            supplies,
                            opening,
                            keys = keys.OrderBy(p => p.Key, StringComparer.Ordinal),
                            selected,
                            reshuffle = Order(),
                            random = RandomJson(scope.Random)
                        });
                        expected ??= actual;
                        Assert(actual == expected,
                            $"act {act + 1}, copies={copies}, Courier={courier}: reversed purchases preserve stock, opening, selection and reshuffle results");
                        RunManager.Instance.CleanUp();
                    }
                }
        await CheckShopCopyLifetime();
        await CheckShopCopyInterleaving();
        await CheckParasolCardKeys();
    }

    private static async Task CheckShopCopyLifetime()
    {
        var (run, shop) = StartShopKeyRun(3);
        var player = run.Players[0];
        var entry = shop.CharacterCardEntries.First(e => e.CreationResult!.Card.Type == CardType.Attack && e.CreationResult.Card.IsUpgradable);
        var displayed = entry.CreationResult!.Card;
        var info = CardOccurrences.Info(displayed);
        // Add the egg after stock generation without refreshing the display, so deck addition really clones it.
        player.AddRelicInternal(ModelDb.Relic<MoltenEgg>().ToMutable());
        var before = player.Deck.Cards.ToArray();
        Assert(await entry.OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "egg-modified shop purchase succeeds");
        var added = player.Deck.Cards.Except(before).ToArray();
        var original = added.Single(c => CardOccurrences.Info(c).Address == info.Address);
        Assert(original != displayed && original.IsUpgraded && !displayed.IsUpgraded && added.Length == 4 &&
            added.All(c => c.IsUpgraded && CardOccurrences.Info(c).SourceKey),
            "deck-add cloning retains the purchased occurrence and source-keys both Hoarder and Bing Bong copies");
        var acquired = added.ToDictionary(c => CardOccurrences.Info(c).Address, CardOccurrences.Info);
        var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
        player.AddRelicInternal(tooth);
        tooth.DebugAddCard(original.ToSerializable());
        await CardPileCmd.RemoveFromDeck(original, false);
        // Direct removal is reachable outside merchant removal, which Hoarder forbids.
        var removed = added.First(c => c != original);
        await CardPileCmd.RemoveFromDeck(removed, false);
        var removedAddress = CardOccurrences.Info(removed).Address;
        var snapshot = RunManager.Instance.ToSave(null);
        var bytes = RunCheckpoints.Encode(snapshot);
        RunManager.Instance.CleanUp();
        var loaded = RunCheckpoints.Decode(Encoding.UTF8.GetString(bytes), snapshot.SchemaVersion);
        run = RunState.FromSerializable(loaded);
        await RunManager.Instance.SetUpSavedSingleplayer(run, loaded);
        player = run.Players[0];
        before = player.Deck.Cards.ToArray();
        await player.Relics.OfType<PaelsTooth>().Single().AfterCombatEnd(null!);
        var returned = player.Deck.Cards.Except(before).ToArray();
        var copies = returned.Where(c => CardOccurrences.Info(c).Address != info.Address).ToArray();
        var expectedAddresses = new[] { ("BING_BONG", 1), ("HOARDER", 2) }.SelectMany(p => Enumerable.Range(0, p.Item2)
            .Select(i => RandomAddress.For("card copy", p.Item1).With(info.Address).At(1).At(i).Key));
        Assert(returned.Length == 4 && CardOccurrences.Info(returned.Single(c => CardOccurrences.Info(c).Address == info.Address)) == acquired[info.Address] &&
            copies.All(c => !CardOccurrences.Info(c).SourceKey) &&
            copies.Select(c => CardOccurrences.Info(c).Address).Order().SequenceEqual(expectedAddresses.Order()) &&
            copies.Select(c => CardOccurrences.Info(c).Acquisition).Distinct().Count() == 1 &&
            copies.All(c => CardOccurrences.Info(c).Acquisition > acquired[info.Address].Acquisition),
            "after reload, Tooth preserves the purchased original but its later copies use the return batch, not shop source keys");
        var retained = CardModel.FromSerializable(JsonSerializer.Deserialize(RunCheckpoints.Require(run).Cards.Removed[removedAddress],
            MegaCrit.Sts2.Core.Saves.JsonSerializationUtility.GetTypeInfo<MegaCrit.Sts2.Core.Saves.Runs.SerializableCard>())!);
        Assert(CardOccurrences.Info(retained) == acquired[removedAddress] &&
            player.Deck.Cards.Where(c => acquired.ContainsKey(CardOccurrences.Info(c).Address))
                .All(c => CardOccurrences.Info(c) == acquired[CardOccurrences.Info(c).Address]),
            "save/load preserves source keys on surviving and retained removed purchase occurrences");
        CombatFixture.CreateActiveCombat(run);
        var combatCards = player.PlayerCombatState!.DrawPile.Cards;
        var expectedKeys = copies.OrderBy(c => c, CardOrder.Permanent).Select((c, i) =>
            (Address: CardOccurrences.Info(c).Address, Key: RandomAddress.For("shuffle key", "second").At(i).Key)).ToDictionary(p => p.Address, p => p.Key);
        Assert(combatCards.Where(c => expectedKeys.ContainsKey(CombatCards.Info(c).Address))
            .All(c => CombatCards.Info(c).Key == expectedKeys[CombatCards.Info(c).Address]),
            "retained removed shop copies consume no acquisition-order sequence positions");
        RunManager.Instance.CleanUp();
    }

    private static async Task CheckShopCopyInterleaving()
    {
        string? expected = null;
        foreach (var mirrorFirst in new[] { false, true })
        {
            var (run, shop) = StartShopKeyRun(3);
            var player = run.Players[0];
            var target = player.Deck.Cards.OfType<Bash>().First();
            async Task Mirror()
            {
                var mirror = ModelDb.Relic<DollysMirror>().ToMutable();
                player.AddRelicInternal(mirror);
                var selector = new TestCardSelector();
                selector.PrepareToSelect([target]);
                using (CardSelectorStack.SetTestSelector(selector)) await mirror.AfterObtained();
            }
            if (mirrorFirst) await Mirror();
            Assert(await shop.CharacterCardEntries[0].OnTryPurchaseUnsynchronized(shop, ignoreCost: true), "interleaved shop purchase succeeds");
            if (!mirrorFirst) await Mirror();
            var ordinary = player.Deck.Cards.Where(c => !CardOccurrences.Info(c).SourceKey).ToArray();
            Assert(ordinary.Length > 0 && ordinary.All(c => c.Id == target.Id),
                "Mirror and its triggered copies remain outside the purchase-only exception");
            var keys = CombatShuffle.Keys(player.Deck.Cards, 0, false);
            var actual = string.Join('|', ordinary.Select(c => $"{CardOccurrences.Info(c).Address}/{keys[c]}").Order(StringComparer.Ordinal));
            expected ??= actual;
            Assert(actual == expected, "shop purchases and their copies do not shift interleaved Mirror acquisition-order keys");
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckParasolCardKeys()
    {
        var (run, shop) = StartShopKeyRun(3);
        var player = run.Players[0];
        var before = player.Deck.Cards.ToArray();
        var offered = shop.CardEntries.Select(e => CardOccurrences.Info(e.CreationResult!.Card).Address).ToHashSet();
        // Isolate Parasol's ordinary card purchases from unrelated relic rewards and removal choices.
        shop = new MerchantInventory(player, shop.CharacterCardEntries.ToList(), shop.ColorlessCardEntries.ToList(), [], [], null, []);
        var parasol = ModelDb.Relic<LordsParasol>().ToMutable();
        player.AddRelicInternal(parasol);
        await (Task)AccessTools.Method(typeof(LordsParasol), "PurchaseEverything").Invoke(parasol, [shop])!;
        var added = player.Deck.Cards.Except(before).ToArray();
        Assert(added.Length == offered.Count * 4 && added.All(c => CardOccurrences.Info(c).SourceKey) &&
            offered.IsSubsetOf(added.Select(c => CardOccurrences.Info(c).Address)),
            "Lord's Parasol uses the same purchase-scoped keys for all shop cards and their immediate copies");
        var extra = run.CreateCard<Anger>(player);
        before = player.Deck.Cards.ToArray();
        await CardPileCmd.Add(extra, PileType.Deck);
        Assert(player.Deck.Cards.Except(before).All(c => !CardOccurrences.Info(c).SourceKey),
            "purchase context does not leak into a later unrelated grant");
        RunManager.Instance.CleanUp();
    }
}
