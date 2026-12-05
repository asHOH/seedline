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
        }
        Assert.Equal("v0.114.0", RunComparisonData.DisplayBuild(histories[0]));
        Assert.Contains("/a7b9a9c0", RunComparisonData.PlayedBuild(histories[0]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WingedBootsShowsSavedUsesNotRemainingCharges(int uses)
    {
        var history = JsonNode.Parse("""
            {"players":[{"relics":[{"id":"RELIC.WINGED_BOOTS","props":{"ints":[{"name":"TimesUsed","value":0}]}}]}]}
            """)!.AsObject();
        history["players"]![0]!["relics"]![0]!["props"]!["ints"]![0]!["value"] = uses;
        Assert.Equal(uses, RunComparisonData.WingedBootsUses(history));
    }

    [Fact]
    public void AbsentOrUnusedWingedBootsHasNoUseMarker()
    {
        Assert.Equal(0, RunComparisonData.WingedBootsUses(JsonNode.Parse("""{"players":[{"relics":[]}]}""")!.AsObject()));
        Assert.Equal(0, RunComparisonData.WingedBootsUses(JsonNode.Parse("""{"players":[{"relics":[{"id":"RELIC.WINGED_BOOTS"}]}]}""")!.AsObject()));
    }

    private static JsonObject ActTwo(bool golden = false, bool spoils = false)
    {
        var ordinary = golden ? 16 : 14;
        var h = History(Enumerable.Range(0, ordinary + 2).Select(i => (3,
            i == 0 ? "event" : i == ordinary ? "rest_site" : i == ordinary + 1 ? "boss" : "monster")).ToArray());
        h["map_point_history"]![0]![0]!["map_point_type"] = "ancient";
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
        Assert.All(cols.Skip(14).Take(2), c => { Assert.Null(c.A); Assert.NotNull(c.B); });
        Assert.Equal(14, cols[16].A); Assert.Equal(16, cols[16].B); Assert.True(cols[16].Shared);
        Assert.Equal(15, cols[17].A); Assert.Equal(17, cols[17].B); Assert.True(cols[17].Shared);
        var reversed = RunComparisonData.RouteColumns(b, a, 1);
        Assert.Equal(cols.Select(c => (c.A, c.B, c.Shared)), reversed.Select(c => (c.B, c.A, c.Shared)));
        Assert.All(RunComparisonData.RouteColumns(b, (JsonObject)b.DeepClone(), 1), c => Assert.True(c.Shared));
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
        Assert.All(RunComparisonData.RouteColumns(ActTwo(golden: true), both, 1), c => Assert.True(c.Shared));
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
