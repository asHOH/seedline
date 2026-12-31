using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Exceptions;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Migrations;

namespace Seedline;

internal static class CheckpointStore
{
    // Pass the selected backup through RitsuLib's load hook, which reads only the primary.
    internal sealed class InactiveBackup(ReadSaveResult<SerializableRun> result, JsonObject ritsu)
        : ReadSaveResult<SerializableRun>(result.SaveData!, result.Status, result.ErrorMessage)
    {
        internal JsonObject Ritsu => ritsu;
    }

    internal sealed class Entry(ISaveStore store, string path, byte[] frozen, int act, MapCoord destination,
        int floor, bool isEntry, long startTime, CrystalSphereObservations observations)
    {
        internal bool IsEntry => isEntry;
        internal long StartTime => startTime;
        internal bool IsCurrent() => store.FileExists(path) && store.ReadFile(path) == Encoding.UTF8.GetString(frozen);
        internal CrystalSphereObservations CrystalSphere { get; private set; } = observations;
        private CrystalSphereObservations? pending;

        // Vanilla continues room entry even after an unsuccessful save. The previous
        // primary can still match byte-for-byte while belonging to a different room.
        internal bool Matches(RunState run) =>
            run.CurrentActIndex == act && run.CurrentMapCoord == destination && run.TotalFloor == floor;

        internal void Record(CrystalSphereObservations next)
        {
            pending = next == CrystalSphere ? null : next;
            FlushPending();
        }

        internal void FlushPending()
        {
            if (pending is not { } next) return;
            try
            {
                var manager = SaveManager.Instance;
                if (manager.CurrentRunSaveTask is { IsCompleted: false } || !IsCurrent())
                {
                    Log.Warn($"Seedline: skipped retry observations for busy, missing or replaced checkpoint at {path}.");
                    return;
                }

                // SerializableRun shares mutable room history with the live run.
                // Patch the exact committed snapshot without invoking normal save callbacks.
                var root = JsonNode.Parse(frozen)!;
                root["seedline"]![RetryObservations.Field] = RetryObservations.Encode(next);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(root);
                using var batch = manager.BeginSaveBatch();
                store.WriteFile(path, bytes);
                frozen = bytes;
                CrystalSphere = next;
                pending = null;
            }
            catch (Exception error)
            {
                // Keep the last committed value and retry accumulated clues on the next click or cleanup.
                Log.Error($"Seedline: retry observation write failed; path={path}; floor={floor}\n{error}");
            }
        }
    }

    private static readonly Func<MigrationManager, string, string?> repairJson =
        AccessTools.MethodDelegate<Func<MigrationManager, string, string?>>(AccessTools.Method(typeof(MigrationManager), "RepairCommonJsonErrors"));

    internal static async Task Write(ISaveStore store, string path, SerializableRun save, bool synchronous, Action? saved)
    {
        var stage = "encode";
        try
        {
            // Freeze the complete checkpoint before the first await, including reload-count rewrites.
            var bytes = RunCheckpoints.Encode(save);
            var state = RunCheckpoints.Find(save)!;
            var attempt = state.Attempt;
            var floor = save.FloorReached;
            var reloads = save.NumReloads;
            var boundary = RunCheckpoints.TraceBoundary(save);
            var entry = save.VisitedMapCoords.Count > 0 && RunCheckpoints.Location(save) is { } location
                ? new Entry(store, path, bytes, save.CurrentActIndex, save.VisitedMapCoords[^1],
                    location.Floor, save.PreFinishedRoom == null, save.StartTime, state.CrystalSphere)
                : null;
            stage = "write";
            if (synchronous)
                store.WriteFile(path, bytes);
            else
                await store.WriteFileAsync(path, bytes);
            RunCheckpoints.Written(attempt, entry, state.Comparison);
            if (state.Comparison.NewCheckpointId is { } id)
                FloorArchive.Enqueue(state.RunId, archive => archive.Write(id, bytes));
            DecisionTrace.Record("checkpoint-written", () => new { reloads, boundary },
                () => new { run = state.RunId, seed = state.Seed, attempt = attempt?.ForRecord(), floor, build = ModEntry.GameBuild, version = ModEntry.TraceVersion });
            stage = "saved callback (write completed)";
            saved?.Invoke();
        }
        catch (Exception error)
        {
            Log.Error($"Seedline: checkpoint {stage} failed; path={path}; {RunCheckpoints.Describe(save)}\n{error}");
            throw;
        }
    }

