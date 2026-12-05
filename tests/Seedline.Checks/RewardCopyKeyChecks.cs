using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static RunState StartRewardCopyRun(int copies, bool draft = false)
    {
        RunManager.Instance.CleanUp();
        List<ModifierModel> modifiers = (copies & 2) != 0 ? [ModelDb.Modifier<Hoarder>().ToMutable()] : [];
        if (draft) modifiers.Add(ModelDb.Modifier<Draft>().ToMutable());
        var run = RunState.CreateForNewRun([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)],
            ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            modifiers,
            GameMode.Standard, copies != 0, 7, "REWARDCOPYKEYS");
        RunManager.Instance.SetUpNewSingleplayer(run, true);
        LocalContext.NetId = RunManager.Instance.NetService.NetId;
        if ((copies & 1) != 0) run.Players[0].AddRelicInternal(ModelDb.Relic<BingBong>().ToMutable());
        run.PushRoom(new MerchantRoom());
        run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
        return run;
    }

    private static CardReward PrepareCopyReward(Player player, bool attacksOnly = false, int count = 3)
    {
        var options = attacksOnly
            ? CardCreationOptions.ForNonCombatWithUniformOdds([player.Character.CardPool], c => c.Type == CardType.Attack)
            : CardCreationOptions.ForNonCombatWithDefaultOdds([player.Character.CardPool]);
        var reward = new CardReward(options, count, player);
        reward.Populate();
        return reward;
    }

    private static async Task ClaimCopyReward(CardReward reward, CardModel card)
    {
        var selector = new TestCardSelector();
        selector.PrepareToSelectCardReward((_, _) => new CardRewardSelection { card = card });
        using (CardSelectorStack.SetTestSelector(selector)) await reward.SelectUnsynchronized();
    }

    private static async Task CheckRewardCopyKeys()
    {
        await CheckCopyOfferAlignment();
        foreach (var copies in new[] { 1, 2, 3 })
            foreach (var act in new[] { 0, 1, 2 })
            {
                string? expected = null;
                foreach (var reverse in new[] { false, true })
                {
                    var run = StartRewardCopyRun(copies);
                    var player = run.Players[0];
                    // Populate both offers first, as on an Orrery reward screen.
                    CardReward[] rewards = [PrepareCopyReward(player, count: 5), PrepareCopyReward(player)];
                    var picks = new[] { rewards[0].Cards.First(c => CardOffers.Info(c).Supplementary), rewards[1].Cards.First() };
                    var before = player.Deck.Cards.ToArray();
                    foreach (var index in reverse ? new[] { 1, 0 } : [0, 1])
                        await ClaimCopyReward(rewards[index], picks[index]);
                    var added = player.Deck.Cards.Except(before).ToArray();
                    Assert(added.Length == 2 * (1 + (copies & 1) + (copies & 2)) &&
                        added.All(c => CardOccurrences.Info(c).SourceKey),
                        $"copies={copies}: separate reward claims source-key originals and all immediate copies");
                    Assert(added.Select(c => CardOccurrences.Info(c).Address).Distinct().Count() == added.Length &&
                        added.Select(c => CardOccurrences.Info(c).Acquisition).Distinct().Count() == 2,
                        "reward claims retain distinct copy occurrences and separate acquisition batches");
                    var records = added.Select(c => $"{c.Id}/{CardOccurrences.Info(c).Address}/{CardOccurrences.Info(c).Key}")
                        .Order(StringComparer.Ordinal).ToArray();
                    run.CurrentActIndex = act;
                    var combat = CombatFixture.CreateActiveCombat(run);
                    var pcs = player.PlayerCombatState!;
                    string[] Order() => pcs.DrawPile.Cards.Select(c => $"{c.Id}/{CombatCards.Info(c).Address}").ToArray();
                    var opening = Order();
                    var keys = pcs.DrawPile.Cards.ToDictionary(c => CombatCards.Info(c).Address, c => CombatCards.Info(c).Key);
                    if (act < 2)
                        Assert(pcs.DrawPile.Cards.Where(c => added.Contains(c.DeckVersion!))
                            .All(c => CombatCards.Info(c).Key == CardOccurrences.Info(c.DeckVersion!).Key),
                            "reward originals and copies initialize combat keys from their source keys");
                    var selected = CombatCards.Info(CombatSelection.Select(pcs.DrawPile.Cards, 1, "exhaust").Single()).Address;
                    foreach (var card in pcs.DrawPile.Cards.ToArray())
                    {
                        card.RemoveFromCurrentPile();
                        pcs.DiscardPile.AddInternal(card);
                    }
                    await CardPileCmd.Shuffle(new ThrowingPlayerChoiceContext(), player);
                    var actual = JsonSerializer.Serialize(new
                    {
                        records,
                        opening,
                        selected,
                        keys = keys.OrderBy(p => p.Key, StringComparer.Ordinal),
                        reshuffle = Order(),
                        random = RandomJson(CombatStateScope.Require(combat).Random)
                    });
                    expected ??= actual;
                    Assert(actual == expected,
                        $"act {act + 1}, copies={copies}: reversed reward claims preserve combat keys, opening, selection and reshuffle");
                    RunManager.Instance.CleanUp();
                }
            }
        await CheckRewardCopyReturns();
        await CheckRewardCopySuspension();
        await CheckNonRewardCopyKeys();
        var bundleRun = StartRewardCopyRun(3);
        var bundlePlayer = bundleRun.Players[0];
        var beforeBundle = bundlePlayer.Deck.Cards.ToArray();
        var scrolls = ModelDb.Relic<ScrollBoxes>().ToMutable();
        bundlePlayer.AddRelicInternal(scrolls);
        await scrolls.AfterObtained();
        var bundle = bundlePlayer.Deck.Cards.Except(beforeBundle).ToArray();
        Assert(bundle.Length == 12 && bundle.All(c => CardOccurrences.Info(c).SourceKey) &&
            bundle.Select(c => CardOccurrences.Info(c).Acquisition).Distinct().Count() == 1,
            "reward bundles source-key each original and its triggered copies within one acquisition batch");
        RunManager.Instance.CleanUp();
    }

    private static async Task CheckRewardCopyReturns()
    {
        foreach (var toothReturn in new[] { false, true })
            foreach (var lateBingBong in new[] { false, true })
            {
                var run = StartRewardCopyRun(lateBingBong ? 0 : 3);
                var player = run.Players[0];
                var reward = PrepareCopyReward(player, true);
                var original = reward.Cards.First(c => c.IsUpgradable);
                await ClaimCopyReward(reward, original);
                var info = CardOccurrences.Info(original);
                if (lateBingBong) player.AddRelicInternal(ModelDb.Relic<BingBong>().ToMutable());
                if (toothReturn)
                {
                    var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
                    player.AddRelicInternal(tooth);
                    tooth.DebugAddCard(original.ToSerializable());
                }
                await CardPileCmd.RemoveFromDeck(original, false);
                if (toothReturn)
                {
                    var saved = player.Deck.Cards.ToDictionary(c => CardOccurrences.Info(c).Address, CardOccurrences.Info);
                    var snapshot = RunManager.Instance.ToSave(null);
                    var bytes = RunCheckpoints.Encode(snapshot);
                    RunManager.Instance.CleanUp();
                    var loaded = RunCheckpoints.Decode(System.Text.Encoding.UTF8.GetString(bytes), snapshot.SchemaVersion);
                    run = RunState.FromSerializable(loaded);
                    await RunManager.Instance.SetUpSavedSingleplayer(run, loaded);
                    player = run.Players[0];
                    Assert(player.Deck.Cards.All(c => saved[CardOccurrences.Info(c).Address] == CardOccurrences.Info(c)),
                        "reload retains reward originals and immediate copies with their source keys and acquisition batches");
                }
                else
                    Assert(CardOffers.Find(original) is { KeyAssigned: true },
                        "same-object Hopper recovery fixture retains reward metadata from its first acquisition");
                var before = player.Deck.Cards.ToArray();
                if (toothReturn) await player.Relics.OfType<PaelsTooth>().Single().AfterCombatEnd(null!);
                else
                {
                    // SwipePower restores run membership before offering the same physical card.
                    run.AddCard(original, player);
                    await new SpecialCardReward(original, player).SelectUnsynchronized();
                }
                var added = player.Deck.Cards.Except(before).ToArray();
                var restored = added.Single(c => CardOccurrences.Info(c).Address == info.Address);
                var copies = added.Where(c => c != restored).ToArray();
                Assert(CardOccurrences.Info(restored) == info && copies.Length == (lateBingBong ? 1 : 3) &&
                    copies.All(c => !CardOccurrences.Info(c).SourceKey && CardOccurrences.Info(c).Acquisition > info.Acquisition),
                    $"Tooth={toothReturn}, late Bing Bong={lateBingBong}: returning a reward preserves its key but not source eligibility for new copies");
                var keys = CombatShuffle.Keys(player.Deck.Cards, 0, false);
                Assert(copies.All(c => keys[c] != CardOccurrences.Info(c).Key),
                    "reward-return copies use acquisition-sequence combat keys");
                RunManager.Instance.CleanUp();
            }
    }

    private static Func<CardModel, Task>? rewardCopyHookProbe;

    private static IEnumerable<CodeInstruction> SuspendRewardCopyHooks(IEnumerable<CodeInstruction> instructions) =>
        RewardPatches.Replace(instructions, method => method.DeclaringType == typeof(Hook) && method.Name == nameof(Hook.AfterCardChangedPiles),
            AccessTools.Method(typeof(Checks), nameof(ObserveRewardCopyHooks)));

    private static async Task ObserveRewardCopyHooks(IRunState run, ICombatState? combat, CardModel card, PileType oldPile, AbstractModel? clonedBy)
    {
        if (rewardCopyHookProbe is { } probe) await probe(card);
        await Hook.AfterCardChangedPiles(run, combat, card, oldPile, clonedBy);
    }

    private static async Task CheckRewardCopySuspension()
    {
        var patch = new Harmony("Seedline.Checks.RewardCopyAwait");
        patch.Patch(RewardPatches.AsyncMethod(typeof(CardPileCmd), nameof(CardPileCmd.Add),
            [typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool)]),
            transpiler: new HarmonyMethod(typeof(Checks), nameof(SuspendRewardCopyHooks)));
        try
        {
            foreach (var fail in new[] { false, true })
            {
                var run = StartRewardCopyRun(3);
                var player = run.Players[0];
                var reward = PrepareCopyReward(player, true);
                var displayed = reward.Cards.First();
                var address = CardOccurrences.Info(displayed).Address;
                // Keep the offer unmodified so the deck-add hook must recreate the card.
                player.AddRelicInternal(ModelDb.Relic<MoltenEgg>().ToMutable(), silent: true);
                var gate = new TaskCompletionSource();
                var observed = false;
                rewardCopyHookProbe = async card =>
                {
                    if (CardOccurrences.Info(card).Address != address) return;
                    observed = true;
                    Assert(card != displayed && card.IsUpgraded,
                        "reward suspension fixture observes a modifier-recreated original");
                    await gate.Task;
                    var nested = run.CreateCard<Anger>(player);
                    var beforeNested = player.Deck.Cards.ToArray();
                    await CardPileCmd.Add(nested, PileType.Deck);
                    Assert(player.Deck.Cards.Except(beforeNested).All(c => !CardOccurrences.Info(c).SourceKey),
                        "nested non-source-keyed grants do not inherit reward eligibility");
                    if (fail) throw new InvalidOperationException("reward-copy suspension fixture");
                };
                var before = player.Deck.Cards.ToArray();
                var claim = ClaimCopyReward(reward, displayed);
                if (claim.IsCompleted) await claim;
                Assert(observed && !claim.IsCompleted, "reward claim suspends at the observed deck-add hook");
                gate.SetResult();
                try
                {
                    await claim;
                    Assert(!fail, "reward claim succeeds when the suspended hook succeeds");
                }
                catch (InvalidOperationException error) when (fail && error.Message == "reward-copy suspension fixture") { }
                var acquired = player.Deck.Cards.Except(before).ToArray();
                Assert(acquired.Count(c => CardOccurrences.Info(c).SourceKey) == (fail ? 1 : 4),
                    "only the reward original and successful immediate copies receive source keys across suspension");
                rewardCopyHookProbe = null;
                var original = acquired.Single(c => CardOccurrences.Info(c).Address == address);
                await CardPileCmd.RemoveFromDeck(original, false);
                run.AddCard(original, player);
                var beforeReturn = player.Deck.Cards.ToArray();
                await new SpecialCardReward(original, player).SelectUnsynchronized();
                var returnCopies = player.Deck.Cards.Except(beforeReturn).Where(c => c != original).ToArray();
                Assert(returnCopies.Length == 3 && returnCopies.All(c => !CardOccurrences.Info(c).SourceKey),
                    $"completed acquisition context does not source-key later return copies, fault={fail}");
                RunManager.Instance.CleanUp();
            }
        }
        finally
        {
            rewardCopyHookProbe = null;
            patch.UnpatchAll(patch.Id);
        }
    }

    private static async Task CheckNonRewardCopyKeys()
    {
        var run = StartRewardCopyRun(3);
        var player = run.Players[0];
        var before = player.Deck.Cards.ToArray();
        var direct = CardGeneration.Create(player, ModelDb.Card<Anger>(), RandomAddress.For("direct-copy fixture").Key);
        await CardPileCmd.Add(direct, PileType.Deck);
        var copies = player.Deck.Cards.Except(before).Where(c => c != direct).ToArray();
        Assert(CardOccurrences.Info(direct).SourceKey && copies.Length == 3 && copies.All(c => CardOccurrences.Info(c).SourceKey),
            "source-keyed direct additions source-key their initial triggered copies");
        var target = player.Deck.Cards.OfType<Bash>().First();
        before = player.Deck.Cards.ToArray();
        var transformed = (await CardCmd.TransformToRandom(target, player.PlayerRng.Transformations, CardPreviewStyle.None)).cardAdded;
        copies = player.Deck.Cards.Except(before).Where(c => c != transformed).ToArray();
        Assert(CardOccurrences.Info(transformed).SourceKey && copies.Length == 1 && copies.All(c => CardOccurrences.Info(c).SourceKey),
            "source-keyed transformations source-key their initial Bing Bong copies");
        before = player.Deck.Cards.ToArray();
        var fixedReplacement = run.CreateCard<Anger>(player);
        var fixedResult = (await CardCmd.Transform(player.Deck.Cards.OfType<StrikeIronclad>().First(), fixedReplacement,
            CardPreviewStyle.None))!.Value.cardAdded;
        var added = player.Deck.Cards.Except(before).ToArray();
        Assert(added.Length == 2 && added.Contains(fixedResult) && added.All(c => !CardOccurrences.Info(c).SourceKey),
            "fixed transformations and their Bing Bong copies remain acquisition-ordered");
        before = player.Deck.Cards.ToArray();
        await CardPileCmd.AddCurseToDeck<Injury>(player);
        added = player.Deck.Cards.Except(before).ToArray();
        Assert(added.Length == 4 && added.All(c => !CardOccurrences.Info(c).SourceKey),
            "fixed card grants and their immediate copies remain acquisition-ordered");
        before = player.Deck.Cards.ToArray();
        var mirror = ModelDb.Relic<DollysMirror>().ToMutable();
        player.AddRelicInternal(mirror);
        var selector = new TestCardSelector();
        selector.PrepareToSelect([direct]);
        using (CardSelectorStack.SetTestSelector(selector)) await mirror.AfterObtained();
        added = player.Deck.Cards.Except(before).ToArray();
        Assert(added.Length == 4 && added.All(c => !CardOccurrences.Info(c).SourceKey),
            "Dolly's Mirror copying a source-keyed card does not inherit eligibility, including its triggered copies");
        RunManager.Instance.CleanUp();
        foreach (var method in new[] { "Study", "TouchCore" })
        {
            run = StartRewardCopyRun(3);
            player = run.Players[0];
            var canonical = ModelDb.Event<InfestedAutomaton>();
            run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, canonical.Id);
            run.PushRoom(new EventRoom(canonical));
            RunManager.Instance.EventSynchronizer.BeginEvent(canonical);
            var source = RunManager.Instance.EventSynchronizer.GetLocalEvent();
            before = player.Deck.Cards.ToArray();
            await (Task)AccessTools.Method(typeof(InfestedAutomaton), method).Invoke(source, [])!;
            added = player.Deck.Cards.Except(before).ToArray();
            Assert(added.Length == 4 && added.All(c => !CardOccurrences.Info(c).SourceKey),
                $"Infested Automaton {method} and its immediate copies remain acquisition-ordered");
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckCopyOfferAlignment()
    {
        foreach (var copies in new[] { 1, 2, 3 })
            foreach (var draft in new[] { false, true })
            {
                string? expected = null;
                string[]? firstPicks = null;
                foreach (var pick in new[] { 0, 1 })
                {
                    var run = StartRewardCopyRun(copies, draft);
                    var player = run.Players[0];
                    var before = player.Deck.Cards.ToArray();
                    var selected = new List<CardModel>();
                    CardModel Choose(IEnumerable<CardModel> cards)
                    {
                        // Preserve ordinary shuffle eligibility while changing the chosen identity.
                        var eligible = cards.Where(c => CardOrder.CapturePermanent(c).Category > 4 &&
                            !c.Keywords.Contains(CardKeyword.Innate)).ToArray();
                        Assert(eligible.Length >= 2, "cross-run offer fixture has two ordinary, non-Innate choices");
                        selected.Add(eligible[pick]);
                        return eligible[pick];
                    }
                    if (draft)
                    {
                        var neow = ModelDb.Event<Neow>().ToMutable();
                        AccessTools.Property(typeof(EventModel), nameof(EventModel.Owner)).SetValue(neow, player);
                        var selector = new TestCardSelector();
                        selector.PrepareToSelectCardReward((options, _) => new CardRewardSelection { card = Choose(options.Select(o => o.Card)) });
                        using (CardSelectorStack.SetTestSelector(selector))
                            await run.Modifiers.OfType<Draft>().Single().GenerateNeowOption(neow)();
                    }
                    else
                    {
                        var reward = PrepareCopyReward(player);
                        await ClaimCopyReward(reward, Choose(reward.Cards));
                    }
                    var identities = selected.Select(c => c.Id.Entry).ToArray();
                    firstPicks ??= identities;
                    Assert(pick == 0 || identities.Zip(firstPicks).All(pair => pair.First != pair.Second),
                        "cross-run comparison chooses different identities from every corresponding offer");
                    var added = player.Deck.Cards.Except(before).ToArray();
                    Assert(added.Length == selected.Count * (1 + (copies & 1) + (copies & 2)) &&
                        added.Select(c => CardOccurrences.Info(c).Key).Distinct().Count() == added.Length &&
                        added.All(c => CardOccurrences.Info(c).SourceKey),
                        "offer originals and triggered copies have distinct source keys within each run");
                    var permanentKeys = added.Select(c => CardOccurrences.Info(c).Key).Order(StringComparer.Ordinal).ToArray();
                    var combat = CombatFixture.CreateActiveCombat(run);
                    var pcs = player.PlayerCombatState!;
                    string[] Keys() => pcs.DrawPile.Cards.Select(c => CombatCards.Info(c).Key).ToArray();
                    var opening = Keys();
                    foreach (var card in pcs.DrawPile.Cards.ToArray())
                    {
                        card.RemoveFromCurrentPile();
                        pcs.DiscardPile.AddInternal(card);
                    }
                    await CardPileCmd.Shuffle(new ThrowingPlayerChoiceContext(), player);
                    var actual = JsonSerializer.Serialize(new { permanentKeys, opening, reshuffle = Keys(), random = RandomJson(CombatStateScope.Require(combat).Random) });
                    expected ??= actual;
                    Assert(actual == expected,
                        $"copies={copies}, Draft={draft}: different choices from corresponding offers align original/copy keys and shuffle positions");
                    RunManager.Instance.CleanUp();
                }
            }
    }
}
