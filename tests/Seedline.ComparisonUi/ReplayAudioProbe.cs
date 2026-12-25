using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Runs;
using Seedline;

public static partial class Probe
{
    private static async Task ConfirmFloorReplay(CharacterModel character, string screenshot)
    {
        using var audio = new ReplayAudioProbe(character);
        var wipe = NGame.Instance!.Transition;
        ReplayChooser().YesButton.ForceClick();
        await WaitForDraw("character wipe", () => wipe.InTransition && wipe.IsVisibleInTree() &&
            wipe.Material is ShaderMaterial shader && shader.ResourcePath == character.CharacterSelectTransitionPath &&
            shader.GetShaderParameter("threshold").AsSingle() is >= .5f and < 1f);
        SaveScreenshot(screenshot);
        Check(wipe.MouseFilter == Control.MouseFilterEnum.Stop, "the wipe blocks clicks on the departing screen");
        for (int i = 0; i < 200 && HistoryReplay.Launching; i++) await Delay(.1);
        Check(!HistoryReplay.Launching && !wipe.InTransition && wipe.MouseFilter == Control.MouseFilterEnum.Ignore,
            "floor replay reveals the loaded room and releases input");
        audio.CheckStarted();
    }

    // The test host uses dummy audio. Observe the game's audio requests around the real button press.
    private sealed class ReplayAudioProbe : IDisposable
    {
        private readonly Harmony patch = new("Seedline.Checks.ReplayAudio");
        private static readonly List<string> events = [];
        private static string transition = "";
        private readonly string path;

        internal ReplayAudioProbe(CharacterModel character)
        {
            events.Clear();
            transition = character.CharacterTransitionSfx;
            path = character.CharacterSelectTransitionPath;
            patch.Patch(AccessTools.Method(typeof(NAudioManager), nameof(NAudioManager.StopMusic)),
                prefix: new HarmonyMethod(typeof(ReplayAudioProbe), nameof(StopMusic)));
            patch.Patch(AccessTools.Method(typeof(NAudioManager), nameof(NAudioManager.PlayOneShot), [typeof(string), typeof(float)]),
                prefix: new HarmonyMethod(typeof(ReplayAudioProbe), nameof(PlayOneShot)));
            patch.Patch(AccessTools.Method(typeof(NTransition), nameof(NTransition.FadeOut)),
                prefix: new HarmonyMethod(typeof(ReplayAudioProbe), nameof(FadeOut)));
        }

        private static void StopMusic() => events.Add(nameof(StopMusic));
        private static void PlayOneShot(string __0)
        {
            if (__0 == transition) events.Add(__0);
        }
        private static void FadeOut(string __1) => events.Add(__1);

        internal void CheckStarted()
        {
            Check(events.SequenceEqual([nameof(StopMusic), transition, path]),
                $"replay stops music and plays {transition} once before {path} (observed {string.Join(", ", events)})");
            var track = AccessTools.FieldRefAccess<NRunMusicController, string>(NRunMusicController.Instance!, "_currentTrack");
            Check(RunManager.Instance.DebugOnlyGetState()!.Act.BgMusicOptions.Contains(track),
                $"replay selects an opening act music track ({track})");
        }

        internal void CheckBlocked() =>
            Check(events.Count == 0, $"blocked replay makes no transition requests (observed [{string.Join(", ", events)}])");

        public void Dispose() => patch.UnpatchAll(patch.Id);
    }
}
