using System.Text.Json.Nodes;
using Xunit;
using static Seedline.DecisionComparison;

namespace Seedline.Tests;

public class DecisionComparisonTests
{
    private static JsonObject[] Runs(string set) => Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, set), "*.run")
        .Order().Select(path => JsonNode.Parse(File.ReadAllText(path))!.AsObject()).ToArray();

    private static Line[] Compare(JsonObject a, JsonObject b)
    {
        static RunComparisonPair.Side Side(JsonObject run) =>
            RunComparisonPair.Side.History(run, run["seedline_comparison"] as JsonObject);
        var columns = Enumerable.Range(0, Math.Max(a["map_point_history"]!.AsArray().Count, b["map_point_history"]!.AsArray().Count))
            .Select(act => RunComparisonData.RouteColumns(a, b, act)).ToArray();
        return new DecisionComparison(key => key).Compare(a, b, new(Side(a), Side(b)), columns);
    }

    [Fact]
    public void BranchDecisionsUseTheOpportunityNotItsFloorOrChosenCard()
    {
        var runs = Runs("branch");
        var rows = Compare(runs[0], runs[1]);
        var cards = rows.Where(r => r.Section == Section.Cards).ToArray();
        Assert.Equal(6, cards.Count(r => r.Difference == Difference.Choice));
        Assert.Equal(2, cards.Count(r => r.Difference == Difference.Offer));
        Assert.Equal(2, cards.Count(r => r.Difference == Difference.Extra));
        Assert.Contains(new Line(Section.Cards, Difference.Choice, 5, "CARD.HEADBUTT", 7, "CARD.EVIL_EYE"), cards);
        Assert.DoesNotContain(cards, r => r.LeftFloor == 13); // Impervious was reordered.
        Assert.Contains(cards, r => r.RightFloor == 19 && r.Right.Contains("BURNING_PACT+") && !r.Right.Contains("Skipped"));
        Assert.Contains(rows, r => r.Section == Section.Shops && r.LeftFloor == 15 && r.RightFloor == 4 && r.Difference == Difference.Partial);
        Assert.Contains(rows, r => r.Section == Section.Shops && r.LeftFloor == 37 &&
            r.Left.Contains("Removal (75)") && r.Right.Contains("Removal (50)"));
        Assert.Contains(rows, r => r.Section == Section.Rewards && r.LeftFloor == 10 && r.Left.Contains("ANCHOR") && r.Right.Contains("BOOK_OF_FIVE_RINGS"));
        Assert.Contains(rows, r => r.Section == Section.Rewards && r.LeftFloor == 39 && r.Difference == Difference.Result);
        Assert.DoesNotContain(rows, r => r.Section == Section.Events && r.LeftFloor == 39);
        var fires = rows.Where(r => r.Section == Section.Campfires && (r.LeftFloor ?? r.RightFloor) <= 16).ToArray();
        Assert.Equal(4, fires.Length);
        Assert.Contains(fires, r => r.LeftFloor == 12 && r.RightFloor == 11);
        Assert.Contains(fires, r => r.LeftFloor == 16 && r.RightFloor == 16);
        Assert.Equal([6, 13], fires.Where(r => r.LeftFloor == null).Select(r => r.RightFloor));
        Assert.DoesNotContain(rows, r => r.Difference == Difference.Unknown);
    }

    [Theory]
    [InlineData("branch")]
    [InlineData("conveyor")]
    [InlineData("natural-drift")]
    public void SwapReversesEveryDifference(string set)
    {
        var runs = Runs(set);
        var forward = Compare(runs[0], runs[1]);
        var reverse = Compare(runs[1], runs[0]);
        Assert.NotEmpty(forward);
        Assert.Equal(forward.OrderBy(r => r.ToString()), reverse.Select(r =>
            new Line(r.Section, r.Difference, r.RightFloor, r.Right, r.LeftFloor, r.Left)).OrderBy(r => r.ToString()));
    }

    [Fact]
    public void RerollIsAnAlternativeAndDoesNotDuplicateTheReplacement()
    {
        var runs = Runs("natural-drift");
        var cards = Compare(runs[0], runs[1]).Where(r => r.Section == Section.Cards).ToArray();
        var row = Assert.Single(cards, r => r.LeftFloor == 19);
        Assert.Equal(Difference.Offer, row.Difference);
        Assert.Contains("Rerolled", row.Left);
        Assert.Contains("TAUNT", row.Right);
        Assert.DoesNotContain(cards, r => r.RightFloor == 23);
    }

    [Fact]
    public void ConveyorComparesTheForkOnlyOnce()
    {
        var r = Runs("conveyor");
        var events = Compare(r[0], r[1]).Where(l => l.Section == Section.Events && l.LeftFloor == 4).ToArray();
        Assert.Single(events, l => l.Difference == Difference.Choice);
        Assert.Equal(5, events.Count(l => l.Difference == Difference.Extra));
    }

    private static JsonObject Fire(int floor, string action, int hp = 0, string? target = null, bool boss = false)
    {
        var points = new JsonArray();
        var run = new JsonObject
        {
            ["map_point_history"] = new JsonArray(points),
            ["seedline_comparison"] = JsonNode.Parse("""{"schema_version":1,"complete":true,"offers":[]}""")
        };
        for (var i = 1; i <= 10; i++)
        {
            var type = i == floor ? "rest_site" : boss && i == floor + 1 ? "boss" : "monster";
            var stats = new JsonObject { ["hp_healed"] = hp };
            if (type == "rest_site")
            {
                stats["rest_site_choices"] = new JsonArray(action);
                if (target != null) stats["upgraded_cards"] = new JsonArray(target);
            }
            points.Add(new JsonObject { ["rooms"] = new JsonArray(new JsonObject { ["room_type"] = type }),
                ["player_stats"] = new JsonArray(stats) });
        }
        return run;
    }

    [Fact]
    public void OptionalFiresPairAcrossFloorsButNotWithThePreBossFire()
    {
        var a = Fire(6, "HEAL", 12);
        var b = Fire(8, "HEAL", 24);
        var row = Assert.Single(Compare(a, b));
        Assert.Equal(new Line(Section.Campfires, Difference.Result, 6, "+12 HP", 8, "+24 HP"), row);
        Assert.Empty(Compare(a, Fire(8, "HEAL", 12)));
        Assert.Equal(Difference.Partial, Assert.Single(Compare(Fire(6, "SMITH", target: "CARD.A"), Fire(8, "SMITH", target: "CARD.B"))).Difference);
        var boss = Compare(a, Fire(8, "HEAL", boss: true));
        Assert.Equal(2, boss.Length);
        Assert.All(boss, r => Assert.Equal(Difference.Extra, r.Difference));
        Assert.Equal(Difference.Unknown, Assert.Single(Compare(Fire(6, "SMITH"), Fire(8, "SMITH", target: "CARD.B"))).Difference);
    }

    [Fact]
    public void EarlierEndReplacesTheUnvisitedTail()
    {
        var longer = Fire(8, "HEAL");
        var shorter = longer.DeepClone().AsObject();
        var visits = shorter["map_point_history"]![0]!.AsArray();
        while (visits.Count > 5) visits.RemoveAt(visits.Count - 1);
        Assert.Equal(new Line(Section.Coverage, Difference.End, 5, "Run end", 10, "Run end"),
            Assert.Single(Compare(shorter, longer)));
    }

    [Fact]
    public void DuplicateOfferCannotEstablishAChoiceOrAnExtraPicker()
    {
        var run = Runs("branch")[0];
        var other = run.DeepClone().AsObject();
        var offers = other["seedline_comparison"]!["offers"]!.AsArray();
        offers.Add(offers[2]!.DeepClone());
        var rows = Compare(run, other);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(Difference.Unknown, row.Difference));
    }

    [Fact]
    public void MissingHistoryAndUnresolvedOffersCannotEstablishASkip()
    {
        var runs = Runs("branch");
        var other = runs[0].DeepClone().AsObject();
        var first = other["seedline_comparison"]!["offers"]![2]!;
        first["state"] = "unresolved";
        first["actions"] = new JsonArray();
        var line = Assert.Single(Compare(runs[0], other));
        Assert.Equal(Difference.Unknown, line.Difference);
        Assert.Equal("Unresolved", line.Right);
        other.Remove("seedline_comparison");
        Assert.Contains(Compare(runs[0], other), r => r.Section == Section.Coverage && r.Difference == Difference.Unknown);
    }

    [Fact]
    public void ClaimAndTargetChangesAreNotConfusedWithDifferentOffers()
    {
        var run = Runs("branch")[0];
        var other = run.DeepClone().AsObject();
        var chest = other["seedline_comparison"]!["offers"]!.AsArray().First(o => (string?)o!["address"] == """["chest",0]""")!;
        chest["actions"] = new JsonArray();
        other["map_point_history"]![1]![4]!["player_stats"]![0]!["cards_enchanted"]![0]!["card"]!["id"] = "CARD.BASH";
        var rows = Compare(run, other);
        Assert.Contains(rows, r => r.LeftFloor == 10 && r.Difference == Difference.Choice && r.Right.Contains("Unclaimed"));
        Assert.Contains(rows, r => r.LeftFloor == 22 && r.Difference == Difference.Partial && r.Right.Contains("CARD.BASH"));
    }

    [Fact]
    public void DigResultsUseThePairedFireAfterAnExtraVisit()
    {
        var a = Fire(8, "DIG");
        var b = Fire(8, "DIG");
        b["map_point_history"]![0]![5] = Fire(6, "HEAL")["map_point_history"]![0]![5]!.DeepClone();
        foreach (var (run, relic) in new[] { (a, "RELIC.A"), (b, "RELIC.B") })
            run["seedline_comparison"]!["offers"] = JsonNode.Parse("""
                [{"kind":"grant","source":"RelicCmd.Obtain","at":[0,7,0],"items":[{"type":"relic","value":{"id":"RELIC.X"}}],
                  "actions":[{"order":0,"items":[0],"result":"success"}]}]
                """.Replace("RELIC.X", relic));
        Assert.Contains(new Line(Section.Rewards, Difference.Result, 8, "RELIC.A", 8, "RELIC.B"), Compare(a, b));
    }

    [Fact]
    public void FreePickupThenDiscardAgreesWithPassingButUsingThePotionDoesNot()
    {
        var a = Fire(6, "HEAL");
        var records = a["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null,null]],[2,"entry",["POTION.B",null]]]""");
        records["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,0],"potion_uses":[]}]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.A"}}],"actions":[{"order":1,"items":[0],"result":"success"}]},
             {"kind":"reward","source":"PotionReward.OnSelect","address":"B","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.B"}}],"actions":[{"order":2,"items":[0],"result":"success"}]}]
            """);
        var b = a.DeepClone().AsObject();
        b["seedline_comparison"]!["offers"]![0]!["actions"] = new JsonArray();
        var stats = a["map_point_history"]![0]![0]!["player_stats"]![0]!;
        stats["potion_discarded"] = new JsonArray("POTION.A");
        Assert.Empty(Compare(a, b));
        var keepA = a.DeepClone().AsObject();
        keepA["seedline_comparison"]!["potion_belts"]![1]![2]![0] = "POTION.A";
        keepA["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.B");
        var kept = Assert.Single(Compare(keepA, b));
        Assert.Equal("Belt · + POTION.A", kept.Left);
        Assert.Equal("Belt · + POTION.B", kept.Right);
        stats["potion_discarded"] = null;
        stats["potion_used"] = new JsonArray("POTION.A");
        Assert.Equal("Used · POTION.A", Assert.Single(Compare(a, b)).Left);
        b["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_used"] = new JsonArray("POTION.A");
        b["seedline_comparison"]!["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray("POTION.A");
        Assert.Contains(Compare(a, b), r => r.Right == "In combat · POTION.A");
        a["seedline_comparison"]!["combat_hp_loss"] = null;
        Assert.Empty(Compare(a, b));
        stats["potion_used"] = null;
        Assert.Equal("Used · POTION.A", Assert.Single(Compare(a, b)).Right);
        Assert.Equal("Used · POTION.A", Assert.Single(Compare(b, a)).Left);
    }

    [Fact]
    public void MixedCoverageDoesNotMisclassifyDiscardingASecondCopyAfterCombat()
    {
        var run = Fire(6, "HEAL");
        var records = run["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",["POTION.A","POTION.A"]],[1,"victory",["POTION.A",null]],[2,"entry",["POTION.B",null]]]
            """);
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"B","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.B"}}],"actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        var stats = run["map_point_history"]![0]![0]!["player_stats"]![0]!;
        stats["potion_used"] = new JsonArray("POTION.A");
        stats["potion_discarded"] = new JsonArray("POTION.A");
        var legacy = run.DeepClone().AsObject();
        records["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,0],"potion_uses":["POTION.A"]}]""");
        Assert.Empty(Compare(run, legacy));
        Assert.Empty(Compare(legacy, run));
    }
}
