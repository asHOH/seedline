using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Migrations;

namespace Seedline;

// One Brotli history followed by an optional floor pack. Browsing never expands the checkpoints.
internal static class RunBundle
{
    private const int MaxHistory = 8 * 1024 * 1024;
    private const int MaxFile = MaxHistory + FloorArchive.MaxExpanded + 1024 * 1024;
    private const string Folder = "imports";
    private const string Extension = ".seedline";

    // Do not mistake a newer comparison format for a legacy run with no build evidence.
    internal sealed record ImportLimit(bool HistoryOnly);
    private static readonly ConditionalWeakTable<RunHistory, ImportLimit> limits = new();
    internal static ImportLimit? Limit(RunHistory history) => limits.TryGetValue(history, out var limit) ? limit : null;

    internal static string ExportName(string character, int ascension, string seed, DateTime date)
    {
        static string Part(string text) => new(text.Take(64)
            .Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return FormattableString.Invariant($"Seedline-{Part(character)}-A{ascension}-{Part(seed)}-{date:yyyy-MM-dd}{Extension}");
    }

    internal static async Task<(string Path, int Included, int Total)> Export(SavedRun run, string path)
    {
        if (run.HistoryId.Source != HistorySource.Personal || !path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a personal run and a .seedline destination.");
        Validate(run.History);
        var json = RunHistoryLabels.SerializeHistory(run.History);
        await FloorArchive.Pending;
        var archive = RunId(run.Records) is { } id ? FloorArchive.Open(id) : null;
        return await Task.Run(() =>
        {
            var (file, included, total) = Create(json, archive);
            var temporary = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");
            var output = new FileStream(temporary, FileMode.CreateNew);
            try
            {
                using (output) output.Write(file);
                var destination = path;
                for (var copy = 2; ; copy++)
                {
                    try
                    {
                        File.Move(temporary, destination);
                        return (destination, included, total);
                    }
                    catch (IOException) when (File.Exists(destination))
                    {
                        destination = $"{path[..^Extension.Length]} ({copy}){Extension}";
                    }
                }
            }
            finally { File.Delete(temporary); }
        });
    }

    private static Guid? RunId(JsonObject? records) =>
        records?["run_id"] is JsonValue id && id.TryGetValue<string>(out var text) &&
        Guid.TryParse(text, out var run) && run != Guid.Empty &&
        records["history_revision"] is JsonValue value && value.TryGetValue<string>(out var ending) &&
        Guid.TryParse(ending, out var revision) && revision != Guid.Empty ? run : null;

    private static IEnumerable<(int Floor, Guid Id)> References(JsonObject records) =>
        Enum.GetValues<ReplayPoint>().SelectMany(p => ComparisonState.FloorEntries(records, p));

    private static void RemoveLocators(JsonObject records)
    {
        records.Remove("replay_prefix");
        if (records["replay_source"] is JsonObject source) source.Remove("history");
    }

    internal static (byte[] File, int Included, int Total) Create(string json, FloorArchive? archive)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        byte[] pack = [];
        var included = 0;
        var total = 0;
        if (root[RunHistoryLabels.ComparisonName] is JsonObject records)
        {
            RemoveLocators(records);
            // Keep similar saves together in the Brotli stream. Stable sorting puts entry before victory.
            var ids = References(records).OrderBy(e => e.Floor).Select(e => e.Id).ToArray();
            total = ids.Length;
            Dictionary<Guid, ReadOnlyMemory<byte>> entries = [];
            if (ids.Length != 0 && RunId(records) is { } run && archive != null)
            {
                entries = archive.Select(ids) ?? throw new InvalidDataException("Run checkpoints exceed the archive size limit.");
                included = entries.Count;
                if (included > 0)
                {
                    foreach (var (id, bytes) in entries)
                    {
                        if (bytes.Span.IndexOf("\"replay_source\""u8) < 0) continue;
                        var save = JsonNode.Parse(bytes.Span)!;
                        RemoveLocators(save["seedline"]!["comparison"]!.AsObject());
                        entries[id] = JsonSerializer.SerializeToUtf8Bytes(save);
                    }
                    pack = FloorArchive.Encode(run, entries) ?? throw new InvalidDataException("Too many checkpoints.");
                }
            }
            foreach (var kind in Enum.GetValues<ReplayPoint>())
            {
                var field = ComparisonState.CheckpointField(kind);
                var kept = ComparisonState.FloorEntries(records, kind).Where(e => entries.ContainsKey(e.Id))
                    .Select(e => new JsonArray(e.Floor, e.Id.ToString())).ToArray();
                if (kept.Length == 0) records.Remove(field);
                else records[field] = new JsonArray(kept);
            }
        }
        var history = JsonSerializer.SerializeToUtf8Bytes(root);
        if (history.Length > MaxHistory) throw new InvalidDataException("Run history exceeds the size limit.");
        using var compressed = new MemoryStream();
        using (var brotli = new BrotliStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            brotli.Write(history);
        var length = (int)compressed.Length;
        var file = new byte[16 + length + pack.Length];
        "SLN1"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), history.Length);
        compressed.GetBuffer().AsSpan(0, length).CopyTo(file.AsSpan(12));
        pack.CopyTo(file, 12 + length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(^4), Crc32.HashToUInt32(file.AsSpan(..^4)));
        return (file, included, total);
    }

