using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

internal sealed record RewardAddress(string Purpose, JsonArray Parts)
{
    // Indexing and diagnostics only need the purpose. Retain parts only for readers that use them.
    internal static string? ReadPurpose(string key, bool draw) =>
        Read(key, draw, static (purpose, _) => purpose);

    internal static RewardAddress? Parse(string? key, bool draw) =>
        Read(key, draw, static (purpose, parts) => new RewardAddress(purpose, JsonArray.Create(parts.Clone())!));

    // History validation only requires a nonempty offer address. Treat unrecognized data as absent.
    private static T? Read<T>(string? key, bool draw, Func<string, JsonElement, T> select) where T : class
    {
        if (key == null) return null;
        try
        {
            using var json = JsonDocument.Parse(key);
            var parts = json.RootElement;
            if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() < 2 ||
                parts[0].ValueKind != JsonValueKind.String) return null;
            var purpose = parts[0].GetString();
            int length = parts.GetArrayLength();
            bool Shape(int names, int ordinals)
            {
                if (length != 1 + names + ordinals) return false;
                for (int i = 1; i <= names; i++)
                    if (parts[i].ValueKind != JsonValueKind.String || string.IsNullOrEmpty(parts[i].GetString())) return false;
                for (int i = names + 1; i < length; i++)
                    if (parts[i].ValueKind != JsonValueKind.Number || !parts[i].TryGetInt64(out var n) || n < 0) return false;
                return true;
            }
            bool known = purpose switch
            {
                "card triple" => Shape(2, draw ? 2 : 1),
                "card offer" => Shape(1, draw ? 2 : 1),
                "card identity" => Shape(3, 1) || Shape(2, 1),
                "event card" => Shape(3, 1),
                "card occurrence" => Shape(1, 2),
                "card copy" => Shape(1, 2) || Shape(2, 2),
                "permanent card identity" or "supplementary card" => Shape(1, 1),
                "Rug colorless identity" => Shape(1, 0),
                "chest" or "chest gold" or "shop" => !draw && Shape(0, 1),
                "gold reward" => !draw && Shape(1, 1),
                "shop card" => Shape(0, 2),
                "relic identity" or "potion identity" or "Courier card identity" => Shape(2, 1),
                _ => false
            };
            return known ? select(purpose!, parts) : null;
        }
        catch (JsonException) { return null; }
    }
}
