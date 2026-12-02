using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckHextechDeactivation(string order)
    {
        var mods = ModManager.Mods.ToList();
        var hextech = mods.Single(m => m.manifest?.id == "HextechRunes");
        var seedline = mods.Single(m => m.manifest?.id == ModEntry.Id);
        Assert(seedline.state == ModLoadState.Loaded && seedline.errors is not { Count: > 0 },
            $"HextechRunes {order}: Seedline initializer completes successfully");
        var patched = Harmony.GetAllPatchedMethods().Any(method => Harmony.GetPatchInfo(method)!.Owners.Contains(ModEntry.Id));
        if (order == "Disabled")
        {
            Assert(hextech.state == ModLoadState.Disabled && patched,
                "disabled HextechRunes does not deactivate Seedline");
            return;
        }

        Assert(hextech.state == ModLoadState.Loaded && hextech.errors is not { Count: > 0 } &&
            (mods.IndexOf(hextech) < mods.IndexOf(seedline)) == (order == "Before"),
            $"HextechRunes {order}: real loader uses requested order");
        Assert(!patched && ModEntry.GameBuild == "", $"HextechRunes {order}: Seedline skips initialization and all patches");
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            [], GameMode.Standard, false, 7, "HEXTECHBYPASS");
        var manager = RunManager.Instance;
        manager.SetUpNewSingleplayer(run, true);
        // Reproduce the relevant lifecycle: another mod adds a modifier after Seedline's startup opportunity.
        run.AddModifierDebug(ModelDb.Modifier<DeprecatedModifier>().ToMutable());
        Assert(RunCheckpoints.Find(run) == null && player.Deck.Cards.All(card => CardOccurrences.Find(card) == null),
            $"HextechRunes {order}: new run has no Seedline state");
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var loaded = SaveManager.Instance.LoadRunSave();
        Assert(loaded.Success && loaded.SaveData != null && RunCheckpoints.Find(loaded.SaveData) == null,
            $"HextechRunes {order}: checkpoint saves and loads after late modifier addition");
        manager.CleanUp();
        var restored = RunState.FromSerializable(loaded.SaveData!);
        await manager.SetUpSavedSingleplayer(restored, loaded.SaveData!);
        Assert(RunCheckpoints.Find(restored) == null && restored.Modifiers.Any(m => m is DeprecatedModifier),
            $"HextechRunes {order}: ordinary save restores without Seedline state");
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        Assert(SaveManager.Instance.LoadRunSave().Success, $"HextechRunes {order}: restored run saves again");
        manager.CleanUp();
    }
}
