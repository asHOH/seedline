using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Runs;

public static partial class Probe
{
    // The test host uses dummy audio. Observe the game's audio requests around the real button press.
    private sealed class ReplayAudioProbe : IDisposable
    {
        private readonly Harmony patch = new("Seedline.Checks.ReplayAudio");
        private static readonly List<string> events = [];
        private static string transition = "";

        internal ReplayAudioProbe(CharacterModel character)
        {
            events.Clear();
            transition = character.CharacterTransitionSfx;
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
        private static void FadeOut() => events.Add(nameof(FadeOut));

        internal void CheckStarted()
        {
            Check(events.SequenceEqual([nameof(StopMusic), transition, nameof(FadeOut)]),
                $"replay stops menu music and plays {transition} once before fade-out (observed {string.Join(", ", events)})");
            var track = AccessTools.FieldRefAccess<NRunMusicController, string>(NRunMusicController.Instance!, "_currentTrack");
            Check(RunManager.Instance.DebugOnlyGetState()!.Act.BgMusicOptions.Contains(track),
                $"replay selects an opening act music track ({track})");
        }

        internal void CheckBlocked() =>
            Check(events.Count == 0, $"blocked replay makes no transition requests (observed [{string.Join(", ", events)}])");

        public void Dispose() => patch.UnpatchAll(patch.Id);
    }
}
