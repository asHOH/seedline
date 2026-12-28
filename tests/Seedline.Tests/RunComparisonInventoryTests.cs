using System.Diagnostics;
using System.Text.Json.Nodes;
using Xunit;
using Difference = Seedline.RunComparisonInventory.CardDifference;

namespace Seedline.Tests;

public class RunComparisonInventoryTests(ITestOutputHelper output)
{
    private static JsonObject History(string type, params JsonObject[] items) => new()
    {
        ["players"] = new JsonArray(new JsonObject { [type == "card" ? "deck" : "relics"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()) }),
        ["map_point_history"] = new JsonArray(new JsonArray()),
        ["seedline_comparison"] = new JsonObject { ["offers"] = new JsonArray() }
    };

    private static HistoryView Split(JsonObject history)
    {
        var records = history["seedline_comparison"]!.AsObject();
        history.Remove("seedline_comparison");
        return new(history, records);
    }

    private static JsonObject Card(string entry, string id = "CARD.STRIKE", int floor = 2) => new()
    {
        ["id"] = id,
        ["floor_added_to_deck"] = floor,
        ["props"] = new JsonObject
        {
            ["strings"] = new JsonArray(new JsonObject
            { ["name"] = "SeedlineOccurrence", ["value"] = new JsonObject { ["Address"] = entry }.ToJsonString() })
        }
    };

