using System.Text.Json.Nodes;

namespace Seedline;

internal static class RunComparisonInventory
{
    internal sealed record Slot(int? A, int? B);
    internal sealed record CardSlot(int[] A, int[] B);
    private sealed record Item(int Index, string? Id, string Source, string? Entry, int Floor, int Position);
    private sealed record Acquisition(JsonObject Offer, JsonObject Item, int Position, int Floor, int Order);

    internal sealed record CardHistory(int? AcquisitionFloor, int[] UpgradeFloors);
    internal sealed record Copy(JsonNode Value, int? Lost = null);

    internal sealed record Side(Copy[] Relics, Copy[] Cards, CardHistory[] Traces, bool Recorded)
    {
        internal int? RelicCount => Recorded ? Relics.Count(copy => copy.Lost == null) : null;
        internal int? DeckCount => Recorded ? Cards.Count(copy => copy.Lost == null) : null;
    }

    internal sealed record View(Side Left, Side? Right, Slot[] RelicSlots, CardSlot[] CardSlots);

    internal static View Final(JsonObject a, JsonObject? b)
    {
        static Side Read(JsonObject run)
        {
            var cards = FinalCopies(run, "deck").Concat(CardLosses(run, int.MaxValue)).ToArray();
            return new(WithLostRelics(run, FinalCopies(run, "relics"), int.MaxValue), cards, DeckHistory(run, cards), true);
        }
        var left = Read(a);
        if (b == null) return InSavedOrder(left, null);
        var right = Read(b);
        // Resolve ambiguous matches in a stable run order, even when the selectors swap.
        bool reverse = string.CompareOrdinal(a.ToJsonString(), b.ToJsonString()) > 0;
        var (firstRun, secondRun, first, second) = reverse ? (b, a, right, left) : (a, b, left, right);
        var relics = AlignRelics(Items(firstRun, first.Relics, "relic", "A"), Items(secondRun, second.Relics, "relic", "B"));
        var cards = AlignCards(firstRun, secondRun, first.Cards, second.Cards);
        return reverse ? new(left, right, relics.Select(s => new Slot(s.B, s.A)).ToArray(),
            cards.Select(s => new CardSlot(s.B, s.A)).ToArray()) : new(left, right, relics, cards);
    }

    internal static View AtEntry(JsonObject a, CheckpointInventory? entryA, JsonObject? b, CheckpointInventory? entryB)
    {
        static Side Read(JsonObject run, CheckpointInventory? entry)
        {
            if (entry == null) return new([], [], [], false);
            var cards = entry.Deck.Select(c => new Copy(c)).Concat(CardLosses(run, entry.Floor)).ToArray();
            var relics = WithLostRelics(run, entry.Relics.Select(r => new Copy(r)), entry.Floor);
            return new(relics, cards, DeckHistory(run, cards, entry.Floor), true);
        }
        return InSavedOrder(Read(a, entryA), b == null ? null : Read(b, entryB));
    }

    private static View InSavedOrder(Side left, Side? right)
    {
        int a = left.Relics.Length, b = right?.Relics.Length ?? 0;
        var relics = Enumerable.Range(0, Math.Max(a, b)).Select(i => new Slot(i < a ? i : null, i < b ? i : null)).ToArray();
        return new(left, right, relics, EntryCardSlots(left.Cards, right?.Cards ?? []));
    }

    private static IEnumerable<Copy> FinalCopies(JsonObject run, string key) =>
        (run["players"]?[0]?[key] as JsonArray ?? []).Select(value => new Copy(value!));

    private static Copy[] WithLostRelics(JsonObject history, IEnumerable<Copy> held, int beforeFloor)
    {
        var copies = held.ToList();
        var relicFloors = new Dictionary<string, int>();
        int floor = 0;
        foreach (var point in history["map_point_history"]!.AsArray().SelectMany(act => act!.AsArray()))
        {
            if (++floor >= beforeFloor) break;
            var stats = point?["player_stats"]?[0];
            foreach (var choice in stats?["relic_choices"] as JsonArray ?? [])
                if ((bool?)choice?["was_picked"] == true) relicFloors[(string)choice["choice"]!] = floor;
            foreach (var loss in stats?["relics_removed"] as JsonArray ?? [])
            {
                var id = (string)loss!;
                var value = new JsonObject { ["id"] = id };
                if (relicFloors.Remove(id, out int acquired)) value["floor_added_to_deck"] = acquired;
                var index = copies.FindIndex(c => (int?)c.Value["floor_added_to_deck"] > acquired);
                copies.Insert(index < 0 ? copies.Count : index, new(value, floor));
            }
        }
        return copies.ToArray();
    }

