using System.Text.Json.Nodes;
using System.Text.Json;

namespace Seedline;

// One immutable history snapshot. Its indexes can be reused with different partners and floors.
internal sealed class RunComparisonInventory(HistoryView view, string? fileName = null)
{
    internal RunComparisonInventory(JsonObject history, string? fileName = null) : this(new HistoryView(history), fileName) { }

    private readonly HistoryView run = view;
    internal sealed record Slot(int? A, int? B);
    internal sealed record CardSlot(int[] A, int[] B);
    private sealed record Item(int Index, string? Id, string Source, string? Entry, int Floor, int Position,
        JsonObject? Offer = null, AncientPick? Ancient = null);
    private sealed record AncientPick(int Act, string Id, int Floor, string? Event);
    private AncientPick[]? ancientPicks;
    private sealed record Acquisition(string Source, string? Entry, int Position, int Floor, int Order, bool Direct, JsonObject Offer);
    private readonly Dictionary<string, string?> addresses = new(StringComparer.Ordinal);
    private Dictionary<(string Type, string Key), List<Acquisition>>? acquisitions;
    private Side? final;
    private Dictionary<int, CheckpointInventory>? entries;
    private readonly Dictionary<CheckpointInventory, Side> checkpoints = new(ReferenceEqualityComparer.Instance);
    private readonly string? name = fileName;

    internal sealed record CardHistory(int? AcquisitionFloor, int[] UpgradeFloors);
    internal sealed record Copy(JsonNode Value, int? Lost = null, int? FinalIndex = null, string? EntryAddress = null);

    internal readonly record struct UpgradeStep(string? Source, IEnumerable<string> Targets, int Index, int GainedDaggers)
    {
        internal int EarlierHits(int copies)
        {
            // Every hit must be on the sole copy, even across different effects.
            // With several copies, one batch targets distinct cards. Only earlier
            // selections introduce ambiguity. The fifth Decipher is one batch.
            var available = copies + GainedDaggers;
            var prior = Source switch
            {
                "EVENT.TABLET_OF_TRUTH" => Math.Min(Index, 4),
                "EVENT.ENDLESS_CONVEYOR" => Index,
                // More hits than copies proves there were multiple selections,
                // even when combat and reward upgrades share a floor log.
                _ => available == 1 || Targets.Count(id => id == "CARD.DINGY_DAGGER") > available ? Index : 0
            };
            return Targets.Take(prior).Count(id => id == "CARD.DINGY_DAGGER");
        }
    }

    // Native upgrade and downgrade lists record IDs, not the resulting card.
    // Only Dingy Dagger can carry an earlier upgrade into the next one.
    internal static int ChangedLevel(string id, bool upgrade, CheckpointInventory? entry, int downgrades, UpgradeStep? step)
    {
        if (id == "CARD.DINGY_DAGGER" && entry != null)
        {
            var levels = entry.Deck.Where(c => (string?)c["id"] == id)
                .Select(c => (int?)c["current_upgrade_level"] ?? 0).Where(n => upgrade || n > 0).ToArray();
            if (levels.Distinct().ToArray() is [var level])
            {
                if (!upgrade) return level - 1;
                var priorUpgrades = step?.EarlierHits(levels.Length) ?? 0;
                if (priorUpgrades > 0 && (levels.Length != 1 || step?.GainedDaggers > 0)) return 1;
                // Reflections downgrades before choosing its upgrade targets.
                if (downgrades == 0) return level + priorUpgrades + 1;
                if (downgrades == levels.Length) return level;
            }
        }
        return upgrade ? 1 : 0;
    }

    internal sealed record Side(Copy[] Relics, Copy[] Cards, CardHistory[] Traces, bool Recorded)
    {
        internal int? RelicCount => Recorded ? Relics.Count(copy => copy.Lost == null) : null;
        internal int? DeckCount => Recorded ? Cards.Count(copy => copy.Lost == null) : null;
    }

    [Flags]
    internal enum CardDifference { None = 0, Copies = 1, Upgrade = 2, Enchantment = 4, Removed = 8 }

    internal sealed record InventoryColumn(Side Inventory, int[] Relics, int[][] Stacks, HashSet<Copy>? Unique,
        IReadOnlyDictionary<Copy, int>? Alternatives = null, CardDifference[]? Differences = null)
    {
        internal bool IsUnique(Copy copy) => Unique?.Contains(copy) == true;
        internal bool IsAlternate(Copy copy) => copy.Lost == null && Alternatives?.ContainsKey(copy) == true;

        // A stack can contain picks from several choices. Its counterpart need not have a mark.
        internal int[] ChoicePairs(params Copy[] copies) => Alternatives == null ? [] :
            copies.Where(Alternatives.ContainsKey).Select(c => Alternatives[c]).ToArray();

        internal InventoryColumn SelectStacks(int[] rows) => this with
        {
            Stacks = rows.Select(i => Stacks[i]).ToArray(),
            Differences = rows.Select(i => Differences![i]).ToArray()
        };
    }

