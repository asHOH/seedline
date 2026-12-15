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
        var baseline = await PlayOpening(run);
        var replay = await PlayOpening(await ResumeEntry());
        RunManager.Instance.CleanUp();
        Assert(replay == baseline, "same plays after entry reload reproduce combat outcomes and RNG");
    }

    private static async Task<RunState> ResumeEntry()
    {
        var manager = RunManager.Instance;
        manager.CleanUp();
        var save = SaveManager.Instance.LoadRunSave().SaveData!;
        var run = RunState.FromSerializable(save);
        await manager.SetUpSavedSingleplayer(run, save);
        LocalContext.NetId = manager.NetService.NetId;
        return run;
    }

    private sealed record Opening(string Deck, string Enemies, string Targets, string Generated, string CombatRng, string RunRng);

    private static async Task<Opening> PlayOpening(RunState run)
    {
        var player = run.Players[0];
        var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<NibbitsNormal>());
        var room = new CombatRoom(combat);
        run.AppendToMapPointHistory(MapPointType.Monster, room.RoomType, room.ModelId);
        run.PushRoom(room);
        await Hook.BeforeCombatStart(run, combat);
        RunManager.Instance.ActionExecutor.Pause();
        await CombatFixture.StartTurn();
        var pcs = player.PlayerCombatState!;
        Assert(pcs.Hand.Cards.Count == 5 && pcs.DrawPile.Cards.Count > 0, "opening shuffle deals a full hand");
        var deck = string.Join("|", pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Select(c => $"{c.Id}:{CombatCards.Info(c).Key}"));
        var enemies = combat.Enemies.ToList();
        var opening = string.Join("|", enemies.Select(e => $"{e.CurrentHp}:{e.Monster!.NextMove.Id}"));
        var history = CombatManager.Instance.History.Entries.Count();
        var attack = combat.CreateCard<SwordBoomerang>(player);
        var skill = combat.CreateCard<InfernalBlade>(player);
        await CardPileCmd.AddGeneratedCardsToCombat([attack, skill], PileType.Hand, player);
        foreach (var card in new CardModel[] { attack, skill })
            await ((Task)AccessTools.Method(typeof(PlayCardAction), "ExecuteAction")
                .Invoke(new PlayCardAction(card, null), null)!).WaitAsync(TimeSpan.FromSeconds(15));

        var hits = CombatManager.Instance.History.Entries.Skip(history).OfType<DamageReceivedEntry>().ToArray();
        var generated = pcs.Hand.Cards.Single(c => c.DeckVersion == null);
        Assert(enemies.Count == 2 && hits.Length == 3 && hits.All(h => h.Result.UnblockedDamage == 3 && enemies.Contains(h.Receiver)) &&
            pcs.Energy == 1 &&
            attack.Pile == pcs.DiscardPile && skill.Pile == pcs.ExhaustPile && generated.Type == CardType.Attack,
            "two real card plays spend energy, deal three random hits and generate an attack");
        return new(deck, opening, string.Join(",", hits.Select(h => enemies.IndexOf(h.Receiver))), generated.Id.Entry,
            RandomJson(CombatStateScope.Require(combat).Random), RandomJson(RunCheckpoints.Require(run).Random));
    }
}
