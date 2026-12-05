using System.Text.Json.Nodes;

namespace Seedline;

// Eligibility reads recorded facts, never the currently installed game or mods.
internal static class RunComparisonData
{
    internal sealed record RouteColumn(int Index, bool HasA, bool HasB, bool Shared, bool DifferentResolution);

    internal static RouteColumn[] RouteColumns(JsonObject a, JsonObject b, int act)
    {
        var left = (a["map_point_history"] as JsonArray)?.ElementAtOrDefault(act) as JsonArray ?? [];
        var right = (b["map_point_history"] as JsonArray)?.ElementAtOrDefault(act) as JsonArray ?? [];
        string? Type(JsonArray points, int i) => (points.ElementAtOrDefault(i)?["rooms"] as JsonArray)?
            .FirstOrDefault()?["room_type"]?.GetValue<string>();
        return Enumerable.Range(0, Math.Max(left.Count, right.Count)).Select(i =>
        {
            var typeA = Type(left, i);
            var typeB = Type(right, i);
            var sameTypes = typeA != null && typeA == typeB &&
                JsonNode.DeepEquals(left[i]?["map_point_type"], right[i]?["map_point_type"]);
            var preBossRest = sameTypes && typeA == "rest_site" &&
                (Type(left, i + 1) == "boss" || Type(right, i + 1) == "boss");
            var coordinate = Coordinate(a, act, i);
            var samePosition = coordinate != null && coordinate == Coordinate(b, act, i);
            var differentResolution = samePosition && typeA != null && typeB != null && typeA != typeB &&
                left[i]?["map_point_type"]?.GetValue<string>() == "unknown" &&
                right[i]?["map_point_type"]?.GetValue<string>() == "unknown";
            return new RouteColumn(i, typeA != null, typeB != null, sameTypes &&
                (preBossRest || samePosition), differentResolution);
        }).ToArray();
    }

    internal static string DisplayBuild(JsonObject history) => PlayedBuild(history)?.Split('/')[0] ?? "Unknown";

    internal static int AscensionGroup(int value) => value switch { 0 => 0, >= 1 and <= 6 => 1, >= 7 and <= 10 => 2, _ => -1 };

    internal static string? PlayedBuild(JsonObject history)
    {
        if (history["seedline_comparison"] is not JsonObject records ||
            records["schema_version"] is not JsonValue schema || !schema.TryGetValue<int>(out var version) || version != 1 ||
            records["complete"] is not JsonValue complete || !complete.TryGetValue<bool>(out var full) || !full ||
            records["environments"] is not JsonArray { Count: > 0 } environments)
            return null;
        var builds = environments.Select(e => e is JsonObject env && env["game_build"] is JsonValue value &&
            value.TryGetValue<string>(out var build) ? build : null).Distinct().ToArray();
        return builds.Length == 1 && !string.IsNullOrWhiteSpace(builds[0]) ? builds[0] : null;
    }

    internal static string[] Problems(JsonObject left, JsonObject right)
    {
        var problems = new List<string>();
        if (left["seedline"]?.GetValue<bool>() != true || right["seedline"]?.GetValue<bool>() != true)
            problems.Add("Both runs must use Seedline.");
        var a = left["players"] as JsonArray;
        var b = right["players"] as JsonArray;
        if (a?.Count != 1 || b?.Count != 1) problems.Add("Only single-player runs can be compared.");
        else if (!JsonNode.DeepEquals(a[0]?["character"], b[0]?["character"])) problems.Add("Choose the same character.");
        if (left["seed"]?.GetValue<string>() != right["seed"]?.GetValue<string>()) problems.Add("Choose runs with the same seed.");
        if (!SupportedMode(left) || !SupportedMode(right)) problems.Add("Choose Standard or Dread runs.");
        var group = AscensionGroup(left["ascension"]?.GetValue<int>() ?? -1);
        if (group < 0 || group != AscensionGroup(right["ascension"]?.GetValue<int>() ?? -1))
            problems.Add("Ascension groups must match: A0, A1–6 or A7–10.");
        var build = PlayedBuild(left);
        var otherBuild = PlayedBuild(right);
        if (build == null || otherBuild == null) problems.Add("Whole-run game-build agreement cannot be established from these records.");
        else if (build != otherBuild) problems.Add("Both runs must use the same game build throughout.");
        if (!JsonNode.DeepEquals(Modifiers(left), Modifiers(right))) problems.Add("Custom modifiers and their settings must match.");
        return problems.ToArray();
    }

    private static bool SupportedMode(JsonObject history) =>
        history["game_mode"]?.GetValue<string>() is "standard" or "dread";

    private static JsonArray Modifiers(JsonObject history) => new((history["modifiers"]?.AsArray() ?? [])
        .OrderBy(m => m?["id"]?.ToJsonString(), StringComparer.Ordinal).Select(m => m?.DeepClone()).ToArray());

    internal static int WingedBootsUses(JsonObject history) =>
        ((history["players"]?[0]?["relics"] as JsonArray)?
            .FirstOrDefault(r => r?["id"]?.GetValue<string>() == "RELIC.WINGED_BOOTS")?["props"]?["ints"] as JsonArray)?
            .FirstOrDefault(p => p?["name"]?.GetValue<string>() == "TimesUsed")?["value"]?.GetValue<int>() ?? 0;

    internal static (int Column, int Row)? Coordinate(JsonObject history, int act, int point)
    {
        if (act < 0 || point < 0 || history["seedline_comparison"]?["map_coords"] is not JsonArray coords || act >= coords.Count ||
            coords[act] is not JsonArray points || point >= points.Count || points[point] is not JsonArray { Count: 2 } xy)
            return null;
        return (xy[0]!.GetValue<int>(), xy[1]!.GetValue<int>());
    }
}
