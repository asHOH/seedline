using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckCombatReplay()
    {
        var run = StartGoldRun(seed: "PLAYBACK");
        // A reset to the first combat must not look like a successful restore.
        RunCheckpoints.Require(run).Random.Advance(RandomAddress.For("combat", RoomType.Monster.ToString()).At(run.CurrentActIndex));
        run.AddVisitedMapCoord(new MapCoord(0, 0));
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var entry = RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!);
        var cutoff = entry.Comparison.Records["trace_path"]![0]!;
        var baseline = await PlayOpening(run);
        var hp = run.Players[0].Creature.CurrentHp;
        var history = RunCheckpoints.Require(run).Comparison.Records["combat_hp_loss"]!.DeepClone();
        var reward = NextGold(run);

        var branch = await ResumeEntry();
        Assert(await PlayOpening(branch) == baseline, "same plays after entry reload reproduce combat outcomes and RNG");
        var state = RunCheckpoints.Require(branch);
        var player = branch.Players[0];
        var combat = ((CombatRoom)branch.CurrentRoom!).CombatState;
        await PlayGranted(combat.CreateCard<Bloodletting>(player), combat.CreateCard<SwordBoomerang>(player));
        Assert(player.Creature.CurrentHp == hp - 3 &&
            !JsonNode.DeepEquals(history, state.Comparison.Records["combat_hp_loss"]) &&
            RandomJson(CombatStateScope.Require(combat).Random) != baseline.CombatRng,
            "the abandoned line changes both recorded HP and combat randomness");

        // Probe a run-scoped reward independently of combat completion.
        NextGold(branch);
        NextGold(branch);
        Assert(state.Random.Position(normalGold) == 2, "the abandoned line advances the reward sequence twice");
        var retry = await ResumeEntry();
        var retained = RunCheckpoints.Require(retry);
        Assert(await PlayOpening(retry) == baseline && retry.Players[0].Creature.CurrentHp == hp &&
            JsonNode.DeepEquals(history, retained.Comparison.Records["combat_hp_loss"]),
            "discarding different plays restores the original combat, HP and turn history");
        Assert(NextGold(retry) == reward && retained.Random.Position(normalGold) == 1,
            "discarded draws do not affect the next reward or its position");
        var path = RunCheckpoints.Require(RunManager.Instance.ToSave(null)).Comparison.Records["trace_path"]!.AsArray();
        Assert(path.Count == 2 && JsonNode.DeepEquals(path[0], cutoff) &&
            (string?)path[1]![0] == retained.Attempt!.Id.ToString() && retained.Attempt.Id != state.Attempt!.Id &&
            retained.Attempt.Reload == 2 && SaveManager.Instance.LoadRunSave().SaveData!.NumReloads == 2,
            "two reload rewrites preserve the original cutoff and exclude the discarded attempt from the retry");
        RunManager.Instance.CleanUp();

        static int NextGold(RunState run)
        {
            var gold = PrepareGold(run, ModelDb.Encounter<NibbitsNormal>());
            gold.Populate();
            return gold.Amount;
        }
    }

    private static async Task<RunState> ResumeEntry()
    {
        var manager = RunManager.Instance;
        manager.CleanUp();
        var save = SaveManager.Instance.LoadRunSave().SaveData!;
        var run = RunState.FromSerializable(save);
        // The game skips rewriting the checkpoint on reload in test mode.
        var previous = TestMode.IsOn;
        TestMode.IsOn = false;
        try { await manager.SetUpSavedSingleplayer(run, save); }
        finally { TestMode.IsOn = previous; }
        LocalContext.NetId = manager.NetService.NetId;
        return run;
    }

    private sealed record Opening(string Deck, string Enemies, string Targets, string Generated, string CombatRng, string RunRng);

    private static async Task<Opening> PlayOpening(RunState run)
    {
        var player = run.Players[0];
        var manager = RunManager.Instance;
        manager.CombatReplayWriter.RecordInitialState(manager.ToSave(null));
        var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<NibbitsNormal>());
        var room = new CombatRoom(combat);
        run.AppendToMapPointHistory(MapPointType.Monster, room.RoomType, room.ModelId);
        run.PushRoom(room);
        await Hook.BeforeCombatStart(run, combat);
        manager.ActionExecutor.Pause();
        await CombatFixture.StartTurn();
        var pcs = player.PlayerCombatState!;
        Assert(pcs.Hand.Cards.Count == 5 && pcs.DrawPile.Cards.Count > 0, "opening shuffle deals a full hand");
        var deck = string.Join("|", pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Select(c => $"{c.Id}:{CombatCards.Info(c).Key}"));
        var enemies = combat.Enemies.ToList();
        var opening = string.Join("|", enemies.Select(e => $"{e.CurrentHp}:{e.Monster!.NextMove.Id}"));
        var history = CombatManager.Instance.History.Entries.Count();
        var attack = combat.CreateCard<SwordBoomerang>(player);
        var skill = combat.CreateCard<InfernalBlade>(player);
        await PlayGranted(attack, skill);

        var hits = CombatManager.Instance.History.Entries.Skip(history).OfType<DamageReceivedEntry>().ToArray();
        var generated = pcs.Hand.Cards.Single(c => c.DeckVersion == null);
        Assert(enemies.Count == 2 && hits.Length == 3 && hits.All(h => h.Result.UnblockedDamage == 3 && enemies.Contains(h.Receiver)) &&
            pcs.Energy == 1 &&
            attack.Pile == pcs.DiscardPile && skill.Pile == pcs.ExhaustPile && generated.Type == CardType.Attack,
            "two real card plays spend energy, deal three random hits and generate an attack");
        return new(deck, opening, string.Join(",", hits.Select(h => enemies.IndexOf(h.Receiver))), generated.Id.Entry,
            RandomJson(CombatStateScope.Require(combat).Random), RandomJson(RunCheckpoints.Require(run).Random));
    }

    private static async Task PlayGranted(params CardModel[] cards)
    {
        await CardPileCmd.AddGeneratedCardsToCombat(cards, PileType.Hand, cards[0].Owner);
        foreach (var card in cards)
            await ((Task)AccessTools.Method(typeof(PlayCardAction), "ExecuteAction")
                .Invoke(new PlayCardAction(card, null), null)!).WaitAsync(TimeSpan.FromSeconds(15));
    }
}
