using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal static class RetryObservations
{
    internal const string Field = "retry_observations";
    private const int Version = 1;

    internal static JsonObject Encode(CrystalSphereObservations sphere)
    {
        var banners = new JsonArray();
        if (sphere.FirstBanner is int first) banners.Add(first);
        if (sphere.SecondBanner is int second) banners.Add(second);
        return new JsonObject
        {
            ["version"] = Version,
            ["crystal_sphere"] = new JsonObject { ["orientations"] = sphere.Orientations, ["banners"] = banners }
        };
    }

    internal static CrystalSphereObservations Read(SerializableRun save, JsonElement state)
    {
        if (!state.TryGetProperty(Field, out var value)) return CrystalSphereObservations.Empty;
        if (save.PreFinishedRoom != null || save.VisitedMapCoords is not { Count: > 0 } ||
            value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("version", out var version) ||
            Integer(version, "version") != Version || !value.TryGetProperty("crystal_sphere", out var sphere) ||
            sphere.ValueKind != JsonValueKind.Object || !sphere.TryGetProperty("orientations", out var orientations) ||
            !sphere.TryGetProperty("banners", out var banners) || banners.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Invalid or unsupported checkpoint retry observations.");

        var mask = Integer(orientations, "crystal_sphere.orientations");
        var count = banners.GetArrayLength();
        // A visible banner has a unique rarity and its 2x2 footprint cannot straddle an 11x11 reflection axis symmetrically.
        if (mask is < 1 or > 15 || count > 2 || count > 0 && (mask & (mask - 1)) != 0)
            throw new InvalidDataException("Invalid Crystal Sphere orientation or banner count.");
        int? first = count > 0 ? Integer(banners[0], "crystal_sphere.banners[0]") : null;
        int? second = count > 1 ? Integer(banners[1], "crystal_sphere.banners[1]") : null;
        if (first is < 0 or > 2 || second is < 0 or > 2 || second != null && second == first)
            throw new InvalidDataException("Invalid Crystal Sphere banner order.");
        return new(mask, first, second);
    }

    private static int Integer(JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : throw new InvalidDataException($"Checkpoint {Field}.{field} must be an integer.");
}