    internal sealed record View(Side Left, Side? Right, Slot[] RelicSlots, CardSlot[] CardSlots, IReadOnlyDictionary<Copy, int>? Alternatives = null)
    {
        internal (InventoryColumn Left, InventoryColumn? Right) Columns(bool final, bool differencesOnly)
        {
            var filter = differencesOnly && Left.Recorded && Right is { Recorded: true };
            var left = Column(0, final, filter);
            var right = Right == null ? null : Column(1, final, filter);
            if (!filter || right == null) return (left, right);

            var columns = new[] { left, right };
            var relics = columns.SelectMany(c => c.Inventory.Relics.Where(c.IsUnique)).Select(Id).ToHashSet();
            var variants = DifferentCounts(Left, right.Inventory, c => c.Lost == null, ComparisonKey);
            var losses = DifferentCounts(Left, right.Inventory, c => c.Lost != null, Id);
            // A removal can be folded into a surviving stack of a different variant.
            // Keep the stack that shows it and its counterpart, not every stack of this ID.
            foreach (var column in columns)
            {
                var cards = column.Inventory.Cards;
                foreach (var stack in column.Stacks)
                    if (losses.Contains(Id(cards[stack[0]])) && stack.Any(i => cards[i].Lost != null))
                        variants.Add(ComparisonKey(cards[stack[0]]));
            }

            // Follow links only from the differing stacks, never from their partners.
            var primary = new HashSet<Copy>(ReferenceEqualityComparer.Instance);
            foreach (var column in columns)
            {
                primary.UnionWith(column.Inventory.Relics.Where(c => relics.Contains(Id(c))));
                var cards = column.Inventory.Cards;
                foreach (var stack in column.Stacks)
                    if (variants.Contains(ComparisonKey(cards[stack[0]])))
                        primary.UnionWith(stack.Select(i => cards[i]));
            }
            var pairs = Alternatives?.Where(p => primary.Contains(p.Key)).Select(p => p.Value).ToHashSet();
            bool Keep(Copy copy) => primary.Contains(copy) ||
                Alternatives != null && Alternatives.TryGetValue(copy, out var pair) && pairs!.Contains(pair);
            InventoryColumn Filter(InventoryColumn column)
            {
                var rows = Enumerable.Range(0, column.Stacks.Length)
                    .Where(row => column.Stacks[row].Any(i => Keep(column.Inventory.Cards[i]))).ToArray();
                return column.SelectStacks(rows) with
                {
                    Relics = column.Relics.Where(i => Keep(column.Inventory.Relics[i])).ToArray()
                };
            }
            return (Filter(left), Filter(right));
        }

        private static HashSet<TKey> DifferentCounts<TKey>(Side left, Side right, Func<Copy, bool> include, Func<Copy, TKey> key)
        {
            var a = left.Cards.Where(include).ToLookup(key);
            var b = right.Cards.Where(include).ToLookup(key);
            return a.Concat(b).Select(g => g.Key).Where(k => a[k].Count() != b[k].Count()).ToHashSet();
        }

        internal InventoryColumn Column(int side, bool final, bool compareEntry = false)
        {
            var inventory = side == 0 ? Left : Right!;
            var relics = RelicSlots.Select(s => side == 0 ? s.A : s.B).OfType<int>().ToArray();
            var stacks = CardSlots.Select(s => side == 0 ? s.A : s.B).Where(s => s.Length > 0).ToArray();
            if (Right == null || !final && !compareEntry) return new(inventory, relics, stacks, null);

            var other = side == 0 ? Right : Left;
            var held = other.Relics.Concat(other.Cards).Where(c => c.Lost == null).Select(Id).ToHashSet();
            var partners = other.Cards.ToLookup(Id);
            var unique = inventory.Relics.Where(c => c.Lost == null).Concat(inventory.Cards)
                .Where(c => c.Lost == null ? !held.Contains(Id(c)) : !partners.Contains(Id(c))).ToHashSet();
            // Resolve ties in comparison order, then move each stack with its marks.
            var differences = CompareCards(inventory.Cards, stacks, partners);
            var column = new InventoryColumn(inventory, relics, stacks, unique, Alternatives, differences);
            if (!final) return column;
            Copy First(int row) => inventory.Cards[stacks[row][0]];
            var order = Enumerable.Range(0, stacks.Length).GroupBy(i => Id(First(i)))
                .SelectMany(group => group.OrderBy(i => Enchantment(First(i)).Id != null)
                    .ThenBy(i => Level(First(i)) > 0)).ToArray();
            return column.SelectStacks(order);
        }

        internal View Swap() => new(Right!, Left, RelicSlots.Select(s => new Slot(s.B, s.A)).ToArray(),
            CardSlots.Select(s => new CardSlot(s.B, s.A)).ToArray(), Alternatives);
    }

