using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class RunBundleTests
{
    [Fact]
    public void ExportNameKeepsRunDetailsInOnePortableFileName()
    {
        Assert.Equal("Seedline-IRONCLAD-A10-DOCKS82200-2026-12-26.seedline",
            RunBundle.ExportName("IRONCLAD", 10, "DOCKS82200", new(2026, 12, 26)));
        Assert.Equal("Seedline-铁甲战士-A0-___test___-2026-01-02.seedline",
            RunBundle.ExportName("铁甲战士", 0, "../test:?*", new(2026, 1, 2)));
    }

    [Fact]
    public void SharingALaterBranchIncludesOnlyItsAvailableEntriesAndVictories()
    {
        var files = new Dictionary<string, byte[]>();
        var run = Guid.NewGuid();
        var first = Guid.NewGuid();
        var discarded = Guid.NewGuid();
        var victory = Guid.NewGuid();
        var next = Guid.NewGuid();
        var victoryOnly = Guid.NewGuid();
        var archive = new FloorArchive(run, files.ContainsKey, name => files.GetValueOrDefault(name),
            (name, file) => files.TryAdd(name, file), files.Remove);
        archive.Write(first, [1]);
        archive.Write(discarded, [2]);
        archive.Pack([first, discarded]);
        archive.Write(victory, [3]);
        archive.Write(next, [4]);
        archive.Write(victoryOnly, [5]);
        var source = files.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        var json = $$"""
            {"seedline":true,"seedline_comparison":{"schema_version":1,"run_id":"{{run}}",
             "history_revision":"{{Guid.NewGuid()}}","floor_entries":[[1,"{{first}}"],[2,"{{next}}"],[3,"{{Guid.NewGuid()}}"]],
             "floor_victories":[[1,"{{victory}}"],[3,"{{victoryOnly}}"]]} }
            """;
        var (file, included, total) = RunBundle.Create(json, archive);
        Assert.Equal((4, 5), (included, total));
        var (history, pack) = RunBundle.Split(file);
        var records = JsonNode.Parse(history.Span)!["seedline_comparison"]!.AsObject();
        Assert.Equal([(1, first), (2, next)], ComparisonState.FloorEntries(records));
        Assert.Equal([(1, victory), (3, victoryOnly)], ComparisonState.FloorEntries(records, ReplayPoint.Victory));
        var data = FloorArchive.Decode(run, pack.Span)!;
        Assert.Equal([first, victory, next, victoryOnly], data.Keys);
        Assert.Equal([1], data[first].ToArray());
        Assert.Equal([3], data[victory].ToArray());
        Assert.Equal([4], data[next].ToArray());
        Assert.Equal([5], data[victoryOnly].ToArray());
        Assert.Null(FloorArchive.Decode(Guid.NewGuid(), pack.Span));
        Assert.Equal(source, files);
    }

    [Fact]
    public void ASharedForkOmitsTheSendersProfileAndEarlierRoomLocators()
    {
        var run = Guid.NewGuid();
        var id = Guid.NewGuid();
        var files = new Dictionary<string, byte[]>();
        var archive = new FloorArchive(run, files.ContainsKey, name => files.GetValueOrDefault(name),
            (name, file) => files.TryAdd(name, file), files.Remove);
        var json = $$"""
            {"seedline":true,"seedline_comparison":{"schema_version":1,"run_id":"{{run}}",
             "history_revision":"{{Guid.NewGuid()}}","floor_entries":[[3,"{{id}}"]],
             "replay_source":{"floor":3,"history":{"Alias":"friend.run","Profile":4} } } }
            """;
        archive.Write(id, """
            {"seedline":{"comparison":{"replay_source":{"floor":3,"history":{"Profile":4}},
            "replay_prefix":[{"import":"friend.seedline"}]}}}
            """u8.ToArray());
        var (history, pack) = RunBundle.Split(RunBundle.Create(json, archive).File);
        var comparison = JsonNode.Parse(history.Span)!["seedline_comparison"]!;
        Assert.Null(comparison["replay_source"]!["history"]);
        var checkpoint = JsonNode.Parse(FloorArchive.Decode(run, pack.Span)![id].Span)!["seedline"]!["comparison"]!;
        Assert.Null(checkpoint["replay_source"]!["history"]);
        Assert.Null(checkpoint["replay_prefix"]);
        Assert.Equal(3, (int)checkpoint["replay_source"]!["floor"]!);
    }

    [Fact]
    public void HistoryOnlyBundlesKeepTheirIdentityWithoutTrustingSenderPaths()
    {
        var (file, included, total) = RunBundle.Create("""{"seedline":true,"start_time":123}""", null);
        var (history, pack) = RunBundle.Split(file);
        Assert.Equal((0, 0), (included, total));
        Assert.True(pack.IsEmpty);
        Assert.Equal(123, (int)JsonNode.Parse(history.Span)!["start_time"]!);
        var name = RunBundle.Name(123, file);
        Assert.True(RunBundle.ValidName(name));
        Assert.True($"imports/{name}".Length <= 72);
        Assert.False(RunBundle.ValidName("../" + name));
        Assert.False(RunBundle.ValidName(name.Replace('-', '/')));
        Assert.NotEqual(name, RunBundle.Name(123, [.. file, 0]));
        Assert.Equal(name, RunBundle.Name(123, file.ToArray()));
    }

    [Fact]
    public void InvalidVersionTruncationChecksumAndOutOfBoundsHistoryFailBeforeParsing()
    {
        var file = RunBundle.Create("""{"seedline":true}""", null).File;
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file[..8]));
        file[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
        void UpdateChecksum() => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(^4), Crc32.HashToUInt32(file.AsSpan(..^4)));
        file[3]++;
        UpdateChecksum();
        Assert.Throws<NotSupportedException>(() => RunBundle.Split(file));
        file[0]++;
        UpdateChecksum();
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
        file[0]--;
        file[3]--;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), int.MaxValue);
        UpdateChecksum();
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
    }
}
