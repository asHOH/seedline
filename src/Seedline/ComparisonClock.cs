using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

// The native timer truncates each active interval to seconds. Measure active time
// separately; menu time is excluded and reload resumes the saved checkpoint.
internal sealed class ComparisonClock(long saved, bool stopped)
{
    private static readonly ConditionalWeakTable<RunState, ComparisonClock> clocks = new();
    private readonly Stopwatch session = stopped ? new() : Stopwatch.StartNew();
    internal long Deciseconds => saved + session.Elapsed.Ticks / (TimeSpan.TicksPerSecond / 10);

    internal static void Start(RunState run, long saved = 0, bool stopped = false) =>
        clocks.Add(run, new(saved, stopped));

    internal static ComparisonClock? For(RunState run) => clocks.TryGetValue(run, out var clock) ? clock : null;

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.IsPaused), MethodType.Setter)]
    private static class Pause
    {
        private static void Postfix(RunManager __instance, bool value)
        {
            if (__instance.DebugOnlyGetState() is not { } run || For(run) is not { } clock || __instance.WinTime > 0) return;
            if (value) clock.session.Stop(); else clock.session.Start();
        }
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.WinTime), MethodType.Setter)]
    private static class Victory
    {
        private static void Postfix(RunManager __instance, long value)
        {
            if (value > 0 && __instance.DebugOnlyGetState() is { } run) For(run)?.session.Stop();
        }
    }
}
