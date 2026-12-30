using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Ascension;

namespace Seedline;

internal enum ActLayout { Standard, Spoils, GoldenCompass }

// Saved runs project native fields separately. Raw history files already contain both parts.
internal readonly record struct HistoryView(JsonObject History, JsonObject? Records)
{
    internal HistoryView(JsonObject history) : this(history, history["seedline_comparison"] as JsonObject) { }
}

// Eligibility reads recorded facts, never the currently installed game or mods.
internal static class RunComparisonData
{
    internal sealed record RouteColumn(int Index, int? A, int? B, bool Shared, bool DifferentResolution, bool BothLocated)
    {
        internal bool HasA => A.HasValue;
        internal bool HasB => B.HasValue;
        internal bool PreBossFire { get; init; }
    }

    internal static ILookup<(int Act, int Point), string> HoverMatches(JsonObject history,
        JsonObject? records, RewardCorrespondence? rewards = null)
    {
        var matches = new List<((int, int) Point, string Key)>();
        var offers = (records?["offers"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(o => o["at"] is JsonArray && (string?)o["kind"] is "reward" or "grant" && !RunComparisonOffer.IsReturnedCard(o))
            .ToLookup(o => ((int)o["at"]![0]!, (int)o["at"]![1]!));

        var acts = history["map_point_history"]!.AsArray();
        int shops = 0;
        int chests = 0;
        int lifts = 0;
        for (int act = 0; act < acts.Count; act++)
        {
            var points = acts[act]!.AsArray();
            for (int i = 0; i < points.Count; i++)
            {
                var room = (points[i]?["rooms"] as JsonArray)?.FirstOrDefault();
                var point = (act, i);
                var stats = points[i]?["player_stats"]?[0];
                switch ((string?)room?["room_type"])
                {
                    case "shop":
                        matches.Add((point, $"shop:{++shops}"));
                        break;
                    case "event" when (string?)room["model_id"] is { } id:
                        matches.Add((point, id));
                        break;
                    case "treasure":
                        var chest = offers[point].FirstOrDefault(o => (string?)o["source"] == "TreasureRoomRelicSynchronizer.BeginRelicPicking");
                        if (chest != null || offers[point].Any(o => (string?)o["source"] == "OneOffSynchronizer.DoTreasureRoomRewards") ||
                            stats?["relic_choices"] is JsonArray { Count: > 0 })
                        {
                            var address = (string?)chest?["address"] ?? RandomAddress.For("chest").At(chests).Key;
                            matches.Add((point, address));
                            chests++;
                        }
                        break;
                    case "rest_site":
                        foreach (var key in RestSiteMatches(stats, ref lifts)) matches.Add((point, key));
                        break;
                }
                foreach (var offer in offers[point])
                    if (rewards?.CardOffer(offer) != null)
                        matches.Add((point, (string)offer["address"]!));
            }
        }
        return matches.ToLookup(m => m.Point, m => m.Key);
    }

    private static List<string> RestSiteMatches(JsonNode? stats, ref int lifts)
    {
        var choices = stats?["rest_site_choices"] as JsonArray ?? [];
        var keys = new List<string>();
        foreach (var choice in choices)
            if ((string?)choice == "LIFT") keys.Add($"lift:{++lifts}");
        // Native history totals the whole floor. Don't attribute another action's relic or upgrade to Dig or Smith.
        var upgrades = stats?["upgraded_cards"] as JsonArray ?? [];
        if (upgrades.Count == choices.Count(c => (string?)c == "SMITH"))
            keys.AddRange(upgrades.Select(card => $"smith:{card}"));
        var relics = (stats?["relic_choices"] as JsonArray ?? []).Where(r => (bool?)r?["was_picked"] == true).ToArray();
        if (relics.Length == choices.Count(c => (string?)c == "DIG"))
            keys.AddRange(relics.Select(r => $"dig:{r!["choice"]}"));
        return keys;
    }

    internal static RouteColumn[] RouteColumns(JsonObject a, JsonObject? b, int act) =>
        RouteColumns(new HistoryView(a), b == null ? null : new HistoryView(b), act);

    internal static RouteColumn[] RouteColumns(HistoryView first, HistoryView? second, int act)
    {
        var a = first.History;
        var left = (a["map_point_history"] as JsonArray)?.ElementAtOrDefault(act) as JsonArray ?? [];
        if (second is not { } partner)
            return left.Select((point, i) => new RouteColumn(i, point?["rooms"] is JsonArray { Count: > 0 } ? i : null, null, false, false, false)).ToArray();
        var b = partner.History;
        var right = (b["map_point_history"] as JsonArray)?.ElementAtOrDefault(act) as JsonArray ?? [];
        string? Type(JsonArray points, int? i) => i is { } index ? (points.ElementAtOrDefault(index)?["rooms"] as JsonArray)?
            .FirstOrDefault()?["room_type"]?.GetValue<string>() : null;
        var layoutA = RecordedLayout(a, act);
        var layoutB = RecordedLayout(b, act);
        var padA = act == 1 && layoutB == ActLayout.GoldenCompass && layoutA != layoutB;
        var padB = act == 1 && layoutA == ActLayout.GoldenCompass && layoutA != layoutB;
        // Only a one-sided Spoils Map rules out ordinary coordinate matches.
        var split = (layoutA == ActLayout.Spoils) != (layoutB == ActLayout.Spoils);
        // Use original visit indices, before inserting gaps ahead of Hive's final campfire.
        const int hiveFire = 14, compassFire = 16;
        bool PreBoss(JsonObject history, JsonArray points, ActLayout layout, int index)
        {
            if (index + 1 < points.Count) return Type(points, index + 1) == "boss";
            // A run can end at the fire. Only known solo layouts establish its position.
            return (string?)(history["acts"] as JsonArray)?.ElementAtOrDefault(act) switch
            {
                "ACT.OVERGROWTH" or "ACT.UNDERDOCKS" => index == 15,
                "ACT.HIVE" => index == (layout == ActLayout.GoldenCompass ? compassFire : hiveFire),
                "ACT.GLORY" => index == 13,
                _ => false
            };
        }
        Dictionary<int, int> Slots(JsonArray points, bool pad) => Enumerable.Range(0, points.Count)
            .Where(i => Type(points, i) != null).ToDictionary(i => i + (pad && i >= hiveFire ? compassFire - hiveFire : 0));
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
            var preBossRest = typeA == "rest_site" && PreBoss(a, left, layoutA, ai!.Value) ||
                typeB == "rest_site" && PreBoss(b, right, layoutB, bi!.Value);
            var anchor = sameTypes && (preBossRest || mapA is "ancient" or "boss");
            var coordinate = RecordedCoordinate(first.Records, act, ai ?? -1);
            var other = RecordedCoordinate(partner.Records, act, bi ?? -1);
            var samePosition = coordinate != null && coordinate == other;
            var differentResolution = !split && samePosition && typeA != null && typeB != null && typeA != typeB &&
                mapA == "unknown" && mapB == "unknown";
            return new RouteColumn(i, ai, bi, anchor || sameTypes && samePosition && !split, differentResolution,
                anchor || coordinate != null && other != null) { PreBossFire = preBossRest };
        }).ToArray();
    }

