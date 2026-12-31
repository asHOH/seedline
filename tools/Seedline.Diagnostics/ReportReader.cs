using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline.Diagnostics;

internal sealed record Report(History Left, History Right, int? FloorA, int? FloorB, List<string> Warnings);

internal static class ReportReader
{
    private static JsonObject Read(ZipArchiveEntry entry)
    {
        if (entry.Length > 32 * 1024 * 1024) throw new InvalidDataException("History or manifest exceeds 32 MiB.");
        using var stream = entry.Open();
        return JsonNode.Parse(stream)?.AsObject() ?? throw new InvalidDataException("Empty history or manifest.");
    }

    internal static IEnumerable<History> Histories(ZipArchive zip, Action<string> warn)
    {
        long budget = 512L * 1024 * 1024;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName is not ("left.run" or "right.run") &&
                !(entry.FullName.StartsWith("saves/", StringComparison.Ordinal) &&
                  entry.FullName.Contains("/history/", StringComparison.Ordinal) &&
                  entry.FullName.EndsWith(".run", StringComparison.Ordinal))) continue;
            budget -= entry.Length;
            if (budget < 0) throw new InvalidDataException("History data exceeds 512 MiB.");
            History run;
            try
            {
                var history = Read(entry);
                if ((bool?)history["seedline"] != true || history["players"] is not JsonArray { Count: 1 }) continue;
                if (history["seedline_comparison"] is JsonValue packed)
                {
                    var records = PackedComparison.Unpack(packed, out var expanded);
                    budget -= expanded;
                    if (budget < 0) throw new InvalidDataException("History data exceeds 512 MiB.");
                    if (records == null || entry.Length + expanded > 32 * 1024 * 1024)
                        throw new InvalidDataException("Invalid compressed history.");
                    history["seedline_comparison"] = records;
                }
                run = new History(history);
                if (run.Start < 0 || string.IsNullOrEmpty(run.Seed) || string.IsNullOrEmpty(run.Character) || run.Ascension == null)
                    throw new InvalidDataException("Missing run metadata.");
            }
            catch (Exception error) when (budget >= 0 && error is JsonException or InvalidOperationException or InvalidDataException or FormatException)
            {
                warn($"Skipped invalid history {entry.Name}.");
                continue;
            }
            yield return run;
        }
    }

    internal static Report Load(ZipArchive zip, string? left = null, string? right = null, int? a = null, int? b = null)
    {
        var warnings = new List<string>();
        History x, y;
        if (zip.GetEntry("comparison.json") is { } manifest)
        {
            if (left != null || right != null) throw new ArgumentException("Comparison ZIPs already specify the pair.");
            var meta = Read(manifest);
            if ((int?)meta["format"] != 1) throw new InvalidDataException("Unknown report format.");
            History Side(string name)
            {
                var entry = zip.GetEntry(name + ".run") ?? throw new InvalidDataException($"Missing {name} history.");
                var run = new History(Read(entry));
                var side = meta[name] ?? throw new InvalidDataException($"Missing {name} metadata.");
                if (run.Start != (long?)side["start_time"] || side["run_id"] != null && run.Id != Guid.Parse((string)side["run_id"]!))
                    throw new InvalidDataException($"Mismatched {name} history.");
                return run;
            }
            x = Side("left");
            y = Side("right");
            if (a == null && b == null)
            {
                a = (int?)meta["left"]!["pinned_floor"] ?? (int?)meta["left"]!["selected_floor"];
                b = (int?)meta["right"]!["pinned_floor"] ?? (int?)meta["right"]!["selected_floor"];
                if (a == null != (b == null)) warnings.Add("One side has no corresponding selected floor. Use --floors to compare two specific rooms.");
            }
            if ((int?)meta["malformed_lines"] > 0 || meta["unreadable_files"] is JsonArray { Count: > 0 })
                warnings.Add("The exporter reported unreadable or malformed trace data.");
        }
        else
        {
            if (left == null || right == null) throw new ArgumentException("Use --list, then pass --left and --right for a full ZIP.");
            bool Match(History h, string key) => h.Start.ToString() == key || Guid.TryParse(key, out var id) && h.Id == id;
            var matches = Histories(zip, warnings.Add).Where(h => Match(h, left) || Match(h, right)).Take(3).ToArray();
            History Resolve(string key) => matches.Where(h => Match(h, key)).ToArray() is [var h] ? h :
                throw new InvalidDataException($"Missing or ambiguous run {key}. Use --list to check identifiers.");
            x = Resolve(left);
            y = Resolve(right);
            if (x == y) throw new ArgumentException("Select two different histories.");
        }
        x.Validate(a);
        y.Validate(b);
        if (x.Seed != y.Seed || x.Character != y.Character) throw new InvalidDataException("Seed and character must match.");
        var shared = x.Id.HasValue && x.Id == y.Id;
        if (shared) warnings.Add("Shared run ID. Only records with matching attempt cutoffs are used.");
        var skipped = 0;
        string[] names = zip.GetEntry("comparison.json") != null
            ? ["decisions.jsonl"] : ["logs/seedline/decisions.previous.jsonl", "logs/seedline/decisions.jsonl"];
        foreach (var name in names)
        {
            if (zip.GetEntry(name) is not { } file) continue;
            if (file.Length > 80 * 1024 * 1024) throw new InvalidDataException("Trace file exceeds 80 MiB.");
            using var reader = new StreamReader(file.Open());
            while (reader.ReadLine() is { } line)
            {
                try
                {
                    if (JsonNode.Parse(line) is not JsonObject record || record["context"] is not JsonObject context ||
                        record["data"] is not JsonObject data) { skipped++; continue; }
                    var owner = History.GuidOf(context["run"]);
                    var explicitRun = History.GuidOf(data["run"]);
                    if (owner.HasValue && explicitRun.HasValue && owner != explicitRun) { skipped++; continue; }
                    if ((owner ?? explicitRun) is not Guid run) continue;
                    if (x.Id == run) x.Observe(record, context, data, shared);
                    if (y.Id == run) y.Observe(record, context, data, shared);
                }
                catch (JsonException) { skipped++; }
            }
        }
        if (skipped != 0) warnings.Add($"Skipped {skipped} malformed or unscoped trace records.");
        return new(x, y, a, b, warnings);
    }
}
