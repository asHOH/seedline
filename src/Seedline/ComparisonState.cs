using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

internal enum ReplayPoint { Entry, Victory }

// Owns only observations. No gameplay state, model instances or RNG live here.
internal sealed class ComparisonState
{
    internal const int SchemaVersion = 1;
    private readonly JsonObject data;
    private CheckpointInventories? inventories;
    internal JsonArray Offers => data["offers"]!.AsArray();
    internal bool Complete => data["complete"]!.GetValue<bool>();

    internal ComparisonState(bool complete = false) : this(new JsonObject
    {
        ["schema_version"] = SchemaVersion,
        ["complete"] = complete,
        ["environments"] = new JsonArray(),
        ["map_coords"] = new JsonArray(),
        ["offers"] = new JsonArray()
    })
    { }

    private ComparisonState(JsonObject data) => this.data = data;

    internal ComparisonClock? Clock { get; set; }
    internal long? CheckpointMilliseconds
    {
        get => data["elapsed_ms"]?.GetValue<long>();
        set
        {
            if (value.HasValue) data["elapsed_ms"] = value.Value;
            else data.Remove("elapsed_ms");
        }
    }

    internal ComparisonState Copy() => new(ToJson());
    internal JsonObject ToJson() => (JsonObject)data.DeepClone();
    internal JsonObject Records => data;

    // Only a new checkpoint or the first write of a fork carries this marker. Copies keep just the IDs.
    internal Guid? NewCheckpointId { get; private set; }
    private ReplayPoint captured;

    internal static string CheckpointField(ReplayPoint point) =>
        point == ReplayPoint.Entry ? "floor_entries" : "floor_victories";

    internal void CaptureCheckpoint(int floor, ReplayPoint point = ReplayPoint.Entry)
    {
        captured = point;
        NewCheckpointId = Guid.NewGuid();
        var rows = (data[CheckpointField(point)] ??= new JsonArray()).AsArray();
        if (rows.Count > 0 && rows[^1]![0]!.GetValue<int>() == floor) rows.RemoveAt(rows.Count - 1);
        rows.Add(new JsonArray(floor, NewCheckpointId.Value.ToString()));
    }

    internal void CommitCheckpoint(ComparisonState snapshot)
    {
        var field = CheckpointField(snapshot.captured);
        data[field] = snapshot.data[field]!.DeepClone();
    }

    // Earlier visits stay in their original archive. Only the new run's own IDs can be packed together.
    internal static JsonObject? EarlierRooms(JsonObject records, Guid run, long startTime, int floor)
    {
        var source = new JsonObject();
        foreach (var kind in Enum.GetValues<ReplayPoint>())
        {
            var rows = new JsonArray();
            foreach (var entry in FloorEntries(records, kind))
                if (entry.Floor < floor) rows.Add(new JsonArray(entry.Floor, entry.Id.ToString()));
            if (rows.Count > 0) source[CheckpointField(kind)] = rows;
        }
        if (source.Count == 0) return null;
        source["run_id"] = run.ToString();
        source["start_time"] = startTime;
        return source;
    }

    internal void ForkCheckpoints(Guid run, long startTime, int floor, ReplayPoint point)
    {
        if (EarlierRooms(data, run, startTime, floor) is { } source)
        {
            if (data["replay_prefix"] is not JsonArray prefix) data["replay_prefix"] = prefix = new JsonArray();
            prefix.Add(source);
        }
        foreach (var kind in Enum.GetValues<ReplayPoint>()) data.Remove(CheckpointField(kind));
        CaptureCheckpoint(floor, point);
    }

