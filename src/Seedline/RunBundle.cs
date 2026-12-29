using System.Buffers.Binary;
using System.Globalization;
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

namespace Seedline;

internal enum ImportOutcome { New, Existing, Restored }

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

    internal static string ExportName(DateTime start, string character, string seed)
    {
        static bool Allowed(char c) => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '\'' or '’' ||
            char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
        static string Part(string text) => new(text.Take(64).Select(c => Allowed(c) ? c : '_').ToArray());
        return FormattableString.Invariant($"{start:yyyy-MM-dd HHmm} - {Part(character)} - {Part(seed)}{Extension}");
    }

    internal static async Task<(string Path, int Included, int Total)> Export(SavedRun run, string path)
    {
        if (run.HistoryId.Source != HistorySource.Personal || !path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a personal run and a .seedline destination.");
        RequireHistoryVersion(run.History.SchemaVersion);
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
            var ids = ComparisonState.PackOrder(records);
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
        ValidateInventoryCounts(history);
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

    private static bool HasValidChecksum(ReadOnlySpan<byte> file) =>
        file.Length >= 16 && Crc32.HashToUInt32(file[..^4]) == BinaryPrimitives.ReadUInt32LittleEndian(file[^4..]);

    internal static (ReadOnlyMemory<byte> History, ReadOnlyMemory<byte> Pack) Split(byte[] file)
    {
        if (file.Length > MaxFile || !file.AsSpan().StartsWith("SLN"u8) || !HasValidChecksum(file))
            throw new InvalidDataException("Invalid Seedline file.");
        if (file[3] != '1') throw new NotSupportedException("Unsupported Seedline file version.");
        var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        var expanded = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        if (length <= 0 || length > file.Length - 16 || expanded is <= 0 or > MaxHistory)
            throw new InvalidDataException("Invalid run history length.");
        var history = new byte[expanded];
        if (!BrotliData.TryDecodeExact(file.AsSpan(12, length), history))
            throw new InvalidDataException("Invalid compressed run history.");
        return (history, file.AsMemory((12 + length)..^4));
    }

    private static void RequireHistoryVersion(int version)
    {
        if (version <= 0) throw new InvalidDataException("Invalid run history version.");
        if (version != SaveManager.Instance.GetLatestSchemaVersion<RunHistory>())
            throw new NotSupportedException("Unsupported run history version.");
    }

    // Native code allocates per slot and loops per upgrade. Both packet fields are eight bits.
    // Cards also occur inside relics, room history and pending rewards, not just the deck.
    internal static void ValidateInventoryCounts(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName ||
                !(reader.ValueTextEquals("max_potion_slot_count"u8) || reader.ValueTextEquals("current_upgrade_level"u8))) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetByte(out _))
                throw new InvalidDataException("Invalid potion slot count or card upgrade level in shared run.");
        }
    }

    private static void Validate(RunHistory history)
    {
        if (history.Players is not [{ Id: 1, Character.Category: "CHARACTER" } player] ||
            player.Deck?.All(c => c?.Id?.Category == "CARD") != true ||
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
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version))
            throw new InvalidDataException("Missing run history version.");
        RequireHistoryVersion(version);
        // A nested compressed value would bypass the shared history size and inventory checks.
        if (root.EnumerateObject().Any(p => p.NameEquals(RunHistoryLabels.ComparisonName) &&
            p.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null)))
            throw new InvalidDataException("Invalid shared comparison records.");
        ValidateInventoryCounts(json.Span);
        var history = root.Deserialize(JsonSerializationUtility.GetTypeInfo<RunHistory>());
        if (history == null || root.TryGetProperty(RunHistoryLabels.ComparisonName, out var comparison) &&
            comparison.ValueKind != JsonValueKind.Null && RunHistoryLabels.ComparisonRecords(history) == null)
            throw new InvalidDataException("Missing or damaged history records.");
        Validate(history);
        return history;
    }

    private static (RunHistory History, Dictionary<Guid, ReadOnlyMemory<byte>>? Entries) Open(byte[] file, bool decode)
    {
        var (json, bytes) = Split(file);
        var history = ReadHistory(json);
        var records = RunHistoryLabels.ComparisonRecords(history);
        FloorArchive.CheckpointPack? pack = null;
        if (!bytes.IsEmpty)
        {
            var run = RunId(records) ?? throw new InvalidDataException("Missing floor pack owner.");
            pack = FloorArchive.ReadPack(run, bytes) ?? throw new InvalidDataException("Invalid floor pack.");
        }
        if (records == null) return (history, null);
        RemoveLocators(records);
        var historyOnly = !RunComparisonData.KnownSchema(records);
        if (historyOnly && (records["schema_version"] is not JsonValue schema ||
            !schema.TryGetValue<int>(out var version) || version <= 0))
            throw new InvalidDataException("Invalid comparison version.");

        // SLN1 keeps checkpoint references stable across comparison versions.
        var newerPack = pack is { Supported: false };
        Dictionary<Guid, ReadOnlyMemory<byte>>? entries = null;
        if (decode && !newerPack)
        {
            if (pack != null) entries = pack.Decode() ?? throw new InvalidDataException("Invalid floor pack data.");
            var ids = ComparisonState.Checkpoints(records).Select(e => e.Id).ToArray();
            if (entries == null ? ids.Length != 0 : entries.Count != ids.Length || !entries.Keys.ToHashSet().SetEquals(ids))
                throw new InvalidDataException("The floor pack does not match the run history.");
        }
        if (!historyOnly && !newerPack) return (history, entries);

        limits.Add(history, new(historyOnly));
        foreach (var point in Enum.GetValues<ReplayPoint>()) records.Remove(ComparisonState.CheckpointField(point));
        return (history, null);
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

    internal sealed class StoredImportReadException() : IOException("Could not read the existing import.");
    internal sealed class StoredImportMismatchException() : IOException("The existing import differs from the selected file.");
    internal sealed class ImportWriteException() : IOException("Could not store the imported run.");

    internal static (HistoryFile File, int Checkpoints, ImportOutcome Outcome) Import(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MaxFile) throw new InvalidDataException("Invalid Seedline file size.");
        var file = new byte[stream.Length];
        stream.ReadExactly(file);
        var (history, entries) = Open(file, decode: true);
        var name = Name(history.StartTime, file);
        var storage = ModStorage.For(ModEntry.Id);
        var key = $"{Folder}/{name}";
        var outcome = ImportOutcome.New;
        if (storage.Exists(key))
        {
            var stored = storage.ReadBytes(key) ?? throw new StoredImportReadException();
            if (file.AsSpan().SequenceEqual(stored)) outcome = ImportOutcome.Existing;
            else if (HasValidChecksum(stored)) throw new StoredImportMismatchException();
            else outcome = ImportOutcome.Restored;
        }
        if (outcome != ImportOutcome.Existing && !storage.WriteBytes(key, file)) throw new ImportWriteException();
        return (new(HistorySource.Imported, name), entries?.Count ?? 0, outcome);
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
