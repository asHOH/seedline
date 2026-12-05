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
}
