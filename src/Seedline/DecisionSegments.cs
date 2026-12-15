using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;

namespace Seedline;

// The game's log collector reads everything under logs/ as text. Store binary segments outside it.
internal static class DecisionSegments
{
    internal const int MaxBytes = 8 * 1024 * 1024;
    internal const int Target = 128 * 1024;
    private const int MaxExpanded = 48 * 1024 * 1024;
    internal static readonly object Gate = new();

    internal static string Folder(string directory)
    {
        var parent = Directory.GetParent(directory);
        return parent?.Name == "logs" && parent.Parent != null
            ? Path.Combine(parent.Parent.FullName, "seedline-trace")
            : Path.Combine(directory, "segments");
    }

    private sealed record Segment(string File, long Index, int Length, long Stored);
    private static Segment[] ListSegments(string directory)
    {
        var folder = Folder(directory);
        if (!Directory.Exists(folder)) return [];
        var files = new List<Segment>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.segment"))
        {
            var name = Path.GetFileNameWithoutExtension(file.Name).Split('-');
            if (name.Length == 2 && long.TryParse(name[0], out var index) && int.TryParse(name[1], out var length) &&
                length is > 0 and <= MaxBytes)
                files.Add(new(file.FullName, index, length, file.Length));
        }
        return files.OrderBy(s => s.Index).ToArray();
    }

    // Called with Gate held. After a crash the segment is either the original JSONL or a complete gzip stream.
    internal static void Seal(string directory, string path, int budget)
    {
        var folder = Folder(directory);
        Directory.CreateDirectory(folder);
        var segments = ListSegments(directory);
        var length = checked((int)new FileInfo(path).Length);
        if (length == 0) return;
        var next = (segments.LastOrDefault()?.Index ?? 0) + 1;
        var destination = Path.Combine(folder, $"{next:D12}-{length}.segment");
        var temp = Path.Combine(folder, "writing.tmp");
        if (Path.GetFileName(path) == "decisions.jsonl")
        {
            // Keep the collector's active filename present even if compression is interrupted.
            File.WriteAllBytes(temp, []);
            File.Replace(temp, path, destination);
        }
        else File.Move(path, destination);
        try
        {
            using (var input = File.OpenRead(destination))
            using (var output = File.Create(temp))
            using (var gzip = new GZipStream(output, CompressionLevel.Fastest))
                input.CopyTo(gzip);
            if (new FileInfo(temp).Length < length)
                File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
        long stored = new FileInfo(destination).Length;
        long expanded = length;
        foreach (var segment in segments.Reverse())
        {
            stored += segment.Stored;
            expanded += segment.Length;
            if (stored > budget || expanded > MaxExpanded) File.Delete(segment.File);
        }
    }

    private sealed record Block(string Name, byte[] Bytes, int Length)
    {
        internal string Decode()
        {
            if (Bytes.Length == Length) return Encoding.UTF8.GetString(Bytes);
            // GZipStream can return the entire payload even if the trailer was cut off.
            if (Bytes.Length < 18 || BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(^4)) != Length)
                throw new InvalidDataException("Missing or invalid decision segment trailer.");
            using var gzip = new GZipStream(new MemoryStream(Bytes), CompressionMode.Decompress);
            var raw = new byte[Length];
            gzip.ReadExactly(raw);
            if (gzip.ReadByte() != -1 || Crc32.HashToUInt32(raw) != BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(^8)))
                throw new InvalidDataException("Damaged decision segment.");
            return Encoding.UTF8.GetString(raw);
        }
    }

    // Snapshot only the stored bytes under the writer lock. Decompress and filter after releasing it.
    internal static IEnumerable<string> Blocks(string directory, List<string> unreadable, bool newestFirst = false, bool includePrevious = true)
    {
        var blocks = new List<Block>();
        void Capture(string file, int? length = null)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > MaxBytes) throw new InvalidDataException("Oversized decision log.");
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                blocks.Add(new(Path.GetFileName(file), bytes, length ?? bytes.Length));
            }
            catch (Exception e) when (length == null && e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                unreadable.Add(Path.GetFileName(file));
            }
        }
        lock (Gate)
        {
            if (includePrevious) Capture(Path.Combine(directory, "decisions.previous.jsonl"));
            try
            {
                foreach (var segment in ListSegments(directory)) Capture(segment.File, segment.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable.Add("seedline-trace");
            }
            Capture(Path.Combine(directory, "decisions.jsonl"));
        }
        if (newestFirst) blocks.Reverse();
        foreach (var block in blocks)
        {
            string text;
            try { text = block.Decode(); }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                unreadable.Add(block.Name);
                continue;
            }
            yield return text;
        }
    }

    internal static IEnumerable<string> Lines(string directory, List<string> unreadable)
    {
        foreach (var block in Blocks(directory, unreadable))
        {
            using var reader = new StringReader(block);
            while (reader.ReadLine() is { } line) yield return line;
        }
    }
}
