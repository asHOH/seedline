using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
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
            activeManager.CleanUp();
            return;
        }

        Assert(incompatible.state == ModLoadState.Loaded && incompatible.errors is not { Count: > 0 } &&
            (mods.IndexOf(incompatible) < mods.IndexOf(seedline)) == (order == "Before"),
            $"{modId} {order}: real loader uses requested order");
        Assert(!patched && ModEntry.GameBuild == "", $"{modId} {order}: Seedline skips initialization and all patches");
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
}
