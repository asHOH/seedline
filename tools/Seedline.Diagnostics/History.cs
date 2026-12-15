using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline.Diagnostics;

internal sealed record Draw(int Floor, string Type, string Address, string Id);
internal sealed record Drop(int Floor, string Encounter, long? Ordinal, bool Hit)
{
    internal string Label => Ordinal is long n ? $"check #{n + 1} {(Hit ? "hit" : "miss")}" : "forced drop";
}

internal sealed class History(JsonObject root)
{
    internal static Guid? GuidOf(JsonNode? node) => Guid.TryParse(node?.ToString(), out var id) ? id : null;
    private static long? Number(JsonNode? node) => long.TryParse(node?.ToString(), out var n) ? n : null;
    private JsonObject? Records => root["seedline_comparison"] as JsonObject;
    internal Guid? Id => GuidOf(Records?["run_id"]);
    internal long Start => (long?)root["start_time"] ?? throw new InvalidDataException("Missing history start time.");
    internal string? Seed => (string?)root["seed"];
    internal string? Character => (string?)root["players"]?[0]?["character"];
    internal int? Ascension => (int?)root["ascension"];
    internal int? Reloads => (int?)Records?["reloads"];
    internal string? Build => (string?)root["build_id"];
    internal JsonNode? Environments => Records?["environments"];
    internal JsonNode? Modifiers => root["modifiers"];
    internal string? Mode => (string?)root["game_mode"];
    internal bool Complete => (bool?)Records?["complete"] == true;
    internal List<string[]> Rooms { get; } = [];
    internal List<Draw> Draws { get; } = [];
    internal List<Drop> Drops { get; } = [];
    internal List<JsonArray> Steps { get; } = [];
    internal List<JsonArray> Rejections { get; } = [];
    internal Dictionary<int, List<JsonObject>> Evidence { get; } = [];
    private sealed record Cutoff(long Last, long? Expected)
    {
        internal Dictionary<long, JsonObject?> Seen { get; } = [];
        internal bool Duplicate { get; set; }
        internal bool HasStart { get; set; }
    }

    private readonly Dictionary<Guid, Cutoff> cutoffs = [];
    private readonly HashSet<JsonObject> conflicts = [];
    internal IEnumerable<string> Coverage(string side)
    {
        var unknown = cutoffs.Count == 0 || Reloads != cutoffs.Count - 1;
        foreach (var (id, cutoff) in cutoffs)
        {
            if (cutoff.Expected is not > 0) unknown = true;
            if (cutoff.Expected is long expected && cutoff.Seen.Count != expected)
                yield return $"{side} incomplete trace — attempt {id} retained {cutoff.Seen.Count} of {expected} expected records.";
            else if (!cutoff.HasStart)
                yield return $"{side} trace — no start or restore record retained for attempt {id}.";
            if (cutoff.Duplicate)
                yield return $"{side} trace — duplicate sequence in attempt {id}.";
        }
        if (unknown) yield return $"{side} trace coverage unknown — no reliable count for every attempt.";
        else if (cutoffs.Values.All(x => x.HasStart && !x.Duplicate && x.Seen.Count == x.Expected))
            yield return $"{side} trace — all {Retained} expected records retained.";
    }
    internal int OutsidePath { get; private set; }
    internal int Unknown { get; private set; }
    internal int Retained { get; private set; }

