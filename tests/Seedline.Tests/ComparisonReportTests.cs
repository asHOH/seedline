using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class ComparisonReportTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("seedline-reports-").FullName;
    private readonly Guid left = Guid.NewGuid();
    private readonly Guid right = Guid.NewGuid();

    private static string Line(Guid run, int floor) =>
        JsonSerializer.Serialize(new { context = new { run, seed = "SAME", floor = floor.ToString() }, data = "sensitive" });

    private (JsonObject Summary, string[] Lines) Export(Guid? a, Guid? b)
    {
        using var stream = new MemoryStream();
        ComparisonReport.Write(stream, new(a, 11, 15, null, [1]), new(b, 22, null, 17, [2]), [3], directory,
            line => line.Replace("sensitive", "removed"));
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        Assert.Equal(["left.run", "right.run", "screenshot.png", "decisions.jsonl", "comparison.json"],
            zip.Entries.Select(e => e.FullName));
        using var manifest = zip.GetEntry("comparison.json")!.Open();
        using var reader = new StreamReader(zip.GetEntry("decisions.jsonl")!.Open());
        return (JsonNode.Parse(manifest)!.AsObject(), reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void FiltersBothFilesByRunNotSeedAndSkipsInterruptedRecords()
    {
        File.WriteAllLines(Path.Combine(directory, "decisions.previous.jsonl"),
            [Line(left, 2), Line(Guid.NewGuid(), 15), "{", "{}", Line(right, 17)]);
        var path = Path.Combine(directory, "decisions.jsonl");
        File.WriteAllLines(path, [Line(left, 15), Line(left, 15), """{"context":{"run":null}}"""]);
        using var live = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var (summary, lines) = Export(left, right);
        Assert.Equal(new[] { Line(left, 2), Line(right, 17), Line(left, 15), Line(left, 15) }
            .Select(l => l.Replace("sensitive", "removed")), lines);
        Assert.Equal(1, (int)summary["malformed_lines"]!);
        Assert.Equal(3, (int)summary["left"]!["records"]!);
        Assert.Equal(2, (int)summary["left"]!["selected_floor_records"]!);
        Assert.Equal("[2,15]", summary["left"]!["recorded_floors"]!.ToJsonString());
        Assert.Equal("retained_records_only", (string?)summary["right"]!["trace"]);
        Assert.Null(summary["right"]!["selected_floor"]);
        Assert.Null(summary["right"]!["selected_floor_records"]);
    }

    [Fact]
    public void MissingIdsAndExpiredLogsDoNotFallBackToOtherRuns()
    {
        File.WriteAllLines(Path.Combine(directory, "decisions.jsonl"), [Line(left, 2)]);
        var (summary, lines) = Export(null, right);
        Assert.Empty(lines);
        Assert.Equal("missing_run_id", (string?)summary["left"]!["trace"]);
        Assert.Equal("no_records_retained", (string?)summary["right"]!["trace"]);
        Assert.Equal(0, (int)summary["right"]!["pinned_floor_records"]!);
    }

    [Fact]
    public void IncludesRunStartBeforeContextExistsButNeverCombinesConflictingRuns()
    {
        var start = JsonSerializer.Serialize(new { kind = "run-start", context = new { run = (string?)null }, data = new { run = left } });
        var conflict = JsonSerializer.Serialize(new { context = new { run = left }, data = new { run = Guid.NewGuid() } });
        File.WriteAllLines(Path.Combine(directory, "decisions.jsonl"), [start, conflict]);
        var (summary, lines) = Export(left, right);
        Assert.Equal(start, Assert.Single(lines));
        Assert.Equal("[]", summary["left"]!["recorded_floors"]!.ToJsonString());
    }

    [Fact]
    public void CountsCheckpointPayloadFloorWhenManagerHasNone()
    {
        var restore = JsonSerializer.Serialize(new { context = new { run = left }, data = new { run = left, floor = 15 } });
        File.WriteAllLines(Path.Combine(directory, "decisions.jsonl"), [restore, Line(right, 20)]);
        var (summary, _) = Export(left, right);
        Assert.Equal(1, (int)summary["left"]!["selected_floor_records"]!);
        Assert.Equal(0, (int)summary["right"]!["pinned_floor_records"]!);
    }

    [Fact]
    public void CompressedSegmentsAreFilteredAndSanitizedWithTheLiveTail()
    {
        using var writer = new DecisionRecorder(() => directory, e => throw e, 512);
        foreach (var run in new[] { left, Guid.NewGuid(), right })
            writer.Write(() => new { context = new { run, floor = "15" }, data = "sensitive" + new string('z', 240) });
        var (summary, lines) = Export(left, right);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.Contains("removed", line));
        Assert.Contains(left.ToString(), lines[0]);
        Assert.Contains(right.ToString(), lines[1]);
        Assert.Empty(summary["unreadable_files"]!.AsArray());
    }

    [Fact]
    public void SharedRunProducesOneCopyOfEachRecord()
    {
        File.WriteAllLines(Path.Combine(directory, "decisions.jsonl"), [Line(right, 17)]);
        var (summary, lines) = Export(right, right);
        Assert.Single(lines);
        Assert.Equal(1, (int)summary["left"]!["records"]!);
        Assert.Equal(1, (int)summary["right"]!["records"]!);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