    private static IEnumerable<Copy> CardLosses(JsonObject history, int beforeFloor)
    {
        int floor = 0;
        foreach (var point in history["map_point_history"]!.AsArray().SelectMany(act => act!.AsArray()))
        {
            if (++floor >= beforeFloor) yield break;
            var stats = point?["player_stats"]?[0];
            var returned = HasHopper(point) ? (stats?["cards_gained"] as JsonArray ?? []).ToList() : [];
            foreach (var card in stats?["cards_removed"] as JsonArray ?? [])
            {
                var match = returned.FindIndex(c => CardAddress(card) is { } address ? CardAddress(c) == address : JsonNode.DeepEquals(card, c));
                if (match >= 0) returned.RemoveAt(match);
                else yield return new(card!, floor);
            }
            foreach (var transform in stats?["cards_transformed"] as JsonArray ?? [])
                yield return new(transform!["original_card"]!, floor);
        }
    }

    private static bool HasHopper(JsonNode? point) => (point?["rooms"] as JsonArray ?? []).Any(room =>
        (room?["monster_ids"] as JsonArray ?? []).Any(id => (string?)id == "MONSTER.THIEVING_HOPPER"));

    private static CardHistory[] DeckHistory(JsonObject history, Copy[] copies, int beforeFloor = int.MaxValue)
    {
        var initialLevels = new Dictionary<string, int>();
        var returns = new Dictionary<(string Address, int Floor), int?>();
        var upgrades = new List<(string Id, int Floor)>();
        int floor = 0;
        foreach (var point in history["map_point_history"]!.AsArray().SelectMany(act => act!.AsArray()))
        {
            if (++floor >= beforeFloor) break;
            var stats = point?["player_stats"]?[0];
            foreach (var id in stats?["upgraded_cards"] as JsonArray ?? [])
                upgrades.Add(((string)id!, floor));
            bool hopper = HasHopper(point);
            foreach (var card in stats?["cards_gained"] as JsonArray ?? [])
            {
                if (CardAddress(card) is not { } address) continue;
                var stolen = hopper ? (stats?["cards_removed"] as JsonArray ?? []).FirstOrDefault(c => CardAddress(c) == address) : null;
                if (stolen == null)
                    initialLevels[address] = (int?)card!["current_upgrade_level"] ?? 0;
                else
                {
                    // The final deck records the return floor. The theft snapshot still has the previous one.
                    int? previous = (int?)stolen["floor_added_to_deck"];
                    returns[(address, floor)] = previous is int f && returns.TryGetValue((address, f), out var origin) ? origin : previous;
                }
            }
        }
        var byId = upgrades.ToLookup(u => u.Id, u => u.Floor);
        return copies.Select(copy =>
        {
            var card = copy.Value;
            int? acquired = (int?)card!["floor_added_to_deck"];
            int initialLevel = 0;
            if (CardAddress(card) is { } address)
            {
                if (acquired is int f && returns.TryGetValue((address, f), out var origin)) acquired = origin;
                initialLevel = initialLevels.GetValueOrDefault(address);
            }
            var upgraded = ((int?)card["current_upgrade_level"] ?? 0) > initialLevel;
            return new CardHistory(acquired, upgraded ? byId[(string)card["id"]!].Where(f => f >= (acquired ?? 0) && f <= (copy.Lost ?? int.MaxValue)).ToArray() : []);
        }).ToArray();
    }

