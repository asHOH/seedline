using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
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
        if (Launching || RunManager.Instance.IsInProgress || (choice == null && SaveManager.Instance.HasRunSave)) return;
        var h = source.History;
        Launching = true;
        var game = NGame.Instance!;
        try
        {
            if (choice != null) source = choice.Activate(source);
            var player = Player.CreateForNewRun(ModelDb.GetById<CharacterModel>(h.Players[0].Character), SaveManager.Instance.GenerateUnlockStateFromProgress(), 1);
            MarkSeeded(player);
            var acts = h.Acts.Select(ModelDb.GetById<ActModel>).ToList();
            var modifiers = RunModifiers.Settings(h.Modifiers).Select(ModifierModel.FromSerializable).ToList();
            NAudioManager.Instance?.StopMusic();
            SfxCmd.Play(player.Character.CharacterTransitionSfx);
            await game.Transition.FadeOut(.8f, player.Character.CharacterSelectTransitionPath);
            var run = await game.StartNewSingleplayerRun(player, true, acts, modifiers, h.Seed, h.GameMode, isCustomGame: true, h.Ascension);
            choice?.ApplyPreferenceAfterStart();
            if (RunComparisonScreen.CanCompare(h)) LiveMapComparison.SelectReplay(run, source);
        }
        catch (Exception error)
        {
            await game.ReturnToMainMenuWithInternalError(error);
        }
        finally { Launching = false; }
    }
}