    internal static (ReadOnlyMemory<byte> History, ReadOnlyMemory<byte> Pack) Split(byte[] file)
    {
        if (file.Length is < 16 or > MaxFile || !file.AsSpan(0, 3).SequenceEqual("SLN"u8) ||
            Crc32.HashToUInt32(file.AsSpan(..^4)) != BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(^4)))
            throw new InvalidDataException("Invalid Seedline file.");
        if (file[3] != '1') throw new NotSupportedException("Unsupported Seedline file version.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        var expanded = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        if (length <= 0 || length > file.Length - 16 || expanded is <= 0 or > MaxHistory)
            throw new InvalidDataException("Invalid run history length.");
        var history = new byte[expanded];
        using var decoder = new BrotliDecoder();
        if (decoder.Decompress(file.AsSpan(12, length), history, out var consumed, out var written) != OperationStatus.Done ||
            consumed != length || written != expanded)
            throw new InvalidDataException("Invalid compressed run history.");
        return (history, file.AsMemory((12 + length)..^4));
    }

    private static void Validate(RunHistory history)
    {
        if (history.SchemaVersion > 0 && history.SchemaVersion != SaveManager.Instance.GetLatestSchemaVersion<RunHistory>())
            throw new NotSupportedException("Unsupported run history version.");

        // Native history allocates one control per slot and applies each card upgrade in a loop.
        // Both counts are eight-bit fields in the game's serialized player/card packets.
        if (history.SchemaVersion <= 0 ||
            history.Players is not [{ Id: 1, Character.Category: "CHARACTER", MaxPotionSlotCount: >= 0 and <= byte.MaxValue } player] ||
            player.Deck?.All(c => c is { Id.Category: "CARD", CurrentUpgradeLevel: >= 0 and <= byte.MaxValue }) != true ||
            player.Relics?.All(r => r?.Id?.Category == "RELIC") != true || player.Potions?.All(p => p?.Id?.Category == "POTION") != true ||
            player.Badges?.All(b => !string.IsNullOrWhiteSpace(b?.Id)) != true || !Enum.IsDefined(history.PlatformType) ||
            !SavedRun.Supports(history) || string.IsNullOrWhiteSpace(history.Seed) || RunComparisonData.AscensionGroup(history.Ascension) < 0 ||
            history.StartTime <= 0 || history.StartTime > DateTimeOffset.MaxValue.ToUnixTimeSeconds() ||
            !float.IsFinite(history.RunTime) || history.RunTime < 0 || history.RunTime >= TimeSpan.MaxValue.TotalSeconds ||
            history.KilledByEncounter == null || history.KilledByEvent == null ||
            history.Acts is not { Count: > 0 } || history.Acts.Any(a => a?.Category != "ACT") || history.MapPointHistory == null ||
            history.MapPointHistory.Count > history.Acts.Count || history.MapPointHistory.Any(a => a is not { Count: > 0 } ||
                a.Any(p => p?.PlayerStats is not [{ PlayerId: 1, CompletedQuests: not null }] ||
                    p.Rooms is not { Count: > 0 } || p.Rooms.Contains(null!))))
            throw new InvalidDataException("Invalid or unsupported single-player Seedline history.");
    }

    private static RunHistory ReadHistory(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schema_version", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version <= 0)
            throw new InvalidDataException("Missing run history version.");
        var saves = SaveManager.Instance;
        var latest = saves.GetLatestSchemaVersion<RunHistory>();
        var history = version == latest ? root.Deserialize(JsonSerializationUtility.GetTypeInfo<RunHistory>()) :
            MigrateHistory(document, saves, version, latest);
        if (history == null || root.TryGetProperty(RunHistoryLabels.ComparisonName, out var comparison) &&
            comparison.ValueKind != JsonValueKind.Null && RunHistoryLabels.ComparisonRecords(history) == null)
            throw new InvalidDataException("Missing or damaged history records.");
        Validate(history);
        return history;
    }

    private static RunHistory MigrateHistory(JsonDocument document, SaveManager saves, int version, int latest)
    {
        // Native LoadSave can repair, infer a version or salvage an incomplete save. Only apply
        // registered history migrations here. Schema 7 predates the game's supported histories.
        if (version < 8 || version > latest || ProfileReadStore.For(saves) is not { } store)
            throw new NotSupportedException("Unsupported run history version.");
        var steps = store.Migrations.GetMigrationsForType(typeof(RunHistory));
        var data = new MigratingData(document);
        while (version < latest)
        {
            var step = steps.FirstOrDefault(m => m.FromVersion == version);
            if (step == null || step.ToVersion <= version || step.ToVersion > latest)
                throw new NotSupportedException("No migration for this history.");
            try { data = step.Migrate(data); }
            catch (MigrationException e) { throw new InvalidDataException("Invalid older run history.", e); }
            version = step.ToVersion;
        }
        var history = data.ToObject<RunHistory>();
        var root = document.RootElement;
        if (!root.TryGetProperty("start_time", out var start) || start.ValueKind != JsonValueKind.Number ||
            !start.TryGetInt64(out var original) || history.StartTime != original)
            throw new InvalidDataException("Run history identity changed during migration.");
        return history;
    }

