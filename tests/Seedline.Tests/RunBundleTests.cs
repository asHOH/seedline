using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class RunBundleTests
{
    [Fact]
    public void ExportNameKeepsRunDetailsInOnePortableFileName()
    {
        Assert.Equal("2026-12-26 1435 - Ironclad - DOCKS82200.seedline",
            RunBundle.ExportName(new(2026, 12, 26, 14, 35, 59), "Ironclad", "DOCKS82200"));
        Assert.Equal("2026-01-02 0304 - 铁甲战士 - ___test___.seedline",
            RunBundle.ExportName(new(2026, 1, 2, 3, 4, 0), "铁甲战士", "../test:?*"));
        Assert.Equal("2026-01-02 0000 - L'Épe\u0301iste _ Mage - SEED.seedline",
            RunBundle.ExportName(new(2026, 1, 2), "L'Épe\u0301iste / Mage", "SEED"));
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
        var data = FloorArchive.Decode(run, pack)!;
        Assert.Equal([first, victory, next, victoryOnly], data.Keys);
        Assert.Equal([1], data[first].ToArray());
        Assert.Equal([3], data[victory].ToArray());
        Assert.Equal([4], data[next].ToArray());
        Assert.Equal([5], data[victoryOnly].ToArray());
        Assert.Null(FloorArchive.Decode(Guid.NewGuid(), pack));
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
        var checkpoint = JsonNode.Parse(FloorArchive.Decode(run, pack)![id].Span)!["seedline"]!["comparison"]!;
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

    private static void UpdateChecksum(byte[] file) =>
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(^4), Crc32.HashToUInt32(file.AsSpan(..^4)));

    [Fact]
    public void SharedHistoryBoundsUpgradesOutsideTheFinalDeck()
    {
        const string history = """
            {"map_point_history":[[{"player_stats":[{"cards_removed":[{"id":"CARD.BASH","current_upgrade_level":256}]}]}]]}
            """;
        Assert.Throws<InvalidDataException>(() => RunBundle.Create(history, null));
    }

    [Fact]
    public void CompressedHistoryHasAnExactBoundaryIndependentOfTheFloorPack()
    {
        var json = new JsonObject { ["seedline"] = true, ["seed"] = new string('A', 4096) }.ToJsonString();
        var file = RunBundle.Create(json, null).File;
        Assert.Equal("SLN1"u8.ToArray(), file[..4]);
        var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        Assert.Equal(file.Length - 16, length);
        Assert.True(length < json.Length);
        Assert.Equal(json.Length, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8)));

        byte[] withTail = [.. file[..^4], 42, 0, 0, 0, 0];
        UpdateChecksum(withTail);
        var (history, pack) = RunBundle.Split(withTail);
        Assert.Equal(json, System.Text.Encoding.UTF8.GetString(history.Span));
        Assert.Equal([42], pack.ToArray());
        // Truncation and trailing bytes inside the compressed section are both invalid.
        foreach (var size in new[] { length - 1, length + 1 })
        {
            BinaryPrimitives.WriteInt32LittleEndian(withTail.AsSpan(4), size);
            UpdateChecksum(withTail);
            Assert.Throws<InvalidDataException>(() => RunBundle.Split(withTail));
        }
        foreach (var size in new[] { 0, json.Length - 1, json.Length + 1 })
        {
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), size);
            UpdateChecksum(file);
            Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
        }
    }

    [Theory]
    [InlineData(8 * 1024 * 1024)]
    [InlineData(8 * 1024 * 1024 + 1)]
    public void HistoryLimitAppliesToActualExpandedBytes(int size)
    {
        var json = new byte[size];
        json.AsSpan().Fill((byte)' ');
        "{}"u8.CopyTo(json);
        using var stream = new MemoryStream();
        using (var brotli = new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true))
            brotli.Write(json);
        byte[] file = [.. "SLN1"u8, .. new byte[8], .. stream.ToArray(), .. new byte[4]];
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), (int)stream.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), size);
        UpdateChecksum(file);
        if (size == 8 * 1024 * 1024) Assert.Equal(size, RunBundle.Split(file).History.Length);
        else Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
    }

    [Fact]
    public void InvalidVersionTruncationChecksumAndOutOfBoundsHistoryFailBeforeParsing()
    {
        var file = RunBundle.Create("""{"seedline":true}""", null).File;
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file[..8]));
        file[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
        file[3]++;
        UpdateChecksum(file);
        Assert.Throws<NotSupportedException>(() => RunBundle.Split(file));
        file[0]++;
        UpdateChecksum(file);
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
        file[0]--;
        file[3]--;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), int.MaxValue);
        UpdateChecksum(file);
        Assert.Throws<InvalidDataException>(() => RunBundle.Split(file));
    }
}