    // Relic map hooks run after deck-card hooks, so Golden Compass replaces Spoils Map's layout.
    internal static ActLayout EffectiveLayout(bool goldenCompass, bool spoilsMap) =>
        goldenCompass ? ActLayout.GoldenCompass : spoilsMap ? ActLayout.Spoils : ActLayout.Standard;

    internal static ActLayout RecordedLayout(JsonObject history, int act) =>
        EffectiveLayout(GoldenCompassAct(history) == act, UsesSpoilsMap(history, act));

    internal static int? GoldenCompassAct(JsonObject history) =>
        ((history["players"]?[0]?["relics"] as JsonArray)?
            .FirstOrDefault(r => r?["id"]?.GetValue<string>() == "RELIC.GOLDEN_COMPASS")?["props"]?["ints"] as JsonArray)?
            .FirstOrDefault(p => p?["name"]?.GetValue<string>() == "GoldenPathAct")?["value"]?.GetValue<int>();

    internal static bool UsesSpoilsMap(int act, int priorGained, int priorRemoved, bool inDeck, bool completedInAct) =>
        act == 1 && (priorGained > 0 ? priorGained > priorRemoved : inDeck || completedInAct);

    internal static bool UsesSpoilsMap(JsonObject history, int act)
    {
        if (act != 1) return false;
        const string id = "CARD.SPOILS_MAP";
        var points = history["map_point_history"] as JsonArray ?? [];
        var priorStats = points.Take(act).OfType<JsonArray>().SelectMany(a => a)
            .SelectMany(p => p?["player_stats"] as JsonArray ?? []).ToArray();
        int Cards(string key) => priorStats.Sum(s => (s?[key] as JsonArray)?.Count(c => c?["id"]?.GetValue<string>() == id) ?? 0);
        // Completing the quest removes the card, so final inventory alone is insufficient.
        var inDeck = (history["players"]?[0]?["deck"] as JsonArray)?.Any(c => c?["id"]?.GetValue<string>() == id) == true;
        var completed = (points.ElementAtOrDefault(act) as JsonArray ?? []).SelectMany(p => p?["player_stats"] as JsonArray ?? [])
            .Any(s => (s?["completed_quests"] as JsonArray)?.Any(q => q?.GetValue<string>() == id) == true);
        return UsesSpoilsMap(act, Cards("cards_gained"), Cards("cards_removed"), inDeck, completed);
    }