    private static (RunHistory History, Dictionary<Guid, ReadOnlyMemory<byte>>? Entries) Open(byte[] file, bool decode)
    {
        var (json, bytes) = Split(file);
        var history = ReadHistory(json);
        var records = RunHistoryLabels.ComparisonRecords(history);
        var historyOnly = records != null && !RunComparisonData.KnownSchema(records);
        if (historyOnly && (records!["schema_version"] is not JsonValue schema ||
            !schema.TryGetValue<int>(out var version) || version <= 0))
            throw new InvalidDataException("Invalid comparison version.");
        if (records != null) RemoveLocators(records);
        FloorArchive.CheckpointPack? pack = null;
        if (!bytes.IsEmpty)
        {
            if (RunId(records) is not { } run || FloorArchive.ReadPack(run, bytes) is not { } archive)
                throw new InvalidDataException("Invalid floor pack or owner.");
            pack = archive;
        }
        Dictionary<Guid, ReadOnlyMemory<byte>>? entries = null;
        if (decode && pack is not { Supported: false })
        {
            var ids = records == null ? [] : References(records).Select(e => e.Id).ToArray();
            entries = pack?.Decode();
            if (pack == null ? ids.Length != 0 :
                entries == null || entries.Count != ids.Length || !entries.Keys.ToHashSet().SetEquals(ids))
                throw new InvalidDataException("The floor pack does not match the run history.");
        }
        if (historyOnly || pack is { Supported: false })
        {
            limits.Add(history, new(historyOnly));
            foreach (var point in Enum.GetValues<ReplayPoint>()) records!.Remove(ComparisonState.CheckpointField(point));
            entries = null;
        }
        return (history, entries);
    }

    // The stable name belongs to the exact bytes, not to a sender's filename or account.
    internal static string Name(long start, byte[] file) =>
        $"{start}-{Convert.ToHexString(SHA256.HashData(file).AsSpan(0, 16))}{Extension}";

    internal static bool ValidName(string name)
    {
        var split = name.IndexOf('-');
        return split is > 0 and <= 12 && name.Length == split + 33 + Extension.Length &&
            name.EndsWith(Extension, StringComparison.Ordinal) && name[..split].All(char.IsAsciiDigit) &&
            name.Substring(split + 1, 32).All(char.IsAsciiHexDigitUpper);
    }

    internal sealed class StorageException() : IOException("Could not store the imported run.");

    internal static (HistoryFile File, int Checkpoints, bool AlreadyImported) Import(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MaxFile) throw new InvalidDataException("Invalid Seedline file size.");
        var file = new byte[stream.Length];
        stream.ReadExactly(file);
        var (history, entries) = Open(file, decode: true);
        var name = Name(history.StartTime, file);
        var storage = ModStorage.For(ModEntry.Id);
        var key = $"{Folder}/{name}";
        var exists = storage.Exists(key);
        if (exists ? !file.AsSpan().SequenceEqual(storage.ReadBytes(key)) : !storage.WriteBytes(key, file))
            throw new StorageException();
        return (new(HistorySource.Imported, name), entries?.Count ?? 0, exists);
    }

    internal static IEnumerable<string> Names()
    {
        try
        {
            return ModStorage.For(ModEntry.Id).List(Folder).Select(path => path[(Folder.Length + 1)..]).Where(ValidName).ToArray();
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: imported runs unavailable: {error.Message}");
            return [];
        }
    }

    private static (RunHistory History, Dictionary<Guid, ReadOnlyMemory<byte>>? Entries) Load(string name, bool decode)
    {
        if (!ValidName(name) || ModStorage.For(ModEntry.Id).ReadBytes($"{Folder}/{name}") is not { } file)
            throw new InvalidDataException("The imported run is unavailable.");
        var run = Open(file, decode);
        if (Name(run.History.StartTime, file) != name) throw new InvalidDataException("The imported run has changed.");
        return run;
    }

    internal static RunHistory? Read(string name)
    {
        try { return Load(name, decode: false).History; }
        catch (Exception error)
        {
            Log.Warn($"Seedline: could not read imported run: {error.Message}");
            return null;
        }
    }

    internal static (RunHistory History, byte[] Bytes) Checkpoint(string name, Guid id)
    {
        var (history, entries) = Load(name, decode: true);
        if (entries == null || !entries.TryGetValue(id, out var bytes))
            throw new InvalidDataException("The imported checkpoint is unavailable.");
        return (history, bytes.ToArray());
    }
}
