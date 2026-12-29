using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal static class HistoryReplay
{
    private static readonly ConditionalWeakTable<Player, object> seeded = new();
    private static RunState? restoringEvent;
    internal static bool Launching { get; private set; }
    internal static void MarkSeeded(Player player) => seeded.GetOrCreateValue(player);
    internal static bool HasExplicitSeed(Player player) => seeded.TryGetValue(player, out _);

    // The archived fight already includes the parent event's entry effects.
    // Only the initial replay load skips them. Continue keeps the game's behavior.
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterRoomEntered))]
    private static class ReplayEventEntry
    {
        private static bool Prefix(IRunState runState, AbstractRoom room, ref Task __result)
        {
            if (runState != restoringEvent || room is not EventRoom) return true;
            __result = Task.CompletedTask;
            return false;
        }
    }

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

    internal static bool Compatible(RunHistory h) =>
        RunBundle.Limit(h)?.HistoryOnly != true &&
        !string.IsNullOrWhiteSpace(h.Seed) && RunComparisonData.AscensionGroup(h.Ascension) >= 0 &&
        h.Acts.Count > 0 && h.Acts.All(id => ModelDb.GetByIdOrNull<ActModel>(id) != null) &&
        ModelDb.GetByIdOrNull<CharacterModel>(h.Players[0].Character) != null &&
        h.Modifiers.All(RunModifiers.CanReplay) &&
        !RunComparisonData.BuildFromRecords(RunHistoryLabels.ComparisonRecords(h))
            .ConflictsWith(new(ModEntry.GameBuild, true, false));

    // Play again uses starting settings. Room replay validates the full modifiers in its own save.
    private static List<ModifierModel> PrepareModifiers(RunHistory history) =>
        RunModifiers.Settings(history.Modifiers).Select(RunModifiers.Restore).ToList();

    internal static bool CanReplay(RunHistory history)
    {
        if (!Compatible(history)) return false;
        try { PrepareModifiers(history); return true; }
        catch (InvalidDataException error)
        {
            Log.Warn($"Seedline: cannot play this history again: {error.Message}");
            return false;
        }
    }

    private static void RestoreOrigin(SaveManager saves, int origin, ProgressState progress)
    {
        if (saves.CurrentProfileId == origin) return;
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

    private static Task FadeOutForRun(NGame game, CharacterModel character)
    {
        NAudioManager.Instance?.StopMusic();
        SfxCmd.Play(character.CharacterTransitionSfx);
        // Native FadeOut only blocks clicks once the screen is fully covered.
        game.Transition.MouseFilter = Godot.Control.MouseFilterEnum.Stop;
        return game.Transition.FadeOut(.8f, character.CharacterSelectTransitionPath);
    }

    // No destination means a disposable session on the active profile.
    internal static async Task<RunState> StartFloor(FloorReplay replay, ReplayProfiles.Choice? choice,
        ReplayPoint point = ReplayPoint.Entry)
    {
        var source = replay.History;
        var live = replay.Live;
        var manager = RunManager.Instance;
        var saves = SaveManager.Instance;
        var game = NGame.Instance!;
        if (Launching || (live == null ? manager.IsInProgress : manager.DebugOnlyGetState() != live))
            throw new InvalidOperationException("A run is already active or starting.");
        if (choice == null && !Compatibility.RewindBridge.AllowsDisposableReplay)
            throw new InvalidOperationException("Cannot protect the original run from Rewind during disposable replay.");
        Launching = true;
        RunState? run = null;
        ProgressState? originProgress = null;
        var committed = false;
        var fadingLive = false;
        try
        {
            if (live != null && saves.CurrentRunSaveTask is { } pending) await pending;
            // A pack can replace loose entries while the player is still on the history screen.
            await FloorArchive.Pending;
            if (live != null && (!FloorReplay.CanLeave(live) || choice != null &&
                (choice.Origin.Number == choice.Destination.Number || !choice.Matches(new ReplayProfiles()))))
                throw new InvalidOperationException("The current checkpoint or destination has changed.");
            var (save, revision) = replay.Resolve(point);
            if (live != null)
            {
                // The menu would start its own reveal while the checkpoint is loading.
                fadingLive = true;
                await FadeOutForRun(game, live.Players[0].Character);
                if (manager.DebugOnlyGetState() != live || !FloorReplay.CanLeave(live) ||
                    choice == null && !Compatibility.RewindBridge.AllowsDisposableReplay)
                    throw new InvalidOperationException("The current checkpoint has changed.");
                // A live handoff bypasses the pause menu. Mark the original run, never the disposable one.
                if (choice == null) Compatibility.RewindBridge.LeaveLiveRun();
                manager.CleanUp();
                game.RootSceneContainer.SetCurrentScene(new Godot.Control());
            }
            if (manager.IsInProgress || saves.CurrentRunSaveTask is { IsCompleted: false } ||
                choice?.Matches(new ReplayProfiles()) == false || ProfileReadStore.For(saves) is not { } store)
                throw new InvalidOperationException("The selected replay profile is no longer available.");
            originProgress = saves.Progress;
            if (choice == null) DisposableReplay.Begin(saves);
            else if (source == null) choice.Activate();
            else source = choice.Activate(source);
            var start = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var history = RunHistorySaveManager.GetHistoryPath(saves.CurrentProfileId);
            // Vanilla deletes a Continue with a matching history on startup.
            while (start == save.StartTime || store.FileExists(Path.Combine(history, $"{start}.run")) ||
                store.FileExists(Path.Combine(history, $"{start}.run.backup"))) start++;
            RunCheckpoints.Fork(save, source?.HistoryId, revision, replay.Floor, start);
            run = RunState.FromSerializable(save);
            if (RunScope.Bypasses(save) || run.AscensionLevel != save.Ascension)
                throw new InvalidDataException("The archived entry could not restore an active Seedline run.");

            await manager.SetUpSavedSingleplayer(run, save);
            committed = RunCheckpoints.HasWrittenCheckpoint(run);
            if (choice != null && !committed)
                throw new InvalidOperationException("The floor replay did not save its starting checkpoint.");
            if (live == null) await FadeOutForRun(game, run.Players[0].Character);
            game.ReactionContainer.InitializeNetworking(new NetSingleplayerGameService());
            if (save.PreFinishedRoom?.ParentEventId != null) restoringEvent = run;
            try { await game.LoadRun(run, save.PreFinishedRoom); }
            finally { restoringEvent = null; }
            await game.Transition.FadeIn();
            choice?.ApplyPreferenceAfterStart();
            return run;
        }
        catch
        {
            // Saved can throw after the write but before setup returns.
            if (run != null) committed |= RunCheckpoints.HasWrittenCheckpoint(run);
            var refresh = choice != null && saves.CurrentProfileId != choice.Origin.Number && originProgress != null;
            if (run != null && ReferenceEquals(manager.DebugOnlyGetState(), run))
            {
                // Setup assigns State before initializing services. Even a cold cleanup failure
                // must not prevent the menu from seeing a write committed before Saved threw.
                manager.SavedMapsToLoad = null;
                manager.MapDrawingsToLoad = null;
                try { manager.CleanUp(); }
                catch (Exception error) { Log.Warn($"Seedline: floor replay cleanup failed: {error.Message}"); }
                refresh = true;
            }
            if (choice == null) DisposableReplay.End();
            else if (!committed && originProgress != null) RestoreOrigin(saves, choice.Origin.Number, originProgress);
            if (fadingLive && manager.IsInProgress)
            {
                game.Transition.MouseFilter = Godot.Control.MouseFilterEnum.Ignore;
                await game.Transition.FadeIn();
            }
            else if (fadingLive || refresh) await game.ReturnToMainMenu();
            throw;
        }
        finally { Launching = false; }
    }

    internal static Task Start(SavedRun source)
    {
        var current = new ReplayProfiles().Origin;
        return current.CanStart ? Start(source, new(current, current)) : Task.CompletedTask;
    }

    internal static async Task Start(SavedRun source, ReplayProfiles.Choice? choice)
    {
        var saves = SaveManager.Instance;
        if (Launching || RunManager.Instance.IsInProgress) return;
        if (choice == null && !Compatibility.RewindBridge.AllowsDisposableReplay)
            throw new InvalidOperationException("Cannot protect the original run from Rewind during disposable replay.");
        var h = source.History;
        var game = NGame.Instance!;
        var menu = game.MainMenu;
        var origin = saves.CurrentProfileId;
        var progress = saves.Progress;
        var transitioning = false;
        Launching = true;
        try
        {
            if (!Compatible(h)) throw new InvalidDataException("The selected history is no longer compatible.");
            var character = ModelDb.GetById<CharacterModel>(h.Players[0].Character);
            var acts = h.Acts.Select(ModelDb.GetById<ActModel>).ToList();
            var modifiers = PrepareModifiers(h);
            if (choice == null) DisposableReplay.Begin(saves);
            else source = choice.Activate(source);
            var player = Player.CreateForNewRun(character, saves.GenerateUnlockStateFromProgress(), 1);
            MarkSeeded(player);
            transitioning = true;
            await FadeOutForRun(game, player.Character);
            var run = await game.StartNewSingleplayerRun(player, choice != null, acts, modifiers, h.Seed, h.GameMode, isCustomGame: true, h.Ascension);
            choice?.ApplyPreferenceAfterStart();
            if (SavedRun.CanInspect(h)) LiveMapComparison.SelectReplay(run, source);
        }
        catch (Exception error)
        {
            // Once the run owns the scene, native recovery must finish on the destination.
            if (menu != null && game.MainMenu == menu)
            {
                // CleanUp can write a replay. Finish it before restoring the source profile.
                try { RunManager.Instance.CleanUp(); }
                catch (Exception cleanup) { Log.Warn($"Seedline: replay cleanup failed: {cleanup}"); }
                RestoreOrigin(saves, origin, progress);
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