    internal static string? MismatchedVersions(JsonObject left, JsonObject right) =>
        MismatchedRecordVersions(left["seedline_comparison"], right["seedline_comparison"]);

    // First release with changed same-seed outcomes or reward correspondence.
    private static readonly Version[] comparisonBoundaries =
    [
        new(0, 2, 2),  // Act 1 selection
        new(0, 2, 3),  // Overgrowth event selection
        new(0, 2, 5),  // Relic and potion draw attribution
        new(0, 2, 8),  // Combat selection and card ordering
        new(0, 2, 10), // The Hermit routing for Curses
        new(0, 2, 14), // Pandora's Box transformations with Auto-Anthonyology
        new(0, 2, 15), // Crystal Sphere banner discovery order and retained clues
        new(0, 2, 17), // Combat card generation and transformations by cost group and card pool
        new(0, 2, 18), // Combat choices when cards enter or leave a hand or pile during selection
    ];

    internal static string? MismatchedRecordVersions(JsonNode? left, JsonNode? right)
    {
        var versions = new[] { left, right }.SelectMany(h => h?["environments"] as JsonArray ?? [])
            .OfType<JsonObject>().Select(env => ReadString(env["seedline_version"])).OfType<string>().Distinct().ToArray();
        return versions.Length > 1 && !CompatibleVersions(versions) ? string.Join(", ", versions) : null;
    }

    internal static bool CompatibleVersions(string[] versions)
    {
        var first = new Version(0, 2, 0);
        var current = typeof(RunComparisonData).Assembly.GetName().Version!;
        int? group = null;
        foreach (var text in versions)
        {
            if (!Version.TryParse(text, out var version) || version.Build < 0 || version.Revision >= 0 ||
                version.ToString() != text || version < first || version > current) return false;
            var index = comparisonBoundaries.Count(boundary => version >= boundary);
            if (group != null && group != index) return false;
            group = index;
        }
        return true;
    }

    internal static int AscensionGroup(int value) => value switch { 0 => 0, >= 1 and <= 6 => 1, >= 7 and <= 10 => 2, _ => -1 };

