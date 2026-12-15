using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Seedline.Tests;

public sealed class DecisionRecorderTests : IDisposable
{
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, "trace-tests", Guid.NewGuid().ToString("N"));

    private static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void FlushesRotatesAndAppendsAcrossRestarts()
    {
        const int limit = 512;
        using (var writer = new DecisionRecorder(() => directory, e => throw e, limit))
            for (var i = 0; i < 15; i++)
            {
                writer.Write(() => new { index = i, text = new string('a', 100) });
                Assert.Contains($"\"index\":\"{i}\"", ReadText(Path.Combine(directory, "decisions.jsonl")));
            }
        var sealedFiles = Directory.GetFiles(DecisionSegments.Folder(directory), "*.segment");
        Assert.NotEmpty(sealedFiles);
        Assert.InRange(sealedFiles.Sum(path => new FileInfo(path).Length), 1, limit);
        var retained = File.ReadAllText(Path.Combine(directory, "decisions.jsonl"));
        using (var writer = new DecisionRecorder(() => directory, e => throw e, limit))
            writer.Write(() => new { index = 15 });
        Assert.StartsWith(retained, File.ReadAllText(Path.Combine(directory, "decisions.jsonl")));
        var indices = DecisionSegments.Lines(directory, []).Select(line =>
        {
            using var json = JsonDocument.Parse(line);
            return int.Parse(json.RootElement.GetProperty("index").GetString()!);
        }).ToArray();
        Assert.Equal(Enumerable.Range(0, 16), indices);
    }

    [Fact]
    public void RotationPreservesLegacyLogsAndRecoversRawSegmentsAfterInterruption()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "decisions.previous.jsonl"), "{\"old\":true}\n");
        File.WriteAllText(Path.Combine(directory, "decisions.jsonl"), "{\"middle\":true}\n");
        using var writer = new DecisionRecorder(() => directory, e => throw e);
        writer.Write(() => new { huge = new string('x', DecisionSegments.Target) });
        writer.Write(() => new { tail = true });
        var lines = DecisionSegments.Lines(directory, []).ToArray();
        Assert.Equal(4, lines.Length);
        Assert.Equal("{\"old\":true}", lines[0]);
        Assert.Equal("{\"middle\":true}", lines[1]);
        Assert.Equal("{\"tail\":true}", lines[3]);
        var folder = DecisionSegments.Folder(directory);
        var compressed = Directory.GetFiles(folder, "*.segment").Order().Last();
        Assert.True(new FileInfo(compressed).Length < 2048);
        var stored = File.ReadAllBytes(compressed);
        File.WriteAllBytes(compressed, stored[..^8]);
        var truncated = new List<string>();
        Assert.Equal(3, DecisionSegments.Lines(directory, truncated).Count());
        Assert.Equal(Path.GetFileName(compressed), Assert.Single(truncated));
        File.WriteAllText(compressed, lines[2] + "\n");
        File.WriteAllText(Path.Combine(folder, "writing.tmp"), "partial");
        Assert.Equal(lines, DecisionSegments.Lines(directory, []).ToArray());
        File.WriteAllBytes(compressed, [1, 2, 3]);
        var unreadable = new List<string>();
        Assert.Equal(3, DecisionSegments.Lines(directory, unreadable).Count());
        Assert.Equal(Path.GetFileName(compressed), Assert.Single(unreadable));
    }

    [Fact]
    public void RetentionEvictsOnlyAnOlderPrefix()
    {
        const int limit = 512;
        using var writer = new DecisionRecorder(() => directory, e => throw e, limit);
        for (var i = 0; i < 100; i++)
            writer.Write(() => new { index = i, text = new string('x', 120) });
        var lines = DecisionSegments.Lines(directory, []).ToArray();
        Assert.InRange(lines.Length, 2, 99);
        for (var i = 0; i < lines.Length; i++)
            Assert.Contains($"\"index\":\"{100 - lines.Length + i}\"", lines[i]);
        Assert.True(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Sum(path => new FileInfo(path).Length) <= 2 * limit);
    }

    [Fact]
    public void DiagnosticNumbersSurviveTextSanitization()
    {
        using var writer = new DecisionRecorder(() => directory, e => throw e);
        writer.Write(() => new { seed = "76561123456789012", value = 76561123456789012UL, fraction = 0.76561123456789012, address = "[\"value\",76561123456789012]" });
        var text = ReadText(Path.Combine(directory, "decisions.jsonl"));
        Assert.DoesNotMatch(new Regex(@"\b76561\d{12}\b"), text);
        using var json = JsonDocument.Parse(text);
        Assert.Equal("76561123456789012", json.RootElement.GetProperty("seed").GetString());
        Assert.Equal("76561123456789012", json.RootElement.GetProperty("value").GetString());
        Assert.Equal("[\"value\",76561123456789012]", json.RootElement.GetProperty("address").GetString());
    }

    [Fact]
    public void FailureStopsOnceWithoutEvaluatingLaterRecords()
    {
        Directory.CreateDirectory(directory);
        var blocked = Path.Combine(directory, "file-not-directory");
        File.WriteAllText(blocked, "occupied");
        var warnings = 0;
        using var writer = new DecisionRecorder(() => blocked, _ => warnings++);
        writer.Write(() => new { first = true });
        writer.Write(() => throw new InvalidOperationException("must not evaluate"));
        Assert.Equal(1, warnings);
        Assert.Equal("occupied", File.ReadAllText(blocked));
    }

    [Fact]
    public void SerializationFailureCannotEscapeIntoGameplay()
    {
        var warnings = 0;
        using var writer = new DecisionRecorder(() => directory, _ => warnings++);
        writer.Write(() => throw new InvalidOperationException("diagnostic projection"));
        writer.Write(() => new { after = true });
        Assert.Equal(1, warnings);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void InterruptedAndOversizedRecordsDoNotHideFollowingRecords()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "decisions.jsonl");
        File.WriteAllText(path, "{\"interrupted\":");
        using var writer = new DecisionRecorder(() => directory, e => throw e, 256);
        writer.Write(() => new { next = true });
        var lines = ReadText(path).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        using (var json = JsonDocument.Parse(lines[1]))
            Assert.True(json.RootElement.GetProperty("next").GetBoolean());
        writer.Write(() => new { huge = new string('x', 1000) });
        Assert.Contains("record-too-large", ReadText(path));
        Assert.InRange(new FileInfo(path).Length, 1, 256);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
