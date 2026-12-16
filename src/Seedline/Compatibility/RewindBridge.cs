using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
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
    private const string Supported = "0.26.21";
    private static Func<bool> replaying = null!;
    private static Func<bool> loadingRoom = null!;
    private static Entry? entry;
    private static byte[]? packet;

    private sealed record Entry(SerializableRun Source, Guid? RunId, string Json);

    // The loader notifies after the mod's initializers run. Wait for both in either order.
    public static void Initialize()
    {
        if (ModManager.Mods.Any(m => m.manifest?.id == "Rewind" && m.state is ModLoadState.None or ModLoadState.Loaded))
            ModManager.OnModDetected += OnLoaded;
    }

    private static void OnLoaded(Mod mod)
    {
        if (mod.manifest?.id is not (ModEntry.Id or "Rewind") ||
            !ModManager.GetLoadedMods().Any(m => m.manifest?.id == ModEntry.Id) ||
            ModManager.GetLoadedMods().FirstOrDefault(m => m.manifest?.id == "Rewind") is not { } rewind) return;

        ModManager.OnModDetected -= OnLoaded;
        if (ModEntry.GameBuild == "") return;
        if (rewind.manifest!.version != Supported)
        {
            Log.Warn($"Seedline: unsupported Rewind {rewind.manifest.version}. Avoid turn and room rewinds.");
            return;
        }

        var harmony = new Harmony(ModEntry.Id + ".Rewind");
        try
        {
            var turns = AccessTools.TypeByName("Rewind.Scripts.TurnRewindManager");
            replaying = AccessTools.PropertyGetter(turns, "IsReplaying").CreateDelegate<Func<bool>>();
            // Rewind 0.26.21 sets this flag around both LoadCheckpointAsync and LoadRedoAsync.
            var rooms = AccessTools.TypeByName("Rewind.Threading.StatelessTask");
            loadingRoom = AccessTools.Method(rooms, "SynchronizeSimpleDecorator").CreateDelegate<Func<bool>>();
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
            Log.Info($"Seedline: enabled Rewind {Supported} bridge.");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Warn($"Seedline: Rewind bridge unavailable. Avoid turn and room rewinds. {error}");
        }
    }

    // Rewind writes the parsed room directly over current_run.save before rebuilding.
    // Check only the run contract, after CheckpointJson binds the complete state.
    private static void GuardRooms(JsonTypeInfo<SerializableRun> __result)
    {
        var previous = __result.OnDeserialized;
        __result.OnDeserialized = instance =>
        {
            previous?.Invoke(instance);
            if (loadingRoom() && RunManager.Instance.DebugOnlyGetState() is { } live)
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
