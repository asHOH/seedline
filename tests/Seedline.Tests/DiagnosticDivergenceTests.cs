using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Seedline.Diagnostics;
using Xunit;

namespace Seedline.Tests;

public sealed class DiagnosticDivergenceTests : IDisposable
{
    private const string Potion = """["potion identity","generic","Rare",1]""";
    private const string Card = """["card triple","IRONCLAD_CARD_POOL","non-Rare",7,1]""";
    private static readonly Guid leftId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid rightId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static JsonObject Run(Guid id, long start, bool extra = false)
    {
        var rooms = extra
            ? new[] { new { room_type = "event", model_id = "EVENT.DENSE_VEGETATION" },
                new { room_type = "monster", model_id = "ENCOUNTER.DENSE_VEGETATION_EVENT_ENCOUNTER" } }
            : [new { room_type = "event", model_id = "EVENT.WELLSPRING" }];
        return JsonSerializer.SerializeToNode(new
        {
            seedline = true,
            seed = "SAMESEED",
            start_time = start,
            ascension = 10,
            game_mode = "standard",
            build_id = "v0.115.0",
            players = new[] { new { character = "CHARACTER.IRONCLAD" } },
            map_point_history = new[] { new[]
            {
                new { rooms },
                new { rooms = new[] { new { room_type = "elite", model_id = "ENCOUNTER.BYGONE_EFFIGY_ELITE" } } },
                new { rooms = new[] { new { room_type = "boss", model_id = "ENCOUNTER.CEREMONIAL_BEAST_BOSS" } } }
            }},
            seedline_comparison = new
            {
                run_id = id,
                schema_version = 1,
                complete = true,
                reloads = 0,
                environments = new[] { new { game_build = "v0.115.0/5b7e59a8", seedline_version = "test" } },
                offers = Array.Empty<object>()
            }
        })!.AsObject();
    }

    private readonly JsonObject a = Run(leftId, 11, extra: true);
    private readonly JsonObject b = Run(rightId, 22);
    private static JsonObject Records(JsonObject run) => run["seedline_comparison"]!.AsObject();

    private static void Offer(JsonObject run, int floor, string address, string id)
    {
        var type = id.Split('.')[0].ToLowerInvariant();
        Records(run)["offers"]!.AsArray().Add(JsonSerializer.SerializeToNode(new
        {
            at = new[] { 0, floor - 1, 0 },
            kind = "reward",
            items = new[] { new { type, entry = address, value = new { id } } }
        }));
    }

    private static string Line(Guid run, string kind, object data, Guid? attempt = null, long sequence = 1, int floor = 2) =>
        JsonSerializer.Serialize(new
        {
            kind,
            sequence = sequence.ToString(),
            context = new { run, floor = floor.ToString(), attempt = attempt.HasValue ? new { Id = attempt } : null },
            data
        });

    private readonly TestDirectory directory = new();
    public void Dispose() => directory.Dispose();

    private Report Pair(params string[] lines)
    {
        File.WriteAllLines(Path.Combine(directory.FullName, "decisions.jsonl"), lines);
        using var stream = new MemoryStream();
        ComparisonReport.Write(stream,
            new(leftId, 11, 1, 2, JsonSerializer.SerializeToUtf8Bytes(a)),
            new(Records(b)["run_id"]!.GetValue<Guid>(), 22, 2, null, JsonSerializer.SerializeToUtf8Bytes(b)),
            [], directory.FullName, line => line);
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        return ReportReader.Load(zip);
    }

    private static string Describe(Report pair) => string.Join(Environment.NewLine, Analysis.Describe(pair));

    [Fact]
    public void AnalyzerOnlyMatchesSupportedDrawsWithValidAddresses()
    {
        const string shop = """["shop card",1,0]""";
        Offer(a, 2, shop, "CARD.A");
        Offer(a, 2, """["shop card",1,-1]""", "CARD.B");
        Offer(a, 2, """["card triple","IRONCLAD","Rare",1]""", "CARD.C");
        Offer(a, 2, """["event card","source","Attack","Rare",0]""", "CARD.D");
        Assert.Equal(shop, Assert.Single(Pair().Left.Draws).Address);
    }

