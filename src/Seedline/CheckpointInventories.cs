using System.Text.Json.Nodes;

namespace Seedline;

// The shared item values are read-only display data. Positions, including duplicate copies, remain distinct.
internal sealed record CheckpointInventory(int Floor, string Kind, JsonObject[] Deck, JsonObject[] Relics)
{
    // Melted wax relics remain in the inventory but no longer participate in hooks or trades.
    internal IEnumerable<JsonObject> ActiveRelics => Relics.Where(r =>
        (r["props"]?["bools"] as JsonArray)?.Any(p => (string?)p?["name"] == "IsMelted" && (bool?)p?["value"] == true) != true);

    internal JsonObject? UniqueActiveRelic(string id) =>
        ActiveRelics.Where(r => (string?)r["id"] == id).ToArray() is [var relic] ? relic : null;
}

internal sealed class CheckpointInventories
{
    private readonly JsonArray states;
    private readonly JsonArray rows;
    private readonly Dictionary<string, List<int>> byId = new(StringComparer.Ordinal);
    private int[] deck = [];
    private int[] relics = [];

    private static JsonObject Table(JsonObject comparison) =>
        (comparison["inventories"] ??= new JsonObject { ["states"] = new JsonArray(), ["rows"] = new JsonArray() }).AsObject();

    internal CheckpointInventories(JsonObject comparison)
    {
        var table = Table(comparison);
        states = table["states"]!.AsArray();
        rows = table["rows"]!.AsArray();
        for (var i = 0; i < states.Count; i++) Variants((string)states[i]!["id"]!).Add(i);
        if (rows.Count > 0)
        {
            var last = Decode(table).Last();
            deck = last.Deck;
            relics = last.Relics;
        }
    }

    private List<int> Variants(string id)
    {
        if (!byId.TryGetValue(id, out var variants)) byId.Add(id, variants = []);
        return variants;
    }

    private int Intern(JsonObject item)
    {
        var variants = Variants((string)item["id"]!);
        foreach (var index in variants)
            if (JsonNode.DeepEquals(states[index], item)) return index;
        variants.Add(states.Count);
        states.Add(item);
        return states.Count - 1;
    }

    // Items are fresh JSON projections of the checkpoint DTOs, never the playable save objects.
    internal void Record(int floor, string kind, IEnumerable<JsonObject> cards, IEnumerable<JsonObject> items, JsonObject snapshot)
    {
        var firstNewState = states.Count;
        var first = rows.Count == 0;
        var nextDeck = cards.Select(Intern).ToArray();
        var nextRelics = items.Select(Intern).ToArray();
        var cardEdit = Edit(deck, nextDeck, first);
        var relicEdit = Edit(relics, nextRelics, first);
        var row = new JsonArray(floor, kind);
        if (cardEdit != null || relicEdit != null) row.Add(cardEdit);
        if (relicEdit != null) row.Add(relicEdit);
        rows.Add(row);
        deck = nextDeck;
        relics = nextRelics;

        // ToSave already froze the preceding timeline. Append only this observation to its independent copy.
        var frozen = Table(snapshot);
        for (var i = firstNewState; i < states.Count; i++) frozen["states"]!.AsArray().Add(states[i]!.DeepClone());
        frozen["rows"]!.AsArray().Add(row.DeepClone());
    }

