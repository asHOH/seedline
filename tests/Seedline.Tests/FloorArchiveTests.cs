using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text.Json;
using Xunit;

namespace Seedline.Tests;

public sealed class FloorArchiveTests
{
    private readonly Dictionary<string, byte[]> files = [];
    private readonly Guid run = Guid.NewGuid();
    private readonly Guid a = Guid.NewGuid();
    private readonly Guid b = Guid.NewGuid();
    private readonly Guid c = Guid.NewGuid();
    private string Pack => $"floor/{run:N}/pack";
    private string Loose(Guid id) => $"floor/{run:N}/{id:N}";

    private FloorArchive Open(bool failWrite = false, bool failDelete = false) =>
        new(run, files.ContainsKey, name => files.GetValueOrDefault(name), (name, bytes) =>
        {
            Assert.InRange(name.Length, 1, 72);
            if (failWrite) return false;
            files[name] = bytes;
            return true;
        }, name => !failDelete && files.Remove(name));

    [Fact]
    public void LooseAndPackedEntriesRoundTripAcrossReopens()
    {
        var first = "floor 1"u8.ToArray();
        byte[] second = [255, 0, 128];
        Assert.True(Open().Write(a, first));
        Assert.False(Open().Write(a, second));
        Assert.True(Open().Write(b, second));
        Assert.Equal(first, Open().Read(a));
        Assert.Equal(second, Open().Read(b));

        Open().Pack([a, b]);
        Assert.Single(files);
        Assert.Equal(first, Open().Read(a));
        Assert.Equal(second, Open().Read(b));
    }

    [Fact]
    public void LaterBranchKeepsTheFirstPackAndNeverSubstitutesItsOtherEnding()
    {
        var archive = Open();
        archive.Write(a, [1]);
        archive.Write(b, [2]);
        archive.Pack([a, b]);
        var pack = files[Pack];

        Assert.True(archive.Write(c, [3]));
        archive.Pack([a, c]);
        Assert.Same(pack, files[Pack]);
        Assert.Equal([1], archive.Read(a));
        Assert.Equal([3], archive.Read(c));
        files.Remove(Loose(c));
        Assert.Null(archive.Read(c));
        Assert.Equal([2], archive.Read(b));
    }

    [Fact]
    public void OnlyReadableEntriesOnTheCommittedRouteArePackedAndRemoved()
    {
        var archive = Open();
        archive.Write(b, [2]);
        files[Loose(b)][^1] ^= 1;
        archive.Pack([a, b]);
        Assert.DoesNotContain(Pack, files.Keys);

        archive.Write(a, [1]);
        archive.Write(c, [3]);
        archive.Pack([a, b]);
        Assert.Contains(Pack, files.Keys);
        Assert.DoesNotContain(Loose(a), files.Keys);
        Assert.Contains(Loose(b), files.Keys);
        Assert.Contains(Loose(c), files.Keys);
        Assert.Null(archive.Read(b));
        Assert.Equal([1], archive.Read(a));
        Assert.Equal([3], archive.Read(c));
        files.Remove(Loose(c));
        Assert.Null(archive.Read(c));
    }

    [Fact]
    public void FailedPublicationLeavesLooseCopiesAndFailedCleanupAllowsFallback()
    {
        Open().Write(a, [1]);
        Open(failWrite: true).Pack([a]);
        Assert.Equal([1], Open().Read(a));

        Open(failDelete: true).Pack([a]);
        var pack = files[Pack];
        pack[^1] ^= 1;
        Assert.Equal([1], Open().Read(a));
        Open().Pack([a]);
        Assert.Same(pack, files[Pack]);
        Assert.True(files.Remove(Loose(a)));
        Assert.Null(Open().Read(a));
    }

    [Fact]
    public void AValidFileForAnotherEntryOrRunDoesNotMatch()
    {
        Open().Write(a, [1]);
        var original = files[Loose(a)];
        Open().Write(b, [2]);
        files[Loose(a)] = files[Loose(b)];
        Assert.Null(Open().Read(a));
        var otherRun = new FloorArchive(Guid.NewGuid(), files.ContainsKey, _ => original, (_, _) => false, files.Remove);
        Assert.Null(otherRun.Read(a));
    }

    [Fact]
    public void OnlyNewerPacksCanReplaceTheEntryIndex()
    {
        static byte[] PackWithHeader(object manifest)
        {
            var header = JsonSerializer.SerializeToUtf8Bytes(manifest);
            byte[] file = [.. new byte[4], .. header, 1, .. new byte[4]];
            BinaryPrimitives.WriteInt32LittleEndian(file, header.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(^4), Crc32.HashToUInt32(file.AsSpan(..^4)));
            return file;
        }

        var future = PackWithHeader(new { Version = 2, Run = run, Entries = new { } });
        Assert.False(FloorArchive.ReadPack(run, future)!.Supported);
        Assert.Null(FloorArchive.ReadPack(Guid.NewGuid(), future));
        Assert.Null(FloorArchive.ReadPack(run, PackWithHeader(new { Version = 1, Run = run, Entries = new { } })));

        Open().Write(a, [1]);
        files[Pack] = PackWithHeader(new { Version = 1, Run = run });
        Assert.Null(FloorArchive.ReadPack(run, files[Pack]));
        Assert.Equal([1], Open().Read(a));
    }

    [Fact]
    public void MalformedManifestWithValidChecksumIsUnavailable()
    {
        Open().Write(a, [1]);
        var file = Assert.Single(files).Value;
        BinaryPrimitives.WriteInt32LittleEndian(file, int.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(^4), Crc32.HashToUInt32(file.AsSpan(..^4)));
        Assert.Null(Open().Read(a));
    }
}