    private static string Id(Copy c) => (string)c.Value["id"]!;
    private static int Level(Copy c) => (int?)c.Value["current_upgrade_level"] ?? 0;
    private static (string? Id, int Amount) Enchantment(Copy c) =>
        ((string?)c.Value["enchantment"]?["id"], (int?)c.Value["enchantment"]?["amount"] ?? 0);
    private static (string Id, int Level, (string? Id, int Amount) Enchantment) ComparisonKey(Copy c) =>
        (Id(c), Level(c), Enchantment(c));

    private static CardDifference[] CompareCards(Copy[] cards, int[][] stacks, ILookup<string, Copy> partners)
    {
        var result = new CardDifference[stacks.Length];
        foreach (var rows in Enumerable.Range(0, stacks.Length).GroupBy(i => Id(cards[stacks[i][0]])))
        {
            if (!partners.Contains(rows.Key)) continue;
            // Compare the whole card name, even when its variants occupy several rows.
            var copies = rows.SelectMany(row => stacks[row].Select(i => (Row: row, Card: cards[i]))).ToArray();
            var held = copies.Where(c => c.Card.Lost == null).ToArray();
            var opposite = partners[rows.Key].Where(c => c.Lost == null).ToList();
            if (copies.Length - held.Length > partners[rows.Key].Count(c => c.Lost != null))
                result[copies.First(c => c.Card.Lost != null).Row] |= CardDifference.Removed;
            if (held.Length == 0 || opposite.Count == 0) continue; // + and × already cover exclusive cards.

            // Cancel equal copies first so matching stacks don't claim another variant's difference.
            var unmatched = new List<(int Row, Copy Card)>();
            foreach (var pick in held)
            {
                var key = ComparisonKey(pick.Card);
                var match = opposite.FindIndex(c => ComparisonKey(c) == key);
                if (match >= 0) opposite.RemoveAt(match);
                else unmatched.Add(pick);
            }
            if (unmatched.Count > opposite.Count)
                result[unmatched.GroupBy(c => c.Row).MaxBy(g => g.Count())!.Key] |= CardDifference.Copies;

            var levels = opposite.Select(Level).OrderDescending().ToArray();
            int index = 0;
            foreach (var pick in unmatched.OrderByDescending(c => Level(c.Card)))
                if (Level(pick.Card) > levels.ElementAtOrDefault(index++))
                    result[pick.Row] |= CardDifference.Upgrade;

            foreach (var group in unmatched.GroupBy(c => Enchantment(c.Card)))
                if (group.Key.Id != null && group.Count() > opposite.Count(c => Enchantment(c) == group.Key))
                    result[group.First().Row] |= CardDifference.Enchantment;
        }
        return result;
    }

    internal static View Final(JsonObject a, JsonObject? b) =>
        new RunComparisonInventory(a).Final(b == null ? null : new(b));

    private Side FinalSide()
    {
        if (final != null) return final;
        return final = ReadSide(FinalCopies(run.History, "relics"), FinalCopies(run.History, "deck"), int.MaxValue);
    }

    // Preserve the former projection's property order only when all run identifiers tie.
    private string OrderKey()
    {
        if (run.Records == null || run.History.ContainsKey("seedline_comparison")) return run.History.ToJsonString();
        var fields = new OrderedDictionary<string, JsonNode?>(run.History);
        var modifiers = fields.IndexOf("modifiers");
        fields.Insert(modifiers < 0 ? fields.Count : modifiers, "seedline_comparison", run.Records);
        return JsonSerializer.Serialize(fields);
    }

    internal CheckpointInventory? Entry(int floor) =>
        (entries ??= CheckpointInventories.Entries(run.Records)).GetValueOrDefault(floor);

    internal View Final(RunComparisonInventory? other, RewardCorrespondence? rewards = null) =>
        Compare(FinalSide(), other, other?.FinalSide(), rewards, final: true);

    private View Compare(Side left, RunComparisonInventory? other, Side? right, RewardCorrespondence? rewards, bool final)
    {
        if (other == null || !left.Recorded || right is not { Recorded: true }) return InSavedOrder(left, right);
        // Resolve ambiguous matches in a stable run order, even when the selectors swap.
        int order = Nullable.Compare((long?)run.History["start_time"], (long?)other.run.History["start_time"]);
        if (order == 0) order = string.CompareOrdinal(name, other.name);
        if (order == 0) order = string.CompareOrdinal((string?)run.Records?["run_id"], (string?)other.run.Records?["run_id"]);
        if (order == 0 && run != other.run) order = string.CompareOrdinal(OrderKey(), other.OrderKey());
        bool reverse = order > 0;
        var (firstRun, secondRun, first, second) = reverse ? (other, this, right, left) : (this, other, left, right);
        var alternatives = new Dictionary<Copy, int>(ReferenceEqualityComparer.Instance);
        void PairChoices(Copy a, Copy b)
        {
            var pair = alternatives.Count;
            alternatives.Add(a, pair);
            alternatives.Add(b, pair);
        }

        var relicsA = firstRun.RelicItems(first.Relics, "A");
        var relicsB = secondRun.RelicItems(second.Relics, "B");
        // Decisions can correspond even when their order crosses another pair in the grid.
        var choicesB = secondRun.RelicChoices(relicsB).ToLookup(p => p.Prompt);
        foreach (var group in firstRun.RelicChoices(relicsA).GroupBy(p => p.Prompt))
            if (group.ToArray() is [var pick] && choicesB[group.Key].ToArray() is [var partner] && partner.Option != pick.Option)
                PairChoices(first.Relics[pick.Index], second.Relics[partner.Index]);
        var copies = PairCards(firstRun, secondRun, first.Cards, second.Cards,
            rewards ?? new(run.Records, other.run.Records), PairChoices);
        if (!final) return InSavedOrder(left, right) with { Alternatives = alternatives };
        var cards = AlignCards(first.Cards, second.Cards, copies);
        var view = new View(first, second, AlignRelics(relicsA, relicsB), cards, alternatives);
        return reverse ? view.Swap() : view;
    }

