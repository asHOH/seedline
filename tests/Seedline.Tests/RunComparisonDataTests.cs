using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public class RunComparisonDataTests
{
    private static RunComparisonData.Setup ReadSetup(JsonObject h) => new((bool?)h["seedline"] == true, (h["players"] as JsonArray)?.Count ?? 0,
        (string?)(h["players"] as JsonArray)?.FirstOrDefault()?["character"], (string?)h["seed"],
        (string?)h["game_mode"] is "standard" or "dread", (int?)h["ascension"] ?? -1, RunComparisonData.BuildFromRecords(h["seedline_comparison"] as JsonObject), h["modifiers"] as JsonArray ?? []);

    private static string[] Problems(JsonObject left, JsonObject right) => RunComparisonData.Problems(ReadSetup(left), ReadSetup(right));

    [Fact]
    public void RealA9AndA10HistoriesShareFirstBossAndKeepSecondBossSeparate()
    {
        var histories = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "a9-a10-histories"), "*.run")
            .Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).OrderBy(h => h["ascension"]!.GetValue<int>()).ToArray();
        Assert.Equal(new[] { 9, 10 }, histories.Select(h => h["ascension"]!.GetValue<int>()));
        Assert.Empty(Problems(histories[0], histories[1]));
        var columns = RunComparisonData.RouteColumns(histories[0], histories[1], 2);
        Assert.Equal(16, columns.Length);
        Assert.True(columns[^2].Shared);
        Assert.Null(columns[^1].A);
        Assert.Equal(15, columns[^1].B);
        var reversed = RunComparisonData.RouteColumns(histories[1], histories[0], 2);
        Assert.Equal(columns.Select(c => (c.A, c.B, c.Shared)), reversed.Select(c => (c.B, c.A, c.Shared)));
    }
    [Fact]
    public void RealAdvisorHistoriesAreEligibleAndHaveDifferentRoutesAndDecks()
    {
        var histories = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "comparison-histories"), "*.run")
            .Order().Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        Assert.Equal(2, histories.Length);
        Assert.Empty(Problems(histories[0], histories[1]));
        Assert.False(JsonNode.DeepEquals(histories[0]["seedline_comparison"]!["map_coords"], histories[1]["seedline_comparison"]!["map_coords"]));
        Assert.False(JsonNode.DeepEquals(histories[0]["players"]![0]!["deck"], histories[1]["players"]![0]!["deck"]));
    }

    private static JsonObject History() => JsonNode.Parse("""
        {"seedline":true,"seed":"TEST","players":[{"character":"CHARACTER.IRONCLAD"}],
         "ascension":7,"game_mode":"standard","modifiers":[],
         "seedline_comparison":{"schema_version":1,"complete":true,
           "environments":[{"game_build":"v1.0.0/a","seedline_version":"0.1.10"}],
           "map_coords":[[[2,0],null]]}}
        """)!.AsObject();

    [Fact]
    public void EligiblePairsAllowModesAndSeedlineVersionsToDiffer()
    {
        var a = History();
        var b = History();
        Assert.Null(RunComparisonData.MismatchedVersions(a, b));
        b["game_mode"] = "dread";
        b["ascension"] = 10;
        b["seedline_comparison"]!["environments"]![0]!["seedline_version"] = "0.2.0";
        Assert.Empty(Problems(a, b));
        Assert.Equal("0.1.10, 0.2.0", RunComparisonData.MismatchedVersions(a, b));
        b["seedline_comparison"]!["environments"]!.AsArray().Add(a["seedline_comparison"]!["environments"]![0]!.DeepClone());
        Assert.Equal("0.1.10, 0.2.0", RunComparisonData.MismatchedVersions(a, b));
    }

    private static JsonObject RecordsWithVersions(params string[] versions)
    {
        var environments = new JsonArray();
        foreach (var version in versions)
            environments.Add(new JsonObject { ["seedline_version"] = version });
        return new JsonObject { ["environments"] = environments };
    }

    [Theory]
    [InlineData("0.2.0", "0.2.1", false)]
    [InlineData("0.2.1", "0.2.2", true)]
    [InlineData("0.2.2", "0.2.3", true)]
    [InlineData("0.2.3", "0.2.4", false)]
    [InlineData("0.2.4", "0.2.5", true)]
    [InlineData("0.2.5", "0.2.7", false)]
    [InlineData("0.2.7", "0.2.8", true)]
    [InlineData("0.2.8", "0.2.9", false)]
    [InlineData("0.2.9", "0.2.10", true)]
    [InlineData("0.2.10", "0.2.13", false)]
    [InlineData("0.2.13", "0.2.14", true)]
    [InlineData("0.2.14", "0.2.15", true)]
    [InlineData("0.2.15", "0.2.15", false)]
    [InlineData("0.2.15", "0.2.16", false)]
    [InlineData("0.2.16", "0.2.17", true)]
    [InlineData("0.2.17", "0.2.17", false)]
    [InlineData("0.2.17", "0.2.18", true)]
    [InlineData("0.2.18", "0.2.18", false)]
    [InlineData("0.2.18", "0.3.0", false)]
    [InlineData("0.2.17", "0.3.0", true)]
    [InlineData("0.3.0", "0.3.1", false)]
    [InlineData("0.2.17", "0.3.1", true)]
    [InlineData("0.3.1", "0.4.0", false)]
    [InlineData("0.2.17", "0.4.0", true)]
    [InlineData("0.4.0", "0.4.1", false)]
    [InlineData("0.2.17", "0.4.1", true)]
    [InlineData("0.4.1", "0.4.2", false)]
    [InlineData("0.2.17", "0.4.2", true)]
    [InlineData("0.4.2", "0.4.3", false)]
    [InlineData("0.2.17", "0.4.3", true)]
    [InlineData("0.4.3", "0.4.4", false)]
    [InlineData("0.2.17", "0.4.4", true)]
    [InlineData("0.1.12", "0.1.10", true)]
    [InlineData("0.2.13", "99.0.0", true)]
    [InlineData("0.2.13", "0.2.13-beta", true)]
    [InlineData("0.2.13", "0.2.13.0", true)]
    [InlineData("0.2.13", "unknown", true)]
    [InlineData("unknown", "unknown", false)]
    public void VersionWarningsRespectComparisonBoundaries(string left, string right, bool warn)
    {
        var a = RecordsWithVersions(left);
        var b = RecordsWithVersions(right);
        Assert.Equal(warn ? $"{left}, {right}" : null, RunComparisonData.MismatchedRecordVersions(a, b));
        Assert.Equal(warn ? $"{right}, {left}" : null, RunComparisonData.MismatchedRecordVersions(b, a));
    }

    [Fact]
    public void VersionWarningsIncludeEveryPlayedEnvironmentInFirstSeenOrder()
    {
        var left = RecordsWithVersions("0.2.13", "0.2.10");
        Assert.Null(RunComparisonData.MismatchedRecordVersions(left, RecordsWithVersions("0.2.11")));
        var right = RecordsWithVersions("0.2.10", "0.2.9", "0.2.13");
        Assert.Equal("0.2.13, 0.2.10, 0.2.9", RunComparisonData.MismatchedRecordVersions(left, right));
    }

    [Theory]
    [InlineData("0.1.14", false)]
    [InlineData("0.1.15", true)]
    [InlineData("0.2.4", true)]
    [InlineData("99.0.0", false)]
    [InlineData("unknown", false)]
    [InlineData(null, false)]
    public void SpoilsReconstructionRequiresKnownGeneratorsThroughout(string? version, bool supported)
    {
        var records = History()["seedline_comparison"]!.AsObject();
        records["environments"]![0]!["seedline_version"] = "0.1.15";
        records["environments"]!.AsArray().Add(new JsonObject { ["seedline_version"] = version });
        Assert.Equal(supported, RunComparisonData.SupportsSpoilsHistoryLayout(records));
    }

    [Fact]
    public void SpoilsReconstructionRequiresCompleteVersionEvidence()
    {
        var records = History()["seedline_comparison"]!.AsObject();
        records["environments"]![0]!["seedline_version"] = "0.1.15";
        records["complete"] = false;
        Assert.False(RunComparisonData.SupportsSpoilsHistoryLayout(records));
        records["complete"] = true;
        records["environments"] = new JsonArray();
        Assert.False(RunComparisonData.SupportsSpoilsHistoryLayout(records));
    }

    [Theory]
    [InlineData("CHARACTER.SILENT", "OTHER", "Choose runs with the same character and seed.")]
    [InlineData("CHARACTER.SILENT", "TEST", "Choose the same character.")]
    [InlineData("CHARACTER.IRONCLAD", "OTHER", "Choose runs with the same seed.")]
    public void ReportsOnlyTheCharacterAndSeedMismatches(string character, string seed, string message)
    {
        var b = History();
        b["players"]![0]!["character"] = character;
        b["seed"] = seed;
        Assert.Equal(message, Assert.Single(Problems(History(), b)));
    }

    [Theory]
    [InlineData("game_mode", "daily")]
    [InlineData("game_mode", "blitz")]
    public void RejectsDifferentSetup(string key, string value)
    {
        var b = History();
        b[key] = value;
        Assert.NotEmpty(Problems(History(), b));
    }

    [Fact]
    public void MissingAndPartialRecordsAllowComparisonWithoutBackfilling()
    {
        foreach (var mode in new[] { "missing", "partial" })
        {
            var b = History();
            b["build_id"] = "v1.0.0/abandoned-elsewhere";
            if (mode == "missing") b.Remove("seedline_comparison");
            else b["seedline_comparison"]!["complete"] = false;
            Assert.False(ReadSetup(b).Build.Complete);
            Assert.Empty(Problems(History(), b));
            Assert.Empty(Problems(b, History()));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordedBuildDifferencesBlockEvenWhenEvidenceIsPartial(bool complete)
    {
        var a = History();
        var b = History();
        var records = b["seedline_comparison"]!;
        records["complete"] = complete;
        records["environments"]![0]!["game_build"] = "v1.0.0/b";
        Assert.NotEmpty(Problems(a, b));
        a.Remove("seedline_comparison");
        Assert.Empty(Problems(a, b));
        records["environments"]!.AsArray().Add(new JsonObject { ["game_build"] = "v1.0.0/a" });
        Assert.NotEmpty(Problems(a, b));
        Assert.NotEmpty(Problems(b, a));
    }

    [Fact]
    public void ChecksCharacterAscensionParticipationAndModifierSettings()
    {
        var mutations = new Action<JsonObject>[] {
            h => h["players"]![0]!["character"] = "CHARACTER.SILENT",
            h => h["players"]!.AsArray().Add(new JsonObject()),
            h => h["ascension"] = 6,
            h => h["seedline"] = false,
            h => h["modifiers"]!.AsArray().Add(new JsonObject { ["id"] = "MODIFIER.HOARDER", ["value"] = 2 }),
            h => h["seedline_comparison"]!["environments"]![0]!["game_build"] = "v1.0.0/b"
        };
        foreach (var change in mutations)
        {
            var b = History(); change(b);
            Assert.NotEmpty(Problems(History(), b));
        }
    }

    [Fact]
    public void MalformedOrUnknownProvenanceCannotEstablishAgreement()
    {
        foreach (var payload in new[] {
            "{\"schema_version\":2,\"complete\":true,\"environments\":[{\"game_build\":\"v1.0.0/a\"}]}",
            "{\"schema_version\":\"1\",\"complete\":true}",
            "{\"schema_version\":1,\"complete\":\"true\"}",
            "{\"schema_version\":1,\"complete\":true,\"environments\":[null]}",
            "{\"schema_version\":1,\"complete\":true,\"environments\":[{\"game_build\":42}]}"
        })
        {
            var history = History();
            history["seedline_comparison"] = JsonNode.Parse(payload);
            Assert.False(ReadSetup(history).Build.Complete);
            Assert.Empty(Problems(History(), history));
        }
    }

    [Fact]
    public void ModifierOrderDoesNotChangeEligibilityButSettingsDo()
    {
        var a = History();
        var b = History();
        a["modifiers"] = JsonNode.Parse("[{\"id\":\"A\",\"value\":1},{\"id\":\"B\",\"value\":2}]");
        b["modifiers"] = JsonNode.Parse("[{\"value\":2,\"id\":\"B\"},{\"value\":1,\"id\":\"A\"}]");
        Assert.Empty(Problems(a, b));
        b["modifiers"]![0]!["value"] = 3;
        Assert.NotEmpty(Problems(a, b));
    }

    [Fact]
    public void MissingCoordinatesRemainUnknownAndReadsDoNotMutateHistory()
    {
        var h = History();
        var before = h.ToJsonString();
        var records = h["seedline_comparison"]!.AsObject();
        Assert.Equal((2, 0), RunComparisonData.RecordedCoordinate(records, 0, 0));
        Assert.Null(RunComparisonData.RecordedCoordinate(records, 0, 1));
        Assert.Null(RunComparisonData.RecordedCoordinate(records, 2, 0));
        Assert.Null(RunComparisonData.RecordedCoordinate(null, 0, 0));
        Assert.Empty(Problems(h, History()));
        Assert.Equal(before, h.ToJsonString());
    }

    [Theory]
    [InlineData(80, 0, 80)]
    [InlineData(80, 1, 80)]
    [InlineData(80, 2, 64)]
    [InlineData(75, 2, 60)]
    [InlineData(79, 10, 63)]
    public void StartingHpAppliesWearyTravelerAtAscensionTwo(int maxHp, int ascension, int expected) =>
        Assert.Equal(expected, RunComparisonData.StartingHp(maxHp, ascension));
}