    [Fact]
    public void ExtraEventCombatSpendsCheckAndSamePotionAppearsLater()
    {
        Records(a)["potion_drops"] = JsonNode.Parse("[[[0,0,1],7,false],[[0,1,0],8,true],[[0,2,0],9,false]]");
        Records(b)["potion_drops"] = JsonNode.Parse("[[[0,1,0],7,false],[[0,2,0],8,true]]");
        Offer(a, 2, Potion, "POTION.GIGANTIFICATION_POTION");
        Offer(b, 3, Potion, "POTION.GIGANTIFICATION_POTION");
        var output = Describe(Pair());
        Assert.Contains("Expected position shift — 1 additional rolled check(s) on the left", output);
        Assert.Contains("F1 ENCOUNTER.DENSE_VEGETATION_EVENT_ENCOUNTER spent check #8 miss", output);
        Assert.Contains("Same draw on different floors — POTION.GIGANTIFICATION_POTION, left F2, right F3", output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullArchiveMatchesGenerationAcrossFilesWithoutInventingAMiss(bool packed)
    {
        Offer(a, 2, Potion, "POTION.GIGANTIFICATION_POTION");
        Offer(b, 3, Potion, "POTION.GIGANTIFICATION_POTION");
        if (packed)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(Records(b));
            using var data = new MemoryStream();
            using (var brotli = new BrotliStream(data, CompressionLevel.Optimal, leaveOpen: true))
                brotli.Write(json);
            b["seedline_comparison"] = $"br1:{json.Length}:{System.Buffers.Text.Base64Url.EncodeToString(data.ToArray())}";
        }
        var generation = new
        {
            Address = Potion,
            Identity = "GIGANTIFICATION_POTION",
            before = "5",
            rarityAddress = """["potion rarity","generic","standard"]"""
        };
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string data)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.WriteLine(data);
            }
            Add("saves/profile2/saves/history/invalid.run", "[]");
            Add("saves/profile2/saves/history/11.run", a.ToJsonString());
            Add("saves/profile2/saves/history/22.run", b.ToJsonString());
            Add("logs/seedline/decisions.previous.jsonl", Line(leftId, "potion-generation", generation));
            Add("logs/seedline/decisions.jsonl", Line(rightId, "potion-generation", generation, floor: 3) + "\n{");
        }
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        var output = Describe(ReportReader.Load(zip, "11", "22", 2, 2));
        Assert.Contains("Skipped invalid history invalid.run", output);
        Assert.Contains("Skipped 1 malformed", output);
        Assert.Contains("Earlier encounter only on the left", output);
        Assert.Contains("Standard potion #6", output);
        Assert.Contains("missing or ambiguous potion checks", output);
        Assert.DoesNotContain("Expected position shift", output);
    }

    [Theory]
    [InlineData("null", "forced drops spend no check")]
    [InlineData("8", "intervening checks are missing or ambiguous")]
    [InlineData("7", "Need both rolls and effective odds")]
    public void NoPositionClaimWithoutInterveningSpends(string ordinal, string expected)
    {
        Records(a)["potion_drops"] = JsonNode.Parse($"[[[0,1,0],{ordinal},true]]");
        Records(b)["potion_drops"] = JsonNode.Parse("[[[0,1,0],7,false]]");
        var output = Describe(Pair());
        Assert.Contains(expected, output);
        Assert.DoesNotContain("Expected position shift", output);
    }

    [Theory]
    [InlineData("0.4", "Expected — same roll")]
    [InlineData("0.7", "Unexplained — the recorded rolls")]
    public void DistinguishesChangedThresholdFromChangedRoll(string rightRoll, string expected)
    {
        Records(a)["potion_drops"] = JsonNode.Parse("[[[0,1,0],7,true]]");
        Records(b)["potion_drops"] = JsonNode.Parse("[[[0,1,0],7,false]]");
        var output = Describe(Pair(
            Line(leftId, "potion-drop", new { ordinal = "7", roll = "0.4", baseChance = "0.3", bonus = "0.125", result = true }),
            Line(rightId, "potion-drop", new { ordinal = "7", roll = rightRoll, baseChance = "0.2", bonus = "0.125", result = false })));
        Assert.Contains(expected, output);
    }

    [Theory]
    [InlineData(false, false, "Expected eligibility difference")]
    [InlineData(true, false, "Unexplained identity difference")]
    [InlineData(false, true, "missing eligibility")]
    public void IdentityChangesRequireCommittedEligibleSets(bool both, bool preview, string expected)
    {
        Offer(a, 2, Potion, "POTION.A");
        Offer(b, 2, Potion, "POTION.B");
        var output = Describe(Pair(
            Line(leftId, "identity-draw", new { Address = Potion, Identity = "A", eligible = new[] { "A", "B" } }),
            Line(rightId, "identity-draw", new { Address = Potion, Identity = "B", eligible = both ? new[] { "A", "B" } : ["B"], preview })));
        Assert.Contains(expected, output);
    }

    [Fact]
    public void CardTriplePoolDoesNotProveSlotEligibility()
    {
        Offer(a, 2, Card, "CARD.A");
        Offer(b, 2, Card, "CARD.B");
        string Reward(Guid run, string identity) => Line(run, "card-reward", new
        {
            cards = new[] { new { occurrence = Card, identity } },
            eligible = new[] { "A", "B" }
        });
        var left = Reward(leftId, "A");
        var right = Reward(rightId, "B");
        Assert.Contains("missing slot-level eligibility", Describe(Pair(left, right)));
        var output = Describe(Pair(left, right,
            Line(leftId, "card-slot", new { entry = Card, identity = "A", eligible = new[] { "A", "B" } }),
            Line(rightId, "card-slot", new { entry = Card, identity = "B", eligible = new[] { "B" } })));
        Assert.Contains("Expected eligibility difference", output);
    }

    [Fact]
    public void BypassNeedsAnExplicitUnambiguousEncounterAndCanFaceARolledCheck()
    {
        Records(b)["potion_drops"] = JsonNode.Parse("[[[0,1,0],7,false]]");
        var bypass = Line(leftId, "potion-drop-bypassed", new { encounter = "BYGONE_EFFIGY_ELITE", reason = "replaced" });
        var output = Describe(Pair(bypass));
        Assert.Contains("Left standard potion check bypassed — default rewards replaced", output);
        Assert.Contains("Right potion drop — check #8 miss", output);
        Assert.DoesNotContain("position shift", output);
        Assert.DoesNotContain("bypassed", Describe(Pair(bypass, bypass)));
        Assert.DoesNotContain("bypassed", Describe(Pair(Line(leftId, "potion-drop-bypassed",
            new { encounter = "OTHER", reason = "tutorial" }))));
        Records(a)["potion_drops"] = JsonNode.Parse("[[[0,1,0],7,true]]");
        Assert.Contains("Left insufficient evidence", Describe(Pair(bypass)));
    }

    [Fact]
    public void LastActBossIsUnknownWithoutObservedBypass()
    {
        foreach (var run in new[] { a, b })
            run["map_point_history"]![0]![1]!["rooms"] = run["map_point_history"]![0]![2]!["rooms"]!.DeepClone();
        Assert.Contains("missing or ambiguous potion checks", Describe(Pair()));
        var data = new { encounter = "CEREMONIAL_BEAST_BOSS", reason = "last-act-boss" };
        var output = Describe(Pair(Line(leftId, "potion-drop-bypassed", data), Line(rightId, "potion-drop-bypassed", data)));
        Assert.Contains("Left standard potion check bypassed — last-act boss", output);
        Assert.Contains("Right standard potion check bypassed — last-act boss", output);
        Assert.DoesNotContain("Insufficient evidence", output);
    }

    [Fact]
    public void CoverageCountsOnlyDistinctRecordsOnEachAttemptThroughTheCutoff()
    {
        var first = Guid.NewGuid();
        var retry = Guid.NewGuid();
        Records(a)["reloads"] = 1;
        Records(a)["trace_path"] = JsonSerializer.SerializeToNode(new object[][] { [first, 100, 2], [retry, 4, 1] });
        var start = Line(leftId, "run-start", new { }, first, 8);
        var end = Line(leftId, "potion-drop", new { result = true }, first, 98);
        var restored = Line(leftId, "checkpoint-restore", new { }, retry, 3);
        var abandoned = Line(leftId, "room", new { }, first, 101);
        var full = Describe(Pair(start, end, abandoned, restored));
        Assert.Contains("Left trace — all 3 expected records retained", full);
        Assert.Contains("Right trace coverage unknown", full);
        var duplicate = Pair(end, end, abandoned, restored);
        Assert.Equal(2, duplicate.Left.Retained);
        Assert.Single(duplicate.Left.At(2, "potion-drop"));
        var conflict = Line(leftId, "potion-drop", new { result = false }, first, 98);
        Assert.Empty(Pair(end, conflict).Left.At(2, "potion-drop"));
        var partial = Describe(duplicate);
        Assert.Contains("retained 1 of 2 expected records", partial);
        Assert.Contains("duplicate sequence", partial);
        Assert.DoesNotContain("all 3 expected", partial);
        Assert.Contains("retained 0 of 1 expected records", Describe(Pair(start, end)));
    }

    [Fact]
    public void SharedRunUsesOnlyTheSavedPrefixAndRetryForEachBranch()
    {
        var first = Guid.NewGuid();
        var retry = Guid.NewGuid();
        Records(b)["run_id"] = leftId;
        Records(a)["reloads"] = 1;
        Records(a)["trace_path"] = JsonSerializer.SerializeToNode(new object[][] { [first, 10], [retry, 2] });
        Records(b)["trace_path"] = JsonSerializer.SerializeToNode(new object[][] { [first, 11] });
        Offer(a, 2, Potion, "POTION.A");
        Offer(b, 2, Potion, "POTION.B");
        var pair = Pair(
            Line(leftId, "room", new { }, first, 10),
            Line(leftId, "identity-draw", new { Address = Potion, Identity = "B", eligible = new[] { "B" } }, first, 11),
            Line(leftId, "identity-draw", new { Address = Potion, Identity = "A", eligible = new[] { "A" } }, retry, 2),
            Line(leftId, "identity-draw", new { Address = Potion, Identity = "A", eligible = new[] { "A", "B" } }, retry, 3),
            Line(leftId, "unscoped", new { }));
        Assert.Equal((2, 2, 1), (pair.Left.Retained, pair.Left.OutsidePath, pair.Left.Unknown));
        Assert.Equal((2, 0, 3), (pair.Right.Retained, pair.Right.OutsidePath, pair.Right.Unknown));
        Assert.Contains("Expected eligibility difference", Describe(pair));
    }

    [Fact]
    public void LegacyReloadOrMissingAttemptCutoffCannotProveEligibility()
    {
        Records(a)["reloads"] = 1;
        var pair = Pair(Line(leftId, "identity-draw", new { }), Line(rightId, "identity-draw", new { }, Guid.NewGuid()));
        Assert.Equal((0, 1), (pair.Left.Retained, pair.Left.Unknown));
        Assert.Equal((0, 1), (pair.Right.Retained, pair.Right.Unknown));
    }

    [Fact]
    public void SharedLegacyRunIdCannotAttributeEvenWithoutReportedReload()
    {
        Records(b)["run_id"] = leftId;
        var pair = Pair(Line(leftId, "potion-drop", new { }));
        Assert.Equal((0, 1), (pair.Left.Retained, pair.Left.Unknown));
        Assert.Equal((0, 1), (pair.Right.Retained, pair.Right.Unknown));
    }

    [Fact]
    public void MixedStandardAndDreadCanMatchOnlyWithCompleteCompatibleEvidence()
    {
        b["game_mode"] = "dread";
        Offer(a, 2, Potion, "POTION.A");
        Offer(b, 2, Potion, "POTION.A");
        Assert.Contains("Aligned — POTION.A", Describe(Pair()));
        Records(b)["complete"] = false;
        var output = Describe(Pair());
        Assert.Contains("Incomplete history", output);
        Assert.DoesNotContain("Aligned", output);
    }
}