    internal static View AtEntry(JsonObject a, CheckpointInventory? entryA, JsonObject? b, CheckpointInventory? entryB)
        => new RunComparisonInventory(a).AtEntry(entryA, b == null ? null : new(b), entryB);

    internal View AtEntry(CheckpointInventory? entryA, RunComparisonInventory? other, CheckpointInventory? entryB,
        RewardCorrespondence? rewards = null) =>
        Compare(EntrySide(entryA), other, other?.EntrySide(entryB), rewards, final: false);

    private Side EntrySide(CheckpointInventory? entry)
    {
        if (entry == null) return new([], [], [], false);
        if (checkpoints.TryGetValue(entry, out var side)) return side;
        return checkpoints[entry] = ReadSide(entry.Relics.Select(r => new Copy(r)), entry.Deck.Select(c => new Copy(c)), entry.Floor);
    }

    private static View InSavedOrder(Side left, Side? right)
    {
        int a = left.Relics.Length, b = right?.Relics.Length ?? 0;
        var relics = Enumerable.Range(0, Math.Max(a, b)).Select(i => new Slot(i < a ? i : null, i < b ? i : null)).ToArray();
        return new(left, right, relics, EntryCardSlots(left.Cards, right?.Cards ?? []));
    }

    private static IEnumerable<Copy> FinalCopies(JsonObject run, string key) =>
        (run["players"]?[0]?[key] as JsonArray ?? []).Select((value, i) => new Copy(value!, FinalIndex: i));

    private static readonly JsonArray empty = [];

    private JsonObject? TradedRelic(JsonNode point, int floor, string id)
    {
        // The Trader records the exact payment. Ranwid records only its ID.
        if ((string?)point["rooms"]?[0]?["model_id"] == "EVENT.RELIC_TRADER")
        {
            var act = point.Parent!.AsArray();
            var offers = RunComparisonOffer.AtPoint(run.Records,
                act.Parent!.AsArray().IndexOf(act), act.IndexOf(point));
            foreach (var offer in offers.Where(o => (string?)o["kind"] == "trade"))
                foreach (var (i, _) in RunComparisonOffer.AcquiredItems(offer))
                    if (offer["items"]![i]!["original"] is JsonObject original && (string?)original["id"] == id)
                        return original;
        }
        return Entry(floor)?.UniqueActiveRelic(id);
    }

