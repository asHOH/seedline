using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerTargetSources()
    {
        var run = StartGoldRun(seed: "FORESEER2");
        var player = run.Players[0];
        var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<SlimesWeak>());
        RunManager.Instance.ActionExecutor.Pause();
        await CombatFixture.StartTurn();
        foreach (var enemy in combat.Enemies) await CreatureCmd.SetMaxAndCurrentHp(enemy, 1000);
        var pcs = player.PlayerCombatState!;
        var context = new ThrowingPlayerChoiceContext();
        var owner = player.Creature;
        pcs.Energy = 10;
        owner.GainBlockInternal(10);
        await OrbCmd.Channel<LightningOrb>(context, player);
        await PowerCmd.Apply<JuggernautPower>(context, owner, 1, owner, null);
        await PowerCmd.Apply<HauntPower>(context, owner, 1, owner, null);
        await PowerCmd.Apply<SerpentFormPower>(context, owner, 1, owner, null);
        await PowerCmd.Apply<ViolentChordPower>(context, owner, 1, owner, null);
        await PowerCmd.Apply<CacophonyPower>(context, owner, 1, owner, null);
        owner.GetPower<CacophonyPower>()!.DynamicVars.Cards.BaseValue = 1;
        var kusarigama = ModelDb.Relic<Kusarigama>().ToMutable();
        player.AddRelicInternal(kusarigama);
        AccessTools.Field(typeof(Kusarigama), "_attacksPlayedThisTurn").SetValue(kusarigama, 2);
        player.AddRelicInternal(ModelDb.Relic<Tingsha>().ToMutable());
        player.AddRelicInternal(ModelDb.Relic<ForgottenSoul>().ToMutable());
        player.AddRelicInternal(ModelDb.Relic<ObsidianVice>().ToMutable());
        player.AddRelicInternal(ModelDb.Relic<ParryingShield>().ToMutable());

        // No reshuffle or random card choice. Beat Down has just one eligible attack and Havoc a known top card.
        pcs.DiscardPile.AddInternal(combat.CreateCard<StrikeIronclad>(player));
        pcs.DrawPile.AddInternal(combat.CreateCard<Defy>(player), 0);
        var predict = AccessTools.Method(ForeseerType("InCombat.CombatCardPrediction"), "Predict");
        Hit[] Preview<T>(params string[] required) where T : CardModel
        {
            var card = combat.CreateCard<T>(player);
            pcs.Hand.AddInternal(card);
            var state = ForeseerState(run, combat);
            var vanilla = run.Rng.CombatTargets.ToSerializable();
            var first = Hits.Count;
            var result = predict.Invoke(null, [card, null, true]);
            var hits = Hits.Skip(first).ToArray();
            var sources = string.Join(", ", hits.Select(h => h.Source));
            Assert(result != null && hits.Length != 0 && hits.All(h => h.Attempt == Attempts) &&
                required.All(source => hits.Any(h => h.Source == source)),
                $"{card.Id} uses one RF attempt for the expected target sources [{string.Join(", ", required)}]. Got {sources}");
            var oracle = new EnemyTargetOracle(CombatStateScope.Require(combat));
            foreach (var hit in hits)
            {
                var group = hit.Source switch
                {
                    "LIGHTNING_ORB" => "Lightning",
                    "OBSIDIAN_VICE" or "FORGOTTEN_SOUL" => "Forgotten Soul / Obsidian Vice",
                    "DEFY" => "Other",
                    _ => "Direct damage"
                };
                Assert(hit.Candidates == 3 && hit.Target == oracle.Pick(combat.Enemies, group)!.CombatId,
                    $"{card.Id} / {hit.Source} continues the {group} sequence");
            }
            Assert(state.SequenceEqual(ForeseerState(run, combat)) && vanilla.Equals(run.Rng.CombatTargets.ToSerializable()),
                $"{card.Id} preserves live randomness and trace");
            card.RemoveFromCurrentPile();
            return hits;
        }

        Preview<SwordBoomerang>("SWORD_BOOMERANG", "KUSARIGAMA", "SERPENT_FORM_POWER", "PARRYING_SHIELD");
        Assert(Preview<BouncingFlask>().Count(h => h.Source == "BOUNCING_FLASK") == 3,
            "each of three poison bounces chooses its own target");
        Preview<BeatDown>("BEAT_DOWN");
        Preview<Havoc>("DEFY", "JUGGERNAUT_POWER", "FORGOTTEN_SOUL", "OBSIDIAN_VICE", "LIGHTNING_ORB");
        Assert(Preview<Dualcast>().Count(h => h.Source == "LIGHTNING_ORB") == 2,
            "both Lightning evokes choose their own targets");
        Preview<Soul>("HAUNT_POWER", "CACOPHONY_POWER");
        Preview<WahHammer>("VIOLENT_CHORD_POWER");
        Preview<CalculatedGamble>("TINGSHA");

        var provider = Installed(combat)!;
        var constructor = AccessTools.Constructor(typeof(RandomTargetContext), [typeof(AbstractModel), typeof(IReadOnlyList<Creature>)]);
        Decision<Creature> Decide(params Creature[] choices) => provider.PickTarget(
            (RandomTargetContext)constructor.Invoke([ModelDb.Card<SwordBoomerang>(), choices]));
        Assert(Decide(owner).Kind == DecisionKind.NotHandled, "a forced ally uses RF targeting");
        var extra = combat.CreateCreature(ModelDb.Monster<Axebot>().ToMutable(), CombatSide.Enemy, null);
        Assert(Decide(combat.Enemies[0], extra).Kind == DecisionKind.Unsupported,
            "a predicted enemy outside the initial snapshot cannot fall back to vanilla randomness");
        RunManager.Instance.CleanUp();
    }
}