    private static CardSlot[] AlignCards(JsonObject a, JsonObject b, Copy[] cardsA, Copy[] cardsB)
    {
        var atomic = MatchCardCopies(a, b, cardsA, cardsB);
        var left = CardGroups(cardsA); var right = CardGroups(cardsB);
        int Shared(int x, int y) => atomic.Count(s => s.A is { } ai && s.B is { } bi && left[x].Contains(ai) && right[y].Contains(bi));
        var choices = left.Select((group, x) => Enumerable.Range(0, right.Length).Where(y => Shared(x, y) > 0)
            .OrderByDescending(y => CardVariant(cardsA[group[0]].Value) == CardVariant(cardsB[right[y][0]].Value))
            .ThenByDescending(y => Shared(x, y)).ThenBy(y => right[y][0]).ToArray()).ToArray();
        var partners = Enumerable.Repeat(-1, right.Length).ToArray();
        bool Match(int x, HashSet<int> seen)
        {
            // Prefer a free counterpart before rearranging an earlier match.
            foreach (var y in choices[x].OrderBy(y => partners[y] >= 0))
            {
                if (!seen.Add(y)) continue;
                if (partners[y] >= 0 && !Match(partners[y], seen)) continue;
                partners[y] = x; return true;
            }
            return false;
        }
        foreach (var x in Enumerable.Range(0, left.Length).OrderBy(x => choices[x].Length)) Match(x, []);
        var slots = left.Select((group, x) =>
        {
            var y = Array.IndexOf(partners, x);
            return new CardSlot(group, y < 0 ? [] : right[y]);
        }).Concat(right.Where((_, y) => partners[y] < 0).Select(group => new CardSlot([], group)));
        int Position(CardSlot slot) => Array.FindIndex(atomic, s => s.A is { } ai && slot.A.Contains(ai) || s.B is { } bi && slot.B.Contains(bi));
        return slots.OrderBy(Position).ToArray();
    }

    internal static CardSlot[] EntryCardSlots(Copy[] left, Copy[] right)
    {
        var a = CardGroups(left);
        var b = CardGroups(right);
        return Enumerable.Range(0, Math.Max(a.Length, b.Length))
            .Select(i => new CardSlot(a.ElementAtOrDefault(i) ?? [], b.ElementAtOrDefault(i) ?? [])).ToArray();
    }

    private static int[][] CardGroups(Copy[] cards)
    {
        var groups = new Dictionary<string, List<int>>();
        var surviving = new Dictionary<string, List<int>>();
        foreach (var (copy, index) in cards.Select((c, i) => (c, i)))
        {
            var variant = CardVariant(copy.Value);
            var id = (string)copy.Value["id"]!;
            if (!groups.TryGetValue(variant, out var group) && !(copy.Lost != null && surviving.TryGetValue(id, out group)))
                groups.Add(variant, group = []);
            group.Add(index);
            if (copy.Lost == null) surviving.TryAdd(id, group);
        }
        return groups.Values.Select(g => g.ToArray()).ToArray();
    }

    private static string CardVariant(JsonNode? card)
    {
        var value = (JsonObject)card!.DeepClone();
        RemoveCardProvenance(value);
        return value.ToJsonString();
    }

    internal static void RemoveCardProvenance(JsonObject value)
    {
        value.Remove("floor_added_to_deck");
        if (value["props"] is JsonObject props)
        {
            if (props["strings"] is JsonArray strings)
                foreach (var item in strings.Where(p => p?["name"]?.GetValue<string>() == "SeedlineOccurrence").ToArray()) strings.Remove(item);
            foreach (var key in props.Where(p => p.Value is JsonArray { Count: 0 }).Select(p => p.Key).ToArray()) props.Remove(key);
            if (props.Count == 0) value.Remove("props");
        }
    }

    internal static Slot[] MatchCardCopies(JsonObject a, JsonObject b, Copy[] cardsA, Copy[] cardsB) =>
        AlignItems(Items(a, cardsA, "card", "A"), Items(b, cardsB, "card", "B"));

    private static Slot[] AlignItems(Item[] left, Item[] right)
    {
        var groups = left.Concat(right).GroupBy(i => i.Source)
            .OrderBy(g => g.Min(i => i.Floor)).ThenBy(g => g.Min(i => i.Index)).ThenBy(g => g.Key, StringComparer.Ordinal);
        var slots = new List<Slot>();
        foreach (var group in groups)
        {
            var aa = left.Where(i => i.Source == group.Key).OrderBy(i => i.Position).ToList();
            var bb = right.Where(i => i.Source == group.Key).OrderBy(i => i.Position).ToList();
            // Multi-pick rewards retain exact entry matches before pairing different choices.
            var pairs = new List<(Item? A, Item? B)>();
            foreach (var item in aa.ToArray())
            {
                var match = bb.FirstOrDefault(i => item.Entry != null && i.Entry == item.Entry);
                if (match == null) continue;
                pairs.Add((item, match)); aa.Remove(item); bb.Remove(match);
            }
            for (var i = 0; i < Math.Max(aa.Count, bb.Count); i++)
                pairs.Add((aa.ElementAtOrDefault(i), bb.ElementAtOrDefault(i)));
            var ordered = pairs.OrderBy(p => Math.Min(p.A?.Position ?? int.MaxValue, p.B?.Position ?? int.MaxValue))
                .ThenBy(p => Math.Max(p.A?.Position ?? -1, p.B?.Position ?? -1));
            foreach (var pair in ordered) slots.Add(new(pair.A?.Index, pair.B?.Index));
        }
        return slots.ToArray();
    }

