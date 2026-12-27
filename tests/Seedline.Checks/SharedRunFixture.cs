using System.Buffers.Binary;
using System.IO.Hashing;
using Seedline;

internal static class SharedRunFixture
{
    internal static void Checksum(Span<byte> data) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data[^4..], Crc32.HashToUInt32(data[..^4]));

    internal static byte[] NewerPack(byte[] file)
    {
        var copy = file.ToArray();
        var length = RunBundle.Split(copy).Pack.Length;
        var pack = copy.AsSpan(copy.Length - length - 4, length);
        var version = "\"Version\":1"u8;
        var offset = pack.IndexOf(version);
        if (offset < 0) throw new InvalidDataException("Expected a version 1 floor pack.");
        pack[offset + version.Length - 1] = (byte)'2';
        Checksum(pack);
        Checksum(copy);
        return copy;
    }
}
