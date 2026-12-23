using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    private static void CheckPileRoutingCoverage()
    {
        var selectors = typeof(CardSelectCmd).GetMethods().Where(m => m.Name == nameof(CardSelectCmd.FromCombatPile)).ToArray();
        var forwarder = RewardPatches.AsyncMethod(selectors.Single(m => m.GetParameters().Length == 4));
        var callers = RewardMaterialization.CallersOf(selectors).Where(m => m != forwarder &&
            PatchProcessor.GetOriginalInstructions(m).Any(c => selectors.Any(s => c.Calls(s)))).ToHashSet();
        foreach (var (source, operation) in CombatRouting.SourceContext.Operations)
        {
            var model = source.DeclaringType!;
            var expected = model.Name switch
            {
                nameof(Cleanse) => "exhaust",
                nameof(Charge) or nameof(Seance) => "transformation",
                nameof(CosmicIndifference) or nameof(Headbutt) or nameof(WahKi) => "choice:" + ModelDb.GetId(model).Entry,
                _ => "retrieval"
            };
            var patches = Harmony.GetPatchInfo(source);
            Assert(callers.Remove(RewardPatches.AsyncMethod((MethodInfo)source)) && operation == expected &&
                patches?.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(CombatRouting.SourceContext)) == true &&
                patches.Finalizers.Any(p => p.PatchMethod.DeclaringType == typeof(CombatRouting.SourceContext)),
                $"{model.Name}.{source.Name} scopes combat pile routing to {expected}");
        }
        Assert(callers.Count == 0, $"uncovered combat pile callers: {string.Join(", ", callers.Select(m => m.DeclaringType))}");
    }

    private static async Task CheckCombatRouting()
    {
        CheckPileRoutingCoverage();
        string? expected = null;
        for (var branch = 0; branch < 2; branch++)
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            foreach (var model in new CardModel[] { ModelDb.Card<GeneticAlgorithm>(), ModelDb.Card<TheScythe>(), ModelDb.Card<ShowOff>() })
                for (var i = 0; i < 2; i++)
                    await CardPileCmd.Add(run.CreateCard(model, player), PileType.Deck);
            foreach (var defend in player.Deck.Cards.OfType<DefendIronclad>().Take(2))
                CardCmd.Enchant<Goopy>(defend, 1);
            var combat = CombatFixture.CreateActiveCombat(run);
            var pcs = player.PlayerCombatState!;
            var scope = CombatStateScope.Require(combat);
            var strikes = pcs.DrawPile.Cards.OfType<StrikeIronclad>().Cast<CardModel>().ToArray();
            var protectedGroups = pcs.DrawPile.Cards.Where(c => c is GeneticAlgorithm or TheScythe or ShowOff || c.Enchantment is Goopy).GroupBy(c => c.Id).ToArray();
            Assert(protectedGroups.Length == 4, "combat copies retain all four protected deck-link cases");
            foreach (var copies in protectedGroups)
            {
                var pair = copies.ToArray();
                Assert(pair.Length == 2 && CardOrder.CombatEquivalent(pair[0], pair[1]) && !CombatRouting.Equivalent(pair[0], pair[1]),
                    $"{copies.Key}: otherwise equal cards with distinct protected deck links stay separate");
            }
            Assert(CombatRouting.Equivalent(strikes[0], strikes[1]), "ordinary duplicate deck links permit routing");
            foreach (var card in strikes)
            {
                card.RemoveFromCurrentPile();
                pcs.Hand.AddInternal(card);
            }
            var context = new ThrowingPlayerChoiceContext();
            var selector = new TestCardSelector();
            using (CardSelectorStack.SetTestSelector(selector))
            {
                var pending = selector.SetupForAsyncCardSelection();
                var task = CardSelectCmd.FromHand(context, player, new(CardSelectorPrefs.DiscardSelectionPrompt, 0, 1), null,
                    ModelDb.Card<Prepared>());
                Assert(!task.IsCompleted && scope.Selection.Clocks.Count == 0, "opening a combat choice leaves routing clocks untouched");
                pending.SetResult([]);
                await task;
                Assert(scope.Selection.Clocks.Count == 0, "cancelling a combat choice leaves routing clocks untouched");
                var only = (await CardSelectCmd.FromHand(context, player, new(CardSelectorPrefs.ExhaustSelectionPrompt, 1),
                    c => c == strikes[0], ModelDb.Card<Purity>())).Single();
                Assert(only == strikes[0] && scope.Selection.Clocks.Count == 1,
                    "automatic hand selection excludes filtered-out equivalent copies from routing");
                var clicked = strikes[branch == 0 ? 0 : 3];
                var entries = strikes.ToDictionary(c => CombatCards.Info(c).Key, HandEntries.Info);
                selector.PrepareToSelect([clicked]);
                var handBefore = pcs.Hand.Cards.ToArray();
                var chosen = (await CardSelectCmd.FromHandForDiscard(context, player,
                    new(CardSelectorPrefs.DiscardSelectionPrompt, 1), null, ModelDb.Card<Prepared>())).Single();
                Assert(ReferenceEquals(chosen, clicked) && pcs.Hand.Cards.SequenceEqual(handBefore),
                    "combat routing preserves the clicked physical model and hand positions");
                Assert(strikes.All(c => ReferenceEquals(HandEntries.Info(c), entries[CombatCards.Info(c).Key]) &&
                    CardOccurrences.Info(c).Address == CombatCards.Info(c).Address &&
                    CardOccurrences.Info(c.DeckVersion!).Address == CombatCards.Info(c).Address),
                    "actual combat choice transfers Oil entries, shuffle metadata and permanent deck links together");
                var actual = CombatCards.Info(chosen).Key + JsonSerializer.Serialize(scope.Selection);
                expected ??= actual;
                Assert(actual == expected, "equivalent duplicate clicks select the same logical occurrence and routing state");
                var discardScope = scope.For("combat routing", "discard", clicked.Id.Entry);
                Assert(scope.Selection.Get(scope.Seed, discardScope, CombatCards.Info(clicked).Key).Renewals == 1,
                    "a committed selection renews its logical clock exactly once");

                var unroutedHand = pcs.Hand.Cards.ToArray();
                var unroutedKeys = unroutedHand.Select(c => CombatCards.Info(c).Key).ToArray();
                var routingBefore = JsonSerializer.Serialize(scope.Selection);
                selector.PrepareToSelect([unroutedHand[^1]]);
                var unrouted = (await CardSelectCmd.FromHand(context, player,
                    new(CardSelectorPrefs.DiscardSelectionPrompt, 1), null, null!)).Single();
                Assert(unrouted == unroutedHand[^1] && pcs.Hand.Cards.SequenceEqual(unroutedHand) &&
                    unroutedHand.Select(c => CombatCards.Info(c).Key).SequenceEqual(unroutedKeys) &&
                    JsonSerializer.Serialize(scope.Selection) == routingBefore,
                    "source-less hand selection preserves the clicked copy, hand order, logical keys and routing clocks");

                var eligible = pcs.Hand.Cards.ToArray();
                var exhaustScope = scope.For("combat routing", "exhaust", clicked.Id.Entry);
                var logicalPicks = scope.Selection.Copy().Select(scope.Seed, exhaustScope,
                    eligible.Select(c => CombatCards.Info(c).Key), 2);
                selector.PrepareToSelect([eligible[^1], eligible[0]]);
                var picked = (await CardSelectCmd.FromHand(context, player,
                    new(CardSelectorPrefs.ExhaustSelectionPrompt, 2), null, ModelDb.Card<Purity>())).ToArray();
                Assert(picked.SequenceEqual(new[] { eligible[^1], eligible[0] }) &&
                    CombatCards.Info(eligible[0]).Key == logicalPicks[0] && CombatCards.Info(eligible[^1]).Key == logicalPicks[1],
                    "batch association follows presentation order while returning the original click order");
            }

            // The real Hologram source establishes retrieval context and moves the clicked discard entry.
            foreach (var card in strikes)
            {
                card.RemoveFromCurrentPile();
                pcs.DiscardPile.AddInternal(card);
            }
            var hologram = combat.CreateCard<Hologram>(player);
            pcs.PlayPile.AddInternal(hologram);
            var discardBefore = pcs.DiscardPile.Cards.ToArray();
            var retrieved = strikes[branch == 0 ? 0 : 3];
            CardPlay Play(CardModel card) => new()
            {
                Card = card,
                Player = player,
                Target = null,
                ResultPile = PileType.Discard,
                Resources = new() { EnergySpent = 0, EnergyValue = 0, StarsSpent = 0, StarValue = 0 },
                IsAutoPlay = false,
                PlayIndex = 0,
                PlayCount = 1
            };
            using (CardSelectorStack.SetTestSelector(selector))
            {
                selector.PrepareToSelect([retrieved]);
                await (Task)AccessTools.Method(typeof(Hologram), "OnPlay").Invoke(hologram, [context, Play(hologram)])!;
            }
            Assert(pcs.Hand.Cards.Contains(retrieved) && pcs.DiscardPile.Cards.SequenceEqual(discardBefore.Where(c => c != retrieved)),
                "Hologram retrieves the clicked entry and preserves the remaining discard order");

            var a = strikes[0];
            var b = strikes[1];
            var encore = await PowerCmd.Apply<EncorePower>(context, player.Creature, 2, player.Creature, null);
            await encore!.BeforeCardPlayed(Play(a));
            Assert(!CombatReferences.PendingEquivalent(a, b) && !CombatReferences.PendingEquivalent(b, a),
                "a single pending Encore play distinguishes the card in either comparison order");
            await encore.BeforeCardPlayed(Play(b));
            Assert(!CombatReferences.PendingEquivalent(a, b) && CombatReferences.PendingEquivalent(strikes[2], strikes[3]),
                "Encore distinguishes two cards at different pending positions and leaves unrelated copies equivalent");
            await PowerCmd.Remove(encore);

            var clone = a.CreateClone();
            pcs.Hand.AddInternal(clone);
            var oldDeckA = a.DeckVersion;
            var oldDeckB = b.DeckVersion;
            var historyPlay = Play(a);
            CombatManager.Instance.History.CardPlayStarted(combat, historyPlay);
            CombatManager.Instance.History.CardPlayFinished(combat, historyPlay);
            var power = await PowerCmd.Apply<AfterimagePower>(context, player.Creature, 1, player.Creature, null);
            await power!.BeforeCardPlayed(historyPlay);
            Assert(!CombatReferences.PendingEquivalent(a, b), "a pending per-copy effect splits otherwise equivalent cards");
            CombatReferences.Rebind(combat, [a, b], [b, a]);
            Assert(a.DeckVersion == oldDeckB && b.DeckVersion == oldDeckA && clone.CloneOf == b && historyPlay.Card == b,
                "reference rebinding transfers deck links, incoming clone links and shared history CardPlay exactly once");
            var data = AccessTools.Field(typeof(PowerModel), "_internalData").GetValue(power)!;
            var amounts = (Dictionary<CardModel, int>)AccessTools.Field(data.GetType(), "amountsForPlayedCards").GetValue(data)!;
            Assert(amounts.ContainsKey(b) && !amounts.ContainsKey(a), "pending power dictionaries follow logical occurrences");

            var pendingSnapshot = new CombatReferences.PendingSnapshot(combat);
            amounts[a] = amounts[b];
            Assert(!pendingSnapshot.Equivalent(a, b) && CombatReferences.PendingEquivalent(a, b),
                "pending-reference snapshots freeze per-copy effects while later choices see updated values");
            amounts.Remove(a);

            // Dowsing room progress sorts the selector, but has no effect on combat equivalence.
            var fresh = combat.CreateCard<Dowsing>(player);
            var progressed = combat.CreateCard<Dowsing>(player);
            progressed.RoomsEntered = 1;
            pcs.DrawPile.AddInternal(fresh);
            pcs.DrawPile.AddInternal(progressed);
            var routingScope = scope.For("combat routing", "retrieval", fresh.Id.Entry);
            var retrievalKeys = scope.Selection.Copy().Select(scope.Seed, routingScope,
                new[] { fresh, progressed }.Select(c => CombatCards.Info(c).Key), 2);
            var stratagem = (StratagemPower)ModelDb.Power<StratagemPower>().ToMutable();
            AccessTools.Property(typeof(PowerModel), nameof(PowerModel.Owner)).SetValue(stratagem, player.Creature);
            stratagem.SetAmount(2);
            using (CardSelectorStack.SetTestSelector(selector))
            {
                selector.PrepareToSelect([fresh, progressed]);
                await stratagem.AfterShuffle(context, player);
            }
            Assert(CombatCards.Info(progressed).Key == retrievalKeys[0] && CombatCards.Info(fresh).Key == retrievalKeys[1],
                "Stratagem routes by selector presentation, independently of draw-pile order and returned click order");
            if (branch == 0)
                await CheckDrawGridRouting(combat, player);

            var hopper = ModelDb.Monster<ThievingHopper>().ToMutable();
            var creature = combat.CreateCreature(hopper, CombatSide.Enemy, null);
            combat.AddCreature(creature);
            await CreatureCmd.SetMaxAndCurrentHp(creature, 100);
            Assert(CombatRouting.Protected(a), "a live Hopper protects all permanent deck links before its theft");
            RunManager.Instance.CleanUp();
        }
        await CheckOpeningHandRouting();
        await CheckOverlappingTurnEndDraws();
        await CheckCombatPlayRouting();
        await CheckPendingCombatRouting();
        await CheckHermitRouting();
        await CheckFlorescenceRouting();
        await CheckWahKiRouting();
    }

    private static async Task CheckOpeningHandRouting()
    {
        var regent = ModelDb.Character<Regent>();
        var dough = ModelDb.Relic<OrangeDough>();
        var chip = ModelDb.Relic<GamblingChip>();
        var generated = await Check(regent, dough, chip, [5]);
        var original = await Check(regent, dough, chip, [0]);
        Assert(generated == original, "selecting either Rend routes the same logical copy with identical clocks");
        await Check(regent, dough, chip, [6, 0]);
        await Check(regent, dough, chip, []);
        // The last slot holds the generated Rend with one slot free, or its deck copy with none.
        await Check(regent, dough, chip, [9], openingDraw: 9);
        await Check(regent, dough, chip, [9], openingDraw: 10);
        await Check(regent, dough, ModelDb.Relic<ToastyMittens>(), [5]);
        await Check(ModelDb.Character<Necrobinder>(), ModelDb.Relic<BigHat>(), chip, [5]);

        static async Task<string> Check(CharacterModel character, RelicModel generator, RelicModel source, int[] indices, int openingDraw = 5)
        {
            var run = StartNeowRelicRun(character, 7, "GOLDCHECK");
            var player = run.Players[0];
            player.AddRelicInternal(generator.ToMutable());
            player.AddRelicInternal(source.ToMutable());
            // This seed's first Orange Dough card is Rend. Give it an equivalent opening copy.
            if (generator is OrangeDough)
                await CardPileCmd.Add(run.CreateCard(ModelDb.Card<Rend>(), player), PileType.Deck);
            var combat = CombatFixture.CreateActiveCombat(run);
            var scope = CombatStateScope.Require(combat);
            var pcs = player.PlayerCombatState!;
            if (generator is OrangeDough)
                pcs.DrawPile.MoveToTopInternal(pcs.DrawPile.Cards.OfType<Rend>().Single());
            if (openingDraw > 5)
                foreach (var card in pcs.DrawPile.Cards.Take(openingDraw))
                    card.AddKeyword(CardKeyword.Innate);
            var manager = RunManager.Instance;
            // A global test selector would skip the choice pause that lets the side-start relic run.
            var selector = new TestCardSelector();
            using var local = manager.CardSelectorStack.UseLocalSelector(selector);
            var pending = selector.SetupForAsyncCardSelection();
            var started = new TaskCompletionSource<HookPlayerChoiceContext>();
            manager.ActionExecutor.BeforeActionExecuted += action =>
            {
                if (action is GenericHookGameAction hook) started.TrySetResult(hook.ChoiceContext!);
            };
            manager.ActionQueueSynchronizer.SetCombatState(ActionSynchronizerCombatState.PreCombatSetup);
            manager.ActionQueueSynchronizer.SetCombatState(ActionSynchronizerCombatState.NotPlayPhase);
            await CombatFixture.StartTurn();
            var context = await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var hand = pcs.Hand.Cards.ToArray();
            var label = $"{source.Id.Entry} with {generator.Id.Entry} after drawing {openingDraw} [{string.Join(",", indices)}]";
            var overflow = pcs.DiscardPile.Cards.ToArray();
            var additions = hand.Skip(openingDraw).Concat(overflow).ToArray();
            Assert(hand.Length == Math.Min(openingDraw + 2, CardPile.MaxCardsInHand) && hand.Take(openingDraw).All(c => c.DeckVersion != null) &&
                additions.Length == 2 && additions.All(c => c.DeckVersion == null) && overflow.All(c => HandEntries.Find(c) == null) &&
                scope.Selection.Clocks.Count == 0, $"{label}: generated cards fill free slots and overflow directly to discard");
            if (generator is OrangeDough)
                Assert(CombatRouting.Equivalent(hand.Take(openingDraw).OfType<Rend>().Single(), additions[0]),
                    $"{label}: both Rend copies are equivalent");
            var clicked = indices.Select(i => hand[i]).ToArray();
            var discard = source is GamblingChip;
            var replacements = pcs.DrawPile.Cards.Take(discard ? clicked.Length : 0).ToArray();
            var eligibleRends = hand.OfType<Rend>().Select(c => scope.For("combat routing", "discard", c.Id.Entry)
                .With(CombatCards.Info(c).Key).Key).ToHashSet();
            pending.SetResult(clicked);
            await context.WaitForCompletion().WaitAsync(TimeSpan.FromSeconds(15));

            var destination = discard ? pcs.DiscardPile : pcs.ExhaustPile;
            Assert(pcs.Phase == PlayerTurnPhase.Play && destination.Cards.ToHashSet().SetEquals(discard ? overflow.Concat(clicked) : clicked) &&
                pcs.Hand.Cards.ToHashSet().SetEquals(hand.Except(clicked).Concat(replacements)),
                $"{label}: moves the selected cards, replaces discards and completes the opening turn setup");
            if (overflow.Length > 0)
                Assert(clicked.Single() is Rend && eligibleRends.SetEquals(scope.Selection.Clocks.Keys),
                    $"{label}: only Rend copies in the hand participate in routing");
            Assert(scope.Selection.Clocks.Values.Sum(c => c.Renewals) == clicked.Length && clicked.All(c =>
                scope.Selection.Get(scope.Seed, scope.For("combat routing", discard ? "discard" : "exhaust", c.Id.Entry),
                    CombatCards.Info(c).Key).Renewals == 1),
                $"{label}: renews each selected routing clock exactly once");
            var result = JsonSerializer.Serialize(new { Keys = clicked.Select(c => CombatCards.Info(c).Key), scope.Selection });
            manager.CleanUp();
            return result;
        }
    }

    private static async Task CheckOverlappingTurnEndDraws()
    {
        foreach (var handChoice in new[] { false, true })
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            var paper = (JossPaper)ModelDb.Relic<JossPaper>().ToMutable();
            player.AddRelicInternal(paper);
            paper.CardsExhausted = 4;
            var combat = CombatFixture.CreateActiveCombat(run);
            var pcs = player.PlayerCombatState!;
            var scope = CombatStateScope.Require(combat);
            var manager = RunManager.Instance;
            manager.ActionQueueSynchronizer.SetCombatState(ActionSynchronizerCombatState.PreCombatSetup);
            manager.ActionQueueSynchronizer.SetCombatState(ActionSynchronizerCombatState.NotPlayPhase);
            manager.ActionExecutor.Unpause();
            var context = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<DarkEmbracePower>(context, player.Creature, 1, player.Creature, null);
            await PowerCmd.Apply<HellraiserPower>(context, player.Creature, 1, player.Creature, null);
            var ethereal = combat.CreateCard<Dazed>(player);
            pcs.Hand.AddInternal(ethereal);
            await CardCmd.Exhaust(context, ethereal, causedByEthereal: true);
            // Dark Embrace and Joss Paper each draw one after the flush. Hellraiser plays the first draw.
            var defends = pcs.DrawPile.Cards.OfType<DefendIronclad>().Take(2).ToArray();
            foreach (var card in pcs.DrawPile.Cards.ToArray()) card.RemoveFromCurrentPile();
            var a = defends[0];
            var b = defends[1];
            var operation = handChoice ? "choice:" + ModelDb.Card<SculptingStrike>().Id.Entry : "retrieval";
            var address = scope.For("combat routing", operation, a.Id.Entry);
            if (handChoice)
            {
                // Two retained cards make Sculpting Strike prompt rather than auto-select.
                pcs.Hand.AddInternal(a);
                pcs.Hand.AddInternal(combat.CreateCard<Bash>(player));
                pcs.DrawPile.AddInternal(combat.CreateCard<SculptingStrike>(player));
            }
            else
            {
                pcs.DrawPile.AddInternal(combat.CreateCard<SeekerStrike>(player));
                pcs.DrawPile.AddInternal(combat.CreateCard<SeekerStrike>(player));
                pcs.DrawPile.AddInternal(a);
                // If the second choice still includes A, its renewed clock will beat B again.
                scope.Selection.Get(scope.Seed, address, CombatCards.Info(a).Key).Remaining = 1;
                scope.Selection.Get(scope.Seed, address, CombatCards.Info(b).Key).Remaining = 1000;
            }
            pcs.DrawPile.AddInternal(b);

            var answer = new TaskCompletionSource<CardModel>();
            CardModel[]? offered = null;
            using var local = manager.CardSelectorStack.UseLocalSelector(new PendingRoutingSelector(options =>
            {
                offered = options;
                return answer.Task;
            }));
            var end = Hook.AfterSideTurnEnd(combat, CombatSide.Player, [player.Creature]);
            Assert(offered != null && !end.IsCompleted && offered.Contains(a) && offered.Contains(b) != handChoice &&
                (handChoice ? b.Pile == pcs.Hand : manager.ActionQueueSynchronizer.NextHookId == 2),
                $"Dark Embrace opens a choice before Joss Paper draws (hand={handChoice})");
            // The native hand refreshes as cards arrive. The first Seeker Strike instead takes A before the second resolves.
            answer.SetResult(handChoice ? b : a);
            await end.WaitAsync(TimeSpan.FromSeconds(15));
            if (handChoice)
                Assert(b.Keywords.Contains(CardKeyword.Ethereal) &&
                    scope.Selection.Get(scope.Seed, address, CombatCards.Info(b).Key).Renewals == 1,
                    "Sculpting Strike routes the newly drawn hand card once and makes it Ethereal");
            else
                Assert(a.Pile == pcs.Hand && b.Pile == pcs.Hand &&
                    new[] { a, b }.All(c => scope.Selection.Get(scope.Seed, address, CombatCards.Info(c).Key).Renewals == 1),
                    "the second Seeker Strike automatically takes the remaining Defend without routing the first again");
            manager.CleanUp();
        }
    }

    private static async Task CheckHermitRouting()
    {
        foreach (var curse in new[] { true, false })
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            var combat = CombatFixture.CreateActiveCombat(run);
            var pcs = player.PlayerCombatState!;
            CardModel[] injuries = [combat.CreateCard<Injury>(player), combat.CreateCard<Injury>(player)];
            CardModel[] strikes = [combat.CreateCard<StrikeIronclad>(player), combat.CreateCard<StrikeIronclad>(player)];
            foreach (var card in injuries.Concat(strikes)) pcs.Hand.AddInternal(card);

            var copies = curse ? injuries : strikes;
            var scope = CombatStateScope.Require(combat);
            var discard = scope.For("combat routing", "discard", copies[0].Id.Entry);
            var exhaust = scope.For("combat routing", "exhaust", copies[0].Id.Entry);
            var keys = copies.Select(c => CombatCards.Info(c).Key).ToArray();
            // Make the clocks prefer opposite copies and click the loser of the intended operation.
            for (var i = 0; i < keys.Length; i++)
            {
                scope.Selection.Get(scope.Seed, discard, keys[i]).Remaining = i + 1;
                scope.Selection.Get(scope.Seed, exhaust, keys[i]).Remaining = 2 - i;
            }
            var operation = curse ? exhaust : discard;
            var predicted = scope.Selection.Copy();
            var key = predicted.Select(scope.Seed, operation, keys, 1).Single();
            predicted.Renew(scope.Seed, operation, key);
            var clicked = copies[curse ? 0 : 1];
            var selector = new TestCardSelector();
            selector.PrepareToSelect([clicked]);
            using (CardSelectorStack.SetTestSelector(selector))
                await CardCmd.AutoPlay(new ThrowingPlayerChoiceContext(), combat.CreateCard<TheHermit>(player), null);

            Assert(clicked.Pile == (curse ? pcs.ExhaustPile : pcs.DiscardPile) && CombatCards.Info(clicked).Key == key &&
                JsonSerializer.Serialize(scope.Selection) == JsonSerializer.Serialize(predicted),
                $"The Hermit routes {clicked.Id.Entry} through the {(curse ? "exhaust" : "discard")} clocks only");
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckFlorescenceRouting()
    {
        foreach (var upgraded in new[] { false, true })
        {
            string? expected = null;
            for (var branch = 0; branch < 2; branch++)
            {
                var run = StartGoldRun();
                var player = run.Players[0];
                var combat = CombatFixture.CreateActiveCombat(run);
                var pcs = player.PlayerCombatState!;
                foreach (var card in pcs.Hand.Cards.ToArray()) card.RemoveFromCurrentPile();
                CardModel[] copies = [combat.CreateCard<StrikeIronclad>(player), combat.CreateCard<StrikeIronclad>(player)];
                foreach (var card in copies) pcs.Hand.AddInternal(card);
                var scope = CombatStateScope.Require(combat);
                var address = scope.For("combat routing", "transformation", copies[0].Id.Entry);
                var predicted = scope.Selection.Copy();
                var key = predicted.Select(scope.Seed, address, copies.Select(c => CombatCards.Info(c).Key), 1).Single();
                var clicked = copies[branch];
                var florescence = combat.CreateCard<Florescence>(player);
                if (upgraded) CardCmd.Upgrade(florescence);
                pcs.PlayPile.AddInternal(florescence);
                var selector = new TestCardSelector();
                selector.PrepareToSelect([clicked]);
                using (CardSelectorStack.SetTestSelector(selector))
                {
                    var play = new CardPlay
                    {
                        Card = florescence,
                        Player = player,
                        Target = null,
                        ResultPile = PileType.Discard,
                        Resources = new() { EnergySpent = 0, EnergyValue = 0, StarsSpent = 0, StarValue = 0 },
                        IsAutoPlay = false,
                        PlayIndex = 0,
                        PlayCount = 1
                    };
                    await (Task)AccessTools.Method(typeof(Florescence), "OnPlay").Invoke(florescence,
                        [new ThrowingPlayerChoiceContext(), play])!;
                }
                var shot = pcs.Hand.Cards.OfType<TheShot>().Single();
                Assert(clicked.Pile == null && pcs.Hand.Cards[branch] == shot && shot.IsUpgraded == upgraded &&
                    CombatCards.Info(clicked).Key == key && JsonSerializer.Serialize(scope.Selection) == JsonSerializer.Serialize(predicted),
                    "Florescence uses transformation routing without renewing the retired input and replaces the clicked hand position");
                Assert(CombatCards.Info(shot).Address == scope.For("token occurrence", shot.Id.Entry).At(0).Key,
                    "Florescence assigns The Shot a fresh token occurrence");
                var signature = JsonSerializer.Serialize(scope.Selection) + CombatCards.Info(copies[1 - branch]).Key + CombatCards.Info(shot).Key;
                expected ??= signature;
                Assert(signature == expected, "Florescence leaves identical logical state when either equivalent copy is chosen");
                RunManager.Instance.CleanUp();
            }
        }
    }

    private static async Task CheckWahKiRouting()
    {
        string? expected = null;
        for (var branch = 0; branch < 2; branch++)
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            var combat = CombatFixture.CreateActiveCombat(run);
            var pcs = player.PlayerCombatState!;
            CardModel[] copies = [combat.CreateCard<Anger>(player), combat.CreateCard<Anger>(player)];
            foreach (var card in copies) pcs.DiscardPile.AddInternal(card);
            var wahKi = combat.CreateCard<WahKi>(player);
            pcs.PlayPile.AddInternal(wahKi);
            var scope = CombatStateScope.Require(combat);
            var address = scope.For("combat routing", "choice:" + wahKi.Id.Entry, copies[0].Id.Entry);
            var predicted = scope.Selection.Copy();
            var key = predicted.Select(scope.Seed, address, copies.Select(c => CombatCards.Info(c).Key), 1).Single();
            predicted.Renew(scope.Seed, address, key);
            var clicked = copies[branch];
            var selector = new TestCardSelector();
            selector.PrepareToSelect([clicked]);
            using (CardSelectorStack.SetTestSelector(selector))
            {
                var play = new CardPlay
                {
                    Card = wahKi,
                    Player = player,
                    Target = combat.Enemies[0],
                    ResultPile = PileType.Discard,
                    Resources = new() { EnergySpent = 0, EnergyValue = 0, StarsSpent = 0, StarValue = 0 },
                    IsAutoPlay = false,
                    PlayIndex = 0,
                    PlayCount = 1
                };
                await (Task)AccessTools.Method(typeof(WahKi), "OnPlay").Invoke(wahKi,
                    [new ThrowingPlayerChoiceContext(), play])!;
            }
            Assert(pcs.DrawPile.Cards[0] == clicked && pcs.DiscardPile.Cards.SequenceEqual([copies[1 - branch]]) &&
                CombatCards.Info(clicked).Key == key && JsonSerializer.Serialize(scope.Selection) == JsonSerializer.Serialize(predicted),
                "Wah Ki routes its discard choice in its own draw-top scope and preserves the unchosen discard entry");
            var signature = CombatCards.Info(clicked).Key + JsonSerializer.Serialize(scope.Selection);
            expected ??= signature;
            Assert(signature == expected, "Wah Ki selects the same logical occurrence when either equivalent copy is clicked");
            RunManager.Instance.CleanUp();
        }
    }

    private static async Task CheckDrawGridRouting(CombatState combat, Player player)
    {
        var pile = player.PlayerCombatState!.DrawPile;
        var rows = Enumerable.Range(0, 19).Select(i => i % 2 == 1 ? (CardModel)combat.CreateCard<StrikeIronclad>(player) :
            combat.CreateCard<DefendIronclad>(player)).ToArray();
        foreach (var card in rows) pile.AddInternal(card);
        var strikes = rows.OfType<StrikeIronclad>().ToArray();
        var screen = NCombatPileCardSelectScreen.Create(pile, new(CardSelectorPrefs.ExhaustSelectionPrompt, strikes.Length), rows.Contains);
        try
        {
            var grid = screen.GetNode<NCardGrid>("%CardGrid");
            // Exercise vanilla sorting off-tree, without starting a layout animation.
            AccessTools.Field(typeof(NCardGrid), "_cardsAnimatingOutForSetCards").SetValue(grid, true);
            grid.SetCards(rows, PileType.Draw, [SortingOrders.RarityAscending, SortingOrders.AlphabetAscending]);
            var selection = new CombatRouting.PileSelection("retrieval", pile.Cards.Where(rows.Contains));
            var pending = selection.Finish(selection.SelectGrid(screen));
            var initial = grid.SortedCards.OfType<StrikeIronclad>().ToArray();
            rows[0].RemoveFromCurrentPile();
            grid.SetCards(rows[1..], PileType.Draw, [SortingOrders.RarityAscending, SortingOrders.AlphabetAscending]);
            var shown = grid.SortedCards.OfType<StrikeIronclad>().Cast<CardModel>().ToArray();
            Assert(!shown.SequenceEqual(strikes) && !shown.SequenceEqual(initial), "a draw while the grid is open reorders tied Strikes");
            var state = CombatStateScope.Require(combat);
            var keys = state.Selection.Copy().Select(state.Seed, state.For("combat routing", "retrieval", shown[0].Id.Entry),
                shown.Select(c => CombatCards.Info(c).Key), shown.Length);
            var result = (TaskCompletionSource<IEnumerable<CardModel>>)AccessTools.Field(typeof(NCardGridSelectionScreen), "_completionSource").GetValue(screen)!;
            result.SetResult(shown.Reverse());
            var clicked = await pending;
            Assert(clicked.SequenceEqual(shown.Reverse()) && shown.Select(c => CombatCards.Info(c).Key).SequenceEqual(keys),
                "the real draw grid assigns routing keys in displayed order and preserves click order");

            // When only selected cards remain the grid completes without another SetCards call.
            var pair = rows.OfType<DefendIronclad>().Skip(1).Take(2).ToArray();
            var shrinking = new CombatRouting.PileSelection("retrieval", pile.Cards.Where(pair.Contains));
            shrinking.Present(pair);
            var address = state.For("combat routing", "retrieval", pair[0].Id.Entry);
            var departed = address.With(CombatCards.Info(pair[0]).Key);
            pair[0].RemoveFromCurrentPile();
            await shrinking.Finish(Task.FromResult<IEnumerable<CardModel>>([pair[1]]));
            Assert(!state.Selection.Clocks.ContainsKey(departed.Key) &&
                state.Selection.Get(state.Seed, address, CombatCards.Info(pair[1]).Key).Renewals == 1,
                "auto-confirming a shrinking grid excludes the departed copy from routing");
        }
        finally { screen.Free(); }
    }

    private static async Task CheckCombatPlayRouting()
    {
        string? expected = null;
        for (var branch = 0; branch < 2; branch++)
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            var combat = CombatFixture.CreateActiveCombat(run);
            RunManager.Instance.ActionExecutor.Pause();
            await CombatFixture.StartTurn();
            var pcs = player.PlayerCombatState!;
            var scope = CombatStateScope.Require(combat);
            var defends = pcs.AllCards.OfType<DefendIronclad>().Cast<CardModel>()
                .OrderBy(c => CombatCards.Info(c).Address, StringComparer.Ordinal).ToArray();
            foreach (var card in defends)
            {
                card.RemoveFromCurrentPile();
                pcs.Hand.AddInternal(card);
            }
            var clicked = defends[branch == 0 ? 0 : defends.Length - 1];
            string Clocks() => JsonSerializer.Serialize(scope.Selection);
            var before = Clocks();
            var associations = defends.Select(c => CombatCards.Info(c).Key).ToArray();
            async Task Execute(PlayCardAction action) => await ((Task)AccessTools.Method(typeof(PlayCardAction), "ExecuteAction")
                .Invoke(action, null)!).WaitAsync(TimeSpan.FromSeconds(15));

            pcs.Energy = 0;
            var invalid = new PlayCardAction(clicked, null);
            await Execute(invalid);
            Assert(invalid.State == GameActionState.Canceled && clicked.Pile == pcs.Hand && Clocks() == before &&
                defends.Select(c => CombatCards.Info(c).Key).SequenceEqual(associations),
                "actual invalid PlayCardAction leaves routing clocks and logical associations untouched");
            var canceled = new PlayCardAction(clicked, null);
            canceled.OnEnqueued(_ => { }, 0);
            canceled.Cancel();
            Assert(canceled.State == GameActionState.Canceled && Clocks() == before,
                "canceling a queued player action consumes no routing opportunity");
            clicked.RemoveFromCurrentPile();
            pcs.DiscardPile.AddInternal(clicked);
            await Execute(new PlayCardAction(clicked, null));
            Assert(Clocks() == before, "a stale action for a card outside hand consumes no routing opportunity");
            clicked.RemoveFromCurrentPile();
            pcs.Hand.AddInternal(clicked);
            pcs.Energy = 3;
            var address = scope.For("combat routing", "play", clicked.Id.Entry);
            var expectedKey = scope.Selection.Copy().Select(scope.Seed, address,
                defends.Select(c => CombatCards.Info(c).Key), 1).Single();
            var handBefore = pcs.Hand.Cards.ToArray();
            var blockBefore = player.Creature.Block;
            await Execute(new PlayCardAction(clicked, null));
            Assert(clicked.Pile == pcs.DiscardPile && pcs.Energy == 2 && player.Creature.Block > blockBefore &&
                pcs.Hand.Cards.SequenceEqual(handBefore.Where(c => c != clicked)),
                "actual successful PlayCardAction spends once, resolves the clicked physical card and preserves other hand positions");
            Assert(CombatCards.Info(clicked).Key == expectedKey &&
                scope.Selection.Get(scope.Seed, address, expectedKey).Renewals == 1 &&
                CombatManager.Instance.History.CardPlaysFinished.Last().CardPlay.Card == clicked,
                "actual player play routes before spending and records its selected logical occurrence exactly once");
            var result = CombatCards.Info(clicked).Key + Clocks();
            expected ??= result;
            Assert(result == expected, "playing either equivalent copy produces identical play-routing state");

            var auto = defends.First(c => c != clicked);
            var autoKey = CombatCards.Info(auto).Key;
            before = Clocks();
            await CardCmd.AutoPlay(new ThrowingPlayerChoiceContext(), auto, null);
            Assert(Clocks() == before && CombatCards.Info(auto).Key == autoKey,
                "an already selected auto-play target bypasses player play routing");

            var decisions = combat.CreateCard<DecisionsDecisions>(player);
            pcs.PlayPile.AddInternal(decisions);
            // Keep its draw effect real while preventing a reshuffle from adding more Defend choices.
            foreach (var card in pcs.Hand.Cards.Where(c => c is not DefendIronclad).ToArray())
            {
                card.RemoveFromCurrentPile();
                pcs.DrawPile.AddInternal(card);
            }
            var remaining = pcs.Hand.Cards.OfType<DefendIronclad>().Cast<CardModel>().ToArray();
            var decisionTarget = remaining[branch == 0 ? 0 : remaining.Length - 1];
            SelectionState? expectedState = null;
            string? decisionKey = null;
            var previousPlays = CombatManager.Instance.History.CardPlaysFinished.Count();
            using (CardSelectorStack.SetTestSelector(new PendingRoutingSelector(options =>
            {
                Assert(options.All(c => c is DefendIronclad) && options.All(c => CombatRouting.Equivalent(c, decisionTarget)),
                    "Decisions fixture offers one equivalent Defend class");
                expectedState = scope.Selection.Copy();
                decisionKey = expectedState.Select(scope.Seed, address, options.Select(c => CombatCards.Info(c).Key), 1).Single();
                expectedState.Renew(scope.Seed, address, decisionKey);
                return decisionTarget;
            })))
            {
                var play = new CardPlay
                {
                    Card = decisions,
                    Player = player,
                    Target = null,
                    ResultPile = PileType.Exhaust,
                    Resources = new() { EnergySpent = 0, EnergyValue = 0, StarsSpent = 0, StarValue = 0 },
                    IsAutoPlay = false,
                    PlayIndex = 0,
                    PlayCount = 1
                };
                await ((Task)AccessTools.Method(typeof(DecisionsDecisions), "OnPlay")
                    .Invoke(decisions, [new ThrowingPlayerChoiceContext(), play])!).WaitAsync(TimeSpan.FromSeconds(15));
            }
            Assert(expectedState != null && CombatRouting.HandOperation(decisions) == "play" && CombatCards.Info(decisionTarget).Key == decisionKey &&
                Clocks() == JsonSerializer.Serialize(expectedState) &&
                CombatManager.Instance.History.CardPlaysFinished.Count() == previousPlays + decisions.DynamicVars.Repeat.IntValue,
                "Decisions, Decisions shares manual play clocks and its repeated auto-plays consume only the initial choice renewal");
            Assert(CombatRouting.HandOperation(ModelDb.Card<Recall>()) != "retrieval" &&
                CombatRouting.HandOperation(ModelDb.Card<ThinkingAhead>()) != CombatRouting.HandOperation(ModelDb.Card<Recall>()),
                "returns to draw-pile top retain source-specific choice scopes");
            before = Clocks();
            using (RunManager.Instance.CardSelectorStack.PushSelector(player, new VakuuCardSelector()))
            {
                var selected = (await CardSelectCmd.FromHand(new ThrowingPlayerChoiceContext(), player,
                    new(CardSelectorPrefs.DiscardSelectionPrompt, 1), null, ModelDb.Card<Prepared>())).Single();
                Assert(selected == pcs.Hand.Cards[0] && Clocks() == before,
                    "Whispering Earring's scripted first-card selector bypasses player-choice routing");
            }
            RunManager.Instance.CleanUp();
        }
    }

    private sealed class PendingRoutingSelector(Func<CardModel[], Task<CardModel>> choose) : ICardSelector
    {
        internal PendingRoutingSelector(Func<CardModel[], CardModel> choose) : this(cards => Task.FromResult(choose(cards))) { }
        public async Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect) =>
            [await choose(options.ToArray())];
        public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options,
            IReadOnlyList<CardRewardAlternative> alternatives) => throw new InvalidOperationException("Unexpected reward choice.");
    }

    private static async Task CheckPendingCombatRouting()
    {
        for (var branch = 0; branch < 2; branch++)
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            var combat = CombatFixture.CreateActiveCombat(run);
            var pcs = player.PlayerCombatState!;
            var context = new ThrowingPlayerChoiceContext();
            var holograms = Enumerable.Range(0, 4).Select(_ => combat.CreateCard<Hologram>(player)).ToArray();
            foreach (var card in holograms)
            {
                CardCmd.Upgrade(card);
                pcs.Hand.AddInternal(card);
                CardCmd.ApplySingleTurnSly(card);
            }
            holograms[3].RemoveFromCurrentPile();
            pcs.DiscardPile.AddInternal(holograms[3]);
            var keys = holograms.Select(c => CombatCards.Info(c).Key).ToArray();
            var choices = 0;
            using (CardSelectorStack.SetTestSelector(new PendingRoutingSelector(options =>
            {
                choices++;
                if (choices == 1)
                {
                    Assert(options.Contains(holograms[1]) && options.Contains(holograms[2]) && options.Contains(holograms[3]),
                        "the first Sly Hologram sees both outstanding queued copies and an unqueued copy");
                    Assert(CardOrder.CombatEquivalent(holograms[1], holograms[2]) &&
                        !CombatReferences.PendingEquivalent(holograms[1], holograms[2]) &&
                        !CombatReferences.PendingEquivalent(holograms[1], holograms[3]),
                        "distinct future Sly positions and queued versus unqueued copies split routing equivalence");
                    return holograms[branch == 0 ? 1 : 2];
                }
                Assert(CombatCards.Info(holograms[1]).Key == keys[1] && CombatCards.Info(holograms[2]).Key == keys[2],
                    "nested retrieval preserves the logical targets held by later Sly iterator positions");
                if (choices == 2)
                {
                    Assert(CombatReferences.PendingEquivalent(holograms[0], holograms[3]),
                        "the resolved first Sly entry is released before the next nested choice");
                    return holograms[3];
                }
                Assert(CombatReferences.PendingEquivalent(holograms[0], holograms[1]),
                    "both completed Sly positions are released while the final entry resolves");
                return options[0];
            })))
                await CardCmd.DiscardAndDraw(context, holograms.Take(3), 0).WaitAsync(TimeSpan.FromSeconds(15));
            Assert(choices == 3 && CombatReferences.PendingEquivalent(holograms[0], holograms[1]),
                "actual Sly discard batch resolves all three choices and releases its pending frame");

            foreach (var pile in pcs.AllPiles)
                foreach (var card in pile.Cards.ToArray()) card.RemoveFromCurrentPile();
            foreach (var enemy in combat.Enemies) await CreatureCmd.SetMaxAndCurrentHp(enemy, 1000);
            var attacks = Enumerable.Range(0, 4).Select(_ => combat.CreateCard<Graveblast>(player)).ToArray();
            var scope = CombatStateScope.Require(combat);
            var autoScope = scope.For("combat card selection", "auto-play");
            for (var i = 0; i < attacks.Length; i++)
            {
                CardCmd.Upgrade(attacks[i]);
                pcs.DiscardPile.AddInternal(attacks[i]);
                scope.Selection.Get(scope.Seed, autoScope, CombatCards.Info(attacks[i]).Key).Remaining = i + 1;
            }
            var attackKeys = attacks.Select(c => CombatCards.Info(c).Key).ToArray();
            var beatDown = combat.CreateCard<BeatDown>(player);
            pcs.PlayPile.AddInternal(beatDown);
            choices = 0;
            using (CardSelectorStack.SetTestSelector(new PendingRoutingSelector(options =>
            {
                choices++;
                if (choices == 1)
                {
                    Assert(options.Contains(attacks[1]) && options.Contains(attacks[2]) && options.Contains(attacks[3]) &&
                        !CombatReferences.PendingEquivalent(attacks[1], attacks[2]) &&
                        !CombatReferences.PendingEquivalent(attacks[1], attacks[3]),
                        "Beat Down's first Graveblast distinguishes both queued positions and the unsampled duplicate");
                    return attacks[branch == 0 ? 1 : 2];
                }
                Assert(CombatCards.Info(attacks[1]).Key == attackKeys[1] && CombatCards.Info(attacks[2]).Key == attackKeys[2],
                    "Graveblast retrieval preserves Beat Down's suspended attack targets");
                if (choices == 2)
                {
                    Assert(CombatReferences.PendingEquivalent(attacks[0], attacks[3]),
                        "Beat Down releases each resolved attack before the next nested choice");
                    return attacks[3];
                }
                return options[0];
            })))
            {
                var play = new CardPlay
                {
                    Card = beatDown,
                    Player = player,
                    Target = null,
                    ResultPile = PileType.Discard,
                    Resources = new() { EnergySpent = 0, EnergyValue = 0, StarsSpent = 0, StarValue = 0 },
                    IsAutoPlay = false,
                    PlayIndex = 0,
                    PlayCount = 1
                };
                await ((Task)AccessTools.Method(typeof(BeatDown), "OnPlay")
                    .Invoke(beatDown, [context, play])!).WaitAsync(TimeSpan.FromSeconds(15));
            }
            Assert(choices == 3 && CombatReferences.PendingEquivalent(attacks[0], attacks[1]),
                "actual Beat Down resolves its three sampled attacks and releases the pending batch");
            RunManager.Instance.CleanUp();
        }
    }
}
