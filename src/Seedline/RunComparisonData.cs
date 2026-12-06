using System.Text.Json.Nodes;

namespace Seedline;

// Eligibility reads recorded facts, never the currently installed game or mods.
internal static class RunComparisonData
{
    internal sealed record RouteColumn(int Index, int? A, int? B, bool Shared, bool DifferentResolution)
    {
        internal bool HasA => A.HasValue;
        internal bool HasB => B.HasValue;
    }

    internal static ILookup<int, string> CardRewardsByPoint(JsonObject history, int act) =>
        (history["seedline_comparison"]?["offers"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(o => (string?)o["kind"] is "reward" or "grant" && o["at"] is JsonArray at && (int)at[0]! == act &&
                o["address"] != null && o["items"]!.AsArray().Any(i => (string?)i?["type"] == "card"))
            .ToLookup(o => (int)o["at"]![1]!, o => (string)o["address"]!);

    internal static RouteColumn[] RouteColumns(JsonObject a, JsonObject b, int act)
    {
        var left = (a["map_point_history"] as JsonArray)?.ElementAtOrDefault(act) as JsonArray ?? [];
        var right = (b["map_point_history"] as JsonArray)?.ElementAtOrDefault(act) as JsonArray ?? [];
        string? Type(JsonArray points, int? i) => i is { } index ? (points.ElementAtOrDefault(index)?["rooms"] as JsonArray)?
            .FirstOrDefault()?["room_type"]?.GetValue<string>() : null;
        var goldenA = GoldenCompassAct(a) == act;
        var goldenB = GoldenCompassAct(b) == act;
        var padA = act == 1 && goldenB && !goldenA;
        var padB = act == 1 && goldenA && !goldenB;
        // Relic map hooks run after deck-card hooks, so Golden Compass replaces Spoils Map's layout.
        var differentMaps = (UsesSpoilsMap(a, act) && !goldenA) != (UsesSpoilsMap(b, act) && !goldenB);
        // Hive has 14 ordinary rows; GoldenPathActMap has 16. Insert gaps before the final campfire.
        Dictionary<int, int> Slots(JsonArray points, bool pad) => Enumerable.Range(0, points.Count)
            .Where(i => Type(points, i) != null).ToDictionary(i => i + (pad && i >= 14 ? 2 : 0));
        var slotsA = Slots(left, padA);
        var slotsB = Slots(right, padB);
        var count = Math.Max(slotsA.Keys.DefaultIfEmpty(-1).Max(), slotsB.Keys.DefaultIfEmpty(-1).Max()) + 1;
        return Enumerable.Range(0, count).Select(i =>
        {
            int? ai = slotsA.TryGetValue(i, out var av) ? av : null;
            int? bi = slotsB.TryGetValue(i, out var bv) ? bv : null;
            var typeA = Type(left, ai);
            var typeB = Type(right, bi);
            var mapA = ai is { } ia ? left[ia]?["map_point_type"]?.GetValue<string>() : null;
            var mapB = bi is { } ib ? right[ib]?["map_point_type"]?.GetValue<string>() : null;
            var sameTypes = typeA != null && typeA == typeB && mapA == mapB;
            var preBossRest = sameTypes && typeA == "rest_site" &&
                (Type(left, ai + 1) == "boss" || Type(right, bi + 1) == "boss");
            var anchor = sameTypes && (preBossRest || mapA is "ancient" or "boss");
            var coordinate = Coordinate(a, act, ai ?? -1);
            var samePosition = coordinate != null && coordinate == Coordinate(b, act, bi ?? -1);
            var differentResolution = !differentMaps && samePosition && typeA != null && typeB != null && typeA != typeB &&
                mapA == "unknown" && mapB == "unknown";
            return new RouteColumn(i, ai, bi, anchor || sameTypes && samePosition && !differentMaps, differentResolution);
        }).ToArray();
    }

    internal static int? GoldenCompassAct(JsonObject history) =>
        ((history["players"]?[0]?["relics"] as JsonArray)?
            .FirstOrDefault(r => r?["id"]?.GetValue<string>() == "RELIC.GOLDEN_COMPASS")?["props"]?["ints"] as JsonArray)?
            .FirstOrDefault(p => p?["name"]?.GetValue<string>() == "GoldenPathAct")?["value"]?.GetValue<int>();

    internal static bool UsesSpoilsMap(JsonObject history, int act)
    {
        if (act != 1) return false;
        const string id = "CARD.SPOILS_MAP";
        var points = history["map_point_history"] as JsonArray ?? [];
        var priorStats = points.Take(act).OfType<JsonArray>().SelectMany(a => a)
            .SelectMany(p => p?["player_stats"] as JsonArray ?? []).ToArray();
        int Cards(string key) => priorStats.Sum(s => (s?[key] as JsonArray)?.Count(c => c?["id"]?.GetValue<string>() == id) ?? 0);
        var gained = Cards("cards_gained");
        if (gained > 0) return gained > Cards("cards_removed");
        // Completing the quest removes the card, so final inventory alone is insufficient.
        return (history["players"]?[0]?["deck"] as JsonArray)?.Any(c => c?["id"]?.GetValue<string>() == id) == true ||
            (points.ElementAtOrDefault(act) as JsonArray ?? []).SelectMany(p => p?["player_stats"] as JsonArray ?? [])
                .Any(s => (s?["completed_quests"] as JsonArray)?.Any(q => q?.GetValue<string>() == id) == true);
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