    private Side ReadSide(IEnumerable<Copy> heldRelics, IEnumerable<Copy> deck, int beforeFloor)
    {
        var relics = heldRelics.ToList();
        var cards = deck.ToList();
        var entryCards = beforeFloor == int.MaxValue ? null : Enumerable.Range(0, cards.Count)
            .ToLookup(i => ((int?)cards[i].Value["floor_added_to_deck"], Id(cards[i])));
        var relicFloors = new Dictionary<string, int>();
        var pickupOrder = new Dictionary<(int Floor, string Id), Queue<int>>();
        var initialLevels = new Dictionary<string, int>();
        var returns = new Dictionary<(string Address, int Floor), int?>();
        var upgrades = new List<(string Id, int Floor)>();
        int floor = 0;
        foreach (var point in run.History["map_point_history"]!.AsArray().SelectMany(act => act!.AsArray()))
        {
            if (++floor >= beforeFloor) break;
            var stats = point?["player_stats"]?[0];
            var position = 0;
            foreach (var choice in stats?["relic_choices"] as JsonArray ?? empty)
            {
                if ((bool?)choice?["was_picked"] != true) continue;
                var id = (string)choice["choice"]!;
                relicFloors[id] = floor;
                if (!pickupOrder.TryGetValue((floor, id), out var picks)) pickupOrder[(floor, id)] = picks = new();
                picks.Enqueue(position++);
            }
            foreach (var loss in stats?["relics_removed"] as JsonArray ?? empty)
            {
                var id = (string)loss!;
                var value = new JsonObject { ["id"] = id };
                if (relicFloors.Remove(id, out int acquired)) value["floor_added_to_deck"] = acquired;
                if (relicFloors.ContainsKey("RELIC.TOY_BOX") && TradedRelic(point!, floor, id)?["props"] is { } props)
                    value["props"] = props.DeepClone();
                relics.Add(new(value, floor));
            }
            var gained = stats?["cards_gained"] as JsonArray ?? empty;
            var removed = stats?["cards_removed"] as JsonArray ?? empty;
            bool hopper = removed.Count != 0 && gained.Count != 0 && HasHopper(point);
            var returned = hopper ? gained.ToList() : null;
            foreach (var card in removed)
            {
                var match = returned?.FindIndex(c => CardAddress(card) is { } address ? CardAddress(c) == address : JsonNode.DeepEquals(card, c)) ?? -1;
                if (match >= 0) returned!.RemoveAt(match);
                else cards.Add(new(card!, floor));
            }
            foreach (var transform in stats?["cards_transformed"] as JsonArray ?? empty)
                cards.Add(new(transform!["original_card"]!, floor));
            foreach (var id in stats?["upgraded_cards"] as JsonArray ?? empty)
                upgrades.Add(((string)id!, floor));
            foreach (var card in gained)
            {
                if (CardAddress(card) is not { } address) continue;
                // Checkpoints strip occurrence tags. Recover a pick only from a one-to-one
                // match to a native gain within this run, never by comparing floors across runs.
                if (entryCards != null && (string?)card!["id"] is { } id &&
                    entryCards[(floor, id)].ToArray() is [var index] && gained.Count(c => (string?)c?["id"] == id) == 1)
                    cards[index] = cards[index] with { EntryAddress = address };
                var stolen = hopper ? removed.FirstOrDefault(c => CardAddress(c) == address) : null;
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
        var traces = cards.Select(copy =>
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
        // Replacements inherit inventory slots, not pickup times. Starters have no recorded
        // pick and precede Neow's gifts on floor one. Preserve saved order for unresolved ties.
        (int Floor, int Position) Pickup(Copy relic)
        {
            var acquired = (int?)relic.Value["floor_added_to_deck"] ?? 0;
            var picks = pickupOrder.GetValueOrDefault((acquired, Id(relic)));
            return (acquired, picks != null && picks.TryDequeue(out var position) ? position : -1);
        }
        return new(relics.OrderBy(Pickup).ToArray(), cards.ToArray(), traces, true);
    }

    private static bool HasHopper(JsonNode? point) => (point?["rooms"] as JsonArray ?? empty).Any(room =>
        (room?["monster_ids"] as JsonArray ?? empty).Any(id => (string?)id == "MONSTER.THIEVING_HOPPER"));

    private static Slot[] PairCards(RunComparisonInventory a, RunComparisonInventory b, Copy[] cardsA, Copy[] cardsB,
        RewardCorrespondence rewards, Action<Copy, Copy> pairChoices)
    {
        var itemsA = a.Items(cardsA, "card", "A");
        var itemsB = b.Items(cardsB, "card", "B");
        var atomic = AlignItems(itemsA, itemsB);
        // Pair picks before stacking. A shared draw, grant or shop slot alone isn't a picker.
        foreach (var slot in atomic)
            if (slot is { A: int l, B: int r } && itemsA[l].Id != itemsB[r].Id &&
                itemsA[l].Offer is { } offer && itemsB[r].Offer is { } other &&
                (string?)offer["kind"] == "reward" && (string?)other["kind"] == "reward" &&
                (string?)offer["state"] != "unresolved" && (string?)other["state"] != "unresolved" &&
                rewards.CardOffer(offer)?.Other.Record == other)
                pairChoices(cardsA[l], cardsB[r]);
        return atomic;
    }

    private static CardSlot[] AlignCards(Copy[] cardsA, Copy[] cardsB, Slot[] atomic)
    {
        var left = CardGroups(cardsA, out var leftVariants, out var leftGroup);
        var right = CardGroups(cardsB, out var rightVariants, out var rightGroup);
        var overlaps = left.Select(_ => new Dictionary<int, int>()).ToArray();
        var leftPos = Enumerable.Repeat(int.MaxValue, left.Length).ToArray();
        var rightPos = Enumerable.Repeat(int.MaxValue, right.Length).ToArray();
        for (int i = 0; i < atomic.Length; i++)
        {
            var x = atomic[i].A is int ai ? leftGroup[ai] : -1;
            var y = atomic[i].B is int bi ? rightGroup[bi] : -1;
            if (x >= 0) leftPos[x] = Math.Min(leftPos[x], i);
            if (y >= 0) rightPos[y] = Math.Min(rightPos[y], i);
            if (x >= 0 && y >= 0) overlaps[x][y] = overlaps[x].GetValueOrDefault(y) + 1;
        }
        var choices = overlaps.Select((counts, x) => counts.Keys
            .OrderByDescending(y => leftVariants[x] == rightVariants[y])
            .ThenByDescending(y => counts[y]).ThenBy(y => right[y][0]).ToArray()).ToArray();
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
        var counterpart = Enumerable.Repeat(-1, left.Length).ToArray();
        for (int y = 0; y < partners.Length; y++)
            if (partners[y] >= 0) counterpart[partners[y]] = y;
        var slots = left.Select((group, x) =>
        {
            var y = counterpart[x];
            return (Slot: new CardSlot(group, y < 0 ? [] : right[y]), Position: y < 0 ? leftPos[x] : Math.Min(leftPos[x], rightPos[y]));
        }).Concat(Enumerable.Range(0, right.Length).Where(y => partners[y] < 0).Select(y => (Slot: new CardSlot([], right[y]), Position: rightPos[y])));
        return slots.OrderBy(pair => pair.Position).Select(pair => pair.Slot).ToArray();
    }

    internal static CardSlot[] EntryCardSlots(Copy[] left, Copy[] right)
    {
        var a = CardGroups(left, out _, out _);
        var b = CardGroups(right, out _, out _);
        return Enumerable.Range(0, Math.Max(a.Length, b.Length))
            .Select(i => new CardSlot(a.ElementAtOrDefault(i) ?? [], b.ElementAtOrDefault(i) ?? [])).ToArray();
    }

    private static int[][] CardGroups(Copy[] cards, out Variant[] variants, out int[] membership)
    {
        var byVariant = new Dictionary<Variant, int>();
        var surviving = new Dictionary<string, int>();
        var groups = new List<List<int>>();
        membership = new int[cards.Length];
        for (int index = 0; index < cards.Length; index++)
        {
            var copy = cards[index];
            var variant = CardVariant(copy.Value);
            if (!byVariant.TryGetValue(variant, out int group) && !(copy.Lost != null && surviving.TryGetValue(variant.Id, out group)))
            {
                byVariant.Add(variant, group = groups.Count);
                groups.Add([]);
            }
            membership[index] = group;
            groups[group].Add(index);
            if (copy.Lost == null) surviving.TryAdd(variant.Id, group);
        }
        variants = byVariant.Keys.ToArray();
        return groups.Select(g => g.ToArray()).ToArray();
    }

    private readonly record struct Variant(string Id, int? Upgrade, JsonObject? Extras)
    {
        public bool Equals(Variant other) => Id == other.Id && Upgrade == other.Upgrade && JsonNode.DeepEquals(Extras, other.Extras);
        public override int GetHashCode() => HashCode.Combine(Id, Upgrade);
    }

    private static Variant CardVariant(JsonNode card)
    {
        JsonObject? extras = null;
        foreach (var (key, value) in card.AsObject())
        {
            if (key is "id" or "current_upgrade_level" or "floor_added_to_deck") continue;
            if (key == "props" && value is JsonObject props)
            {
                JsonObject? saved = null;
                foreach (var (prop, entries) in props)
                {
                    if (entries is JsonArray { Count: 0 }) continue;
                    if (prop == "strings" && entries is JsonArray strings)
                    {
                        JsonArray? other = null;
                        foreach (var entry in strings)
                            if ((string?)entry?["name"] != "SeedlineOccurrence") (other ??= []).Add(entry?.DeepClone());
                        if (other != null) (saved ??= [])[prop] = other;
                    }
                    else (saved ??= [])[prop] = entries?.DeepClone();
                }
                if (saved != null) (extras ??= [])[key] = saved;
            }
            else (extras ??= [])[key] = value?.DeepClone();
        }
        return new((string)card["id"]!, (int?)card["current_upgrade_level"], extras);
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
        AlignItems(new RunComparisonInventory(a).Items(cardsA, "card", "A"), new RunComparisonInventory(b).Items(cardsB, "card", "B"));

    private static Slot[] AlignItems(Item[] left, Item[] right)
    {
        var groups = left.Select(i => (Item: i, Left: true)).Concat(right.Select(i => (Item: i, Left: false)))
            .GroupBy(row => row.Item.Source).OrderBy(g => g.Min(row => row.Item.Floor))
            .ThenBy(g => g.Min(row => row.Item.Index)).ThenBy(g => g.Key, StringComparer.Ordinal);
        var slots = new List<Slot>();
        foreach (var group in groups)
        {
            // A single occurrence in each run needs neither sorting nor multi-pick matching.
            if (group.Count() == 1)
            {
                var row = group.First();
                slots.Add(row.Left ? new(row.Item.Index, null) : new(null, row.Item.Index));
                continue;
            }
            if (group.Count() == 2 && group.First().Left && !group.Last().Left)
            {
                slots.Add(new(group.First().Item.Index, group.Last().Item.Index));
                continue;
            }
            var aa = group.Where(row => row.Left).Select(row => row.Item).OrderBy(i => i.Position).ToList();
            var bb = group.Where(row => !row.Left).Select(row => row.Item).OrderBy(i => i.Position).ToList();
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

    private AncientPick[] AncientPicks => ancientPicks ??= ReadAncientPicks().ToArray();

    internal int? HoverAncientAct(string id, int floor) =>
        AncientPicks.FirstOrDefault(p => p.Act > 0 && p.Id == id && p.Floor == floor)?.Act;

    private IEnumerable<AncientPick> ReadAncientPicks()
    {
        var acts = run.History["map_point_history"]!.AsArray();
        int floor = 0;
        for (int act = 0; act < acts.Count; act++)
        {
            var points = acts[act]!.AsArray();
            for (int i = 0; i < points.Count; i++)
            {
                floor++;
                if ((string?)points[i]?["map_point_type"] != "ancient") continue;
                var source = (string?)points[i]!["rooms"]?.AsArray().FirstOrDefault()?["model_id"];
                if (points[i]!["player_stats"]?[0]?["ancient_choice"] is JsonArray { Count: > 0 } native)
                {
                    if (native.Where(c => (bool?)c?["was_chosen"] == true).ToArray() is [var choice] &&
                        (string?)choice?["TextKey"] is { } key)
                        yield return new(act, "RELIC." + key, floor, source);
                    continue;
                }
                // The native menu is saved only after the pickup effect finishes.
                var picked = from offer in RunComparisonOffer.AtPoint(run.Records, act, i)
                             where (string?)offer["kind"] == "ancient"
                             from item in RunComparisonOffer.AcquiredItems(offer)
                             select (Id: (string?)offer["items"]![item.Position]!["value"]?["relic"]?["id"], Source: (string?)offer["source"]);
                if (picked.ToArray() is [(string id, var origin)]) yield return new(act, id, floor, source ?? origin);
            }
        }
    }

    private Item[] RelicItems(Copy[] saved, string side)
    {
        var items = Items(saved, "relic", side);
        foreach (var pick in AncientPicks)
            if (items.Where(i => i.Id == pick.Id && i.Floor == pick.Floor).ToArray() is [var chosen])
                items[chosen.Index] = chosen with { Ancient = pick };
        return items;
    }

    private IEnumerable<(string Prompt, string Option, int Index)> RelicChoices(Item[] relics)
    {
        foreach (var item in relics)
        {
            if (item.Ancient is { Event: { } ancient } pick)
            {
                yield return ($"ancient/{pick.Act}/{ancient}", pick.Id, item.Index);
                continue;
            }
            if (item.Offer is not { } offer || (string?)offer["state"] == "unresolved" ||
                (string?)offer["source"] is not { } source || !source.StartsWith("EVENT.", StringComparison.Ordinal)) continue;
            var kind = (string?)offer["kind"];
            if (kind == "trade" && item.Id != null)
            {
                yield return ((string)offer["address"]!, item.Id, item.Index);
                continue;
            }
            if (source == "EVENT.WELCOME_TO_WONGOS")
            {
                // The relic payout is a child grant. Compare the purchase, not the blind draw.
                var position = item.Position;
                if (kind == "grant" && offer["parent"] is { } parent && (int?)parent["item"] is int slot)
                {
                    offer = offer.Parent![(int)parent["offer"]!]!.AsObject();
                    position = slot;
                }
                if ((string?)offer["kind"] == "shop" && (string?)offer["state"] != "unresolved" &&
                    (string?)offer["items"]!.AsArray().ElementAtOrDefault(position)?["value"]?["option_id"] is { } option)
                    yield return ((string)offer["address"]!, option, item.Index);
                continue;
            }
            // Only a fixed event grant with a resolved choice can establish an alternative.
            if (kind != "grant" || item.Entry != null ||
                run.Records?["event_menus"] is not JsonArray menus) continue;
            var prompts = menus.OfType<JsonObject>().Where(m => JsonNode.DeepEquals(m["at"], offer["at"]) &&
                m["options"] is JsonArray { Count: > 1 }).ToArray();
            if (prompts is not [.., var page] || Pick(page) is not { } selected ||
                page["options"]!.AsArray().Count - (page["locked"]?.AsArray().Count ?? 0) <= 1) continue;
            if (prompts.Length == 1) yield return (item.Source, selected.ToJsonString(), item.Index);
            // Doll Room records the chosen relic on a second page after the opening choice.
            else if (source == "EVENT.DOLL_ROOM" && prompts.Length == 2 && Pick(prompts[0]) is { } branch &&
                selected is JsonValue && (string?)selected == item.Id)
                yield return ($"{item.Source}/{branch}", selected.ToJsonString(), item.Index);
        }

        static JsonNode? Pick(JsonObject page) => (int?)page["chosen"] is int index
            ? page["options"]!.AsArray().ElementAtOrDefault(index) : null;
    }

    private static Slot[] AlignRelics(Item[] left, Item[] right)
    {
        var slots = new List<Slot>();
        int i = 0, j = 0;
        // Merge only the gaps between fixed matches. Floor order must never change which relics pair.
        foreach (var (a, b) in RelicMatches(left, right).Append((left.Length, right.Length)))
        {
            while (i < a || j < b)
            {
                if (j == b || i < a && (right[j].Floor == 0 || left[i].Floor <= right[j].Floor))
                    slots.Add(new(i++, null));
                else slots.Add(new(null, j++));
            }
            if (a < left.Length) slots.Add(new(i++, j++));
        }
        return slots.ToArray();
    }

    private static IEnumerable<(int A, int B)> RelicMatches(Item[] left, Item[] right)
    {
        // Each tier outweighs all lower-tier matches combined. The Ancient picks occur in act
        // order, so matching them divides the remaining alignment into independent spans.
        var identityWeight = Math.Min(left.Length, right.Length) + 1;
        int Weight(Item x, Item y) =>
            x.Ancient != null && x.Ancient.Act == y.Ancient?.Act ? identityWeight * identityWeight :
            x.Id != null && x.Id == y.Id ? identityWeight : x.Source == y.Source ? 1 : 0;
        var scores = new int[left.Length + 1, right.Length + 1];
        for (var x = left.Length - 1; x >= 0; x--)
            for (var y = right.Length - 1; y >= 0; y--)
                scores[x, y] = Math.Max(Weight(left[x], right[y]) + scores[x + 1, y + 1],
                    Math.Max(scores[x + 1, y], scores[x, y + 1]));
        var i = 0; var j = 0;
        while (i < left.Length && j < right.Length)
        {
            var weight = Weight(left[i], right[j]);
            if (weight > 0 && scores[i, j] == weight + scores[i + 1, j + 1])
                yield return (i++, j++);
            else if (scores[i, j] == scores[i + 1, j]) i++;
            else j++;
        }
    }

    private Dictionary<(string Type, string Key), List<Acquisition>> IndexAcquisitions()
    {
        var index = new Dictionary<(string, string), List<Acquisition>>();
        if (run.Records?["offers"] is not JsonArray offers) return index;
        var starts = new List<int> { 0 };
        foreach (var act in run.History["map_point_history"]!.AsArray()) starts.Add(starts[^1] + act!.AsArray().Count);
        foreach (var offer in offers.OfType<JsonObject>())
        {
            if (RunComparisonOffer.IsReturnedCard(offer) || RunComparisonOffer.IsToothReturn(offer) ||
                offer["items"] is not JsonArray { Count: > 0 } entries) continue;
            foreach (var (i, order) in RunComparisonOffer.AcquiredItems(offer))
            {
                if (entries[i] is not JsonObject item) continue;
                var type = (string?)item["type"];
                var entry = (string?)item["entry"];
                var key = type switch
                {
                    "card" => entry,
                    "relic" => (string?)item["value"]?["id"],
                    "option" => (string?)item["value"]?["relic"]?["id"],
                    _ => null
                };
                if (key == null) continue;
                int floor = offer["at"] is JsonArray at ? starts[Math.Clamp((int)at[0]!, 0, starts.Count - 1)] + (int)at[1]! + 1 : 0;
                var source = (string)offer["address"]!;
                if ((string?)offer["kind"] is "shop" or "fake_merchant" or "trade")
                    source = new JsonArray(source, (int?)item["slot"] ?? i).ToJsonString();
                var bucket = (type == "card" ? "card" : "relic", key);
                if (!index.TryGetValue(bucket, out var list)) index[bucket] = list = [];
                list.Add(new(source, entry, i, floor, order, type != "option", offer));
            }
        }
        return index;
    }

    private Item[] Items(Copy[] saved, string type, string side)
    {
        acquisitions ??= IndexAcquisitions();
        var used = new HashSet<Acquisition>(ReferenceEqualityComparer.Instance);
        return saved.Select((copy, index) =>
        {
            var value = copy.Value;
            var entry = type == "card" ? CardAddress(value) ?? copy.EntryAddress : null;
            var floor = value?["floor_added_to_deck"]?.GetValue<int>() ?? 0;
            var id = value?["id"]?.GetValue<string>();
            // Only the acquisition's source, not its floor, can establish an offer match.
            if ((type == "card" ? entry : id) is string key && acquisitions.TryGetValue((type, key), out var candidates))
            {
                Acquisition? acquired = null;
                foreach (var candidate in candidates)
                {
                    if (used.Contains(candidate) || type != "card" && candidate.Floor != floor && !(candidate.Floor == 0 && floor <= 1)) continue;
                    if (acquired == null || (candidate.Direct, candidate.Order).CompareTo((acquired.Direct, acquired.Order)) > 0)
                        acquired = candidate;
                }
                if (acquired != null)
                {
                    used.Add(acquired);
                    return new Item(index, id, acquired.Source, acquired.Entry, floor, acquired.Position, acquired.Offer);
                }
            }
            var fallback = entry ?? new JsonArray("unrecorded", side, index).ToJsonString();
            return new Item(index, id, fallback, entry, floor, index);
        }).ToArray();
    }

    private string? CardAddress(JsonNode? card)
    {
        if (card?["props"]?["strings"] is not JsonArray strings) return null;
        foreach (var prop in strings)
        {
            if ((string?)prop?["name"] != "SeedlineOccurrence") continue;
            if ((string?)prop["value"] is not string json) return null;
            if (addresses.TryGetValue(json, out var address)) return address;
            return addresses[json] = OccurrenceAddress(json);
        }
        return null;
    }

    internal static string? OccurrenceAddress(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("Address", out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        }
        catch (JsonException) { }
        return null;
    }
}