    private static Slot[] AlignRelics(Item[] left, Item[] right)
    {
        // One more identical relic outweighs any number of address-only matches.
        var identityWeight = Math.Min(left.Length, right.Length) + 1;
        int Weight(Item x, Item y) => x.Id != null && x.Id == y.Id ? identityWeight : x.Source == y.Source ? 1 : 0;
        var scores = new int[left.Length + 1, right.Length + 1];
        for (var x = left.Length - 1; x >= 0; x--)
            for (var y = right.Length - 1; y >= 0; y--)
                scores[x, y] = Math.Max(Weight(left[x], right[y]) + scores[x + 1, y + 1],
                    Math.Max(scores[x + 1, y], scores[x, y + 1]));
        var slots = new List<Slot>();
        var i = 0; var j = 0;
        while (i < left.Length || j < right.Length)
        {
            var weight = i < left.Length && j < right.Length ? Weight(left[i], right[j]) : 0;
            if (weight > 0 && scores[i, j] == weight + scores[i + 1, j + 1])
                slots.Add(new(i++, j++));
            else if (i < left.Length && scores[i, j] == scores[i + 1, j])
                slots.Add(new(i++, null));
            else slots.Add(new(null, j++));
        }
        return slots.ToArray();
    }

    private static Item[] Items(JsonObject history, Copy[] saved, string type, string side)
    {
        var offers = history["seedline_comparison"]?["offers"] as JsonArray ?? [];
        var acquisitions = new List<Acquisition>();
        foreach (var offer in offers.OfType<JsonObject>())
        {
            if (RunComparisonOffer.IsReturnedCard(offer)) continue;
            var entries = offer["items"] as JsonArray ?? [];
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] is not JsonObject item) continue;
                if (RunComparisonOffer.ForItem(offer, i).AcquisitionOrder is not { } order) continue;
                if (item["type"]?.GetValue<string>() != type && !(type == "relic" && item["type"]?.GetValue<string>() == "option" && item["value"]?["relic"] != null)) continue;
                var at = offer["at"] as JsonArray;
                var floor = at == null ? 0 : (history["map_point_history"] as JsonArray ?? []).Take(at[0]!.GetValue<int>())
                    .OfType<JsonArray>().Sum(a => a.Count) + at[1]!.GetValue<int>() + 1;
                acquisitions.Add(new(offer, item, i, floor, order));
            }
        }
        var used = new HashSet<Acquisition>();
        return saved.Select((copy, index) =>
        {
            var value = copy.Value;
            var entry = type == "card" ? CardAddress(value) : null;
            var floor = value?["floor_added_to_deck"]?.GetValue<int>() ?? 0;
            var id = value?["id"]?.GetValue<string>();
            // Floors disambiguate acquisition records within this run, never correspondence between runs.
            var candidates = acquisitions.Where(a => !used.Contains(a) && (type == "card"
                ? entry != null && a.Item["entry"]?.GetValue<string>() == entry
                : (a.Item["value"]?["relic"] ?? a.Item["value"])?["id"]?.GetValue<string>() == id && (a.Floor == floor || a.Floor == 0 && floor <= 1)));
            var acquired = candidates.OrderByDescending(a => a.Item["type"]?.GetValue<string>() == type)
                .ThenByDescending(a => a.Order).FirstOrDefault();
            if (acquired != null)
            {
                used.Add(acquired);
                var source = acquired.Offer["address"]!.GetValue<string>();
                if (acquired.Offer["kind"]?.GetValue<string>() is "shop" or "fake_merchant" or "trade")
                    source = new JsonArray(source, acquired.Item["slot"]?.GetValue<int>() ?? acquired.Position).ToJsonString();
                return new Item(index, id, source, acquired.Item["entry"]?.GetValue<string>(), floor, acquired.Position);
            }
            var fallback = entry ?? new JsonArray("unrecorded", side, index).ToJsonString();
            return new Item(index, id, fallback, entry, floor, index);
        }).ToArray();
    }

    private static string? CardAddress(JsonNode? card)
    {
        var json = (card?["props"]?["strings"] as JsonArray)?.FirstOrDefault(p => p?["name"]?.GetValue<string>() == "SeedlineOccurrence")?["value"]?.GetValue<string>();
        if (json == null) return null;
        try { return JsonNode.Parse(json)?["Address"]?.GetValue<string>(); }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