    internal void Validate(int? selected)
    {
        if ((bool?)root["seedline"] != true || root["players"] is not JsonArray { Count: 1 } ||
            string.IsNullOrEmpty(Seed) || string.IsNullOrEmpty(Character) || root["map_point_history"] is not JsonArray acts)
            throw new InvalidDataException("Expected a single-player Seedline history.");
        var locations = new Dictionary<(int Act, int Point, int Room), (int Floor, string Name)>();
        for (var act = 0; act < acts.Count; act++)
        {
            var points = acts[act]?.AsArray() ?? throw new InvalidDataException("Missing act.");
            for (var point = 0; point < points.Count; point++)
            {
                var rooms = points[point]?["rooms"]?.AsArray() ?? throw new InvalidDataException("Missing rooms.");
                var names = rooms.Select(r => (string?)r?["model_id"] ?? (string?)r?["room_type"] ?? "?").ToArray();
                Rooms.Add(names);
                for (var room = 0; room < names.Length; room++) locations[(act, point, room)] = (Rooms.Count, names[room]);
            }
        }
        if (selected < 1 || selected > Rooms.Count) throw new InvalidDataException($"Floor {selected} not found in run {Start}.");
        if (Records == null) return;
        if ((int?)Records["schema_version"] != 1) throw new InvalidDataException("Unsupported history schema.");
        (int Floor, string Name) Locate(JsonNode? at) =>
            at is JsonArray { Count: 3 } pos && locations.TryGetValue(((int?)pos[0] ?? -1, (int?)pos[1] ?? -1, (int?)pos[2] ?? -1), out var location)
                ? location : throw new InvalidDataException("Invalid room location.");

        foreach (var row in Rows("trace_path", 2, 3))
        {
            var expected = row.Count == 3 ? Number(row[2]) : null;
            if (GuidOf(row[0]) is not Guid id || Number(row[1]) is not long n || n < 0 ||
                row.Count == 3 && (expected == null || expected < 0 || expected > n) || !cutoffs.TryAdd(id, new(n, expected)))
                throw new InvalidDataException("Invalid trace cutoff.");
        }
        foreach (var row in Rows("potion_drops", 3))
        {
            var location = Locate(row[0]);
            var ordinal = (long?)row[1];
            if (ordinal < 0 || (bool?)row[2] is not bool hit || ordinal == null && !hit)
                throw new InvalidDataException("Invalid potion drop.");
            Drops.Add(new(location.Floor, location.Name, ordinal, hit));
        }
        Steps.AddRange(Rows("sequence_steps", 6));
        Rejections.AddRange(Rows("event_rejections", 6));
        foreach (var offer in (Records["offers"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (offer["at"] == null || offer["items"] is not JsonArray items || (string?)offer["source"] == "POWER.SWIPE_POWER") continue;
            foreach (var item in items.OfType<JsonObject>())
            {
                if ((string?)item["type"] is not ("card" or "potion" or "relic") ||
                    item["value"] is not JsonObject model || (string?)model["id"] is not string id ||
                    (string?)item["entry"] is not string entry || !KnownEntry(entry)) continue;
                Draws.Add(new(Locate(offer["at"]).Floor, (string)item["type"]!, entry, id));
            }
        }
    }

    private IEnumerable<JsonArray> Rows(string key, int size, int? alternate = null)
    {
        if (Records?[key] == null) yield break;
        foreach (var node in Records[key]!.AsArray())
            yield return node is JsonArray row && (row.Count == size || row.Count == alternate) ? row : throw new InvalidDataException($"Invalid {key}.");
    }

    private static bool KnownEntry(string key)
    {
        try
        {
            if (JsonNode.Parse(key) is not JsonArray { Count: >= 3 } parts) return false;
            var (names, numbers) = parts[0]?.ToString() switch
            {
                "card triple" => (2, 2),
                "potion identity" or "relic identity" or "Courier card identity" => (2, 1),
                "card identity" => (parts.Count == 5 ? 3 : 2, 1),
                "shop card" => (0, 2),
                _ => (-1, -1)
            };
            return parts.Count == names + numbers + 1 &&
                parts.Skip(1).Take(names).All(n => n is JsonValue v && v.TryGetValue<string>(out var name) && name.Length > 0) &&
                parts.Skip(names + 1).All(n => n is JsonValue v && v.TryGetValue<long>(out var i) && i >= 0);
        }
        catch (JsonException) { return false; }
    }

    internal void Observe(JsonObject record, JsonObject context, JsonObject data, bool shared)
    {
        var relevant = record["kind"]?.ToString() is "potion-drop" or "potion-drop-bypassed" or "identity-draw" or "potion-generation" or "card-reward" or "card-slot" or "shop-card";
        if (context["attempt"] is JsonObject attempt && GuidOf(attempt["Id"]) is Guid id &&
            Number(record["sequence"]) is long sequence && sequence > 0 && cutoffs.TryGetValue(id, out var cutoff))
        {
            if (sequence > cutoff.Last) { OutsidePath++; return; }
            if (!cutoff.Seen.TryAdd(sequence, relevant ? record : null))
            {
                cutoff.Duplicate = true;
                if (cutoff.Seen[sequence] is { } prior && !JsonNode.DeepEquals(prior, record))
                    conflicts.Add(prior);
                return;
            }
            if (record["kind"]?.ToString() is "run-start" or "checkpoint-restore") cutoff.HasStart = true;
        }
        else if (shared || context["attempt"] != null || Reloads != 0 || cutoffs.Count != 0)
        {
            Unknown++;
            return;
        }
        Retained++;
        if (Number(context["floor"] ?? data["floor"]) is not long floor || floor < 1 || floor > Rooms.Count) return;
        if (!relevant) return;
        if (!Evidence.TryGetValue((int)floor, out var list)) Evidence[(int)floor] = list = [];
        list.Add(record);
    }

    internal IEnumerable<JsonObject> At(int floor, string kind) =>
        (Evidence.GetValueOrDefault(floor) ?? []).Where(r => !conflicts.Contains(r) && r["kind"]?.ToString() == kind)
            .Select(r => r["data"]!.AsObject()).Where(d => (bool?)d["preview"] != true);

    internal string Room(int floor) => string.Join(" / ", Rooms[floor - 1]);
}
