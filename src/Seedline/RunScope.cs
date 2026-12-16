using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal static class RunScope
{
    private static readonly ConditionalWeakTable<IRunState, object> multiplayer = new();
    private static readonly HashSet<ModelId> supportedModifiers =
    [
        new("MODIFIER", "FLIGHT"), new("MODIFIER", "MURDEROUS"), new("MODIFIER", "TERMINAL"),
        new("MODIFIER", "NIGHT_TERRORS"), new("MODIFIER", "MIDAS"), new("MODIFIER", "BIG_GAME_HUNTER"),
        new("MODIFIER", "CHARACTER_CARDS"), new("MODIFIER", "HOARDER"), new("MODIFIER", "DRAFT")
    ];

    internal static bool Supports(ModelId? modifier) => modifier != null && supportedModifiers.Contains(modifier);
    internal static bool Bypasses(GameMode mode) => mode is GameMode.Blitz or GameMode.Daily;
    internal static bool Bypasses(IRunState? run) => run != null &&
        (Bypasses(run.GameMode) || multiplayer.TryGetValue(run, out _) ||
         run.Players.Count == 1 && SeededRunOptOut.IsMarked(run.Players[0]) || run.Modifiers.Any(m => !RunModifiers.SupportsLive(m)));
    // Captured checkpoints may contain save-only carriers consumed before live run setup.
    internal static bool Bypasses(SerializableRun save) => Bypasses(save.GameMode) || SeededRunOptOut.IsMarked(save) ||
        RunCheckpoints.Find(save) == null && save.Modifiers.Any(m => !Supports(m.Id));
    internal static bool IsBypassed => Bypasses(RunManager.Instance.DebugOnlyGetState());

    // A multiplayer lobby can contain just one player.
    internal static void Multiplayer(RunState run) => multiplayer.GetOrCreateValue(run);
}
