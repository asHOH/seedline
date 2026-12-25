using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline.Compatibility;

// Rewind copies the replay packet for turn selection, defeat and replay prefixes.
// Keep its JSON-only state out of the packet, including the opt-out marker.
[ModInitializer(nameof(Initialize))]
internal static class RewindBridge
{
    private static Func<bool> replaying = null!;
    private static Func<bool> loadingRoom = null!;
    private static Func<bool> rerolling = null!;
    private static Action? markSaveAndQuit;
    private static Action<bool>? suspend;
    private static Entry? entry;
    private static byte[]? packet;

    private sealed record Entry(SerializableRun Source, Guid? RunId, string Json);

    public static void Initialize() => ModBridge.Register("Rewind", "0.26.21", "Avoid turn and room rewinds.", Install);

    internal static bool AllowsDisposableReplay => suspend != null
        ? !loadingRoom() && !replaying() && !rerolling()
        : !ModManager.GetLoadedMods().Any(m => m.manifest?.id == "Rewind");

    internal static void LeaveLiveRun() => markSaveAndQuit?.Invoke();

    internal static void Suspend(bool active) => suspend?.Invoke(active);

    private static bool OutsideDisposableReplay() => !DisposableReplay.Active;

    private static void Install(Mod _, Harmony harmony)
    {
        var turns = AccessTools.TypeByName("Rewind.Scripts.TurnRewindManager");
        replaying = AccessTools.PropertyGetter(turns, "IsReplaying").CreateDelegate<Func<bool>>();
        // Rewind 0.26.21 sets this flag around both LoadCheckpointAsync and LoadRedoAsync.
        var rooms = AccessTools.TypeByName("Rewind.Threading.StatelessTask");
        loadingRoom = AccessTools.Method(rooms, "SynchronizeSimpleDecorator").CreateDelegate<Func<bool>>();
        rerolling = AccessTools.Method(AccessTools.TypeByName("Rewind.Threading.TaskSolver"), "SynchronizeScalableBuilder")
            .CreateDelegate<Func<bool>>();
        harmony.Patch(AccessTools.Method(JsonSerializationUtility.DefaultResolver.GetType(), "Create_SerializableRun"),
            postfix: new HarmonyMethod(typeof(RewindBridge), nameof(GuardRooms)) { after = [ModEntry.Id] });
        // RitsuLib appends its own payload. Compare the finished packet and
        // replace the decoded run only after its packet reader has finished.
        HarmonyMethod AfterRitsu(string method) => new(typeof(RewindBridge), method)
        {
            priority = Priority.Last,
            after = [RitsuBridge.PatchId]
        };
        harmony.Patch(AccessTools.Method(typeof(CombatReplay), nameof(CombatReplay.Serialize)),
            postfix: AfterRitsu(nameof(Remember)));
        harmony.Patch(AccessTools.Method(typeof(CombatReplay), nameof(CombatReplay.Deserialize)),
            postfix: AfterRitsu(nameof(Restore)));

        // Rewind ignores ShouldSave. Keep the original run's counters and Continue token.
        var outside = new HarmonyMethod(typeof(RewindBridge), nameof(OutsideDisposableReplay));
        var stats = AccessTools.TypeByName("Rewind.Scripts.RunStatsTracker");
        harmony.Patch(AccessTools.Method(turns, "OnTurnStarted"), prefix: outside);
        harmony.Patch(AccessTools.Method(AccessTools.TypeByName("Rewind.Scripts.Patches.RunEndedPatch"), "Postfix"), prefix: outside);
        harmony.Patch(AccessTools.Method(stats, "MarkLegitimateContinueForActiveRun"), prefix: outside);

        // The room-load flag blocks capture, lazy history resets, F9, redo and reroll.
        // RunStarted ignores it and would clear checkpoints for the fork's new start time.
        var busy = AccessTools.Field(rooms, "isExtractorProxy") ?? throw new MissingFieldException("Rewind room-load flag");
        var startRooms = AccessTools.Method(rooms, "SynchronizeAlphabeticUser").CreateDelegate<Action<RunState>>();
        var startStats = AccessTools.Method(stats, "OnRunStarted").CreateDelegate<Action<RunState>>();
        markSaveAndQuit = AccessTools.Method(stats, "MarkLegitimateContinueForActiveRun").CreateDelegate<Action>();
        suspend = active =>
        {
            busy.SetValue(null, active);
            if (active)
            {
                RunManager.Instance.RunStarted -= startRooms;
                RunManager.Instance.RunStarted -= startStats;
            }
            else
            {
                RunManager.Instance.RunStarted += startRooms;
                RunManager.Instance.RunStarted += startStats;
            }
        };
    }

    // Rewind writes the parsed room directly over current_run.save before rebuilding.
    // Check only the run contract, after CheckpointJson binds the complete state.
    private static void GuardRooms(JsonTypeInfo<SerializableRun> __result)
    {
        var previous = __result.OnDeserialized;
        __result.OnDeserialized = instance =>
        {
            previous?.Invoke(instance);
            if (!DisposableReplay.Active && loadingRoom() && RunManager.Instance.DebugOnlyGetState() is { } live)
                ValidateRoom(live, (SerializableRun)instance);
        };
    }

    private static void ValidateRoom(RunState live, SerializableRun save)
    {
        if (RunCheckpoints.Find(live) is { } active)
        {
            if (RunCheckpoints.Find(save)?.RunId != active.RunId)
                throw new JsonException("Seedline: Rewind room is missing this run's checkpoint.");
        }
        else if (live.Players.Count == 1 && SeededRunOptOut.IsMarked(live.Players[0]) && !SeededRunOptOut.IsMarked(save))
            throw new JsonException("Seedline: Rewind room is missing this run's opt-out marker.");
    }

    private static void Remember(CombatReplay __instance, PacketWriter writer)
    {
        var source = __instance.serializableRun;
        var state = RunCheckpoints.Find(source);
        // Vanilla disk replays use a separate, anonymized copy without a binding.
        if (state == null && !SeededRunOptOut.IsMarked(source)) return;

        packet = null;
        if (entry?.Source != source)
            entry = new(source, state?.RunId, JsonSerializationUtility.ToJson(source));
        packet = writer.Buffer[..writer.BytePosition];
    }

    private static void Restore(CombatReplay __instance, PacketReader reader)
    {
        if (!replaying()) return;
        var live = RunManager.Instance.DebugOnlyGetState();
        if (live != null && RunScope.Bypasses(live) && !SeededRunOptOut.IsMarked(live.Players[0])) return;

        // The first read is before Rewind tears down the live run. Its second read
        // trims the event list for another undo, so never return the mutable original.
        if (entry == null || !reader.Buffer.AsSpan().SequenceEqual(packet) ||
            live != null && RunCheckpoints.Find(live)?.RunId != entry.RunId)
            throw new InvalidDataException($"Seedline: no matching combat entry for Rewind (saved bytes={packet?.Length}, replay bytes={reader.Buffer.Length}, run={entry?.RunId}).");

        var restored = JsonSerializationUtility.FromJson<SerializableRun>(entry.Json).SaveData;
        if (restored == null || (entry.RunId is { } id
                ? RunCheckpoints.Find(restored)?.RunId != id
                : !SeededRunOptOut.IsMarked(restored)))
            throw new InvalidDataException("Seedline: invalid Rewind combat entry.");
        __instance.serializableRun = restored;
    }
}
