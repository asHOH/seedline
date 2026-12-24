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
    private const int MaxExpanded = 32 * 1024 * 1024;
    private readonly record struct Entry(Guid Id, int Length);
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
        Publish(Loose(id), [(id, bytes)]);

    internal byte[]? Read(Guid id) => Decode(read(PackName), id, loose: false) ?? ReadLoose(id);

    private byte[]? ReadLoose(Guid id) => Decode(read(Loose(id)), id, loose: true);

    internal void Pack(IEnumerable<Guid> history)
    {
        // A later branch can share the run ID and depend on entries only the first pack contains.
        if (exists(PackName)) return;
        List<(Guid Id, byte[] Bytes)> entries = [];
        var total = 0;
        foreach (var id in history.Distinct())
        {
            if (ReadLoose(id) is not { } bytes) continue;
            if (bytes.Length > MaxExpanded - total) return;
            total += bytes.Length;
            entries.Add((id, bytes));
        }

        if (entries.Count == 0 || !Publish(PackName, entries)) return;
        foreach (var entry in entries) delete(Loose(entry.Id));
    }

    private bool Publish(string name, List<(Guid Id, byte[] Bytes)> entries)
    {
        var manifest = new Manifest(1, runId, entries.Select(e => new Entry(e.Id, e.Bytes.Length)).ToArray());
        var header = JsonSerializer.SerializeToUtf8Bytes(manifest);
        if (header.Length > MaxManifest) return false;

        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write(header.Length);
        writer.Write(header);
        using (var brotli = new BrotliStream(file, CompressionLevel.Optimal, leaveOpen: true))
            foreach (var entry in entries) brotli.Write(entry.Bytes);
        writer.Write(Crc32.HashToUInt32(file.GetBuffer().AsSpan(0, (int)file.Length)));
        return write(name, file.ToArray());
    }

    private byte[]? Decode(ReadOnlySpan<byte> file, Guid id, bool loose)
    {
        if (file.Length < 8 || Crc32.HashToUInt32(file[..^4]) != BinaryPrimitives.ReadUInt32LittleEndian(file[^4..]))
            return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(file);
        if (length is <= 0 or > MaxManifest || length > file.Length - 8) return null;
        Manifest? manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(file.Slice(4, length)); }
        catch (JsonException) { return null; }
        if (manifest is not { Version: 1, Entries: { } entries } || manifest.Run != runId ||
            loose && entries.Length != 1) return null;

        var total = 0;
        var start = -1;
        var size = 0;
        foreach (var entry in entries)
        {
            if (entry.Length <= 0 || entry.Length > MaxExpanded - total) return null;
            if (entry.Id == id)
            {
                if (start >= 0) return null;
                start = total;
                size = entry.Length;
            }
            total += entry.Length;
        }
        if (start < 0) return null;

        var compressed = file[(4 + length)..^4];
        var raw = new byte[total];
        using var decoder = new BrotliDecoder();
        if (decoder.Decompress(compressed, raw, out var consumed, out var written) != OperationStatus.Done ||
            consumed != compressed.Length || written != total) return null;
        return size == total ? raw : raw.AsSpan(start, size).ToArray();
    }
}
