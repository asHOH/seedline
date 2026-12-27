using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text.Json;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace Seedline;

// Checkpoint bytes are opaque here.
internal sealed class FloorArchive(Guid runId, Func<string, bool> exists, Func<string, byte[]?> read,
    Func<string, byte[], bool> write, Func<string, bool> delete)
{
    private const int MaxManifest = 64 * 1024;
    internal const int MaxExpanded = 32 * 1024 * 1024;
    internal readonly record struct Entry(Guid Id, int Length);
    private sealed record Manifest(int Version, Guid Run, Entry[] Entries);

    private static readonly object gate = new();
    internal static Task Pending { get; private set; } = Task.CompletedTask;

    // Bind account storage on the caller thread. Pack behind the writes already accepted for the run.
    internal static void Enqueue(Guid runId, Action<FloorArchive> work)
    {
        FloorArchive archive;
        try { archive = Open(runId); }
        catch (Exception error)
        {
            Log.Warn($"Seedline: floor archive unavailable: {error.Message}");
            return;
        }
        lock (gate)
            Pending = Pending.ContinueWith(_ =>
            {
                try { work(archive); }
                catch (Exception error) { Log.Warn($"Seedline: floor archive update failed: {error.Message}"); }
            }, TaskScheduler.Default);
    }

    internal static FloorArchive Open(Guid runId)
    {
        var storage = ModStorage.For(ModEntry.Id);
        return new(runId, storage.Exists, storage.ReadBytes, storage.WriteBytes, storage.Delete);
    }

    // ModStorage allows 72 characters for the entire relative name.
    private string Loose(Guid id) => $"floor/{runId:N}/{id:N}";
    private string PackName => $"floor/{runId:N}/pack";

    internal bool Write(Guid id, byte[] bytes) =>
        id != Guid.Empty && bytes.Length is > 0 and <= MaxExpanded && !exists(Loose(id)) &&
        Encode(runId, new() { [id] = bytes }) is { } file && write(Loose(id), file);

    internal byte[]? Read(Guid id) => Find(Decode(runId, read(PackName)), id)?.ToArray();

    private ReadOnlyMemory<byte>? Find(Dictionary<Guid, ReadOnlyMemory<byte>>? pack, Guid id)
    {
        if (pack != null && pack.TryGetValue(id, out var packed)) return packed;
        var loose = Decode(runId, read(Loose(id)), loose: true);
        if (loose != null && loose.TryGetValue(id, out var copy)) return copy;
        return null;
    }

    // A single history can reference part of an earlier pack plus new loose checkpoints.
    // Expand the pack once and never include the other branch in a shared run.
    internal Dictionary<Guid, ReadOnlyMemory<byte>>? Select(IEnumerable<Guid> ids)
    {
        var pack = Decode(runId, read(PackName));
        var selected = new Dictionary<Guid, ReadOnlyMemory<byte>>();
        var total = 0;
        foreach (var id in ids.Distinct())
        {
            if (Find(pack, id) is not { } bytes) continue;
            if (bytes.Length > MaxExpanded - total) return null;
            total += bytes.Length;
            selected.Add(id, bytes);
        }
        return selected;
    }

    internal void Pack(IEnumerable<Guid> history)
    {
        // A later branch can share the run ID and depend on entries only the first pack contains.
        if (exists(PackName) || Select(history) is not { Count: > 0 } entries ||
            Encode(runId, entries) is not { } file || !write(PackName, file)) return;
        foreach (var id in entries.Keys) delete(Loose(id));
    }

    internal static byte[]? Encode(Guid run, Dictionary<Guid, ReadOnlyMemory<byte>> entries)
    {
        var manifest = new Manifest(1, run, entries.Select(e => new Entry(e.Key, e.Value.Length)).ToArray());
        var header = JsonSerializer.SerializeToUtf8Bytes(manifest);
        if (header.Length > MaxManifest) return null;

        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write(header.Length);
        writer.Write(header);
        using (var brotli = new BrotliStream(file, CompressionLevel.Optimal, leaveOpen: true))
            foreach (var bytes in entries.Values) brotli.Write(bytes.Span);
        writer.Write(Crc32.HashToUInt32(file.GetBuffer().AsSpan(0, (int)file.Length)));
        return file.ToArray();
    }

    internal static Dictionary<Guid, ReadOnlyMemory<byte>>? Decode(Guid run, ReadOnlyMemory<byte> file, bool loose = false) =>
        ReadPack(run, file)?.Decode(loose);

    // Version and owner are common to all packs. A newer payload need not use the same index.
    internal static CheckpointPack? ReadPack(Guid run, ReadOnlyMemory<byte> bytes)
    {
        var file = bytes.Span;
        if (file.Length < 8 || Crc32.HashToUInt32(file[..^4]) != BinaryPrimitives.ReadUInt32LittleEndian(file[^4..]))
            return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(file);
        if (length is <= 0 or > MaxManifest || length >= file.Length - 8) return null;
        try
        {
            using var document = JsonDocument.Parse(bytes.Slice(4, length));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var format) || format <= 0 ||
                !root.TryGetProperty("Run", out var owner) || owner.ValueKind != JsonValueKind.String ||
                !owner.TryGetGuid(out var id) || id != run) return null;
            if (format != 1) return new(null, default);
            if (!root.TryGetProperty("Entries", out var index) || index.Deserialize<Entry[]>() is not { Length: > 0 } entries)
                return null;
            return new(entries, bytes[(4 + length)..^4]);
        }
        catch (JsonException) { return null; }
    }

    internal sealed class CheckpointPack(Entry[]? entries, ReadOnlyMemory<byte> payload)
    {
        internal bool Supported => entries != null;

        internal Dictionary<Guid, ReadOnlyMemory<byte>>? Decode(bool loose = false)
        {
            if (entries == null || loose && entries.Length != 1) return null;
            var total = 0;
            foreach (var entry in entries)
            {
                if (entry.Length <= 0 || entry.Length > MaxExpanded - total) return null;
                total += entry.Length;
            }

            var compressed = payload.Span;
            var raw = new byte[total];
            using var decoder = new BrotliDecoder();
            if (decoder.Decompress(compressed, raw, out var consumed, out var written) != OperationStatus.Done ||
                consumed != compressed.Length || written != total) return null;
            var result = new Dictionary<Guid, ReadOnlyMemory<byte>>(entries.Length);
            var offset = 0;
            foreach (var entry in entries)
            {
                if (!result.TryAdd(entry.Id, raw.AsMemory(offset, entry.Length))) return null;
                offset += entry.Length;
            }
            return result;
        }
    }
}
