using System.Buffers;
using System.Buffers.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Seedline;

// Personal .run storage only. Shared runs already compress the entire history.
internal static class PackedComparison
{
    private const int MaxBytes = 8 * 1024 * 1024;

    internal static string? Pack(JsonObject records)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(records);
        // The game's feedback archive redacts Steam IDs by scanning the raw save text.
        if (json.Length > MaxBytes || json.AsSpan().IndexOf("76561"u8) >= 0 &&
            Regex.IsMatch(Encoding.Latin1.GetString(json), @"\b76561\d{12}\b")) return null;
        using var stream = new MemoryStream();
        using (var brotli = new BrotliStream(stream, CompressionLevel.Optimal, leaveOpen: true))
            brotli.Write(json);
        var packed = $"br1:{json.Length}:{Base64Url.EncodeToString(stream.GetBuffer().AsSpan(0, (int)stream.Length))}";
        return packed.Length + 2 < json.Length ? packed : null;
    }

    internal static JsonObject? Unpack(JsonValue value, out int expanded)
    {
        expanded = 0;
        try
        {
            if (!value.TryGetValue<string>(out var text) || text.Length > MaxBytes ||
                text.Split(':', 3) is not ["br1", var size, var data] ||
                !int.TryParse(size, out var length) || length is <= 0 or > MaxBytes) return null;
            var compressed = Base64Url.DecodeFromChars(data);
            expanded = length;
            var json = new byte[length];
            using var decoder = new BrotliDecoder();
            if (decoder.Decompress(compressed, json, out var consumed, out var written) != OperationStatus.Done ||
                consumed != compressed.Length || written != length) return null;
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (Exception error) when (error is FormatException or JsonException or InvalidOperationException) { return null; }
    }
}
