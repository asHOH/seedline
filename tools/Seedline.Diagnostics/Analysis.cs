using System.Text.Json.Nodes;

namespace Seedline.Diagnostics;

internal static class Analysis
{
    private static string Summary(string side, History run) =>
        $"{side} {run.Start} ({run.Id?.ToString() ?? "no run ID"}) — {run.Retained} trace records on path, " +
        $"{run.OutsidePath} past cutoff, {run.Unknown} unverified. {run.Rejections.Count} recorded event rejections.";

    private static string? Incompatibility(History a, History b)
    {
        static int Group(int? n) => n switch { 0 => 0, >= 1 and <= 6 => 1, >= 7 and <= 10 => 2, _ => -1 };
        static string? Version(History h)
        {
            if (h.Environments is not JsonArray { Count: > 0 } rows) return null;
            var versions = rows.Select(e => e?["seedline_version"]?.ToString()).Distinct().ToArray();
            var builds = rows.Select(e => e?["game_build"]?.ToString()).Distinct().ToArray();
            return versions is [string version] && builds is [string build] ? version + "/" + build : null;
        }
        if (!a.Complete || !b.Complete) return "Incomplete history recording.";
        if (a.Mode is not ("standard" or "dread") || b.Mode is not ("standard" or "dread")) return "Unsupported game mode.";
        if (Group(a.Ascension) < 0 || Group(a.Ascension) != Group(b.Ascension)) return "Incompatible Ascension groups.";
        if (!JsonNode.DeepEquals(a.Modifiers, b.Modifiers)) return "Different custom modifier settings.";
        if (a.Build != b.Build || Version(a) is not string version || version != Version(b))
            return "Game builds or Seedline versions differ or could not be verified.";
        return null;
    }

    internal static IEnumerable<string> Describe(Report report)
    {
        var a = report.Left;
        var b = report.Right;
        yield return $"Seed {a.Seed} · {a.Character}";
        yield return Summary("Left", a);
        yield return Summary("Right", b);
        foreach (var line in a.Coverage("Left").Concat(b.Coverage("Right"))) yield return line;
        foreach (var warning in report.Warnings) yield return warning;
        if (Incompatibility(a, b) is string conflict)
        {
            yield return $"Insufficient evidence — {conflict}";
            yield break;
        }
        if (report.FloorA != null || report.FloorB != null)
        {
            if (report.FloorA is not int fa || report.FloorB is not int fb)
            {
                yield return "Insufficient evidence — specify both floors.";
                yield break;
            }
            foreach (var line in Explain(a, b, fa, fb)) yield return line;
            yield break;
        }

        var compared = 0;
        for (var floor = 1; floor <= Math.Min(a.Rooms.Count, b.Rooms.Count); floor++)
        {
            if (a.Room(floor) != b.Room(floor)) continue;
            if (a.Drops.Any(d => d.Floor == floor) || b.Drops.Any(d => d.Floor == floor) ||
                a.At(floor, "potion-drop-bypassed").Any() || b.At(floor, "potion-drop-bypassed").Any() ||
                a.Draws.Any(d => d.Floor == floor) || b.Draws.Any(d => d.Floor == floor))
            {
                compared++;
                foreach (var line in Explain(a, b, floor, floor)) yield return line;
            }
        }
        if (compared == 0) yield return "Insufficient evidence — no common rooms with recorded checks or draws. Use --floors to select two rooms.";
    }