    // A broken optional archive reference must not invalidate Continue or the comparison.
    internal static (int Floor, Guid Id)[] FloorEntries(JsonObject records, ReplayPoint point = ReplayPoint.Entry)
    {
        if (records[CheckpointField(point)] is not JsonArray rows) return [];
        var entries = new (int Floor, Guid Id)[rows.Count];
        var previous = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not JsonArray { Count: 2 } row ||
                row[0] is not JsonValue number || !number.TryGetValue<int>(out var floor) || floor <= previous ||
                row[1] is not JsonValue value || !value.TryGetValue<string>(out var text) ||
                !Guid.TryParse(text, out var id) || id == Guid.Empty) return [];
            entries[i] = (floor, id);
            previous = floor;
        }
        return entries;
    }

    internal static IEnumerable<(int Floor, Guid Id)> Checkpoints(JsonObject records) =>
        Enum.GetValues<ReplayPoint>().SelectMany(point => FloorEntries(records, point));

    // Keep similar saves together for compression. Stable sorting puts entry before victory.
    internal static Guid[] PackOrder(JsonObject records) =>
        Checkpoints(records).OrderBy(e => e.Floor).Select(e => e.Id).ToArray();

    internal JsonObject ToHistory(Guid runId, int reloads)
    {
        var result = ToJson();
        result.Remove("replay_prefix");
        result["run_id"] = runId.ToString();
        result["reloads"] = reloads;
        return result;
    }

    internal void EnterEnvironment(int reload, string build, string version, IEnumerable<(string Id, string? Version)> mods)
    {
        var loaded = new JsonArray(mods.OrderBy(m => m.Id, StringComparer.Ordinal).Select(m => (JsonNode)new JsonObject
        {
            ["id"] = m.Id,
            ["version"] = m.Version
        }).ToArray());
        var environments = data["environments"]!.AsArray();
        if (environments.LastOrDefault() is { } previous &&
            previous["game_build"]!.GetValue<string>() == build &&
            previous["seedline_version"]!.GetValue<string>() == version &&
            JsonNode.DeepEquals(previous["mods"], loaded))
            return;
        environments.Add(new JsonObject
        {
            ["reload"] = reload,
            ["from"] = Offers.Count,
            ["game_build"] = build,
            ["seedline_version"] = version,
            ["mods"] = loaded
        });
    }

    internal void RecordMapPoint(int act, int historyIndex, int? column, int? row)
    {
        var acts = data["map_coords"]!.AsArray();
        while (acts.Count <= act) acts.Add(new JsonArray());
        var points = acts[act]!.AsArray();
        while (points.Count <= historyIndex) points.Add(null);
        points[historyIndex] = column.HasValue && row.HasValue ? new JsonArray(column.Value, row.Value) : null;
    }

    internal string? SinglePlayedBuild
    {
        get
        {
            var builds = data["environments"]!.AsArray().Select(e => e!["game_build"]!.GetValue<string>()).Distinct().ToArray();
            return Complete && builds.Length == 1 ? builds[0] : null;
        }
    }

    internal void RecordWingedBootsUse(int floor)
    {
        var floors = (data["winged_boots_floors"] ??= new JsonArray()).AsArray();
        if (floors.Count == 0 || floors[^1]!.GetValue<int>() != floor) floors.Add(floor);
    }

    internal void RecordFloorEntry(int index, long seconds, long? milliseconds)
    {
        RecordEntry("floor_times", index, seconds);
        if (milliseconds.HasValue) RecordEntry("floor_times_ms", index, milliseconds.Value);
    }

    private void RecordEntry(string field, int index, long time)
    {
        var floors = (data[field] ??= new JsonArray()).AsArray();
        while (floors.Count <= index) floors.Add(null);
        floors[index] = time;
    }

    internal void RecordCombatVictory(int index, long seconds, long? milliseconds)
    {
        RecordVictory("floor_times", index, seconds);
        if (milliseconds.HasValue) RecordVictory("floor_times_ms", index, milliseconds.Value);
    }

    private void RecordVictory(string field, int index, long time)
    {
        if (data[field] is JsonArray floors && index >= 0 && index < floors.Count && floors[index] is JsonValue entry)
            floors[index] = new JsonArray(entry.GetValue<long>(), time);
    }

    internal void RecordCombatPotionUse(JsonArray at, string id)
    {
        var fight = (data["combat_hp_loss"] as JsonArray)?.OfType<JsonObject>().LastOrDefault(f => JsonNode.DeepEquals(f["at"], at));
        (fight?["potion_uses"] as JsonArray)?.Add(id);
    }

    internal void RecordPotionDrop(JsonArray at, long? ordinal, bool dropped) =>
        (data["potion_drops"] ??= new JsonArray()).AsArray().Add(new JsonArray(at, ordinal, dropped));

    internal void RecordEventRejection(int act, long ordinal, string condition, bool passed, string? candidate, int nextPosition) =>
        (data["event_rejections"] ??= new JsonArray()).AsArray().Add(
            new JsonArray(act, ordinal, condition, passed, candidate, nextPosition));

    // Store only committed, run-wide steps that cannot be recovered from visible offers.
    internal int? RecordStep(int floor, RandomAddress address, long before, long after, string action, string detail)
    {
        if (floor < 1) return null;
        var steps = (data["sequence_steps"] ??= new JsonArray()).AsArray();
        steps.Add(new JsonArray(floor, address.Key, before, after, action, detail));
        return steps.Count - 1;
    }

    // A single use can generate its cards in several calls. Exempt uses can share an ordinal.
    internal JsonArray RecordPotionCards(int step, IEnumerable<string> ids)
    {
        var batches = data["potion_cards"] ??= new JsonObject();
        var cards = (batches[step.ToString(System.Globalization.CultureInfo.InvariantCulture)] ??= new JsonArray()).AsArray();
        foreach (var id in ids)
            cards.Add(InventoryProjection.Clean(new JsonObject { ["id"] = id }));
        return cards;
    }

    internal void RecordPotionBelt(int floor, string checkpoint, string?[] slots)
    {
        var rows = (data["potion_belts"] ??= new JsonArray()).AsArray();
        var previous = rows.LastOrDefault(r => r is JsonArray { Count: 3 })?[2];
        var belt = new JsonArray(slots.Select(s => (JsonNode?)s).ToArray());
        var row = new JsonArray(floor, checkpoint);
        if (!JsonNode.DeepEquals(belt, previous)) row.Add(belt);
        rows.Add(row);
    }

    internal void RecordInventory(int floor, string checkpoint, IEnumerable<JsonObject> deck, IEnumerable<JsonObject> relics,
        ComparisonState snapshot) =>
        (inventories ??= new CheckpointInventories(data)).Record(floor, checkpoint, deck, relics, snapshot.data);

    internal JsonObject RecordMenu(JsonArray at, JsonArray options)
    {
        var menu = new JsonObject { ["at"] = at, ["options"] = options };
        (data["event_menus"] ??= new JsonArray()).AsArray().Add(menu);
        return menu;
    }

    internal JsonObject BeginCombatHpLoss(JsonArray location, int? initialCount = null)
    {
        var turns = new JsonArray();
        var fight = new JsonObject { ["at"] = location, ["turns"] = turns, ["hp_changes"] = new JsonArray(), ["potion_uses"] = new JsonArray() };
        if (initialCount != null) fight["initial_count"] = initialCount;
        (data["combat_hp_loss"] ??= new JsonArray()).AsArray().Add(fight);
        return fight;
    }

    internal static void AddHpLoss(JsonArray losses, JsonNode? cause, int amount)
    {
        foreach (var loss in losses)
            if (JsonNode.DeepEquals(loss![0], cause))
            {
                loss[1] = loss[1]!.GetValue<long>() + amount;
                return;
            }
        losses.Add(new JsonArray(cause, (long)amount));
    }

    internal void RecordTraceCutoff(Guid attempt, long sequence, long? count = null)
    {
        var row = new JsonArray(attempt.ToString(), sequence);
        if (count.HasValue) row.Add(count.Value);
        (data["trace_path"] ??= new JsonArray()).AsArray().Add(row);
    }

    internal void RecordReload(int floor, string checkpoint)
    {
        var locations = (data["reload_locations"] ??= new JsonArray()).AsArray();
        foreach (var row in locations)
            if (row![0]!.GetValue<int>() == floor && row[1]!.GetValue<string>() == checkpoint)
            {
                row[2] = checked(row[2]!.GetValue<int>() + 1);
                return;
            }
        locations.Add(new JsonArray(floor, checkpoint, 1));
    }

    internal void Write(Utf8JsonWriter writer)
    {
        writer.WritePropertyName("comparison");
        data.WriteTo(writer);
    }

    internal static ComparisonState Read(JsonElement element)
    {
        if (JsonNode.Parse(element.GetRawText()) is not JsonObject root)
            throw new InvalidDataException("Expected comparison records.");
        ValidateRecords(root);
        if (root.TryGetPropertyValue("replay_source", out var source)) ValidateReplayCredit(source);
        foreach (var point in Enum.GetValues<ReplayPoint>())
            if (FloorEntries(root, point).Length == 0) root.Remove(CheckpointField(point));
        if (root.TryGetPropertyValue("inventories", out var inventory)) CheckpointInventories.Validate(inventory);
        return new(root);
    }

    // Only checkpoints feed progress and scoring. Older replays lack the starting counters.
    private static void ValidateReplayCredit(JsonNode? source)
    {
        static bool Optional<T>(JsonObject link, string key) =>
            !link.TryGetPropertyValue(key, out var node) || node is JsonValue value && value.TryGetValue<T>(out _);

        if (source is not JsonObject link || link["floor"] is not JsonValue number ||
            !number.TryGetValue<int>(out var floor) || floor < 1 ||
            link.TryGetPropertyValue("victory", out var victory) && victory?.GetValueKind() != JsonValueKind.True ||
            !Optional<long>(link, "seconds") || !Optional<int>(link, "wongo") || !Optional<int>(link, "kills"))
            throw new InvalidDataException("Invalid floor replay progress.");
    }

    internal static void ValidateRecords(JsonObject root)
    {
        try
        {
            if (root["schema_version"]?.GetValue<int>() != SchemaVersion || root["complete"] is null ||
                root["environments"] is not JsonArray environments || root["map_coords"] is not JsonArray coords ||
                root["offers"] is not JsonArray offers)
                throw new InvalidDataException("Invalid comparison fields or schema.");
            var complete = root["complete"]!.GetValue<bool>();
            if (complete && environments.Count == 0)
                throw new InvalidDataException("Complete comparison requires played provenance.");
            var lastReload = -1;
            var lastFrom = -1;
            foreach (var environment in environments)
            {
                var reload = environment!["reload"]!.GetValue<int>();
                var from = environment["from"]!.GetValue<int>();
                if (reload < 0 || from < 0 || reload < lastReload || from < lastFrom || from > offers.Count ||
                    string.IsNullOrWhiteSpace(environment["game_build"]!.GetValue<string>()) ||
                    string.IsNullOrWhiteSpace(environment["seedline_version"]!.GetValue<string>()))
                    throw new InvalidDataException("Invalid comparison environment.");
                foreach (var mod in environment["mods"]!.AsArray())
                {
                    if (string.IsNullOrWhiteSpace(mod!["id"]!.GetValue<string>()))
                        throw new InvalidDataException("Invalid comparison mod ID.");
                    _ = mod["version"]?.GetValue<string>();
                }
                lastReload = reload;
                lastFrom = from;
            }
            foreach (var act in coords)
                foreach (var coord in act!.AsArray())
                    if (coord != null)
                    {
                        if (coord.AsArray().Count != 2) throw new InvalidDataException("Invalid comparison coordinate.");
                        _ = coord[0]!.GetValue<int>();
                        _ = coord[1]!.GetValue<int>();
                    }
            if (root.TryGetPropertyValue("elapsed_ms", out var elapsed) && !IsTime(elapsed))
                throw new InvalidDataException("Invalid comparison clock.");
            foreach (var field in new[] { "floor_times", "floor_times_ms", "floor_times_ds" })
            {
                if (!root.TryGetPropertyValue(field, out var times)) continue;
                if (times is not JsonArray floors || floors.All(t => t is null) || floors.Any(t => t != null && !IsTime(t) &&
                    !(t is JsonArray { Count: 2 } pair && pair.All(IsTime))))
                    throw new InvalidDataException("Invalid floor checkpoint times.");
            }
            if (OptionalRows(root, "winged_boots_floors") is { } floorsUsed)
            {
                var previous = 0;
                foreach (var entry in floorsUsed)
                {
                    if (entry is not JsonValue value || !value.TryGetValue<int>(out var floor) || floor <= previous)
                        throw new InvalidDataException("Winged Boots floors must be positive and strictly increasing.");
                    previous = floor;
                }
            }
            for (var index = 0; index < offers.Count; index++) ValidateOffer(offers[index], index);
            if (OptionalRows(root, "event_menus") is { } menus)
                foreach (var menu in menus) ValidateEventMenu(menu);
            if (OptionalRows(root, "event_rejections") is { } rejections)
            {
                foreach (var row in rejections)
                    if (row is not JsonArray { Count: 6 } || row[0]!.GetValue<int>() < 0 || row[1]!.GetValue<long>() < 0 ||
                        !IsName(row[2]) || row[3] is not JsonValue value || !value.TryGetValue<bool>(out var passed) ||
                        row[5]!.GetValue<int>() < 0 || row[4] != null && (!passed || !IsName(row[4]) || row[5]!.GetValue<int>() == 0))
                        throw new InvalidDataException("Invalid event rejection.");
            }
            var steps = OptionalRows(root, "sequence_steps");
            if (steps != null)
            {
                foreach (var row in steps)
                {
                    if (row is not JsonArray { Count: 6 } || row[0]!.GetValue<int>() < 1 || !IsName(row[1]) ||
                        row[2]!.GetValue<long>() < 0 || row[3]!.GetValue<long>() < row[2]!.GetValue<long>() ||
                        !IsName(row[4]) || !IsName(row[5]))
                        throw new InvalidDataException("Invalid sequence step.");
                    RandomAddress.Parse(row[1]!.GetValue<string>());
                }
            }
            if (root.TryGetPropertyValue("potion_cards", out var batches))
            {
                if (batches is not JsonObject { Count: > 0 } cards || steps == null)
                    throw new InvalidDataException("Expected potion card batches.");
                foreach (var (key, batch) in cards)
                    if (!int.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index) ||
                        index >= steps.Count || (string?)steps[index]![4] != "use" ||
                        batch is not JsonArray { Count: > 0 and <= 3 } items || items.Any(c => !IsModel(c, "CARD.")) ||
                        items.Any(c => c!["chosen"] is { } chosen && !chosen.GetValue<bool>()) ||
                        items.Count(c => c!["chosen"] != null) > 1)
                        throw new InvalidDataException("Invalid potion card batch.");
            }
            if (OptionalRows(root, "potion_drops") is { } drops)
            {
                foreach (var row in drops)
                    if (row is not JsonArray { Count: 3 } check || !IsLocation(check[0]) || check[2] is not JsonValue result ||
                        !result.TryGetValue<bool>(out var dropped) || (check[1] == null ? !dropped : check[1]!.GetValue<long>() < 0))
                        throw new InvalidDataException("Invalid potion drop check.");
            }
            if (OptionalRows(root, "potion_belts") is { } belts)
            {
                if (belts[0] is not JsonArray { Count: 3 })
                    throw new InvalidDataException("Expected an initial potion belt.");
                var minimumFloor = 1;
                foreach (var row in belts)
                {
                    if (row is not JsonArray { Count: 2 or 3 } record || record[0]!.GetValue<int>() < minimumFloor ||
                        !IsCheckpointKind(record[1]) ||
                        (record.Count == 3 && (record[2] is not JsonArray slots || slots.Any(s => s != null && !IsName(s)))))
                        throw new InvalidDataException("Invalid potion belt checkpoint.");
                    minimumFloor = record[0]!.GetValue<int>();
                }
            }
            if (OptionalRows(root, "combat_hp_loss") is { } combats)
                foreach (var fight in combats) ValidateCombatHp(fight);
            if (OptionalRows(root, "trace_path") is { } path)
            {
                var ids = new HashSet<Guid>();
                foreach (var row in path)
                    if (row is not JsonArray { Count: 2 or 3 } cutoff || !Guid.TryParse(row[0]!.GetValue<string>(), out var id) ||
                        !ids.Add(id) || row[1]!.GetValue<long>() < 0 ||
                        cutoff.Count == 3 && (row[2]!.GetValue<long>() < 0 || row[2]!.GetValue<long>() > row[1]!.GetValue<long>()))
                        throw new InvalidDataException("Invalid trace cutoff.");
            }
            if (OptionalRows(root, "reload_locations") is { } reloads)
            {
                var locations = new HashSet<(int, string)>();
                foreach (var row in reloads)
                    if (row is not JsonArray { Count: 3 } || row[0]!.GetValue<int>() < 1 || row[2]!.GetValue<int>() < 1 ||
                        !IsCheckpointKind(row[1]) ||
                        !locations.Add((row[0]!.GetValue<int>(), row[1]!.GetValue<string>())))
                        throw new InvalidDataException("Invalid reload location.");
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException or FormatException)
        {
            throw new InvalidDataException("Invalid comparison records.", error);
        }
    }

    private static JsonArray? OptionalRows(JsonObject root, string field)
    {
        if (!root.TryGetPropertyValue(field, out var node)) return null;
        return node is JsonArray { Count: > 0 } rows ? rows : throw new InvalidDataException($"Expected nonempty {field} array.");
    }

    private static bool IsLocation(JsonNode? node) =>
        node is JsonArray { Count: 3 } at && at.All(v => v!.GetValue<int>() >= 0);

    private static void ValidateEventMenu(JsonNode? menu)
    {
        if (menu is not JsonObject page || !IsLocation(page["at"]) || page["options"] is not JsonArray { Count: > 0 } options ||
            options.Any(o => !IsName(o) && !(o is JsonArray { Count: 2 } pair && pair.All(IsName))) ||
            (page.ContainsKey("locked") && (page["locked"] is not JsonArray locked ||
                locked.Any(i => (uint)i!.GetValue<int>() >= options.Count))) ||
            (page.ContainsKey("history_key") && !IsName(page["history_key"])) ||
            (page.TryGetPropertyValue("chosen", out var chosen) && (uint)chosen!.GetValue<int>() >= options.Count))
            throw new InvalidDataException("Invalid event menu.");
    }

    private static void ValidateCombatHp(JsonNode? record)
    {
        if (record is not JsonObject fight || !IsLocation(fight["at"]) || fight["turns"] is not JsonArray turns ||
            fight.ContainsKey("initial_count") && fight["initial_count"]!.GetValue<int>() < 0)
            throw new InvalidDataException("Invalid combat HP location or turns.");
        if (fight.TryGetPropertyValue("hp_changes", out var changes) &&
            (changes is not JsonArray rows || rows.Count != turns.Count || rows.Any(row =>
                row is not JsonArray deltas || deltas.Any(delta => delta is not JsonValue v || !v.TryGetValue<int>(out var d) || d == 0))))
            throw new InvalidDataException("Invalid turn HP changes.");
        if (fight.TryGetPropertyValue("potion_uses", out var potions) &&
            (potions is not JsonArray ids || ids.Any(id => !IsName(id))))
            throw new InvalidDataException("Invalid combat potion uses.");
        foreach (var turn in turns)
            if (turn is not JsonArray { Count: 1 or 2 } sides || sides.Any(side => side is not JsonArray losses ||
                losses.Any(loss => loss is not JsonArray { Count: 2 } pair || pair[1]!.GetValue<long>() <= 0 ||
                    !(pair[0] == null || IsName(pair[0]) || pair[0] is JsonArray { Count: 2 } move && move.All(IsName)))))
                throw new InvalidDataException("Invalid turn HP losses.");
    }

    private static bool IsTime(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out _);
    private static bool IsCheckpointKind(JsonNode? node) => node?.GetValue<string>() is "entry" or "victory" or "ancient";
    private static bool IsName(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var name) && !string.IsNullOrEmpty(name);

    private static bool IsModel(JsonNode? node, string prefix) =>
        node is JsonObject model && model["id"]?.GetValue<string>() is { } id &&
        id.StartsWith(prefix, StringComparison.Ordinal) && id.Length > prefix.Length && id.IndexOf('.', prefix.Length) < 0;

    private static bool ValidItem(JsonObject item) => item.TryGetPropertyValue("value", out var value) &&
        item["type"]?.GetValue<string>() switch
        {
            "card" => IsModel(value, "CARD."),
            "removal" => value == null || IsModel(value, "CARD."),
            "relic" => IsModel(value, "RELIC."),
            "potion" => IsModel(value, "POTION."),
            "option" => value is JsonObject option && IsName(option["option_id"]) &&
                (option["relic"] == null || IsModel(option["relic"], "RELIC.")),
            "gold" => value is JsonValue gold && gold.TryGetValue<int>(out _),
            _ => false
        };

    private static void ValidateOffer(JsonNode? node, int index)
    {
        if (node is not JsonObject offer || offer["items"] is not JsonArray items || offer["actions"] is not JsonArray actions ||
            offer["kind"]?.GetValue<string>() is not ("reward" or "shop" or "shop_removal" or "fake_merchant" or "ancient" or "grant" or "transform" or "trade") ||
            offer["state"]?.GetValue<string>() is not ("unresolved" or "closed" or "rerolled") ||
            string.IsNullOrEmpty(offer["source"]?.GetValue<string>()) || string.IsNullOrEmpty(offer["address"]?.GetValue<string>()) ||
            !offer.ContainsKey("at"))
            throw new InvalidDataException("Invalid comparison offer.");
        if (offer["at"] is { } at && !IsLocation(at))
            throw new InvalidDataException("Invalid comparison location.");
        foreach (var item in items)
            if (item is not JsonObject value || !ValidItem(value))
                throw new InvalidDataException("Invalid comparison item.");
        bool ItemIndices(JsonNode? list) => list is JsonArray indices && indices.All(v => (uint)v!.GetValue<int>() < items.Count);
        if (offer.TryGetPropertyValue("bundles", out var bundles) && (bundles is not JsonArray groups || !groups.All(ItemIndices)))
            throw new InvalidDataException("Invalid comparison bundle.");
        foreach (var action in actions)
            if (action is not JsonObject || action["order"]!.GetValue<int>() < 0 || !ItemIndices(action["items"]) ||
                action["result"]?.GetValue<string>() is not ("success" or "skipped" or "failed" or "bought" or "combat_reward"))
                throw new InvalidDataException("Invalid comparison action.");
        if (offer["parent"] is { } parent && (parent["offer"]!.GetValue<int>() < 0 || parent["offer"]!.GetValue<int>() >= index))
            throw new InvalidDataException("Invalid comparison parent.");
    }
}
