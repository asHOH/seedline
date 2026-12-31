using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal static class DisposableReplay
{
    private static ProgressState? original;
    internal static bool Active => original != null;

    internal static void Begin(SaveManager saves)
    {
        // ToSerializable alone shares mutable enemy and encounter stats with the profile.
        var json = JsonSerializationUtility.ToJson(saves.Progress.ToSerializable());
        var copy = ProgressState.FromSerializable(JsonSerializationUtility.FromJson<SerializableProgress>(json).SaveData!, new());
        original = saves.Progress;
        saves.Progress = copy;
        Compatibility.RewindBridge.Suspend(true);
    }

    internal static void End()
    {
        if (original == null) return;
        SaveManager.Instance.Progress = original;
        original = null;
        Compatibility.RewindBridge.Suspend(false);
    }

    [HarmonyPatch(typeof(RunManager), "InitializeShared")]
    private static class DisableSaving
    {
        private static void Prefix(ref bool shouldSave)
        {
            if (Active) shouldSave = false;
        }

        private static void Postfix(RunManager __instance)
        {
            if (Active) __instance.CombatReplayWriter.IsEnabled = false;
        }
    }

    // Travel and discoveries save progress independently of RunManager.ShouldSave.
    [HarmonyPatch(typeof(ProgressSaveManager), nameof(ProgressSaveManager.SaveProgress))]
    private static class DiscardProgress
    {
        private static bool Prefix() => !Active;
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    private static class RestoreProfile
    {
        private static void Finalizer() => End();
    }

    // The vanilla summary expects a saved history and can award unlocks.
    [HarmonyPatch(typeof(NRun), nameof(NRun.ShowGameOverScreen))]
    private static class Finish
    {
        private static bool Prefix()
        {
            if (!Active) return true;
            TaskHelper.RunSafely(NGame.Instance!.ReturnToMainMenuAfterRun());
            return false;
        }
    }
}