    private static IEnumerable<string> Explain(History a, History b, int fa, int fb)
    {
        yield return $"Left F{fa} {a.Room(fa)} | Right F{fb} {b.Room(fb)}";
        foreach (var extra in EarlierCombats(a, b, fa, fb, "left").Concat(EarlierCombats(b, a, fb, fa, "right")))
            yield return extra;
        foreach (var detail in Steps("Left", a, fa).Concat(Steps("Right", b, fb))) yield return detail;
        var left = a.Drops.Where(d => d.Floor == fa).ToArray();
        var right = b.Drops.Where(d => d.Floor == fb).ToArray();
        var leftBypass = a.At(fa, "potion-drop-bypassed").ToArray();
        var rightBypass = b.At(fb, "potion-drop-bypassed").ToArray();
        var bypass = leftBypass.Length + rightBypass.Length > 0;
        if (bypass)
        {
            yield return DescribeCheck("Left", a, fa, left, leftBypass);
            yield return DescribeCheck("Right", b, fb, right, rightBypass);
        }
        else if (left is [var x] && right is [var y])
        {
            yield return $"  Potion drop — left {x.Label}, right {y.Label}.";
            if (x.Ordinal == null || y.Ordinal == null)
                yield return "  Expected — forced drops spend no check. Compare rolled positions separately.";
            else if (x.Ordinal != y.Ordinal)
            {
                var extra = x.Ordinal > y.Ordinal ? a : b;
                var earlier = Math.Min(x.Ordinal.Value, y.Ordinal.Value);
                var later = Math.Max(x.Ordinal.Value, y.Ordinal.Value);
                var prior = extra.Drops.Where(d => d.Floor < (extra == a ? fa : fb) && d.Ordinal >= earlier && d.Ordinal < later).ToArray();
                var offset = later - earlier;
                if (prior.Length != offset || prior.Where((d, i) => d.Ordinal != earlier + i).Any())
                    yield return $"  Insufficient evidence — positions differ by {offset}, but the intervening checks are missing or ambiguous.";
                else
                {
                    yield return $"  Expected position shift — {offset} additional rolled check(s) on the {(extra == a ? "left" : "right")}.";
                    foreach (var drop in prior) yield return $"    F{drop.Floor} {drop.Encounter} spent {drop.Label}.";
                }
            }
            else if (x.Hit != y.Hit)
                yield return ExplainOdds(a, b, x, y);
            else yield return "  Aligned — same check and result.";
        }
        else if (left.Length + right.Length > 0 || a.Room(fa).Contains("ENCOUNTER.") || b.Room(fb).Contains("ENCOUNTER."))
            yield return "  Insufficient evidence — missing or ambiguous potion checks. Do not infer a miss.";

        var seen = new HashSet<(string, string)>();
        foreach (var draw in a.Draws.Where(d => d.Floor == fa).Concat(b.Draws.Where(d => d.Floor == fb)))
        {
            if (!seen.Add((draw.Type, draw.Address))) continue;
            var matchesA = a.Draws.Where(d => d.Type == draw.Type && d.Address == draw.Address).ToArray();
            var matchesB = b.Draws.Where(d => d.Type == draw.Type && d.Address == draw.Address).ToArray();
            if (matchesA is not [var first] || matchesB is not [var second])
            {
                yield return $"  Insufficient evidence — {draw.Id} has no unique counterpart at {draw.Address}.";
                continue;
            }
            var location = $"left F{first.Floor}, right F{second.Floor}";
            if (first.Id == second.Id)
            {
                var status = first.Floor == second.Floor ? "Aligned" : "Same draw on different floors";
                var standard = first.Type == "potion" && StandardPosition(a, first) is long n && StandardPosition(b, second) == n
                    ? $" Standard potion #{n + 1}." : "";
                yield return $"  {status} — {first.Id}, {location}, {first.Address}.{standard}";
            }
            else
            {
                var why = Eligibility(a, b, first, second);
                yield return $"  {why} — {first.Id} vs {second.Id}, {location}, {first.Address}.";
            }
        }
        if (!bypass && seen.Count == 0 && left.Length + right.Length == 0)
            yield return "  Insufficient evidence — no comparable reward addresses or drop checks.";
    }

    private static string DescribeCheck(string side, History run, int floor, Drop[] checks, JsonObject[] bypasses)
    {
        if (checks is [var check] && bypasses.Length == 0) return $"  {side} potion drop — {check.Label}.";
        if (checks.Length == 0 && bypasses is [var bypass] && !run.At(floor, "potion-drop").Any() &&
            run.Rooms[floor - 1].Where(n => n.StartsWith("ENCOUNTER.", StringComparison.Ordinal)).ToArray() is [var encounter] &&
            encounter == "ENCOUNTER." + (string?)bypass["encounter"])
        {
            var reason = (string?)bypass["reason"] switch
            {
                "last-act-boss" => "last-act boss",
                "tutorial" => "tutorial rewards",
                "replaced" => "default rewards replaced",
                "empty-room-rewards" => "empty room rewards",
                "proceed-without-rewards" => "proceeded without room rewards",
                _ => null
            };
            if (reason != null) return $"  {side} standard potion check bypassed — {reason}.";
        }
        return $"  {side} insufficient evidence — missing or ambiguous potion checks.";
    }