    internal readonly record struct BuildEvidence(string? Observed, bool Complete, bool Mixed)
    {
        internal bool ConflictsWith(BuildEvidence other) => Mixed || other.Mixed ||
            (Observed != null && other.Observed != null && Observed != other.Observed);
    }

    private static string? ReadString(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) &&
        !string.IsNullOrWhiteSpace(text) ? text : null;

    internal static bool KnownSchema(JsonObject? records) =>
        records?["schema_version"] is JsonValue schema && schema.TryGetValue<int>(out var version) && version == 1;

    internal static bool SupportsSpoilsHistoryLayout(JsonObject? records)
    {
        if (!KnownSchema(records) || records?["complete"] is not JsonValue flag || !flag.TryGetValue<bool>(out var complete) ||
            !complete || records["environments"] is not JsonArray { Count: > 0 } environments) return false;
        // Before 0.1.15, Spoils used the vanilla generator. A newer history may use a generator we don't know.
        var firstAligned = new Version(0, 1, 15);
        var current = typeof(RunComparisonData).Assembly.GetName().Version!;
        return environments.All(env => Version.TryParse(ReadString((env as JsonObject)?["seedline_version"]), out var version) &&
            version.Build >= 0 && version >= firstAligned && version <= current);
    }

    internal static BuildEvidence BuildFromRecords(JsonObject? records)
    {
        if (!KnownSchema(records) || records?["environments"] is not JsonArray { Count: > 0 } environments) return default;
        var complete = records["complete"] is JsonValue flag && flag.TryGetValue<bool>(out var full) && full;
        string? observed = null;
        foreach (var env in environments)
        {
            var build = ReadString((env as JsonObject)?["game_build"]);
            if (build == null) complete = false;
            else if (observed != null && build != observed) return new(null, false, true);
            else observed = build;
        }
        return new(observed, complete, false);
    }

    internal sealed record Setup(bool Seedline, int Players, string? Character, string? Seed, bool SupportedMode,
        int Ascension, BuildEvidence Build, JsonArray Modifiers);

    internal static string[] Problems(Setup left, Setup right)
    {
        var problems = new List<string>();
        if (!left.Seedline || !right.Seedline) problems.Add("Both runs must use Seedline.");
        var singlePlayer = left.Players == 1 && right.Players == 1;
        if (!singlePlayer) problems.Add("Only single-player runs can be compared.");
        if (singlePlayer && left.Character != right.Character)
            problems.Add(left.Seed != right.Seed ? "Choose runs with the same character and seed." : "Choose the same character.");
        else if (left.Seed != right.Seed) problems.Add("Choose runs with the same seed.");
        if (!left.SupportedMode || !right.SupportedMode) problems.Add("Choose Standard or Dread runs.");
        var group = AscensionGroup(left.Ascension);
        if (group < 0 || group != AscensionGroup(right.Ascension)) problems.Add("Ascension groups must match: A0, A1–6 or A7–10.");
        if (left.Build.ConflictsWith(right.Build)) problems.Add("Both runs must use the same game build throughout.");
        if (!SameModifiers(left.Modifiers, right.Modifiers)) problems.Add("Custom modifiers and their settings must match.");
        return problems.ToArray();
    }

    internal static bool SameModifiers(JsonArray left, JsonArray right)
    {
        static JsonArray Ordered(JsonArray mods) => new(mods.OrderBy(m => (string?)m?["id"], StringComparer.Ordinal).Select(m => m?.DeepClone()).ToArray());
        return JsonNode.DeepEquals(Ordered(left), Ordered(right));
    }

    internal static bool UsedBootsOnFloor(JsonNode? records, int floor) =>
        records?["winged_boots_floors"] is JsonArray used && used.Any(f => (int)f! == floor);