    private static JsonArray? Edit(int[] before, int[] after, bool first)
    {
        var start = 0;
        var common = Math.Min(before.Length, after.Length);
        while (start < common && before[start] == after[start]) start++;
        if (!first && start == before.Length && start == after.Length) return null;
        var suffix = 0;
        while (suffix < common - start && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        var edit = new JsonArray(start, before.Length - start - suffix);
        for (var i = start; i < after.Length - suffix; i++) edit.Add(after[i]);
        return edit;
    }

    private sealed record Row(int Floor, string Kind, int[] Deck, int[] Relics);

    private static int Number(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : throw new InvalidDataException("Invalid inventory index.");

    private static bool IsCardState(JsonNode? state)
    {
        if (state is JsonObject item && item["id"] is JsonValue id && id.TryGetValue<string>(out var name))
        {
            if (name.StartsWith("CARD.", StringComparison.Ordinal) && name.Length > 5) return true;
            if (name.StartsWith("RELIC.", StringComparison.Ordinal) && name.Length > 6) return false;
        }
        throw new InvalidDataException("Invalid checkpoint inventory state.");
    }

    private static int[] Apply(int[] before, JsonNode? node, bool[] cardStates, bool deck)
    {
        if (node == null) return before;
        if (node is not JsonArray { Count: >= 2 } edit) throw new InvalidDataException("Invalid inventory edit.");
        var start = Number(edit[0]);
        var remove = Number(edit[1]);
        if (start > before.Length || remove > before.Length - start) throw new InvalidDataException("Inventory edit outside list.");
        var result = new int[before.Length - remove + edit.Count - 2];
        Array.Copy(before, result, start);
        for (var i = 2; i < edit.Count; i++)
        {
            var index = Number(edit[i]);
            if (index >= cardStates.Length || cardStates[index] != deck)
                throw new InvalidDataException("Invalid inventory item reference.");
            result[start + i - 2] = index;
        }
        Array.Copy(before, start + remove, result, start + edit.Count - 2, before.Length - start - remove);
        return result;
    }

    private static IEnumerable<Row> Decode(JsonNode? table)
    {
        if (table is not JsonObject record || record["states"] is not JsonArray states || record["rows"] is not JsonArray { Count: > 0 } rows)
            throw new InvalidDataException("Expected checkpoint inventories.");
        var cardStates = states.Select(IsCardState).ToArray();
        int[] deck = [], relics = [];
        var previousFloor = 0;
        foreach (var node in rows)
        {
            if (node is not JsonArray { Count: >= 2 and <= 4 } row) throw new InvalidDataException("Invalid inventory checkpoint.");
            var floor = Number(row[0]);
            if (floor < Math.Max(1, previousFloor) || row[1] is not JsonValue label || !label.TryGetValue<string>(out var kind) ||
                kind is not ("entry" or "ancient" or "victory") ||
                (row.Count > 2 && row[^1] == null) ||
                (previousFloor == 0 && (row.Count != 4 || row[2] == null || row[3] == null)))
                throw new InvalidDataException("Invalid inventory checkpoint.");
            deck = Apply(deck, row.Count > 2 ? row[2] : null, cardStates, deck: true);
            relics = Apply(relics, row.Count > 3 ? row[3] : null, cardStates, deck: false);
            yield return new(floor, kind, deck, relics);
            previousFloor = floor;
        }
    }

    internal static void Validate(JsonNode? table)
    {
        foreach (var _ in Decode(table)) { }
    }

    internal static Dictionary<int, CheckpointInventory> Entries(JsonObject? comparison) =>
        ReadHistory(comparison).Where(row => row.Kind == "entry").GroupBy(row => row.Floor).ToDictionary(g => g.Key, g => g.Last());

    // Histories are read independently of the strict playable-checkpoint loader.
    internal static CheckpointInventory[] ReadHistory(JsonObject? comparison)
    {
        if (comparison?["inventories"] is not { } table) return [];
        if (table is JsonObject record && record["states"] is JsonArray models && !models.All(ComparisonEvidence.ReadableModel)) return [];
        try
        {
            return Decode(table).Select(row =>
            {
                var states = table["states"]!.AsArray();
                return new CheckpointInventory(row.Floor, row.Kind, row.Deck.Select(i => states[i]!.AsObject()).ToArray(),
                    row.Relics.Select(i => states[i]!.AsObject()).ToArray());
            }).ToArray();
        }
        catch (InvalidDataException) { return []; }
    }
}