    private static long? StandardPosition(History history, Draw draw)
    {
        var matching = history.At(draw.Floor, "potion-generation").Where(d => (string?)d["Address"] == draw.Address &&
            (string?)d["rarityAddress"] == """["potion rarity","generic","standard"]""" && d["fixedRarity"] == null &&
            draw.Id == "POTION." + (string?)d["Identity"]).ToArray();
        return matching is [var one] && long.TryParse(one["before"]?.ToString(), out var n) && n >= 0 ? n : null;
    }

    private static IEnumerable<string> EarlierCombats(History a, History b, int fa, int fb, string side)
    {
        var other = b.Rooms.Take(fb - 1).SelectMany(names => names).CountBy(name => name).ToDictionary();
        for (var i = 0; i < fa - 1; i++)
            foreach (var name in a.Rooms[i].Where(n => n.StartsWith("ENCOUNTER.", StringComparison.Ordinal)))
            {
                if (other.GetValueOrDefault(name) > 0) other[name]--;
                else yield return $"  Earlier encounter only on the {side} — F{i + 1} {name}.";
            }
    }

    private static IEnumerable<string> Steps(string side, History history, int floor)
    {
        foreach (var step in history.Steps.Where(s => (int?)s[0] == floor))
            yield return $"  {side} {step[1]} {step[2]} → {step[3]} ({step[4]}, {step[5]}).";
    }

    private static string ExplainOdds(History a, History b, Drop x, Drop y)
    {
        static (double Roll, float Chance)? Get(History run, Drop drop)
        {
            var matches = run.At(drop.Floor, "potion-drop").Where(d => d["ordinal"]?.ToString() == drop.Ordinal?.ToString()).ToArray();
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            if (matches is not [var record] || !double.TryParse(record["roll"]?.ToString(), culture, out var roll) ||
                !float.TryParse(record["baseChance"]?.ToString(), culture, out var chance) ||
                !float.TryParse(record["bonus"]?.ToString(), culture, out var bonus)) return null;
            if (!(roll >= 0 && roll < 1) || !float.IsFinite(chance + bonus) || (bool?)record["result"] != drop.Hit) return null;
            return (roll, chance + bonus);
        }
        if (Get(a, x) is not { } l || Get(b, y) is not { } r)
            return "  Insufficient evidence — same ordinal but different outcomes. Need both rolls and effective odds.";
        if (l.Roll == r.Roll && l.Chance != r.Chance && l.Roll < l.Chance == x.Hit && r.Roll < r.Chance == y.Hit)
            return $"  Expected — same roll {l.Roll:P2} against different chances {l.Chance:P2} and {r.Chance:P2}.";
        return "  Unexplained — the recorded rolls and odds do not explain the different results at this ordinal.";
    }

    private static string Eligibility(History a, History b, Draw x, Draw y)
    {
        static HashSet<string>? Eligible(History run, Draw draw, out bool broad)
        {
            broad = false;
            var matches = run.At(draw.Floor, "identity-draw")
                .Where(d => (string?)d["Address"] == draw.Address && (string?)d["Identity"] == Entry(draw)).ToArray();
            if (matches.Length == 0 && draw.Type == "card")
            {
                matches = run.At(draw.Floor, "shop-card").Concat(run.At(draw.Floor, "card-slot")).Where(d => (string?)d["entry"] == draw.Address &&
                    (string?)d["identity"] == Entry(draw)).ToArray();
                if (matches.Length == 0)
                {
                    broad = true;
                    matches = run.At(draw.Floor, "card-reward").Where(d => d["cards"] is JsonArray cards &&
                        cards.Any(c => (string?)c?["occurrence"] == draw.Address && (string?)c?["identity"] == Entry(draw))).ToArray();
                }
            }
            return matches is [var one] && one["eligible"] is JsonArray { Count: > 0 } choices && choices.All(v => v != null)
                ? choices.Select(v => v!.GetValue<string>()).ToHashSet(StringComparer.Ordinal) : null;
        }
        static string Entry(Draw d) => d.Id[(d.Id.IndexOf('.') + 1)..];
        var l = Eligible(a, x, out var broadLeft);
        var r = Eligible(b, y, out var broadRight);
        if (l == null || r == null) return "Insufficient evidence (different identities, missing eligibility)";
        if (l.Contains(Entry(x)) && r.Contains(Entry(y)) && (!l.Contains(Entry(y)) || !r.Contains(Entry(x))))
            return "Expected eligibility difference (one result unavailable on the other side)";
        return broadLeft || broadRight ? "Insufficient evidence (missing slot-level eligibility)" : "Unexplained identity difference";
    }
}