    private static void Offer(JsonObject h, string address, string kind, string type, params (string Entry, string Id, int Slot)[] items)
    {
        h["seedline_comparison"]!["offers"]!.AsArray().Add(new JsonObject
        {
            ["address"] = address,
            ["kind"] = kind,
            ["at"] = new JsonArray(0, 1, 0),
            ["items"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject
            { ["type"] = type, ["entry"] = i.Entry, ["slot"] = i.Slot, ["value"] = new JsonObject { ["id"] = i.Id } }).ToArray()),
            ["actions"] = new JsonArray(new JsonObject
            {
                ["order"] = 1,
                ["result"] = "success",
                ["items"] = new JsonArray(items.Select((_, i) => (JsonNode)JsonValue.Create(i)!).ToArray())
            })
        });
    }

    private static RunComparisonInventory.Slot[] MatchCardCopies(JsonObject a, JsonObject b) =>
        RunComparisonInventory.MatchCardCopies(a, b, RunComparisonInventory.Final(a, null).Left.Cards,
            RunComparisonInventory.Final(b, null).Left.Cards);

    [Fact]
    public void ToothKeepsTheReturnedCopyAlignedWithItsOriginalReward()
    {
        JsonObject Upgraded(int floor)
        {
            var card = Card("picked", "CARD.ANGER", floor);
            card["current_upgrade_level"] = 1;
            return card;
        }
        var tooth = History("card", Card("other", "CARD.ANGER"), Upgraded(4));
        var smith = History("card", Upgraded(2));
        foreach (var run in new[] { tooth, smith })
            Offer(run, "group", "reward", "card", ("picked", "CARD.ANGER", 0));
        tooth["map_point_history"]![0] = JsonNode.Parse("""[{}, {}, {"player_stats":[{}]}, {}]""");
        tooth["map_point_history"]![0]![2]!["player_stats"]![0]!["cards_removed"] = new JsonArray(Card("picked", "CARD.ANGER"));
        Offer(tooth, "picked", "grant", "card", ("picked", "CARD.ANGER", 0));
        var grant = tooth["seedline_comparison"]!["offers"]![1]!;
        grant["source"] = "RELIC.PAELS_TOOTH";
        grant["at"]![1] = 3;
        grant["actions"]![0]!["order"] = 2;
        var pair = Assert.Single(RunComparisonInventory.Final(tooth, smith).CardSlots, slot => slot.B.Length > 0);
        Assert.Equal([1], pair.A);
    }

    [Fact]
    public void MeasureFreshFinalOnStandardPair()
    {
        var runs = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "comparison-histories"), "*.run")
            .Order().Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        var left = new RunComparisonInventory(runs[0]);
        var right = new RunComparisonInventory(runs[1]);
        Measure("Fresh Final, materialized standard pair", () => RunComparisonInventory.Final(runs[0], runs[1]));
        Measure("New alignment, prepared run indexes", () => left.Final(right));

        void Measure(string name, Func<RunComparisonInventory.View> build)
        {
            // Neither path uses the screen's pair-view cache.
            for (int i = 0; i < 12; i++) build();
            var samples = new double[51];
            for (int i = 0; i < samples.Length; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var view = build();
                samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.NotEmpty(view.CardSlots);
            }
            Array.Sort(samples);
            output.WriteLine($"{name}: median {samples[25]:F3} ms, p95 {samples[48]:F3} ms");
        }
    }

    [Fact]
    public void LostRelicAppearsAfterTheTradeWithoutChangingTheHeldCount()
    {
        var h = History("relic");
        var points = h["map_point_history"]![0]!.AsArray();
        void Floor(JsonObject stats) => points.Add(new JsonObject { ["player_stats"] = new JsonArray(stats) });
        Floor(new JsonObject { ["relic_choices"] = new JsonArray(new JsonObject { ["choice"] = "RELIC.BOWLER_HAT", ["was_picked"] = true }) });
        Floor(new JsonObject { ["relics_removed"] = new JsonArray("RELIC.BOWLER_HAT") });
        JsonObject Held(string id, int floor) => new() { ["id"] = id, ["floor_added_to_deck"] = floor };
        var trade = new CheckpointInventory(2, "entry", [], [Held("RELIC.BOWLER_HAT", 1)]);
        var after = new CheckpointInventory(3, "entry", [], [Held("RELIC.LANTERN", 2)]);
        var view = RunComparisonInventory.AtEntry(h, trade, h, after);
        Assert.Null(Assert.Single(view.Left.Relics).Lost);
        Assert.Equal(1, view.Right!.RelicCount);
        var lost = view.Right.Relics[0];
        Assert.Equal("RELIC.BOWLER_HAT", (string?)lost.Value["id"]);
        Assert.Equal(1, (int?)lost.Value["floor_added_to_deck"]);
        Assert.Equal(2, lost.Lost);
        Assert.Null(view.Right.Relics[1].Lost);
        Assert.Null(view.RelicSlots[1].A);
    }

    [Fact]
    public void ReplacementsJoinThePickupSequenceWithoutMovingEarlierRelics()
    {
        var run = History("relic", Relic("RELIC.INFUSED_CORE", 4), Relic("RELIC.ARCANE_SCROLL", 1),
            Relic("RELIC.SWORD_OF_JADE", 5), Relic("RELIC.SHURIKEN", 3), Relic("RELIC.TOUCH_OF_OROBAS", 4),
            Relic("RELIC.JOSS_PAPER", 5));
        void Floor(string? loss, params string[] gains)
        {
            var stats = new JsonObject
            {
                ["relic_choices"] = new JsonArray(gains.Select(id => (JsonNode)new JsonObject
                    { ["choice"] = "RELIC." + id, ["was_picked"] = true }).ToArray())
            };
            if (loss != null) stats["relics_removed"] = new JsonArray("RELIC." + loss);
            run["map_point_history"]![0]!.AsArray().Add(new JsonObject { ["player_stats"] = new JsonArray(stats) });
        }
        Floor(null, "ARCANE_SCROLL");
        Floor(null, "SWORD_OF_STONE");
        Floor(null, "SHURIKEN");
        Floor("CRACKED_CORE", "TOUCH_OF_OROBAS", "INFUSED_CORE");
        Floor("SWORD_OF_STONE", "SWORD_OF_JADE", "JOSS_PAPER");

        var held = run["players"]![0]!["relics"]!.AsArray().OfType<JsonObject>().ToArray();
        var before = new CheckpointInventory(4, "entry", [],
            [Relic("RELIC.CRACKED_CORE", 1), held[1], Relic("RELIC.SWORD_OF_STONE", 2), held[3]]);
        var after = new CheckpointInventory(6, "entry", [], held);
        var inventory = new RunComparisonInventory(run);
        var entries = inventory.AtEntry(before, inventory, after);
        var final = inventory.Final(null).Left;
        string[] order = ["CRACKED_CORE", "ARCANE_SCROLL", "SWORD_OF_STONE", "SHURIKEN",
            "TOUCH_OF_OROBAS", "INFUSED_CORE", "SWORD_OF_JADE", "JOSS_PAPER"];
        static string[] Ids(RunComparisonInventory.Side side) =>
            side.Relics.Select(c => ((string)c.Value["id"]!)[6..]).ToArray();
        Assert.Equal(order[..4], Ids(entries.Left));
        Assert.Equal(4, entries.Left.RelicCount);
        foreach (var side in new[] { entries.Right!, final })
        {
            Assert.Equal(order, Ids(side));
            Assert.Equal(new int?[] { 4, null, 5, null, null, null, null, null }, side.Relics.Select(c => c.Lost));
            Assert.Equal(6, side.RelicCount);
        }
        Assert.Equal(new int?[] { null, 1, null, 3, 4, 0, 2, 5 }, final.Relics.Select(c => c.FinalIndex));
    }

    [Fact]
    public void TradedWaxRelicKeepsItsPickupFloorAndPreTradeState()
    {
        var run = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ordinals", "1797426572.run")))!.AsObject();
        var view = Split(run);
        var records = view.Records!;
        var inventory = new RunComparisonInventory(view);
        var mask = inventory.Entry(43)!.UniqueActiveRelic("RELIC.RED_MASK")!;
        foreach (var side in new[] { inventory.Final(null).Left, inventory.AtEntry(inventory.Entry(44), null, null).Left })
        {
            var lost = Assert.Single(side.Relics, r => r.Lost == 43);
            var index = Array.IndexOf(side.Relics, lost);
            Assert.Equal("RELIC.VAJRA", (string?)side.Relics[index - 1].Value["id"]);
            Assert.Equal("RELIC.CENTENNIAL_PUZZLE", (string?)side.Relics[index + 1].Value["id"]);
            Assert.Equal(18, (int?)lost.Value["floor_added_to_deck"]);
            Assert.True(JsonNode.DeepEquals(mask["props"], lost.Value["props"]));
        }

        records.Remove("inventories");
        JsonNode LostMask() => Assert.Single(new RunComparisonInventory(view).Final(null).Left.Relics, r => r.Lost == 43).Value;
        Assert.Null(LostMask()["props"]);
        run["map_point_history"]![2]![9]!["rooms"]![0]!["model_id"] = "EVENT.RELIC_TRADER";
        var trade = JsonNode.Parse("""
            {"kind":"trade","source":"EVENT.RELIC_TRADER","at":[2,9,0],
             "items":[{"original":{"id":"RELIC.RED_MASK"}},{}],"actions":[{"items":[1],"order":1,"result":"success"}]}
            """)!;
        trade["items"]![1]!["original"] = mask.DeepClone();
        records["offers"]!.AsArray().Add(trade);
        Assert.True(JsonNode.DeepEquals(mask["props"], LostMask()["props"]));
    }

    [Fact]
    public void EntryDeckFoldsEqualCopiesInFirstSeenOrderButKeepsSavedVariants()
    {
        var upgraded = Card("upgraded");
        upgraded["current_upgrade_level"] = 1;
        var progressing = Card("progressing");
        progressing["props"]!["ints"] = new JsonArray(new JsonObject { ["name"] = "Progress", ["value"] = 2 });
        var slots = RunComparisonInventory.EntryCardSlots(
            [new(Card("a")), new(Card("bash", "CARD.BASH")), new(Card("b", floor: 5)), new(upgraded), new(progressing)], [new(Card("c")), new(Card("d"))]);
        Assert.Equal(4, slots.Length);
        Assert.Equal(new[] { 0, 2 }, slots[0].A);
        Assert.Equal(new[] { 0, 1 }, slots[0].B);
        Assert.Equal(new[] { 1, 3, 4 }, slots.Skip(1).Select(s => Assert.Single(s.A)));
        Assert.All(slots.Skip(1), s => Assert.Empty(s.B));
    }

    [Fact]
    public void FilteredEntriesKeepSavedOrderAndBothSidesOfAnUpgrade()
    {
        var upgraded = Card("upgraded");
        upgraded["current_upgrade_level"] = 1;
        var a = new CheckpointInventory(3, "entry", [upgraded, Card("bash", "CARD.BASH"), Card("plain")],
            [Relic("RELIC.PEAR"), Relic("RELIC.ANCHOR"), Relic("RELIC.RED_MASK"), Relic("RELIC.LANTERN")]);
        var b = new CheckpointInventory(3, "entry", [Card("bash", "CARD.BASH"), Card("one"), Card("two")],
            [Relic("RELIC.PEAR"), Relic("RELIC.RED_MASK")]);
        var view = RunComparisonInventory.AtEntry(History("card"), a, History("card"), b);
        var (left, right) = view.Columns(final: false, differencesOnly: true);
        Assert.Equal([1, 3], left.Relics);
        Assert.Empty(right!.Relics);
        Assert.Equal(4, left.Inventory.RelicCount);
        Assert.Equal(3, left.Inventory.DeckCount);
        Assert.Equal([0, 2], left.Stacks.Select(s => Assert.Single(s)));
        Assert.Equal([Difference.Upgrade, Difference.None], left.Differences);
        Assert.Equal([1, 2], Assert.Single(right.Stacks));
        Assert.Equal(Difference.None, Assert.Single(right.Differences!));

        var (full, _) = view.Columns(final: false, differencesOnly: false);
        Assert.Equal([0, 1, 2], full.Stacks.Select(s => Assert.Single(s)));
        Assert.Null(full.Differences);
        Assert.False(full.IsUnique(full.Inventory.Relics[1]));
    }

    [Fact]
    public void FilteringHidesMatchingEntriesButKeepsKnownItemsWhenTheOtherEntryIsMissing()
    {
        var entry = new CheckpointInventory(3, "entry", [Card("a")], [Relic("RELIC.PEAR")]);
        var history = History("card");
        var match = RunComparisonInventory.AtEntry(history, entry, history, entry).Columns(false, true);
        Assert.Empty(match.Left.Stacks);
        Assert.Empty(match.Left.Relics);
        Assert.Empty(match.Right!.Stacks);
        Assert.Empty(match.Right.Relics);

        var missing = RunComparisonInventory.AtEntry(history, null, history, entry).Columns(false, true);
        Assert.Null(missing.Left.Inventory.DeckCount);
        Assert.Equal([0], Assert.Single(missing.Right!.Stacks));
        Assert.Equal([0], missing.Right.Relics);
        Assert.Null(missing.Right.Differences);
        Assert.False(missing.Right.IsUnique(missing.Right.Inventory.Relics[0]));

        var solo = RunComparisonInventory.Final(History("card", Card("a")), null).Columns(true, true);
        Assert.Equal([0], Assert.Single(solo.Left.Stacks));
        Assert.Null(solo.Left.Differences);
        Assert.Null(solo.Right);
    }

    [Fact]
    public void EqualStartTimesUseFileIdentityAndSwapTheSameSlots()
    {
        JsonObject Run(string first, string second) => History("relic",
            new JsonObject { ["id"] = first }, new JsonObject { ["id"] = second });
        var a = new RunComparisonInventory(Run("RELIC.A", "RELIC.B"), "alias.run");
        var b = new RunComparisonInventory(Run("RELIC.B", "RELIC.A"), "original.run");
        var forward = a.Final(b);
        var reverse = b.Final(a);
        Assert.Equal(forward.RelicSlots.Select(s => (s.A, s.B)), reverse.RelicSlots.Select(s => (s.B, s.A)));
        Assert.Equal(forward.RelicSlots, a.Final(b).RelicSlots);
    }

    [Theory]
    [InlineData(1, 2, 2, 1)] // Run ID wins over the earlier field in the serialized records.
    [InlineData(1, 1, 1, 2)] // With the same ID, records win over modifier listing order.
    public void SameTimeAndFilenameOrderByRunIdThenRecordsThenModifiers(int idA, int idB, int elapsedA, int elapsedB)
    {
        RunComparisonInventory Run(int id, int elapsed, string first, string second)
        {
            var history = History("card", new JsonObject { ["id"] = "CARD.BASH" });
            history["start_time"] = 42L;
            var view = Split(history);
            view.Records!["elapsed_ms"] = elapsed;
            view.Records["run_id"] = $"00000000-0000-0000-0000-{id:D12}";
            history["modifiers"] = new JsonArray(new JsonObject { ["id"] = first }, new JsonObject { ["id"] = second });
            return new(view, "same.run");
        }

        // With no acquisition evidence the copies occupy separate slots in stable run order.
        var forward = Run(idA, elapsedA, "Z", "A").Final(Run(idB, elapsedB, "A", "Z"));
        var reverse = Run(idB, elapsedB, "A", "Z").Final(Run(idA, elapsedA, "Z", "A"));
        Assert.Equal(2, forward.CardSlots.Length);
        Assert.Equal(2, reverse.CardSlots.Length);
        Assert.Single(forward.CardSlots[0].A);
        Assert.Single(reverse.CardSlots[0].B);
    }

    [Fact]
    public void FinalIndexRefersOnlyToHeldCopiesInTheOriginalSavedOrder()
    {
        var run = History("relic", new JsonObject { ["id"] = "RELIC.LATE", ["floor_added_to_deck"] = 4 });
        run["map_point_history"]![0]!.AsArray().Add(new JsonObject
        {
            ["player_stats"] = new JsonArray(new JsonObject { ["relics_removed"] = new JsonArray("RELIC.LOST") })
        });
        var final = RunComparisonInventory.Final(run, null).Left;
        Assert.Equal(new int?[] { null, 0 }, final.Relics.Select(copy => copy.FinalIndex));
        var entry = new CheckpointInventory(1, "entry", [Card("kept")], []);
        Assert.Null(Assert.Single(RunComparisonInventory.AtEntry(run, entry, null, null).Left.Cards).FinalIndex);
    }

    [Fact]
    public void TransformedAndRemovedCopiesTraceLossWithoutSplittingTheSurvivingStack()
    {
        var h = History("card", Card("kept"));
        var upgraded = Card("transformed");
        upgraded["current_upgrade_level"] = 1;
        var points = h["map_point_history"]![0]!.AsArray();
        points.Add(new JsonObject());
        points.Add(new JsonObject());
        points.Add(new JsonObject
        {
            ["player_stats"] = new JsonArray(new JsonObject
            {
                ["cards_transformed"] = new JsonArray(new JsonObject { ["original_card"] = upgraded }),
                ["cards_removed"] = new JsonArray(Card("removed"), Card("gone", "CARD.BASH"))
            })
        });
        var copies = RunComparisonInventory.Final(h, null).Left.Cards;
        Assert.Equal(new int?[] { null, 3, 3, 3 }, copies.Select(c => c.Lost));
        Assert.Equal(2, (int?)copies[3].Value["floor_added_to_deck"]);
        var slots = RunComparisonInventory.Final(h, (JsonObject)h.DeepClone()).CardSlots;
        Assert.Contains(slots, s => s.A.SequenceEqual(new[] { 0, 1, 3 }));
        Assert.Contains(slots, s => s.A.SequenceEqual(new[] { 2 }));
        CheckpointInventory Enter(int floor) => new(floor, "entry", [Card("kept")], []);
        var missing = RunComparisonInventory.AtEntry(h, null, h, Enter(3));
        Assert.Null(missing.Left.DeckCount);
        Assert.Null(missing.Left.RelicCount);
        Assert.Empty(missing.Left.Cards);
        Assert.Empty(missing.Left.Traces);
        Assert.Equal(0, missing.Right!.RelicCount);
        Assert.Null(Assert.Single(missing.Right.Cards).Lost);
        var afterLoss = RunComparisonInventory.AtEntry(h, Enter(4), null, null);
        Assert.Null(afterLoss.Right);
        Assert.Equal(1, afterLoss.Left.DeckCount);
        Assert.Equal(copies.Select(c => c.Lost), afterLoss.Left.Cards.Select(c => c.Lost));
        var entrySlots = afterLoss.CardSlots;
        Assert.Contains(entrySlots, s => s.A.SequenceEqual(new[] { 0, 1, 3 }));
        Assert.Contains(entrySlots, s => s.A.SequenceEqual(new[] { 2 }));
    }

    [Fact]
    public void FinalColumnsKeepVariantsAdjacentAndMarkOnlyNewCardIdentities()
    {
        var upgraded = Card("c");
        upgraded["current_upgrade_level"] = 1;
        var a = History("card", Card("a"), Card("b", "CARD.BASH"), upgraded, Card("d"));
        var b = History("card", Card("a"));
        var view = RunComparisonInventory.Final(a, b);
        var left = view.Column(0, true);
        Assert.Equal(new[] { new[] { 0, 3 }, new[] { 2 }, new[] { 1 } }, left.Stacks);
        Assert.Equal([false, true, false, false], left.Inventory.Cards.Select(left.IsUnique));
        Assert.Equal([0], Assert.Single(view.Column(1, true).Stacks));
        Assert.False(RunComparisonInventory.Final(a, null).Column(0, true).IsUnique(view.Left.Cards[1]));
    }

    private static JsonObject Variant(string entry, bool upgraded, string? enchantment = null, int amount = 1)
    {
        var card = Card(entry);
        if (upgraded) card["current_upgrade_level"] = 1;
        if (enchantment != null) card["enchantment"] = new JsonObject { ["id"] = enchantment, ["amount"] = amount };
        return card;
    }

    [Fact]
    public void PairedFinalOrdersVariantsWithoutMovingMarksToAnotherCopy()
    {
        var a = History("card", Variant("a", true, "ENCHANTMENT.SHARP"), Card("b", "CARD.BASH"),
            Variant("c", false, "ENCHANTMENT.GLAM"), Variant("d", true), Variant("e", false, "ENCHANTMENT.SHARP"),
            Card("f"), Card("g"));
        var view = RunComparisonInventory.Final(a, History("card", Card("f")));
        var column = view.Column(0, true);
        Assert.Equal(new[] { new[] { 5, 6 }, new[] { 3 }, new[] { 2 }, new[] { 4 }, new[] { 0 }, new[] { 1 } }, column.Stacks);
        Assert.Equal([Difference.None, Difference.Upgrade, Difference.Enchantment, Difference.None,
            Difference.Copies | Difference.Upgrade | Difference.Enchantment, Difference.None], column.Differences);
        var swapped = view.Swap().Column(1, true);
        Assert.Equal(column.Stacks, swapped.Stacks);
        Assert.Equal(column.Differences, swapped.Differences);
        var solo = RunComparisonInventory.Final(a, null).Column(0, true);
        Assert.Equal([0, 1, 2, 3, 4, 5], solo.Stacks.Select(s => s[0]));
    }

    [Fact]
    public void FilteringHidesEqualVariantsButKeepsBothUnequalStacksInSavedOrFinalOrder()
    {
        JsonObject[] a = [Variant("a", true), Variant("b", true, "ENCHANTMENT.SHARP"), Card("c"), Card("d")];
        JsonObject[] b = [Variant("e", true), Card("f"), Variant("g", true, "ENCHANTMENT.SHARP", 2)];
        var entry = RunComparisonInventory.AtEntry(History("card"), new(3, "entry", a, []),
            History("card"), new(3, "entry", b, []));
        var (left, right) = entry.Columns(final: false, differencesOnly: true);
        Assert.Equal(new[] { new[] { 1 }, new[] { 2, 3 } }, left.Stacks);
        Assert.Equal([1, 2], right!.Stacks.Select(Assert.Single));
        Assert.Equal([Difference.Copies | Difference.Enchantment, Difference.None], left.Differences);
        Assert.Equal([Difference.None, Difference.Enchantment], right.Differences);

        var final = RunComparisonInventory.Final(History("card", a), History("card", b));
        var filtered = final.Columns(final: true, differencesOnly: true);
        Assert.Equal(left.Stacks.Reverse(), filtered.Left.Stacks);
        Assert.Equal(right.Stacks, filtered.Right!.Stacks);
        Assert.Equal(filtered.Left.Stacks, final.Swap().Columns(true, true).Right!.Stacks);
        Assert.Equal(3, final.Columns(true, false).Left.Stacks.Length);
    }

    [Fact]
    public void FilteringDetectsAnEnchantmentOnADifferentUpgradeEvenWhenTotalsMatch()
    {
        var a = History("card", Card("a"), Variant("b", true, "ENCHANTMENT.SHARP"), Variant("c", false, "ENCHANTMENT.GLAM"));
        var b = History("card", Variant("d", true), Variant("e", false, "ENCHANTMENT.SHARP"), Variant("f", false, "ENCHANTMENT.GLAM"));
        var (left, right) = RunComparisonInventory.Final(a, b).Columns(true, true);
        Assert.Equal([0, 1], left.Stacks.Select(Assert.Single));
        Assert.Equal([0, 1], right!.Stacks.Select(Assert.Single));
    }

    [Fact]
    public void FilteringKeepsTheStackShowingAFoldedLossAndItsCounterpart()
    {
        var a = History("card", Variant("a", true), Variant("b", false, "ENCHANTMENT.GLAM"));
        var b = History("card", Variant("c", true), Variant("d", false, "ENCHANTMENT.GLAM"));
        a["map_point_history"]![0]!.AsArray().Add(new JsonObject
        {
            ["player_stats"] = new JsonArray(new JsonObject { ["cards_removed"] = new JsonArray(Card("gone")) })
        });
        var (left, right) = RunComparisonInventory.Final(a, b).Columns(true, true);
        Assert.Equal([0, 2], Assert.Single(left.Stacks));
        Assert.Equal(Difference.Removed, Assert.Single(left.Differences!));
        Assert.Equal([0], Assert.Single(right!.Stacks));
    }

    [Fact]
    public void FinalComparesHeldTotalsAcrossVariantsAndShowsLossesSeparately()
    {
        var a = History("card", Card("a"), Card("b"), Card("c"), Card("d"));
        var upgraded = Card("g");
        upgraded["current_upgrade_level"] = 1;
        var b = History("card", Card("e"), Card("f"), upgraded);
        b["map_point_history"]![0]!.AsArray().Add(new JsonObject
        {
            ["player_stats"] = new JsonArray(new JsonObject
            {
                ["cards_removed"] = new JsonArray(Card("h"), Card("i", "CARD.BASH"))
            })
        });
        var view = RunComparisonInventory.Final(a, b);
        Assert.Equal(Difference.Copies, Assert.Single(view.Column(0, true).Differences!));
        var right = view.Column(1, true);
        Difference Row(int copy) => right.Differences![Array.FindIndex(right.Stacks, stack => stack.Contains(copy))];
        Assert.Equal(Difference.Removed, Row(0));
        Assert.Equal(Difference.Upgrade, Row(2));
        Assert.Equal(Difference.None, Row(4));
        Assert.True(right.IsUnique(right.Inventory.Cards[4]));
        Assert.False(view.Column(1, false).IsUnique(right.Inventory.Cards[4]));
        Assert.Equal(right.Differences, view.Swap().Column(0, true).Differences);
        Assert.Null(view.Column(1, false).Differences);
        Assert.Null(RunComparisonInventory.Final(a, null).Column(0, true).Differences);
    }

    [Fact]
    public void FinalOnlyComparesLossesForCardsThatAppearedInBothDecks()
    {
        static JsonObject Deck(bool kept, int removed)
        {
            var history = kept ? History("card", Card("kept")) : History("card");
            history["map_point_history"]![0]!.AsArray().Add(new JsonObject
            {
                ["player_stats"] = new JsonArray(new JsonObject
                {
                    ["cards_removed"] = new JsonArray(Enumerable.Range(0, removed).Select(i => Card($"lost{i}")).ToArray())
                })
            });
            return history;
        }

        var bothLost = RunComparisonInventory.Final(Deck(false, 2), Deck(false, 1));
        var more = bothLost.Column(0, true);
        var less = bothLost.Column(1, true);
        Assert.DoesNotContain(more.Inventory.Cards, more.IsUnique);
        Assert.DoesNotContain(less.Inventory.Cards, less.IsUnique);
        Assert.Equal(Difference.Removed, Assert.Single(more.Differences!));
        Assert.Equal(Difference.None, Assert.Single(less.Differences!));

        var oneKept = RunComparisonInventory.Final(Deck(true, 0), Deck(false, 1));
        Assert.True(oneKept.Column(0, true).IsUnique(oneKept.Left.Cards[0]));
        var removed = oneKept.Column(1, true);
        Assert.False(removed.IsUnique(removed.Inventory.Cards[0]));
        Assert.Equal(Difference.Removed, Assert.Single(removed.Differences!));

        var exclusive = RunComparisonInventory.Final(Deck(true, 1), Deck(false, 0)).Column(0, true);
        Assert.True(exclusive.IsUnique(exclusive.Inventory.Cards[0]));
        Assert.Equal(Difference.None, Assert.Single(exclusive.Differences!));
    }

    [Fact]
    public void ExtraCopiesMarkTheUnmatchedVariantEvenWhenAnotherStackIsLarger()
    {
        var upgraded = Card("c");
        upgraded["current_upgrade_level"] = 1;
        var a = History("card", Card("a"), Card("b"), upgraded);
        var b = History("card", Card("a"), Card("b"));
        var left = RunComparisonInventory.Final(a, b).Column(0, true);
        Assert.Equal(Difference.None, left.Differences![Array.FindIndex(left.Stacks, row => row.Length == 2)]);
        Assert.Equal(Difference.Copies | Difference.Upgrade, left.Differences[Array.FindIndex(left.Stacks, row => row.Length == 1)]);
    }

    [Fact]
    public void CardDifferencesCanCoexistAndRespectEnchantmentTypeAndAmount()
    {
        JsonObject Pick(int level, string enchantment, int amount)
        {
            var card = Card("a");
            card["current_upgrade_level"] = level;
            card["enchantment"] = new JsonObject { ["id"] = enchantment, ["amount"] = amount };
            return History("card", card);
        }
        var a = Pick(1, "ENCHANTMENT.SHARP", 3);
        var b = Pick(0, "ENCHANTMENT.CORRUPTED", 1);
        var view = RunComparisonInventory.Final(a, b);
        Assert.Equal(Difference.Upgrade | Difference.Enchantment, Assert.Single(view.Column(0, true).Differences!));
        Assert.Equal(Difference.Enchantment, Assert.Single(view.Column(1, true).Differences!));
        var changed = RunComparisonInventory.Final(a, Pick(1, "ENCHANTMENT.SHARP", 2));
        Assert.Equal(Difference.Enchantment, Assert.Single(changed.Column(0, true).Differences!));
        var same = RunComparisonInventory.Final(a, a.DeepClone().AsObject());
        Assert.Equal(Difference.None, Assert.Single(same.Column(0, true).Differences!));
        var unique = RunComparisonInventory.Final(a, History("card", Card("b", "CARD.BASH")));
        Assert.Equal(Difference.None, Assert.Single(unique.Column(0, true).Differences!));
    }

    [Fact]
    public void OnlyRelicsStillHeldByOneRunGetMarkedInFinal()
    {
        var a = History("relic", Relic("RELIC.PEAR"), Relic("RELIC.ANCHOR"));
        var b = History("relic", Relic("RELIC.PEAR", 4));
        b["map_point_history"]![0] = JsonNode.Parse("""[{"player_stats":[{"relics_removed":["RELIC.ANCHOR","RELIC.RED_MASK"]}]}]""");
        var view = RunComparisonInventory.Final(a, b);
        var left = view.Column(0, true);
        var right = view.Column(1, true);
        Assert.Equal([false, true], left.Inventory.Relics.Select(left.IsUnique));
        Assert.DoesNotContain(right.Inventory.Relics, right.IsUnique);
        Assert.False(view.Column(0, false).IsUnique(view.Left.Relics[1]));
    }

    [Fact]
    public void OnlyTheCopySelectedFromThePairedCardRewardIsAnAlternate()
    {
        const string address = """["card triple","IRONCLAD_CARD_POOL","non-Rare",0]""";
        const string strike = """["card triple","IRONCLAD_CARD_POOL","non-Rare",0,0]""";
        const string bash = """["card triple","IRONCLAD_CARD_POOL","non-Rare",0,1]""";
        var a = History("card", Card("other"), Card(strike));
        var b = History("card", Card(bash, "CARD.BASH"));
        foreach (var history in new[] { a, b })
        {
            var records = history["seedline_comparison"]!;
            records["schema_version"] = 1;
            Offer(history, address, "reward", "card", (strike, "CARD.STRIKE", 0), (bash, "CARD.BASH", 1));
            var offer = records["offers"]![0]!;
            offer["state"] = "closed";
            offer["actions"]![0]!["items"] = new JsonArray(history == a ? 0 : 1);
        }
        var view = RunComparisonInventory.Final(a, b);
        var left = view.Column(0, true);
        Assert.Equal([0, 1], Assert.Single(left.Stacks));
        Assert.Equal([false, true], left.Inventory.Cards.Select(left.IsAlternate));
        Assert.True(view.Swap().Column(0, true).IsAlternate(view.Right!.Cards[0]));
        var pair = Assert.Single(left.ChoicePairs(left.Inventory.Cards));
        Assert.Equal(pair, Assert.Single(view.Swap().Column(0, true).ChoicePairs(view.Right.Cards[0])));
        Assert.Empty(left.ChoicePairs(left.Inventory.Cards[0]));

        b["seedline_comparison"]!["offers"]![0]!["kind"] = "grant";
        var unpaired = RunComparisonInventory.Final(a, b).Column(0, true);
        Assert.DoesNotContain(unpaired.Inventory.Cards, unpaired.IsAlternate);
    }

    private static void PickTwoStrikesAgainstBashAndDefend(JsonObject a, JsonObject b)
    {
        foreach (var h in new[] { a, b })
        {
            var records = h["seedline_comparison"]!;
            records["schema_version"] = 1;
            Offer(h, """["card triple","IRONCLAD_CARD_POOL","non-Rare",0]""", "reward", "card",
                ("a", "CARD.STRIKE", 0), ("c", "CARD.BASH", 1));
            Offer(h, """["card triple","IRONCLAD_CARD_POOL","non-Rare",1]""", "reward", "card",
                ("b", "CARD.STRIKE", 0), ("d", "CARD.DEFEND", 1));
            foreach (var offer in records["offers"]!.AsArray())
            {
                offer!["state"] = "closed";
                offer["actions"]![0]!["items"] = new JsonArray(h == a ? 0 : 1);
            }
        }
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(2, 1, false)]
    [InlineData(1, 2, false)]
    public void EntryChoicesRequireAnUnambiguousGainAndCopy(int gains, int copies, bool linked)
    {
        static CheckpointInventory Entry(JsonObject history, string id, string address, int gains, int copies)
        {
            var points = history["map_point_history"]![0]!.AsArray();
            points.Add(new JsonObject());
            var cards = new JsonArray(Card(address, id));
            if (gains == 2) cards.Add(new JsonObject { ["id"] = id });
            points.Add(new JsonObject { ["player_stats"] = new JsonArray(new JsonObject { ["cards_gained"] = cards }) });
            return new(3, "entry", Enumerable.Range(0, copies)
                .Select(_ => new JsonObject { ["id"] = id, ["floor_added_to_deck"] = 2 }).ToArray(), []);
        }
        var a = History("card");
        var b = History("card");
        PickTwoStrikesAgainstBashAndDefend(a, b);
        var strikes = Entry(a, "CARD.STRIKE", "a", gains, copies);
        var bash = Entry(b, "CARD.BASH", "c", 1, 1);
        // The second run already had as many Strikes, so only the link to Bash can keep them on the left.
        var matching = strikes.Deck.Select(_ => new JsonObject { ["id"] = "CARD.STRIKE", ["floor_added_to_deck"] = 1 });
        var view = RunComparisonInventory.AtEntry(a, strikes, b, bash with { Deck = [.. bash.Deck, .. matching] });
        var (left, right) = view.Columns(final: false, differencesOnly: true);
        Assert.Equal(linked, right!.IsAlternate(right.Inventory.Cards[0]));
        Assert.Equal(linked ? 1 : 0, left.Stacks.Length);
    }

    [Fact]
    public void FilteringDoesNotFollowChoicesFromAMatchingVariant()
    {
        var a = History("card", Card("a"), Variant("b", true), Card("match", "CARD.BASH"), Card("other", "CARD.DEFEND"));
        var b = History("card", Card("c", "CARD.BASH"), Card("d", "CARD.DEFEND"), Card("plain"));
        PickTwoStrikesAgainstBashAndDefend(a, b);
        var view = RunComparisonInventory.Final(a, b);
        var (left, right) = view.Columns(true, true);
        Assert.True(left.IsAlternate(left.Inventory.Cards[0]));
        Assert.Equal([1], Assert.Single(left.Stacks));
        Assert.Equal([1], Assert.Single(right!.Stacks));
    }

    [Fact]
    public void FilteringKeepsTheDirectAlternativeWithoutFollowingItsOtherChoices()
    {
        var a = History("card", Card("a"), Card("b"), Card("match", "CARD.DEFEND"));
        var b = History("card", Card("c", "CARD.BASH"), Card("d", "CARD.DEFEND"), Card("one"), Card("two"));
        PickTwoStrikesAgainstBashAndDefend(a, b);
        var view = RunComparisonInventory.Final(a, b);
        // Only Bash differs. Its counterpart is a Strike stack whose other pick is linked to a matching Defend.
        var (left, right) = view.Columns(final: true, differencesOnly: true);
        Assert.Equal([0, 1], Assert.Single(left.Stacks));
        Assert.Equal(Difference.None, Assert.Single(left.Differences!));
        Assert.Equal([0], Assert.Single(right!.Stacks));
        Assert.True(right.IsAlternate(right.Inventory.Cards[0]));
        var swapped = view.Swap().Columns(final: true, differencesOnly: true);
        Assert.Equal(right.Stacks, swapped.Left.Stacks);
        Assert.Equal(left.Stacks, swapped.Right!.Stacks);
    }

    [Fact]
    public void AnUnmarkedStackKeepsTheDistinctChoicesOfItsCopies()
    {
        var a = History("card", Card("a"), Card("b"));
        var b = History("card", Card("c", "CARD.BASH"), Card("d", "CARD.DEFEND"), Card("unrelated"));
        PickTwoStrikesAgainstBashAndDefend(a, b);
        var view = RunComparisonInventory.Final(a, b);
        var left = view.Column(0, true);
        var right = view.Column(1, true);
        Assert.Single(left.Stacks);
        Assert.False(left.IsUnique(left.Inventory.Cards[0]));
        Assert.Empty(right.ChoicePairs(right.Inventory.Cards[2]));
        var pairs = left.ChoicePairs(left.Inventory.Cards);
        Assert.Equal(2, pairs.Distinct().Count());
        for (int i = 0; i < 2; i++)
        {
            Assert.True(right.IsUnique(right.Inventory.Cards[i]));
            var partner = Assert.Single(right.ChoicePairs(right.Inventory.Cards[i]));
            Assert.Equal(partner, Assert.Single(left.ChoicePairs(left.Inventory.Cards[i])));
            Assert.Contains(partner, pairs);
        }
    }

    [Fact]
    public void StartingCardsStayStackedAndUpgradesStaySeparate()
    {
        var a = History("card", Card("start-0"), Card("start-1"), Card("start-2"), Card("start-3"), Card("start-4"));
        a["players"]![0]!["deck"]![4]!["current_upgrade_level"] = 1;
        var b = (JsonObject)a.DeepClone();
        var slots = RunComparisonInventory.Final(a, b).CardSlots;
        Assert.Equal(2, slots.Length);
        Assert.Equal(4, slots[0].A.Length); Assert.Equal(4, slots[0].B.Length);
        Assert.Single(slots[1].A);
    }

    [Fact]
    public void StacksTakePriorityOverConflictingRewardCorrespondences()
    {
        var a = History("card", Card("a"), Card("b"));
        var b = History("card", Card("a"), Card("c", "CARD.OTHER"));
        Offer(a, "reward-0", "reward", "card", ("a", "CARD.STRIKE", 0));
        Offer(a, "reward-1", "reward", "card", ("b", "CARD.STRIKE", 0));
        Offer(b, "reward-0", "reward", "card", ("a", "CARD.STRIKE", 0));
        Offer(b, "reward-1", "reward", "card", ("c", "CARD.OTHER", 1));
        var slots = RunComparisonInventory.Final(a, b).CardSlots;
        Assert.Equal(2, slots.Length);
        Assert.Contains(slots, s => s.A.Length == 2 && s.B.SequenceEqual(new[] { 0 }));
        Assert.Contains(slots, s => s.A.Length == 0 && s.B.SequenceEqual(new[] { 1 }));
    }

    [Fact]
    public void DifferentRewardChoicesAlignDespiteDifferentFloorsAndIdentities()
    {
        var a = History("card", Card("entry-a", "CARD.A"));
        var b = History("card", Card("entry-b", "CARD.B", 7));
        Offer(a, "reward-0", "reward", "card", ("entry-a", "CARD.A", 0));
        Offer(b, "reward-0", "reward", "card", ("entry-b", "CARD.B", 1));
        var slot = Assert.Single(MatchCardCopies(a, b));
        Assert.Equal(0, slot.A); Assert.Equal(0, slot.B);
        var stack = Assert.Single(RunComparisonInventory.Final(a, b).CardSlots);
        Assert.Single(stack.A); Assert.Single(stack.B);
    }

    [Fact]
    public void UnrelatedAddressesDoNotEstablishMatchesEvenWhenCardsStack()
    {
        var a = History("card", Card("a"), Card("b"));
        var b = History("card", Card("c"));
        Offer(a, "reward-0", "reward", "card", ("a", "CARD.STRIKE", 0));
        Offer(a, "reward-1", "reward", "card", ("b", "CARD.STRIKE", 0));
        Offer(b, "reward-2", "reward", "card", ("c", "CARD.STRIKE", 0));
        var slots = MatchCardCopies(a, b);
        Assert.Equal(3, slots.Length);
        Assert.All(slots, s => Assert.True(s.A == null || s.B == null));
        var stacks = RunComparisonInventory.Final(a, b).CardSlots;
        Assert.Equal(2, stacks.Length);
        Assert.Contains(stacks, s => s.A.Length == 2 && s.B.Length == 0);
    }

    [Fact]
    public void ShopSlotsLeaveHolesAndRemovedCardsAreNotInvented()
    {
        var a = History("card", Card("a"), Card("b"));
        var b = History("card", Card("b"), Card("c"));
        foreach (var h in new[] { a, b }) Offer(h, "shop-0", "shop", "card",
            ("a", "CARD.STRIKE", 0), ("b", "CARD.STRIKE", 1), ("c", "CARD.STRIKE", 2));
        var slots = MatchCardCopies(a, b);
        Assert.Equal(3, slots.Length);
        Assert.Single(slots, s => s.A != null && s.B != null);
        Assert.Single(slots, s => s.A == null);
        Assert.Single(slots, s => s.B == null);
    }

    [Fact]
    public void MultiPickRewardsMatchSharedEntryBeforeOtherChoices()
    {
        var a = History("card", Card("a"), Card("b"));
        var b = History("card", Card("b"), Card("c"));
        foreach (var h in new[] { a, b }) Offer(h, "reward-0", "reward", "card",
            ("a", "CARD.STRIKE", 0), ("b", "CARD.STRIKE", 1), ("c", "CARD.STRIKE", 2));
        var slots = MatchCardCopies(a, b);
        Assert.Equal(2, slots.Length);
        Assert.Contains(slots, s => s.A == 1 && s.B == 0);
        Assert.Contains(slots, s => s.A == 0 && s.B == 1);
    }

    [Fact]
    public void RelicsJoinTheirOwnAcquisitionsThenAlignRewardAddresses()
    {
        var a = History("relic", new JsonObject { ["id"] = "RELIC.A", ["floor_added_to_deck"] = 2 });
        var b = History("relic", new JsonObject { ["id"] = "RELIC.B", ["floor_added_to_deck"] = 5 });
        Offer(a, "chest-0", "reward", "relic", ("a", "RELIC.A", 0));
        Offer(b, "chest-0", "reward", "relic", ("b", "RELIC.B", 0));
        b["seedline_comparison"]!["offers"]![0]!["at"]![1] = 4;
        var view = new RunComparisonInventory(Split(a)).Final(new(Split(b)));
        var slot = Assert.Single(view.RelicSlots);
        Assert.Equal(0, slot.A); Assert.Equal(0, slot.B);
        Assert.False(view.Column(0, true).IsAlternate(view.Left.Relics[0]));
    }

    [Theory]
    [InlineData("shop", true)]
    [InlineData("fake_merchant", true)]
    [InlineData("reward", false)]
    public void LaterFailurePreservesAcquisitionOnlyForShopStock(string kind, bool aligned)
    {
        JsonObject Run(string id)
        {
            var history = History("relic", new JsonObject { ["id"] = id, ["floor_added_to_deck"] = 2 });
            Offer(history, "same-offer", kind, "relic", ("entry", id, 0));
            return history;
        }
        var a = Run("RELIC.A");
        var b = Run("RELIC.B");
        var actions = a["seedline_comparison"]!["offers"]![0]!["actions"]!.AsArray();
        actions[0]!["result"] = kind == "reward" ? "success" : "bought";
        actions.Add(new JsonObject { ["order"] = 2, ["result"] = "failed", ["items"] = new JsonArray(0) });

        var view = RunComparisonInventory.Final(a, b);
        Assert.Equal(aligned, view.RelicSlots.Any(slot => slot.A == 0 && slot.B == 0));
        Assert.False(view.Column(0, true).IsAlternate(view.Left.Relics[0]));
    }

    [Fact]
    public void FailedPurchasesCannotAlignDifferentRelicsByShopSlot()
    {
        var a = History("relic", new JsonObject { ["id"] = "RELIC.A", ["floor_added_to_deck"] = 2 });
        var b = History("relic", new JsonObject { ["id"] = "RELIC.B", ["floor_added_to_deck"] = 2 });
        foreach (var h in new[] { a, b })
        {
            Offer(h, "shop-0", "shop", "relic", ("a", h["players"]![0]!["relics"]![0]!["id"]!.GetValue<string>(), 0));
            h["seedline_comparison"]!["offers"]![0]!["actions"]![0]!["result"] = "failed";
        }
        Assert.Equal(2, RunComparisonInventory.Final(a, b).RelicSlots.Length);
    }

    private static JsonObject Relic(string id, int floor = 2) => new() { ["id"] = id, ["floor_added_to_deck"] = floor };

    private static JsonNode Ancient(string pick) => JsonNode.Parse($$"""
        {"map_point_type":"ancient","player_stats":[{"ancient_choice":[{"TextKey":"{{pick}}","was_chosen":true}]}]}
        """)!;

    [Theory]
    [InlineData("EVENT.OROBAS", "GLASS_EYE", true)]
    [InlineData("EVENT.PAEL", "PAELS_TOOTH", false)]
    public void DifferentAncientsDoNotEstablishAnAlternateChoice(string source, string pick, bool alternate)
    {
        JsonObject Run(string ancient, string relic)
        {
            var h = History("relic", Relic("RELIC." + relic));
            var point = Ancient(relic);
            point["rooms"] = new JsonArray(new JsonObject { ["room_type"] = "event", ["model_id"] = ancient });
            h["map_point_history"] = new JsonArray(new JsonArray(new JsonObject()), new JsonArray(point));
            return h;
        }
        var view = RunComparisonInventory.Final(Run("EVENT.OROBAS", "ALCHEMICAL_COFFER"), Run(source, pick));
        Assert.Single(view.RelicSlots);
        Assert.Equal(alternate, view.Column(0, true).IsAlternate(view.Left.Relics[0]));
        Assert.Equal(alternate, view.Column(1, true).IsAlternate(view.Right!.Relics[0]));
    }

    [Fact]
    public void WongosComparesThePurchaseRatherThanTheBlindPayout()
    {
        JsonObject Run(string id, int chosen)
        {
            var h = History("relic", Relic(id));
            var offers = h["seedline_comparison"]!["offers"]!.AsArray();
            var shop = JsonNode.Parse("""
                {"kind":"shop","source":"EVENT.WELCOME_TO_WONGOS","address":"shop","at":[0,1,0],"state":"closed",
                 "items":[{"type":"option","value":{"option_id":"FEATURED_ITEM","relic":{"id":"RELIC.A"}}},
                          {"type":"option","value":{"option_id":"BARGAIN_BIN"}}],
                 "actions":[{"order":0,"items":[0],"result":"bought"}]}
                """)!;
            shop["actions"]![0]!["items"]![0] = chosen;
            offers.Add(shop);
            Offer(h, "payout", "grant", "relic", ("draw", id, 0));
            offers[1]!["source"] = "EVENT.WELCOME_TO_WONGOS";
            offers[1]!["parent"] = new JsonObject { ["offer"] = 0, ["item"] = chosen };
            return h;
        }
        var blind = Run("RELIC.B", 1);
        var different = RunComparisonInventory.Final(Run("RELIC.A", 0), blind);
        Assert.True(different.Column(0, true).IsAlternate(different.Left.Relics[0]));
        Assert.True(different.Column(1, true).IsAlternate(different.Right!.Relics[0]));
        var same = RunComparisonInventory.Final(Run("RELIC.C", 1), blind).Column(0, true);
        Assert.True(same.IsUnique(same.Inventory.Relics[0]));
        Assert.False(same.IsAlternate(same.Inventory.Relics[0]));
    }

    [Fact]
    public void AFixedEventGrantNeedsTwoResolvedPicksToCountAsAnAlternate()
    {
        JsonObject Run(int chosen)
        {
            var id = chosen == 0 ? "RELIC.BIG_MUSHROOM" : "RELIC.FRAGRANT_MUSHROOM";
            var h = History("relic", Relic(id));
            h["map_point_history"]![0] = JsonNode.Parse("""
                [{},{"map_point_type":"unknown","rooms":[{"room_type":"event","model_id":"EVENT.HUNGRY_FOR_MUSHROOMS"}],"player_stats":[{}]}]
                """);
            var records = h["seedline_comparison"]!;
            records["schema_version"] = 1;
            records["event_menus"] = JsonNode.Parse("""
                [{"at":[0,1,0],"options":["HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.BIG_MUSHROOM","HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.FRAGRANT_MUSHROOM"]}]
                """);
            records["event_menus"]![0]!["chosen"] = chosen;
            Offer(h, """["history","grant","EVENT.HUNGRY_FOR_MUSHROOMS",0]""", "grant", "relic", ("", id, 0));
            var grant = records["offers"]![0]!;
            grant["source"] = "EVENT.HUNGRY_FOR_MUSHROOMS";
            grant["state"] = "closed";
            grant["items"]![0]!.AsObject().Remove("entry");
            return h;
        }
        var a = Run(0);
        var b = Run(1);
        var view = RunComparisonInventory.Final(a, b);
        var matched = view.Column(0, true);
        Assert.True(matched.IsAlternate(matched.Inventory.Relics[0]));
        var pair = Assert.Single(matched.ChoicePairs(matched.Inventory.Relics[0]));
        Assert.Equal(pair, Assert.Single(view.Column(1, true).ChoicePairs(view.Right!.Relics[0])));
        Assert.Empty(view.Column(0, false).ChoicePairs(matched.Inventory.Relics[0]));
        b["seedline_comparison"]!["event_menus"]![0]!.AsObject().Remove("chosen");
        var unknown = RunComparisonInventory.Final(a, b).Column(0, true);
        Assert.True(unknown.IsUnique(unknown.Inventory.Relics[0]));
        Assert.False(unknown.IsAlternate(unknown.Inventory.Relics[0]));
        Assert.Empty(unknown.ChoicePairs(unknown.Inventory.Relics[0]));
    }

    [Fact]
    public void AncientPicksStayTogetherEvenWhenSeveralIdenticalRelicsCrossActs()
    {
        var a = History("relic", Relic("RELIC.ALCHEMICAL_COFFER", 3), Relic("RELIC.BAG_OF_MARBLES", 4),
            Relic("RELIC.SIGNET_RING", 6), Relic("RELIC.REGAL_PILLOW", 7), Relic("RELIC.RED_MASK", 8));
        var b = History("relic", Relic("RELIC.BAG_OF_MARBLES", 2), Relic("RELIC.ALCHEMICAL_COFFER", 4),
            Relic("RELIC.REGAL_PILLOW", 5), Relic("RELIC.RED_MASK", 6), Relic("RELIC.FUR_COAT", 7));
        a["map_point_history"] = new JsonArray(new JsonArray(new JsonObject(), new JsonObject()),
            new JsonArray(Ancient("ALCHEMICAL_COFFER"), new JsonObject(), new JsonObject()),
            new JsonArray(Ancient("SIGNET_RING"), new JsonObject(), new JsonObject()));
        b["map_point_history"] = new JsonArray(new JsonArray(new JsonObject(), new JsonObject(), new JsonObject()),
            new JsonArray(Ancient("ALCHEMICAL_COFFER"), new JsonObject(), new JsonObject()), new JsonArray(Ancient("FUR_COAT")));

        var slots = RunComparisonInventory.Final(a, b).RelicSlots;
        Assert.Equal(new RunComparisonInventory.Slot[]
        {
            new(null, 0), new(0, 1), new(1, null), new(null, 2), new(null, 3), new(2, 4), new(3, null), new(4, null)
        }, slots);
        Assert.Equal(slots.Select(s => (s.A, s.B)), RunComparisonInventory.Final(b, a).RelicSlots.Select(s => (s.B, s.A)));
    }

    [Theory]
    [InlineData("success", true)]
    [InlineData("failed", false)]
    public void OnlyTheConfirmedAncientOptionPairsWhenNativeChoicesAreMissing(string result, bool paired)
    {
        var a = History("relic", Relic("RELIC.BURNING_BLOOD", 1), Relic("RELIC.NEOWS_TORMENT", 1));
        var b = History("relic", Relic("RELIC.BURNING_BLOOD", 1), Relic("RELIC.SCROLL_BOXES", 1), Relic("RELIC.BONUS", 1));
        a["map_point_history"]![0] = new JsonArray(Ancient("NEOWS_TORMENT"));
        b["map_point_history"]![0] = JsonNode.Parse("""[{"map_point_type":"ancient","player_stats":[{}]}]""");
        var offer = JsonNode.Parse("""
            {"kind":"ancient","address":"neow","at":[0,0,0],
             "items":[{"type":"option","value":{"relic":{"id":"RELIC.SCROLL_BOXES"}}}],
             "actions":[{"order":1,"items":[0]}]}
            """)!;
        offer["actions"]![0]!["result"] = result;
        b["seedline_comparison"]!["offers"]!.AsArray().Add(offer);

        var slots = new RunComparisonInventory(Split(a)).Final(new(Split(b))).RelicSlots;
        Assert.Equal(new RunComparisonInventory.Slot(0, 0), slots[0]);
        Assert.Equal(paired, slots.Any(s => s.A == 1 && s.B == 1));
        Assert.Contains(new RunComparisonInventory.Slot(null, 2), slots);
    }

    [Fact]
    public void AncientPicksFromDifferentActsDoNotFormAPair()
    {
        var a = History("relic", Relic("RELIC.ALCHEMICAL_COFFER", 2));
        var b = History("relic", Relic("RELIC.FUR_COAT", 3));
        a["map_point_history"] = new JsonArray(new JsonArray(new JsonObject()), new JsonArray(Ancient("ALCHEMICAL_COFFER")));
        b["map_point_history"] = new JsonArray(new JsonArray(new JsonObject()), new JsonArray(new JsonObject()), new JsonArray(Ancient("FUR_COAT")));
        Assert.Equal(new RunComparisonInventory.Slot[] { new(0, null), new(null, 0) }, RunComparisonInventory.Final(a, b).RelicSlots);
    }

    [Fact]
    public void UnmatchedRelicsInterleaveByFloorWithoutSplittingTheNextMatch()
    {
        var a = History("relic", Relic("RELIC.A", 2), Relic("RELIC.C", 4), Relic("RELIC.MATCH", 5));
        var b = History("relic", Relic("RELIC.B", 3), Relic("RELIC.D", 6), Relic("RELIC.MATCH", 7));
        Assert.Equal(new RunComparisonInventory.Slot[] { new(0, null), new(null, 0), new(1, null), new(null, 1), new(2, 2) },
            RunComparisonInventory.Final(a, b).RelicSlots);
    }

    [Fact]
    public void FloorsDoNotBreakTiesBetweenCrossedMatches()
    {
        var first = Relic("RELIC.A", 2);
        var a = History("relic", first, Relic("RELIC.B", 5));
        var b = History("relic", Relic("RELIC.B", 3), Relic("RELIC.A", 6));
        a["start_time"] = 1L;
        b["start_time"] = 2L;
        var before = RunComparisonInventory.Final(a, b).RelicSlots;
        first["floor_added_to_deck"] = 4;
        Assert.Equal(before, RunComparisonInventory.Final(a, b).RelicSlots);
    }

    [Theory]
    [InlineData("reward")]
    [InlineData("shop")]
    public void RelicsKeepAcquisitionOrderWhenSourcesCross(string kind)
    {
        var a = History("relic", Relic("RELIC.A"), Relic("RELIC.B"), Relic("RELIC.C"));
        var b = History("relic", Relic("RELIC.B"), Relic("RELIC.A"), Relic("RELIC.C"));
        foreach (var h in new[] { a, b })
        {
            if (kind == "shop") Offer(h, "shop-0", kind, "relic", ("a", "RELIC.A", 0), ("b", "RELIC.B", 1), ("c", "RELIC.C", 2));
            else
                foreach (var id in new[] { "A", "B", "C" }) Offer(h, "reward-" + id, kind, "relic", (id, "RELIC." + id, 0));
        }
        var slots = RunComparisonInventory.Final(a, b).RelicSlots;
        Assert.Equal(new[] { 0, 1, 2 }, slots.Where(s => s.A != null).Select(s => s.A!.Value));
        Assert.Equal(new[] { 0, 1, 2 }, slots.Where(s => s.B != null).Select(s => s.B!.Value));
        Assert.Equal(2, slots.Count(s => s.A != null && s.B != null));
        Assert.Equal(4, slots.Length);
        Assert.Equal(slots.Select(s => (s.A, s.B)), RunComparisonInventory.Final(b, a).RelicSlots.Select(s => (s.B, s.A)));
    }

    [Fact]
    public void IdenticalRelicsCanAlignWithoutOffers()
    {
        var a = History("relic", new JsonObject { ["id"] = "RELIC.UNKNOWN", ["floor_added_to_deck"] = 1 });
        Assert.Single(RunComparisonInventory.Final(a, (JsonObject)a.DeepClone()).RelicSlots);
    }

    [Fact]
    public void IroncladFast3AlignsBookAnchorAndClayWithOnlyOneLeadingGap()
    {
        var runs = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "comparison-histories"), "*.run")
            .Order().Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        var slots = RunComparisonInventory.Final(runs[0], runs[1]).RelicSlots;
        Assert.Equal(new RunComparisonInventory.Slot[] { new(2, null), new(3, 2), new(4, 3), new(5, 4) }, slots[2..6]);
    }

    [Theory]
    [InlineData("comparison-histories")]
    [InlineData("a9-a10-histories")]
    public void RealFixturesKeepEveryInventoryItemOnceAndSwapSymmetrically(string directory)
    {
        var h = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, directory), "*.run")
            .Order().Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        var view = RunComparisonInventory.Final(h[0], h[1]);
        var swapped = RunComparisonInventory.Final(h[1], h[0]);
        foreach (var type in new[] { "card", "relic" })
        {
            var inventories = type == "card" ? new[] { view.Left.Cards, view.Right!.Cards } : [view.Left.Relics, view.Right!.Relics];
            var slots = type == "card" ? RunComparisonInventory.MatchCardCopies(h[0], h[1], inventories[0], inventories[1]) : view.RelicSlots;
            var reverse = type == "card" ? RunComparisonInventory.MatchCardCopies(h[1], h[0], inventories[1], inventories[0]) : swapped.RelicSlots;
            Assert.Equal(slots.Select(s => (s.A, s.B)), reverse.Select(s => (s.B, s.A)));
            Assert.Equal(Enumerable.Range(0, inventories[0].Length), slots.Where(s => s.A != null).Select(s => s.A!.Value).Order());
            Assert.Equal(Enumerable.Range(0, inventories[1].Length), slots.Where(s => s.B != null).Select(s => s.B!.Value).Order());
            Assert.Contains(slots, s => s.A != null && s.B != null);
            Assert.Contains(slots, s => s.A == null || s.B == null);
            if (type != "card")
            {
                Assert.Equal(Enumerable.Range(0, inventories[0].Length), slots.Where(s => s.A != null).Select(s => s.A!.Value));
                Assert.Equal(Enumerable.Range(0, inventories[1].Length), slots.Where(s => s.B != null).Select(s => s.B!.Value));
                continue;
            }
            var stacks = view.CardSlots;
            var reversedStacks = swapped.CardSlots;
            Assert.Equal(stacks.Select(s => (string.Join(',', s.A), string.Join(',', s.B))), reversedStacks.Select(s => (string.Join(',', s.B), string.Join(',', s.A))));
            Assert.Equal(Enumerable.Range(0, inventories[0].Length), stacks.SelectMany(s => s.A).Order());
            Assert.Equal(Enumerable.Range(0, inventories[1].Length), stacks.SelectMany(s => s.B).Order());
            Assert.Contains(stacks, s => s.A.Count(i => inventories[0][i].Lost == null) == 4);
        }
    }
}
