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
            harmony.Patch(AccessTools.Method(typeof(CombatReplay), nameof(CombatReplay.Serialize)),
                postfix: new HarmonyMethod(typeof(RewindBridge), nameof(Remember)));
            harmony.Patch(AccessTools.Method(typeof(CombatReplay), nameof(CombatReplay.Deserialize)),
                postfix: new HarmonyMethod(typeof(RewindBridge), nameof(Restore)));
            Log.Info($"Seedline: enabled Rewind {Supported} bridge.");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Warn($"Seedline: Rewind bridge unavailable. Avoid turn and room rewinds. {error}");
        }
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
            throw new InvalidDataException("Seedline: no matching combat entry for Rewind.");

        var restored = JsonSerializationUtility.FromJson<SerializableRun>(entry.Json).SaveData;
        if (restored == null || (entry.RunId is { } id
                ? RunCheckpoints.Find(restored)?.RunId != id
                : !SeededRunOptOut.IsMarked(restored)))
            throw new InvalidDataException("Seedline: invalid Rewind combat entry.");
        __instance.serializableRun = restored;
    }
}
