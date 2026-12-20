using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RandomForeseer.Api;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerOrbs()
    {
        await Chain<BulkUp, Chaos, TheMagician>(slots: 1, failed: 2, successful: 3);
        await Chain<Chaos, Capacitor, Chaos>(slots: 0, failed: 2, successful: 2);
        await Chain<Modded, Chaos, DefendDefect>(slots: 0, failed: 0, successful: 2);
        await Chain<Chaos, Turbo, TheMagician>(slots: 3, failed: 0, successful: 7);
        await Chain<Zap, Chaos, Chaos>(slots: 1, failed: 0, successful: 4);

        // Distilled Chaos plays three known cards from the top. Upgrade Chaos to repeat each attempt.
        static async Task Chain<TFirst, TSecond, TThird>(int slots, int failed, int successful)
            where TFirst : CardModel where TSecond : CardModel where TThird : CardModel
        {
            var player = Player.CreateForNewRun<Defect>(UnlockState.all, 1);
            // All five types in seven draws. Only Lightning deals damage during the Zap chain.
            var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
                [], GameMode.Standard, false, 7, "FORESEERORB81");
            RunManager.Instance.SetUpNewSingleplayer(run, true);
            LocalContext.NetId = RunManager.Instance.NetService.NetId;
            var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<SlimesWeak>());
            RunManager.Instance.ActionExecutor.Pause();
            await CombatFixture.StartTurn();
            var context = new ThrowingPlayerChoiceContext();
            foreach (var enemy in combat.Enemies) await CreatureCmd.SetMaxAndCurrentHp(enemy, 1000);
            var pcs = player.PlayerCombatState!;
            var queue = pcs.OrbQueue;
            OrbCmd.RemoveSlots(player, queue.Capacity);
            if (slots > 0) await OrbCmd.AddSlots(player, slots);
            CardModel[] cards = [combat.CreateCard<TFirst>(player), combat.CreateCard<TSecond>(player), combat.CreateCard<TThird>(player)];
            foreach (var card in cards.Reverse())
            {
                if (card is Chaos) CardCmd.Upgrade(card);
                pcs.DrawPile.AddInternal(card, 0);
            }
            if (cards[1] is Turbo)
                await PowerCmd.Apply<TrashToTreasurePower>(context, player.Creature, 2, player.Creature, null);

            var potion = ModelDb.Potion<DistilledChaos>().ToMutable();
            player.AddPotionInternal(potion);
            var hover = AccessTools.Method(ForeseerType("InCombat.CombatPotionPrediction"), "GetHoverTips");
            IReadOnlyList<IHoverTip> Tips() => (IReadOnlyList<IHoverTip>)hover.Invoke(null, [potion])!;
            var label = string.Join(" / ", cards.Select(c => c.Id.Entry));
            var state = ForeseerState(run, combat);
            var vanilla = run.Rng.CombatOrbGeneration.ToSerializable();
            var targets = run.Rng.CombatTargets.ToSerializable();
            var start = OrbPicks.Count;
            if (slots == 0)
                WithForeseerOption("CombatOrbGenerationPredictionEnabled", false, () =>
                {
                    Tips();
                    Assert(OrbPicks.Count == start, "disabled orb forecasts omit random channels");
                });
            var attempts = Attempts;
            var hits = Hits.Count;
            var channels = Channels.Count;
            var tips = Tips();
            var picks = OrbPicks.Skip(start).ToArray();
            var predicted = Channels.Skip(channels).ToArray();
            Assert(Attempts == attempts + 1 && picks.Length == failed + successful && predicted.Length == successful,
                $"{label} selected {picks.Length} orbs and channeled {predicted.Length} in one forecast");
            Assert(picks.Take(failed).All(p => p.Id == predicted[0]) && picks.Skip(failed).Select(p => p.Id).SequenceEqual(predicted),
                $"{label} advances only after successful channels");
            Assert(tips.OfType<HoverTip>().Where(t => t.Id.Contains("ORB.", StringComparison.Ordinal))
                .Select(t => t.Title).SequenceEqual(predicted.Select(id => ModelDb.GetById<OrbModel>(id).Title.GetFormattedText())),
                $"{label} shows the successful orbs in order");
            if (cards[1] is Turbo)
                Assert(picks.Count(p => p.Source == "TRASH_TO_TREASURE_POWER") == 2 && predicted.Distinct().Count() == 5,
                    "Chaos, two Trash to Treasure stacks and The Magician share a sequence covering all five types");
            Assert(state.SequenceEqual(ForeseerState(run, combat)) && vanilla.Equals(run.Rng.CombatOrbGeneration.ToSerializable()) &&
                targets.Equals(run.Rng.CombatTargets.ToSerializable()) && queue.Capacity == slots && queue.Orbs.Count == 0 &&
                pcs.DrawPile.Cards.Take(3).SequenceEqual(cards), $"{label} preserves live state, piles and slots");

            var history = CombatManager.Instance.History.Entries.Count();
            potion.RemoveBeforeUse();
            await (Task)AccessTools.Method(typeof(DistilledChaos), "OnUse").Invoke(potion, [context, player.Creature])!;
            var entries = CombatManager.Instance.History.Entries.Skip(history).ToArray();
            var actual = entries.OfType<OrbChanneledEntry>().Select(e => e.Orb.Id).Skip(cards[0] is Zap ? 1 : 0);
            var scope = CombatStateScope.Require(combat);
            Assert(actual.SequenceEqual(predicted) && scope.Random.Position(scope.For("orb type")) == successful,
                $"{label} matches actual channels and live consumption");
            if (cards[0] is BulkUp) CheckOrbNotifications(combat);
            if (cards[0] is Zap)
                Assert(Hits.Count == hits + 3 && Hits.Skip(hits).All(h => h.Source == "LIGHTNING_ORB" && h.Attempt == Attempts) &&
                    Hits.Skip(hits).Select(h => h.Target).SequenceEqual(entries.OfType<DamageReceivedEntry>().Select(h => h.Receiver.CombatId)),
                    "the fixed and both random Lightning orbs evoke on the forecast targets");
            RunManager.Instance.CleanUp();
        }
    }

    private static void CheckOrbNotifications(CombatState combat)
    {
        // After three channels this seed continues Plasma, Glass, Dark, Glass.
        var provider = Installed(combat)!;
        var constructor = AccessTools.Constructor(typeof(RandomOrbContext), [typeof(AbstractModel), typeof(IReadOnlyList<OrbModel>)]);
        RandomOrbContext Context(params OrbModel[] options) =>
            (RandomOrbContext)constructor.Invoke([ModelDb.Card<Chaos>(), options]);
        var plasma = ModelDb.Orb<PlasmaOrb>();
        var glass = ModelDb.Orb<GlassOrb>();
        var dark = ModelDb.Orb<DarkOrb>();
        var outer = Context(glass, dark, plasma);
        var inner = Context(plasma, glass, dark);
        Assert(provider.PickOrb(Context(glass, dark)).Kind == DecisionKind.Unsupported &&
            provider.PickOrb(outer).Value == plasma && provider.PickOrb(inner).Value == plasma,
            "nested selections see the same next canonical orb until a channel succeeds");
        provider.OnRandomOrbChanneled(inner, plasma.ToMutable());
        Assert(provider.PickOrb(outer).Value == glass, "a nested success advances before its parent");
        provider.OnRandomOrbChanneled(outer, plasma.ToMutable());
        Assert(provider.PickOrb(inner).Value == dark, "the parent commits the next position");
        var skipped = Installed(combat)!;
        skipped.OnRandomOrbChanneled(outer, dark.ToMutable());
        Assert(skipped.PickOrb(inner).Value == glass, "a random channel handled by an earlier provider still advances the sequence");
    }
}
