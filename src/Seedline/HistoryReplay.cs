using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal static class HistoryReplay
{
    private static readonly ConditionalWeakTable<Player, object> seeded = new();
    internal static bool Launching { get; private set; }
    internal static void MarkSeeded(Player player) => seeded.GetOrCreateValue(player);
    internal static bool HasExplicitSeed(Player player) => seeded.TryGetValue(player, out _);

    // By run setup, a generated seed and a player-entered seed are both plain strings.
    [HarmonyPatch(typeof(StartRunLobby), nameof(StartRunLobby.GeneratePlayers))]
    private static class LobbySeed
    {
        private static void Postfix(StartRunLobby __instance, List<Player> __result)
        {
            if (__result.Count != 1) return;
            SeededRunOptOut.Carry(__instance, __result[0]);
            if (__instance.Seed != null || NGame.Instance?.DebugSeedOverride != null)
                MarkSeeded(__result[0]);
        }
    }

    internal static bool CanReplay(RunHistory h) =>
        !string.IsNullOrWhiteSpace(h.Seed) && RunComparisonData.AscensionGroup(h.Ascension) >= 0 &&
        h.Acts.Count > 0 && h.Acts.All(id => ModelDb.GetByIdOrNull<ActModel>(id) != null) &&
        ModelDb.GetByIdOrNull<CharacterModel>(h.Players[0].Character) != null &&
        h.Modifiers.All(RunModifiers.CanReplay) &&
        !RunComparisonData.BuildFromRecords(RunHistoryLabels.ComparisonRecords(h))
            .ConflictsWith(new(ModEntry.GameBuild, true, false));

    internal static async Task Start(RunComparisonScreen.SavedRun source, ReplayProfiles.Choice? choice = null)
    {
        var saves = SaveManager.Instance;
        if (Launching || RunManager.Instance.IsInProgress || (choice == null && saves.HasRunSave)) return;
        var h = source.History;
        var game = NGame.Instance!;
        var menu = game.MainMenu;
        var origin = saves.CurrentProfileId;
        var progress = saves.Progress;
        var transitioning = false;
        Launching = true;
        try
        {
            // Deserializing modifier properties can still fail on a displayable history.
            var character = ModelDb.GetById<CharacterModel>(h.Players[0].Character);
            var acts = h.Acts.Select(ModelDb.GetById<ActModel>).ToList();
            var modifiers = RunModifiers.Settings(h.Modifiers).Select(ModifierModel.FromSerializable).ToList();
            if (choice != null) source = choice.Activate(source);
            var player = Player.CreateForNewRun(character, saves.GenerateUnlockStateFromProgress(), 1);
            MarkSeeded(player);
            transitioning = true;
            NAudioManager.Instance?.StopMusic();
            SfxCmd.Play(player.Character.CharacterTransitionSfx);
            await game.Transition.FadeOut(.8f, player.Character.CharacterSelectTransitionPath);
            var run = await game.StartNewSingleplayerRun(player, true, acts, modifiers, h.Seed, h.GameMode, isCustomGame: true, h.Ascension);
            choice?.ApplyPreferenceAfterStart();
            if (RunComparisonScreen.CanCompare(h)) LiveMapComparison.SelectReplay(run, source);
        }
        catch (Exception error)
        {
            // Once the run owns the scene, native recovery must finish on the destination.
            if (menu != null && game.MainMenu == menu)
            {
                // CleanUp can write a replay. Finish it before restoring the source profile.
                try { RunManager.Instance.CleanUp(); }
                catch (Exception cleanup) { Log.Warn($"Seedline: replay cleanup failed: {cleanup}"); }
                if (saves.CurrentProfileId != origin)
                {
                    // SwitchProfileId sets the active ID before saving it or notifying listeners.
                    try { saves.SwitchProfileId(origin); }
                    catch (Exception restore) { Log.Warn($"Seedline: restoring the replay source failed: {restore}"); }
                    // A disabled origin can refuse the switch. Never assign its progress to another profile.
                    if (saves.CurrentProfileId == origin) saves.Progress = progress;
                    else if (saves.Progress == progress)
                    {
                        try { saves.InitProgressData(); }
                        catch (Exception load) { Log.Warn($"Seedline: loading the active profile failed: {load}"); }
                    }
                    try { saves.InitPrefsData(); }
                    catch (Exception prefs) { Log.Warn($"Seedline: restoring preferences failed: {prefs}"); }
                }
                // StartRun can evict menu assets before changing scenes. Restore assets, music and fade.
                if (transitioning)
                {
                    try { await game.ReturnToMainMenu(); }
                    catch (Exception reload) { Log.Warn($"Seedline: reloading the menu failed: {reload}"); }
                }
            }
            await game.ReturnToMainMenuWithInternalError(error);
        }
        finally { Launching = false; }
    }
}
