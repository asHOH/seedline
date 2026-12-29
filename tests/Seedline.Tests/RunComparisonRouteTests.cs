using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public class RunComparisonRouteTests
{
    private static JsonObject History(params (int Column, string Type)[] points) => new()
    {
        ["map_point_history"] = new JsonArray(new JsonArray(points.Select(p => (JsonNode)new JsonObject
        {
            ["map_point_type"] = p.Type == "event" ? "unknown" : p.Type,
            ["rooms"] = new JsonArray(new JsonObject { ["room_type"] = p.Type })
        }).ToArray())),
        ["seedline_comparison"] = new JsonObject
        {
            ["map_coords"] = new JsonArray(new JsonArray(points.Select((p, i) => (JsonNode)new JsonArray(p.Column, i)).ToArray()))
        }
    };

    [Fact]
    public void ShopVisitNumbersSpanActsAndIncludeUnknownShopsButNotEvents()
    {
        var a = History((0, "event"), (1, "shop"));
        var firstAct = a["map_point_history"]![0]!;
        firstAct[0]!["rooms"]![0]!["model_id"] = "EVENT.FAKE_MERCHANT";
        firstAct[1]!["map_point_type"] = "unknown";
        a["map_point_history"]!.AsArray().Add(History((2, "shop"))["map_point_history"]![0]!.DeepClone());
        var b = History((3, "shop"), (3, "shop"));
        var left = RunComparisonData.HoverMatches(a, null);
        var right = RunComparisonData.HoverMatches(b, null);
        Assert.Equal(left[(0, 1)].Single(), right[(0, 0)].Single());
        Assert.Equal(left[(1, 0)].Single(), right[(0, 1)].Single());
        Assert.NotEqual(left[(0, 0)].Single(), right[(0, 0)].Single());
        Assert.NotEqual(left[(0, 1)].Single(), left[(1, 0)].Single());
    }

    [Fact]
    public void ChestOrdinalSkipsEmptyTreasuresAndCountsUnknownTreasures()
    {
        var run = History((0, "treasure"), (1, "treasure"), (2, "treasure"));
        var points = run["map_point_history"]![0]!;
        points[1]!["map_point_type"] = "unknown";
        points[0]!["player_stats"] = JsonNode.Parse("""[{"gold_gained":12}]"""); // Maw Bank, not a chest reward.
        run["seedline_comparison"]!["offers"] = JsonNode.Parse("""[{"kind":"grant","source":"OneOffSynchronizer.DoTreasureRoomRewards","at":[0,1,0],"items":[{"type":"gold"}]}]""");
        points[2]!["player_stats"] = JsonNode.Parse("""[{"relic_choices":[{"choice":"RELIC.GIRYA","was_picked":false}]}]""");
        var matches = RunComparisonData.HoverMatches(run, run["seedline_comparison"]!.AsObject());
        Assert.Empty(matches[(0, 0)]);
        Assert.Equal("""["chest",0]""", matches[(0, 1)].Single());
        Assert.Equal("""["chest",1]""", matches[(0, 2)].Single());
        // Without original records, only the native relic choice establishes a chest.
        var native = RunComparisonData.HoverMatches(run, null);
        Assert.Empty(native[(0, 1)]);
        Assert.Equal("""["chest",0]""", native[(0, 2)].Single());
    }

    [Fact]
    public void RestSitesKeepSmithLiftAndDigAndLinkOnlyUniqueRecordedOffers()
    {
        var run = History((0, "rest_site"), (1, "rest_site"), (2, "rest_site"), (3, "rest_site"));
        var points = run["map_point_history"]![0]!;
        points[0]!["player_stats"] = JsonNode.Parse("""[{"rest_site_choices":["SMITH","LIFT"],"upgraded_cards":["CARD.BASH"]}]""");
        points[1]!["player_stats"] = JsonNode.Parse("""[{"rest_site_choices":["LIFT"]}]""");
        points[2]!["player_stats"] = JsonNode.Parse("""[{"rest_site_choices":["DIG"],"relic_choices":[{"choice":"RELIC.ANCHOR","was_picked":true}]}]""");
        points[3]!["player_stats"] = JsonNode.Parse("""[{"rest_site_choices":["HEAL"]}]""");
        var records = run["seedline_comparison"]!.AsObject();
        records["schema_version"] = 1;
        const string key = """["card triple","IRONCLAD","non-Rare",4]""";
        var offer = new JsonObject
        {
            ["kind"] = "reward",
            ["address"] = key,
            ["at"] = new JsonArray(0, 3, 0),
            ["items"] = JsonNode.Parse("""[{"type":"card","value":{"id":"CARD.BASH"}}]""")
        };
        records["offers"] = new JsonArray(offer);
        var other = records.DeepClone().AsObject();
        other["offers"]![0]!["at"]![1] = 1;
        var matches = RunComparisonData.HoverMatches(run, records, new RewardCorrespondence(records, other));
        Assert.Equal(new[] { "lift:1", "smith:CARD.BASH" }, matches[(0, 0)].Order());
        Assert.Equal("lift:2", matches[(0, 1)].Single());
        Assert.Equal("dig:RELIC.ANCHOR", matches[(0, 2)].Single());
        Assert.Equal(key, matches[(0, 3)].Single());
        other["offers"]!.AsArray().Add(offer.DeepClone());
        Assert.Empty(RunComparisonData.HoverMatches(run, records, new RewardCorrespondence(records, other))[(0, 3)]);
        points[0]!["player_stats"]![0]!["upgraded_cards"]!.AsArray().Add("CARD.STRIKE");
        Assert.Equal("lift:1", RunComparisonData.HoverMatches(run, records)[(0, 0)].Single());
    }

    [Theory]
    [InlineData("""{"upgraded_cards":["CARD.BASH"]}""")]
    [InlineData("""{"downgraded_cards":["CARD.BASH"]}""")]
    [InlineData("""{"cards_enchanted":[{"card":{"id":"CARD.BASH","floor_added_to_deck":1},"enchantment":"ENCHANTMENT.PERFECT_FIT"}]}""")]
    [InlineData("""{"cards_transformed":[{"original_card":{"id":"CARD.BASH","floor_added_to_deck":1}}]}""")]
    [InlineData("""{"cards_removed":[{"id":"CARD.BASH","floor_added_to_deck":1}]}""")]
    public void ChangingAnAcquiredCardDoesNotReuseItsRewardMatch(string change)
    {
        var run = History((0, "monster"), (1, "event"));
        var points = run["map_point_history"]![0]!;
        points[0]!["player_stats"] = JsonNode.Parse("""[{"cards_gained":[{"id":"CARD.BASH","floor_added_to_deck":1}]}]""");
        points[1]!["player_stats"] = new JsonArray(JsonNode.Parse(change));
        var records = run["seedline_comparison"]!.AsObject();
        records["schema_version"] = 1;
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","address":"[\"card triple\",\"IRONCLAD\",\"non-Rare\",0]",
              "at":[0,0,0],"items":[{"type":"card","value":{"id":"CARD.BASH"}}]}]
            """);
        var matches = RunComparisonData.HoverMatches(run, records, new RewardCorrespondence(records, records.DeepClone().AsObject()));
        Assert.Single(matches[(0, 0)]);
        Assert.Empty(matches[(0, 1)]);
    }

    [Fact]
    public void IdenticalRoutesHaveOneSharedNodePerColumn()
    {
        var a = History((3, "event"), (2, "monster"), (1, "rest_site"), (3, "boss"));
        var b = (JsonObject)a.DeepClone();
        b["map_point_history"]![0]![1]!["rooms"]![0]!["model_id"] = "DIFFERENT_ENEMY";
        Assert.All(RunComparisonData.RouteColumns(a, b, 0), c => Assert.True(c.Shared));
    }

    [Fact]
    public void BranchesOnDifferentPositionsOrResolvedTypesAndRejoins()
    {
        var a = History((3, "event"), (2, "monster"), (1, "event"), (3, "monster"));
        var b = History((3, "event"), (4, "monster"), (1, "shop"), (3, "monster"));
        b["map_point_history"]![0]![2]!["map_point_type"] = "unknown";
        Assert.Equal(new[] { true, false, false, true }, RunComparisonData.RouteColumns(a, b, 0).Select(c => c.Shared));
    }

    [Fact]
    public void OnlyPreBossCampfiresIgnoreDifferentPositions()
    {
        var a = History((1, "rest_site"), (1, "monster"), (1, "rest_site"), (3, "boss"));
        var b = History((6, "rest_site"), (6, "monster"), (6, "rest_site"), (3, "boss"));
        Assert.Equal(new[] { false, false, true, true }, RunComparisonData.RouteColumns(a, b, 0).Select(c => c.Shared));
    }

    [Fact]
    public void AnEndedRouteHasNoInventedCampfireOrBoss()
    {
        var a = History((1, "monster"), (1, "monster"), (1, "rest_site"), (3, "boss"));
        var b = History((1, "monster"), (6, "monster"));
        var columns = RunComparisonData.RouteColumns(a, b, 0);
        Assert.Equal(4, columns.Length);
        Assert.All(columns.Skip(2), c => { Assert.True(c.HasA); Assert.False(c.HasB); Assert.False(c.Shared); });
        Assert.Empty(RunComparisonData.RouteColumns(a, b, 1));
    }

    [Fact]
    public void MissingCoordinatesDoNotEstablishSharedNodes()
    {
        var a = History((1, "monster"));
        var b = History((1, "monster"));
        b["seedline_comparison"]!["map_coords"]![0]![0] = null;
        Assert.False(RunComparisonData.RouteColumns(a, b, 0)[0].Shared);
    }

    [Fact]
    public void DifferentUnknownResolutionsKeepOnePathButDifferentMapNodesBranch()
    {
        var a = History((1, "event"), (1, "event"), (1, "event"));
        var b = History((1, "monster"), (6, "monster"), (1, "shop"));
        foreach (var point in b["map_point_history"]![0]!.AsArray()) point!["map_point_type"] = "unknown";
        Assert.Equal(new[] { true, false, true }, RunComparisonData.RouteColumns(a, b, 0).Select(c => c.DifferentResolution));
        Assert.All(RunComparisonData.RouteColumns(a, b, 0), c => Assert.False(c.Shared));
        b["seedline_comparison"]!["map_coords"]![0]![0] = null;
        Assert.False(RunComparisonData.RouteColumns(a, b, 0)[0].DifferentResolution);
    }

    [Fact]
    public void RealRoutesMergeBeforeEveryBossAndSwapSymmetrically()
    {
        var histories = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "comparison-histories"), "*.run")
            .Order().Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        for (var act = 0; act < 3; act++)
        {
            var columns = RunComparisonData.RouteColumns(histories[0], histories[1], act);
            Assert.True(columns[^2].Shared);
            Assert.True(columns[^1].Shared);
            Assert.Contains(columns, c => !c.Shared);
            Assert.Equal(columns, RunComparisonData.RouteColumns(histories[1], histories[0], act));

            var points = histories[0]["map_point_history"]![act]!.AsArray();
            points.RemoveAt(points.Count - 1);
            Assert.True(RunComparisonData.RouteColumns(histories[0], History(), act)[^1].PreBossFire);
        }
        var build = RunComparisonData.BuildFromRecords(histories[0]["seedline_comparison"] as JsonObject);
        Assert.True(build.Complete);
        Assert.Equal("v0.114.0/a7b9a9c0", build.Observed);
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    [InlineData(14, true)]
    [InlineData(15, true)]
    public void BootsMarkersUseRecordedDestinationFloors(int floor, bool used)
    {
        var records = JsonNode.Parse("""{"winged_boots_floors":[7,14,15]}""");
        Assert.Equal(used, RunComparisonData.UsedBootsOnFloor(records, floor));
    }

    [Fact]
    public void MissingBootsDestinationsProduceNoMarker()
    {
        Assert.False(RunComparisonData.UsedBootsOnFloor(null, 7));
        Assert.False(RunComparisonData.UsedBootsOnFloor(new JsonObject(), 7));
    }

    [Fact]
    public void DifferentLiveLayoutsShareOnlyTheirOpeningVisits()
    {
        var compass = new LiveRouteAttachment(ActLayout.GoldenCompass, ActLayout.Standard);
        var spoils = new LiveRouteAttachment(ActLayout.Standard, ActLayout.Spoils);
        for (var i = 0; i <= 5; i++)
        {
            compass.Advance(i, hasNode: true, connected: i > 0);
            spoils.Advance(i, hasNode: true, connected: i > 0);
            Assert.Equal(i >= 2, compass.Detached);
            Assert.Equal(i >= 5, spoils.Detached);
        }
    }

    [Fact]
    public void BrokenOpeningStaysDetachedOnlyOnDifferentLayouts()
    {
        foreach (var live in new[] { ActLayout.Standard, ActLayout.Spoils })
        {
            var route = new LiveRouteAttachment(ActLayout.Standard, live);
            route.Advance(0, hasNode: true, connected: false);
            route.Advance(1, hasNode: true, connected: false);
            Assert.Equal(live == ActLayout.Spoils, route.Detached);
            route.Advance(2, hasNode: true, connected: true);
            Assert.Equal(live == ActLayout.Spoils, route.Detached);
        }
    }

    [Fact]
    public void MissingStartingNodeDetachesEvenBeforeAnIncomingPathIsRequired()
    {
        var route = new LiveRouteAttachment(ActLayout.Spoils, ActLayout.Standard);
        route.Advance(0, hasNode: false, connected: false);
        Assert.True(route.Detached);
    }

    private static JsonObject ActTwo(bool golden = false, bool spoils = false)
    {
        var ordinary = golden ? 16 : 14;
        var h = History(Enumerable.Range(0, ordinary + 2).Select(i => (3,
            i == 0 ? "event" : i == ordinary ? "rest_site" : i == ordinary + 1 ? "boss" : "monster")).ToArray());
        h["map_point_history"]![0]![0]!["map_point_type"] = "ancient";
        h["acts"] = new JsonArray("ACT.OVERGROWTH", "ACT.HIVE");
        h["map_point_history"]!.AsArray().Insert(0, new JsonArray());
        h["seedline_comparison"]!["map_coords"]!.AsArray().Insert(0, new JsonArray());
        h["players"] = JsonNode.Parse("""[{"deck":[],"relics":[]}]""");
        if (golden) h["players"]![0]!["relics"]!.AsArray().Add(JsonNode.Parse("""{"id":"RELIC.GOLDEN_COMPASS","props":{"ints":[{"name":"GoldenPathAct","value":1}]}}"""));
        if (spoils) h["map_point_history"]![0]!.AsArray().Add(JsonNode.Parse("""{"player_stats":[{"cards_gained":[{"id":"CARD.SPOILS_MAP"}]}]}"""));
        return h;
    }

    [Fact]
    public void GoldenCompassAddsTwoEmptySlotsBeforeSharedCampfire()
    {
        var a = ActTwo(); var b = ActTwo(golden: true);
        var cols = RunComparisonData.RouteColumns(a, b, 1);
        Assert.Equal(18, cols.Length);
        Assert.True(cols[2].Shared); // Equal ordinary coordinates can still match after the live overlay splits.
        Assert.All(cols.Skip(14).Take(2), c => { Assert.Null(c.A); Assert.NotNull(c.B); });
        Assert.Equal(14, cols[16].A); Assert.Equal(16, cols[16].B); Assert.True(cols[16].Shared);
        Assert.Equal(15, cols[17].A); Assert.Equal(17, cols[17].B); Assert.True(cols[17].Shared);
        var reversed = RunComparisonData.RouteColumns(b, a, 1);
        Assert.Equal(cols.Select(c => (c.A, c.B, c.Shared)), reversed.Select(c => (c.B, c.A, c.Shared)));
        Assert.All(RunComparisonData.RouteColumns(b, (JsonObject)b.DeepClone(), 1), c => Assert.True(c.Shared));
    }

    [Fact]
    public void OnlyCommonMilestonesLeaveTheNodeMixAndCompassGapsDoNotCount()
    {
        var a = ActTwo();
        var b = ActTwo(golden: true);
        foreach (var run in new[] { a, b })
        {
            var hive = run["map_point_history"]![1]!;
            hive[8]!["map_point_type"] = "treasure";
            hive[11]!["map_point_type"] = "shop";
        }
        b["map_point_history"]![1]![10]!["map_point_type"] = "treasure";
        // The first fight and first chest have matching symbols on different paths.
        b["seedline_comparison"]!["map_coords"]![1]![1]![0] = 2;
        b["seedline_comparison"]!["map_coords"]![1]![8]![0] = 2;
        static DecisionComparison.RouteAgreement Measure(JsonObject x, JsonObject y) =>
            DecisionComparison.RouteAgreement.Measure(x, y, [[], RunComparisonData.RouteColumns(x, y, 1)]);

        var result = Measure(a, b);
        Assert.Equal(new DecisionComparison.RouteAgreement(new(13, 16), 3, new(10, 11), new(10, 10)), result);
        Assert.Equal(result, Measure(b, a));
        Assert.Equal(new DecisionComparison.RouteAgreement(new(18, 18), 6, new(12, 12), new(12, 12)), Measure(b, b));
    }

    [Fact]
    public void AbandonedHiveFiresAlignBeforeEitherRunEntersTheBoss()
    {
        var compass = ActTwo(golden: true);
        compass["map_point_history"]![1]!.AsArray().RemoveAt(17);
        Assert.True(RunComparisonData.RouteColumns(compass, History(), 1)[^1].PreBossFire);
        foreach (var other in new[] { ActTwo(), ActTwo(spoils: true) })
        {
            other["map_point_history"]![1]!.AsArray().RemoveAt(15);
            Assert.True(RunComparisonData.RouteColumns(other, History(), 1)[^1].PreBossFire);
            var fire = RunComparisonData.RouteColumns(other, compass, 1)[^1];
            Assert.True(fire is { A: 14, B: 16, Shared: true, BothLocated: true, PreBossFire: true });
        }
    }

    [Fact]
    public void GoldenCompassPaddingDoesNotExtendAnEndedRun()
    {
        var a = ActTwo(); var b = ActTwo(golden: true);
        while (b["map_point_history"]![1]!.AsArray().Count > 10) b["map_point_history"]![1]!.AsArray().RemoveAt(10);
        var cols = RunComparisonData.RouteColumns(a, b, 1);
        Assert.All(cols.Skip(10), c => Assert.False(c.HasB));
        Assert.False(cols[14].HasA); Assert.False(cols[15].HasA);
        Assert.Equal(14, cols[16].A);
    }

    [Fact]
    public void SpoilsMapOnlySplitsDifferentLayoutsAndSurvivesQuestRemoval()
    {
        var a = ActTwo(); var b = ActTwo(spoils: true);
        Assert.True(RunComparisonData.UsesSpoilsMap(b, 1));
        Assert.False(RunComparisonData.UsesSpoilsMap(b, 2));
        var cols = RunComparisonData.RouteColumns(a, b, 1);
        Assert.True(cols[0].Shared); Assert.True(cols[^2].Shared); Assert.True(cols[^1].Shared);
        Assert.All(cols.Skip(1).Take(cols.Length - 3), c => { Assert.False(c.Shared); Assert.False(c.DifferentResolution); });
        Assert.All(RunComparisonData.RouteColumns(b, (JsonObject)b.DeepClone(), 1), c => Assert.True(c.Shared));
        b["map_point_history"]![0]![0]!["player_stats"]![0]!["cards_removed"] = JsonNode.Parse("""[{"id":"CARD.SPOILS_MAP"}]""");
        Assert.False(RunComparisonData.UsesSpoilsMap(b, 1));
        var both = ActTwo(golden: true, spoils: true);
        Assert.Equal(ActLayout.GoldenCompass, RunComparisonData.RecordedLayout(both, 1));
        Assert.False(RunComparisonData.RouteColumns(ActTwo(spoils: true), both, 1)[2].Shared);
        Assert.All(RunComparisonData.RouteColumns(ActTwo(golden: true), both, 1), c => Assert.True(c.Shared));
    }

    [Fact]
    public void SpoilsMapDecisionHandlesResumedQuestCompletionAndActOneRemoval()
    {
        // Resumed Act 2 after completing the Spoils quest (card no longer in deck).
        Assert.True(RunComparisonData.UsesSpoilsMap(act: 1, priorGained: 1, priorRemoved: 0, inDeck: false, completedInAct: true));
        Assert.True(RunComparisonData.UsesSpoilsMap(act: 1, priorGained: 0, priorRemoved: 0, inDeck: false, completedInAct: true));
        // Card gained and removed in Act 1 before entering Act 2; second copy survives.
        Assert.False(RunComparisonData.UsesSpoilsMap(act: 1, priorGained: 1, priorRemoved: 1, inDeck: false, completedInAct: false));
        Assert.True(RunComparisonData.UsesSpoilsMap(act: 1, priorGained: 2, priorRemoved: 1, inDeck: false, completedInAct: false));
        // Held in deck without prior-act history.
        Assert.True(RunComparisonData.UsesSpoilsMap(act: 1, priorGained: 0, priorRemoved: 0, inDeck: true, completedInAct: false));
        // Only Act 2 uses Spoils Map layout.
        Assert.False(RunComparisonData.UsesSpoilsMap(act: 0, priorGained: 1, priorRemoved: 0, inDeck: true, completedInAct: true));
        Assert.False(RunComparisonData.UsesSpoilsMap(act: 2, priorGained: 1, priorRemoved: 0, inDeck: true, completedInAct: true));

        // JSON overload falls back to Act 2 completed_quests when SpoilsMap was not recorded in Act 1 cards_gained.
        var completedWithoutPriorGain = ActTwo();
        completedWithoutPriorGain["map_point_history"]![1]![0]!["player_stats"] = JsonNode.Parse("""[{"completed_quests":["CARD.SPOILS_MAP"]}]""");
        Assert.True(RunComparisonData.UsesSpoilsMap(completedWithoutPriorGain, 1));
    }

    [Fact]
    public void DoubleBossAddsOnlyTheSecondRunsFinalBoss()
    {
        var a = History((3, "event"), (3, "rest_site"), (3, "boss"));
        var b = History((3, "event"), (3, "rest_site"), (3, "boss"), (3, "boss"));
        var cols = RunComparisonData.RouteColumns(a, b, 0);
        Assert.True(cols[2].Shared);
        Assert.False(cols[3].HasA); Assert.True(cols[3].HasB); Assert.False(cols[3].Shared);
    }
}