    internal static (int Column, int Row)? RecordedCoordinate(JsonObject? records, int act, int point)
    {
        if (act < 0 || point < 0 || records?["map_coords"] is not JsonArray coords || act >= coords.Count ||
            coords[act] is not JsonArray points || point >= points.Count || points[point] is not JsonArray { Count: 2 } xy)
            return null;
        return (xy[0]!.GetValue<int>(), xy[1]!.GetValue<int>());
    }

    // The first checkpoint stores every slot. Later checkpoints can reuse the last
    // snapshot, including one taken at an Ancient or on a previous floor.
    internal static IEnumerable<(int Floor, string Kind, JsonArray Slots)> PotionBelts(JsonNode? records)
    {
        if (records?["potion_belts"] is not JsonArray rows) yield break;
        JsonArray? slots = null;
        foreach (var row in rows.Cast<JsonArray>())
        {
            if (row.Count == 3) slots = row[2]!.AsArray();
            yield return ((int)row[0]!, (string)row[1]!, slots!);
        }
    }

    // The first entry ends the previous visit. The last entry starts this one.
    internal readonly record struct FloorBelts(JsonArray? FirstEntry, JsonArray? LastEntry, JsonArray? Victory);

    internal static Dictionary<int, FloorBelts> BeltsByFloor(JsonNode? records)
    {
        var belts = new Dictionary<int, FloorBelts>();
        foreach (var (floor, kind, slots) in PotionBelts(records))
        {
            var current = belts.GetValueOrDefault(floor);
            if (kind == "entry") belts[floor] = new(current.FirstEntry ?? slots, slots, current.Victory);
            else if (kind == "victory") belts[floor] = current with { Victory = slots };
        }
        return belts;
    }

    internal readonly record struct FloorTiming(long Start, long? Victory, long? End, int Units, bool FinalBoss)
    {
        // A combat split alone doesn't tell us how long the rewards took.
        internal double? TotalSeconds => (FinalBoss ? Victory ?? End : End) is long stop && stop >= Start
            ? (stop - Start) / (double)Units : null;

        internal Dictionary<string, string> Details()
        {
            var spans = new Dictionary<string, string>();
            var units = Units;
            void Span(string name, long from, long? to)
            {
                if (to is not { } t || t < from) return;
                var delta = t - from;
                long seconds = delta / units;
                spans[name] = $"{seconds / 60}:{seconds % 60:00}" + (units > 1 ? $".{delta % units / (units / 10)}" : "");
            }
            if (Victory is long victory)
            {
                Span("entry", Start, victory);
                if (!FinalBoss) Span("victory", victory, End);
            }
            else Span("floor", Start, End);
            return spans;
        }
    }

    internal static FloorTiming FloorTimes(JsonObject? records, int floor, int totalFloors, bool finalBoss,
        bool isFinished, long? finalRunTimeSeconds)
    {
        if (!KnownSchema(records)) return default;
        var ms = records!["floor_times_ms"] as JsonArray;
        var ds = records["floor_times_ds"] as JsonArray;
        var times = ms ?? ds ?? records["floor_times"] as JsonArray;
        if (times == null) return default;
        var units = ms != null ? 1000 : ds != null ? 10 : 1;
        static long? Entry(JsonNode? time) => (long?)(time is JsonArray pair ? pair[0] : time);
        var current = floor <= times.Count ? times[floor - 1] : null;
        if (Entry(current) is not { } start) return default;
        long? end = floor < times.Count ? Entry(times[floor]) : isFinished && floor == totalFloors
            ? (units == 1 ? finalRunTimeSeconds : (long?)records[ms != null ? "elapsed_ms" : "run_time_ds"]) : null;
        return new(start, current is JsonArray pair ? (long)pair[1]! : null, end, units, finalBoss);
    }

    // Neow sets HP to zero and heals to starting health before any choice.
    internal static int StartingHp(int startingMaxHp, int ascension) =>
        ascension >= (int)AscensionLevel.WearyTraveler ? startingMaxHp * 8 / 10 : startingMaxHp;
}
