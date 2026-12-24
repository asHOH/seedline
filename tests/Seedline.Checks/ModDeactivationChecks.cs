using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckModDeactivation(string modId, string order)
    {
        var mods = ModManager.Mods.ToList();
        var incompatible = mods.Single(m => m.manifest?.id == modId);
        var seedline = mods.Single(m => m.manifest?.id == ModEntry.Id);
        Assert(seedline.state == ModLoadState.Loaded && seedline.errors is not { Count: > 0 },
            $"{modId} {order}: Seedline initializer completes successfully");
        var patched = Harmony.GetAllPatchedMethods().Any(method => Harmony.GetPatchInfo(method)!.Owners
            .Any(owner => owner == ModEntry.Id || owner.StartsWith(ModEntry.Id + ".", StringComparison.Ordinal)));
        var handoff = Environment.GetEnvironmentVariable("SEEDLINE_SWITCH_SAVE");
        if (order == "Disabled")
        {
            Assert(incompatible.state == ModLoadState.Disabled && patched && ModEntry.GameBuild != "",
                $"disabled {modId} does not deactivate Seedline");
            var activePlayer = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
            var activeRun = RunState.CreateForNewRun([activePlayer], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
                [], GameMode.Standard, false, 7, "MODACTIVE");
            var activeManager = RunManager.Instance;
            activeManager.SetUpNewSingleplayer(activeRun, true);
            Assert(RunCheckpoints.Find(activeRun) != null && activePlayer.Deck.Cards.All(card => CardOccurrences.Find(card) != null),
                $"disabled {modId}: new run initializes Seedline state and card occurrences");
            await SaveManager.Instance.SaveRun(null, saveProgress: false);
            var activeLoaded = SaveManager.Instance.LoadRunSave();
            Assert(activeLoaded.Success && activeLoaded.SaveData != null && RunCheckpoints.Find(activeLoaded.SaveData) != null,
                $"disabled {modId}: Seedline checkpoint saves and loads");
            activeManager.CleanUp();
            var activeRestored = RunState.FromSerializable(activeLoaded.SaveData!);
            await activeManager.SetUpSavedSingleplayer(activeRestored, activeLoaded.SaveData!);
            Assert(RunCheckpoints.Find(activeRestored) != null,
                $"disabled {modId}: Seedline checkpoint restores cleanly");
            if (!string.IsNullOrEmpty(handoff))
                await SaveBeforeDeactivation(activeRestored, handoff);
            activeManager.CleanUp();
            return;
        }

        Assert(incompatible.state == ModLoadState.Loaded && incompatible.errors is not { Count: > 0 } &&
            (mods.IndexOf(incompatible) < mods.IndexOf(seedline)) == (order == "Before"),
            $"{modId} {order}: real loader uses requested order");
        Assert(!patched && ModEntry.GameBuild == "", $"{modId} {order}: Seedline skips initialization and all patches");
        if (!string.IsNullOrEmpty(handoff))
            await ContinueAfterDeactivation(handoff);
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            [], GameMode.Standard, false, 7, "MODBYPASS");
        var manager = RunManager.Instance;
        manager.SetUpNewSingleplayer(run, true);
        if (modId == "HextechRunes")
            // HextechRunes adds a modifier after Seedline's startup opportunity.
            run.AddModifierDebug(ModelDb.Modifier<DeprecatedModifier>().ToMutable());
        var reward = new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player);
        reward.Populate();
        Assert(reward.Cards.Count() == 3, $"{modId} {order}: card reward generation succeeds");
        var chosen = reward.Cards.First();
        await CardPileCmd.Add(chosen, PileType.Deck, skipVisuals: true);
        Assert(player.Deck.Cards.Contains(chosen), $"{modId} {order}: reward card enters the deck");
        Assert(RunCheckpoints.Find(run) == null && player.Deck.Cards.All(card => CardOccurrences.Find(card) == null),
            $"{modId} {order}: new run has no Seedline state");
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var loaded = SaveManager.Instance.LoadRunSave();
        Assert(loaded.Success && loaded.SaveData != null && RunCheckpoints.Find(loaded.SaveData) == null,
            $"{modId} {order}: checkpoint saves and loads");
        manager.CleanUp();
        var restored = RunState.FromSerializable(loaded.SaveData!);
        await manager.SetUpSavedSingleplayer(restored, loaded.SaveData!);
        Assert(RunCheckpoints.Find(restored) == null &&
            (modId != "HextechRunes" || restored.Modifiers.Any(m => m is DeprecatedModifier)),
            $"{modId} {order}: ordinary save restores without Seedline state");
        Assert(restored.Players[0].Deck.Cards.Count == player.Deck.Cards.Count &&
            restored.Players[0].Deck.Cards.Last().Id == chosen.Id,
            $"{modId} {order}: acquired reward survives save/load");
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        Assert(SaveManager.Instance.LoadRunSave().Success, $"{modId} {order}: restored run saves again");
        manager.CleanUp();
    }

    private static string SwitchCheckpoint => Godot.ProjectSettings.GlobalizePath(
        SaveManager.Instance.GetProfileScopedPath("saves/current_run.save"));

    private static async Task SaveBeforeDeactivation(RunState run, string handoff)
    {
        var player = run.Players[0];
        var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
        player.AddRelicInternal(tooth);
        run.AddVisitedMapCoord(new MapCoord(0, 0));
        run.AppendToMapPointHistory(MapPointType.RestSite, RoomType.RestSite, null);
        run.CurrentMapPointHistoryEntry!.PlayerStats.Single().CardsGained.Add(player.Deck.Cards[0].ToSerializable());
        var stored = player.Deck.Cards[1];
        tooth.DebugAddCard(stored.ToSerializable());
        await CardPileCmd.RemoveFromDeck(stored);
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var loaded = SaveManager.Instance.LoadRunSave().SaveData!;
        Assert(loaded.MapPointHistory.Single().Single().PlayerStats.Single().CardsGained.Single().Props!.strings!
            .Any(p => p.name == CardOccurrences.SavedName), "Seedline retains occurrence data in room history");
        File.Copy(SwitchCheckpoint, handoff);
    }

    private static async Task ContinueAfterDeactivation(string handoff)
    {
        File.Copy(handoff, SwitchCheckpoint);
        var manager = RunManager.Instance;
        var replay = Godot.ProjectSettings.GlobalizePath(SaveManager.Instance.GetProfileScopedPath("replays/latest.mcr"));
        var save = SaveManager.Instance.LoadRunSave().SaveData!;
        var run = RunState.FromSerializable(save);
        await manager.SetUpSavedSingleplayer(run, save);
        LocalContext.NetId = manager.NetService.NetId;
        Assert(run.TotalFloor == 1 && run.Players[0].Relics.OfType<PaelsTooth>().Single().SerializableCards.Count == 1 &&
            !File.ReadAllText(SwitchCheckpoint).Contains("seedline", StringComparison.OrdinalIgnoreCase),
            "unpatched Continue retains progress and rewrites the run without Seedline fields");
        var entry = manager.ToSave(null);
        manager.CombatReplayWriter.RecordInitialState(entry);
        manager.CleanUp();
        Assert(!manager.IsInProgress && new FileInfo(replay).Length > 0, "unpatched Save and Quit writes its replay and finishes");
        File.Delete(replay);

        save = SaveManager.Instance.LoadRunSave().SaveData!;
        run = RunState.FromSerializable(save);
        await manager.SetUpSavedSingleplayer(run, save);
        LocalContext.NetId = manager.NetService.NetId;
        Assert(manager.CombatReplayWriter.IsEnabled && manager.ChecksumTracker.IsEnabled,
            "continued combat uses real replay and checksum serialization");
        manager.CombatReplayWriter.RecordInitialState(manager.ToSave(null));
        var wasTestMode = TestMode.IsOn;
        TestMode.IsOn = true;
        try
        {
            var room = new CombatRoom(CombatFixture.CreateActiveCombat(run));
            run.PushRoom(room);
            run.AddVisitedMapCoord(new MapCoord(0, 1));
            run.AppendToMapPointHistory(MapPointType.Monster, room.RoomType, room.ModelId);
            await (Task)AccessTools.Method(typeof(CombatManager), "EndCombatInternal", Type.EmptyTypes).Invoke(CombatManager.Instance, null)!;
            var won = SaveManager.Instance.LoadRunSave().SaveData!;
            Assert(new FileInfo(replay).Length > 0 && won.PreFinishedRoom?.IsPreFinished == true &&
                won.Players[0].Deck.Count == entry.Players[0].Deck.Count + 1,
                "unpatched victory writes the replay and saves the card returned by Pael's Tooth");
            var reward = new CardReward(CardCreationOptions.ForRoom(run.Players[0], RoomType.Monster), 3, run.Players[0]);
            reward.Populate();
            Assert(reward.Cards.Count() == 3, "unpatched card rewards generate after victory");
        }
        finally
        {
            manager.CleanUp();
            TestMode.IsOn = wasTestMode;
        }
    }
}
