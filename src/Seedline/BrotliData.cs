using System.Buffers;
using System.IO.Compression;

namespace Seedline;

internal static class BrotliData
{
    internal static bool TryDecodeExact(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        using var decoder = new BrotliDecoder();
        return decoder.Decompress(source, destination, out var consumed, out var written) == OperationStatus.Done &&
            consumed == source.Length && written == destination.Length;
    }
}
