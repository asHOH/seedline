using System.IO.Compression;
using System.Text.Json;

namespace Seedline;

internal static class ComparisonReport
{
    internal sealed record Side(Guid? RunId, long StartTime, int? SelectedFloor, int? PinnedFloor, byte[] History);

    private sealed class Coverage(Side side)
    {
        private readonly SortedDictionary<int, int> floors = [];
        private int count;

        internal void Include(int? floor)
        {
            count++;
            if (floor is int n) floors[n] = floors.GetValueOrDefault(n) + 1;
        }

        private int? RecordsAt(int? floor) => floor is int n && side.RunId.HasValue ? floors.GetValueOrDefault(n) : null;

        internal object Summary() => new
        {
            run_id = side.RunId,
            start_time = side.StartTime,
            selected_floor = side.SelectedFloor,
            selected_floor_records = RecordsAt(side.SelectedFloor),
            pinned_floor = side.PinnedFloor,
            pinned_floor_records = RecordsAt(side.PinnedFloor),
            trace = side.RunId == null ? "missing_run_id" : count == 0 ? "no_records_retained" : "retained_records_only",
            records = count,
            recorded_floors = floors.Keys
        };
    }

    internal static void Write(Stream output, Side left, Side right, byte[] screenshot, string logDirectory, Func<string, string> sanitize)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        void Add(string name, byte[] bytes)
        {
            using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
            entry.Write(bytes);
        }

        Add("left.run", left.History);
        Add("right.run", right.History);
        Add("screenshot.png", screenshot);
        var a = new Coverage(left);
        var b = new Coverage(right);
        var skipped = 0;
        var unreadable = new List<string>();
        using (var writer = new StreamWriter(zip.CreateEntry("decisions.jsonl", CompressionLevel.Fastest).Open()))
        {
            foreach (var file in new[] { "decisions.previous.jsonl", "decisions.jsonl" })
            {
                var path = Path.Combine(logDirectory, file);
                foreach (var line in ReadLines(path, unreadable))
                {
                    try
                    {
                        using var document = JsonDocument.Parse(line);
                        var record = document.RootElement;
                        if (record.ValueKind != JsonValueKind.Object || !record.TryGetProperty("context", out var context) ||
                            context.ValueKind != JsonValueKind.Object) continue;
                        // run-start fires before RunManager exposes the active run.
                        var run = RunId(context);
                        var floor = Floor(context);
                        if (record.TryGetProperty("data", out var data) && RunId(data) is { } explicitRun)
                        {
                            if (run.HasValue && run != explicitRun) continue;
                            run = explicitRun;
                            floor ??= Floor(data);
                        }
                        if (!run.HasValue) continue;
                        if (run != left.RunId && run != right.RunId) continue;
                        if (run == left.RunId) a.Include(floor);
                        if (run == right.RunId) b.Include(floor);
                        writer.WriteLine(sanitize(line));
                    }
                    catch (JsonException) { skipped++; }
                }
            }
        }
        Add("comparison.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = 1,
            left = a.Summary(),
            right = b.Summary(),
            malformed_lines = skipped,
            unreadable_files = unreadable
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static Guid? RunId(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("run", out var id) &&
        id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var run) ? run : null;

    private static int? Floor(JsonElement element) =>
        element.TryGetProperty("floor", out var floor) && int.TryParse(floor.ToString(), out var n) ? n : null;

    private static IEnumerable<string> ReadLines(string path, List<string> unreadable)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { yield break; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable.Add(Path.GetFileName(path));
            yield break;
        }
        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = reader.ReadLine(); }
                catch (IOException)
                {
                    unreadable.Add(Path.GetFileName(path));
                    yield break;
                }
                if (line == null) yield break;
                yield return line;
            }
        }
    }
}