    internal static ReadSaveResult<SerializableRun> Read(ISaveStore store, string path, int gameSchema,
        MigrationManager? vanilla = null)
    {
        ModEntry.LogLoadedMods();
        var selectedPath = path;
        var context = "run=unknown";
        var primaryFailure = "";
        try
        {
            var primary = ReadOne(store, path, gameSchema, ref context, vanilla);
            if (primary.Success || primary.Status is not (ReadSaveStatus.FileNotFound or ReadSaveStatus.JsonParseError or ReadSaveStatus.FileEmpty))
                return primary;

            primaryFailure = $"primary={primary.Status} {primary.ErrorMessage}; {context}";
            selectedPath = path + ".backup";
            context = "run=unknown";
            var backup = ReadOne(store, selectedPath, gameSchema, ref context, vanilla, backup: true);
            if (backup.Success)
            {
                Log.Warn($"Seedline: recovered complete checkpoint from {selectedPath}; {primaryFailure}; {RunCheckpoints.Describe(backup.SaveData!)}.");
                return backup;
            }
            if (primary.Status != ReadSaveStatus.FileNotFound || backup.Status != ReadSaveStatus.FileNotFound)
                Log.Error($"Seedline: checkpoint read failed; files preserved; path={path}; {primaryFailure}; backup={backup.Status} {backup.ErrorMessage}; {context}.");
            return primary.Status == ReadSaveStatus.FileNotFound ? backup : primary;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or SaveException)
        {
            Log.Error($"Seedline: checkpoint load rejected; files preserved; path={selectedPath}; {context}; {primaryFailure}\n{error}");
            return new ReadSaveResult<SerializableRun>(ReadSaveStatus.ValidationFailed, error.Message);
        }
    }

    private static ReadSaveResult<SerializableRun> ReadOne(ISaveStore store, string path, int gameSchema, ref string context,
        MigrationManager? vanilla, bool backup = false)
    {
        if (!store.FileExists(path))
            return new ReadSaveResult<SerializableRun>(ReadSaveStatus.FileNotFound);
        var json = store.ReadFile(path);
        if (string.IsNullOrWhiteSpace(json))
            return new ReadSaveResult<SerializableRun>(ReadSaveStatus.FileEmpty);
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                root.TryGetProperty("seedline", out var state);
                var floor = root.TryGetProperty("map_point_history", out var history) && history.ValueKind == JsonValueKind.Array
                    ? history.EnumerateArray().Where(act => act.ValueKind == JsonValueKind.Array).Sum(act => act.GetArrayLength()).ToString()
                    : "unknown";
                context = $"run={Field(state, "run_id")}; seed={Field(state, "seed")}; act_index={Field(root, "current_act_index")}; floor={floor}";
            }
            var result = vanilla != null && Bypasses(root)
                ? vanilla.LoadSave<SerializableRun>(path)
                : new ReadSaveResult<SerializableRun>(RunCheckpoints.Decode(root, gameSchema, allowUnmarked: true));
            if (backup && result.SaveData is { } save && SeededRunOptOut.IsMarked(save) && root.TryGetProperty("_ritsulib", out var ritsu))
            {
                RitsuBridge.CheckConfiguration(true);
                var payload = RitsuBridge.Read(ritsu)!;
                // Reject an incompatible payload here, before the load postfix can run.
                RitsuBridge.Attach(save, payload);
                return new InactiveBackup(result, payload);
            }
            return result;
        }
        catch (JsonException error)
        {
            if (vanilla != null && repairJson(vanilla, json) is { } repaired)
            {
                // Inspect repaired JSON only to route bypassed modes; never repair a Seedline checkpoint.
                using var document = JsonDocument.Parse(repaired);
                if (Bypasses(document.RootElement))
                    return vanilla.LoadSave<SerializableRun>(path);
            }
            context += $"\n{error}";
            return new ReadSaveResult<SerializableRun>(ReadSaveStatus.JsonParseError, error.Message);
        }
    }

    private static bool Bypasses(JsonElement root) => root.ValueKind == JsonValueKind.Object &&
        !root.TryGetProperty("seedline", out _) && root.TryGetProperty("game_mode", out var mode) &&
        mode.ValueKind == JsonValueKind.String && Enum.TryParse<GameMode>(mode.GetString(), true, out var value) &&
        (RunScope.Bypasses(value) || root.TryGetProperty(SeededRunOptOut.SavedName, out var inactive) && inactive.ValueKind == JsonValueKind.True ||
            root.TryGetProperty("modifiers", out var modifiers) && HasUnsupportedModifier(modifiers));

    private static bool HasUnsupportedModifier(JsonElement modifiers)
    {
        if (modifiers.ValueKind != JsonValueKind.Array) return false;
        var unsupported = false;
        foreach (var modifier in modifiers.EnumerateArray())
        {
            if (modifier.ValueKind != JsonValueKind.Object || !modifier.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.String) return false;
            // Only a well-formed modifier list can route a save without an envelope to vanilla.
            try { unsupported |= !RunScope.Supports(ModelId.Deserialize(id.GetString()!)); }
            catch (Exception error) when (error is JsonException or ArgumentException) { return false; }
        }
        return unsupported;
    }

    private static string Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.GetRawText() : "unknown";
}
