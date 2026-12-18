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
        Assert.Contains(cards, r => r.RightFloor == 19 && r.Right == "CARD.BURNING_PACT+" && r.Left == "Skipped" &&
            r.LeftDetail.Options == "CARD.BURNING_PACT" && r.RightDetail.Options == null);
        Assert.Contains(rows, r => r.Section == Section.Shops && r.LeftFloor == 15 && r.RightFloor == 4 && r.Difference == Difference.Partial);
        Assert.Contains(rows, r => r.Section == Section.Shops && r.LeftFloor == 37 &&
            r.Left.Contains("Removal (75)") && r.Right.Contains("Removal (50)"));
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && (r.LeftFloor is 7 or 10 || r.RightFloor is 10 or 12));
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.LeftFloor == 19);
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
            new Line(r.Section, r.Difference, r.RightFloor, r.Right, r.LeftFloor, r.Left,
                r.RightDetail, r.LeftDetail, r.Action)).OrderBy(r => r.ToString()));
    }

    [Fact]
    public void RerollIsAnAlternativeAndDoesNotDuplicateTheReplacement()
    {
        var runs = Runs("natural-drift");
        var cards = Compare(runs[0], runs[1]).Where(r => r.Section == Section.Cards).ToArray();
        var row = Assert.Single(cards, r => r.LeftFloor == 19);
        Assert.Equal(Difference.Offer, row.Difference);
        Assert.Contains("Rerolled", row.Left);
        Assert.Null(row.LeftDetail.Options);
        Assert.Contains("TAUNT", row.Right);
        Assert.DoesNotContain(cards, r => r.RightFloor == 23);
    }

    [Fact]
    public void CardOfferKeepsItsCombatRoomInsideAnEvent()
    {
        var runs = Runs("natural-drift");
        var action = runs[0]["seedline_comparison"]!["offers"]!.AsArray().Single(o =>
            o!["at"]![0]!.GetValue<int>() == 0 && o["at"]![1]!.GetValue<int>() == 12 &&
            o["at"]![2]!.GetValue<int>() == 1 && (string?)o["source"] == "CardReward.OnSelect")!;
        action["actions"]![0]!["items"]![0] = 1;
        var row = Assert.Single(Compare(runs[0], runs[1]), l => l.Section == Section.Cards && l.LeftFloor == 13);
        Assert.Equal(1, row.LeftDetail.Room);
        Assert.Equal(0, row.RightDetail.Room);
        Assert.Equal("CARD.FLAME_BARRIER", row.Left);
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
    public void ChangedGoldAmountAppearsOnlyOncePerSide()
    {
        var run = Runs("branch")[0];
        var other = run.DeepClone().AsObject();
        var offer = other["seedline_comparison"]!["offers"]!.AsArray().First(o =>
            (string?)o!["source"] == "GoldReward.OnSelect")!;
        offer["items"]![0]!["value"] = 12;
        Assert.Equal(new Line(Section.Rewards, Difference.Offer, 2, "14 Gold", 2, "12 Gold"),
            Assert.Single(Compare(run, other)));
    }

    [Fact]
    public void RecoveryComparesTheChangeFromTheftToTheNextDeck()
    {
        var runs = Runs("branch");
        var left = runs[0];
        var right = runs[1];
        var before = right["map_point_history"]![1]![1]!["player_stats"]![0]!["cards_removed"]![0]!;
        var offer = right["seedline_comparison"]!["offers"]!.AsArray().OfType<JsonObject>()
            .Single(RunComparisonOffer.IsReturnedCard);
        var original = offer["items"]![0]!["value"]!;
        var returned = ReturnState(right);
        foreach (var snapshot in new[] { before, original, returned }) snapshot["id"] = "CARD.HEADBUTT";
        // Both cards come back unchanged, despite different IDs, starting upgrades and acquisition floors.
        Assert.Empty(Recoveries(left, right));
        // CardsGained and the special reward both predate on-add upgrades.
        ReturnState(left)["current_upgrade_level"] = 1;
        var row = Assert.Single(Recoveries(left, right));
        Assert.Equal(Difference.Result, row.Difference);
        Assert.Equal("CARD.FLASH_OF_STEEL → CARD.FLASH_OF_STEEL+", row.Left);
        Assert.Equal("CARD.HEADBUTT+ → CARD.HEADBUTT+", row.Right);
        before.AsObject().Remove("current_upgrade_level");
        original.AsObject().Remove("current_upgrade_level");
        Assert.Empty(Recoveries(left, right));
        returned["enchantment"] = new JsonObject { ["id"] = "ENCHANTMENT.NIMBLE" };
        Assert.Contains("NIMBLE", Assert.Single(Recoveries(left, right)).Right);
        ReturnState(left)["enchantment"] = returned["enchantment"]!.DeepClone();
        Assert.Empty(Recoveries(left, right));
    }

    private static JsonNode ReturnState(JsonObject run) => run["seedline_comparison"]!["inventories"]!["states"]!.AsArray()
        .Single(c => (string?)c!["id"] == "CARD.FLASH_OF_STEEL" && (int?)c["floor_added_to_deck"] == 19)!;

    private static Line[] Recoveries(JsonObject left, JsonObject right) => Compare(left, right)
        .Where(r => r.Section == Section.Rewards && r.LeftFloor == 19).ToArray();

    [Fact]
    public void ExpiringCurseInTheHopperFightIsNotATheft()
    {
        var runs = Runs("branch");
        var removed = runs[1]["map_point_history"]![1]![1]!["player_stats"]![0]!["cards_removed"]!.AsArray();
        removed.Add(new JsonObject { ["id"] = "CARD.GUILTY" });
        Assert.Empty(Recoveries(runs[0], runs[1]));
        removed.RemoveAt(0);
        foreach (var run in runs)
        {
            var offers = run["seedline_comparison"]!["offers"]!.AsArray();
            offers.Remove(offers.OfType<JsonObject>().Single(RunComparisonOffer.IsReturnedCard));
        }
        Assert.DoesNotContain(Compare(runs[0], runs[1]), l => l.Section == Section.Rewards &&
            (l.LeftFloor == 19 || l.RightFloor == 19));
    }

    [Fact]
    public void TheftDistinguishesLossUnclaimedAndUnknownRecovery()
    {
        var runs = Runs("branch");
        var right = runs[1];
        var offers = right["seedline_comparison"]!["offers"]!.AsArray();
        var offer = offers.OfType<JsonObject>().Single(RunComparisonOffer.IsReturnedCard);
        offer["source"] = "SpecialCardReward.OnSelect";
        Assert.Empty(Recoveries(runs[0], right));
        Assert.DoesNotContain(Compare(runs[0], right), r => r.Section == Section.Cards && r.Right.Contains("FLASH_OF_STEEL"));
        var states = right["seedline_comparison"]!["inventories"]!["states"]!.AsArray();
        var deck = right["seedline_comparison"]!["inventories"]!["rows"]!.AsArray()
            .Single(row => (int)row![0]! == 20 && (string?)row[1] == "entry")![2]!.AsArray();
        deck.Add(states.Count);
        states.Add(new JsonObject { ["floor_added_to_deck"] = 19, ["id"] = "CARD.FLASH_OF_STEEL" });
        Assert.Equal(Difference.Unknown, Assert.Single(Recoveries(runs[0], right)).Difference);
        right["seedline_comparison"]!.AsObject().Remove("inventories");
        Assert.Equal(Difference.Unknown, Assert.Single(Recoveries(runs[0], right)).Difference);
        offer["actions"] = new JsonArray();
        offer["state"] = "unresolved";
        Assert.Equal(Difference.Unknown, Assert.Single(Recoveries(runs[0], right)).Difference);
        offer["state"] = "closed";
        Assert.Contains("Unclaimed", Assert.Single(Recoveries(runs[0], right)).Right);
        offers.Remove(offer);
        right["map_point_history"]![1]![1]!["player_stats"]![0]!["stolen_loot"] = 1;
        Assert.Contains("Lost", Assert.Single(Recoveries(runs[0], right)).Right);
    }

    [Fact]
    public void RelicClaimsFollowTheDrawAcrossElitesChestsAndGrants()
    {
        var runs = Runs("branch");
        var chest = runs[1]["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["address"] == """["chest",0]""")!;
        var elite = runs[0]["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["address"] ==
            """["relic identity","generic","Common",0]""")!;
        Line[] Claims() => Compare(runs[0], runs[1]).Where(r => r.Section == Section.Rewards &&
            (r.LeftFloor is 7 or 10 || r.RightFloor is 10 or 12)).ToArray();
        chest["actions"] = new JsonArray();
        Assert.Equal(new Line(Section.Rewards, Difference.Choice, 7, "RELIC.BOOK_OF_FIVE_RINGS",
            10, "RELIC.BOOK_OF_FIVE_RINGS · Unclaimed"), Assert.Single(Claims()));
        elite["kind"] = "grant";
        elite["source"] = "RelicCmd.Obtain";
        Assert.Equal(Difference.Result, Assert.Single(Claims()).Difference);
        chest["actions"] = elite["actions"]!.DeepClone();
        Assert.Empty(Claims());
        chest["items"]![0]!["value"]!["id"] = "RELIC.OTHER";
        Assert.True(Assert.Single(Claims()) is { LeftFloor: 7, RightFloor: 10, Right: "RELIC.OTHER" });
    }

    [Fact]
    public void PotionChecksAndDrawsCanMoveIndependently()
    {
        var a = Fire(6, "HEAL");
        var records = a["seedline_comparison"]!;
        records["potion_drops"] = JsonNode.Parse("""[[[0,0,0],0,true],[[0,1,0],1,true],[[0,2,0],2,false]]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","at":[0,0,0],"state":"closed","address":"A",
              "items":[{"type":"potion","entry":"[\"potion identity\",\"generic\",\"Common\",0]","value":{"id":"POTION.A"}}],"actions":[]},
             {"kind":"reward","source":"PotionReward.OnSelect","at":[0,1,0],"state":"closed","address":"B",
              "items":[{"type":"potion","entry":"[\"potion identity\",\"generic\",\"Common\",1]","value":{"id":"POTION.B"}}],"actions":[]}]
            """);
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!;
        other["potion_drops"]![0]![2] = false;
        other["potion_drops"]![2]![2] = true;
        other["offers"]![0]!["at"]![1] = 1;
        other["offers"]![1]!["at"]![1] = 2;
        Assert.Equal([
            new Line(Section.Potions, Difference.Result, 1, "POTION.A", 1, "No drop"),
            new Line(Section.Potions, Difference.Result, 3, "No drop", 3, "POTION.B")], Compare(a, b));
        other["offers"]![0]!["items"]![0]!["value"]!["id"] = "POTION.C";
        Assert.Contains(new Line(Section.Potions, Difference.Result, 1, "POTION.A", 2, "POTION.C"), Compare(a, b));
    }

    [Fact]
    public void FailedPotionGrantDoesNotConsumeTheNextDraw()
    {
        var run = Runs("branch")[0];
        var other = run.DeepClone().AsObject();
        var offers = other["seedline_comparison"]!["offers"]!.AsArray();
        var preview = offers.First(o => (string?)o!["source"] == "PotionReward.OnSelect")!.DeepClone();
        preview["kind"] = "grant";
        preview["source"] = "RELIC.PHIAL_HOLSTER";
        preview["at"]![1] = 0;
        preview["actions"]![0]!["result"] = "failed";
        offers.Insert(0, preview);
        Assert.DoesNotContain(Compare(run, other), r => r.Section == Section.Potions);
        preview["actions"]![0]!["result"] = "success";
        var duplicates = Compare(run, other).Where(r => r.Section == Section.Potions).ToArray();
        Assert.Equal(2, duplicates.Length);
        Assert.All(duplicates, row => Assert.Equal(Difference.Unknown, row.Difference));
    }

    [Fact]
    public void OnlyTheUnpairedLeafyPoulticeDrawShowsItsResult()
    {
        var runs = Runs("leaf-draw");
        var effects = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Rewards && r.LeftFloor == 1);
        Assert.Contains("Transform · CARD.STRIKE_IRONCLAD", effects.Left);
        Assert.Contains("CARD.DEFEND_IRONCLAD → CARD.ANGER", effects.Left);
        Assert.DoesNotContain("PYRE", effects.Left + effects.Right);
    }

    [Fact]
    public void RandomTransformAndDirectAdditionShareTheResultButNotATarget()
    {
        var a = Fire(6, "HEAL");
        a["seedline_comparison"]!["offers"] = JsonNode.Parse("""
            [{"kind":"transform","source":"RELIC.LEAFY_POULTICE","at":[0,0,0],"state":"closed","address":"A",
              "items":[{"type":"card","entry":"[\"permanent card identity\",\"IRONCLAD_CARD_POOL\",0]",
              "original":{"id":"CARD.STRIKE_IRONCLAD"},"value":{"id":"CARD.STOKE"}}],
              "actions":[{"order":0,"items":[0],"result":"success"}]}]
            """);
        var b = a.DeepClone().AsObject();
        var grant = b["seedline_comparison"]!["offers"]![0]!;
        grant["kind"] = "grant";
        grant["source"] = "RELIC.ARCANE_SCROLL";
        grant["at"]![1] = 1;
        grant["items"]![0]!.AsObject().Remove("original");
        Assert.DoesNotContain(Compare(a, b), r => r.Left.Contains("STOKE") || r.Right.Contains("STOKE"));
        grant["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        Assert.Contains(new Line(Section.Rewards, Difference.Result, 1, "CARD.STOKE", 2, "CARD.STOKE+"), Compare(a, b));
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
        Assert.Equal("Belt", kept.Action);
        Assert.Equal("+ POTION.A", kept.Left);
        Assert.Equal("+ POTION.B", kept.Right);
        stats["potion_discarded"] = null;
        stats["potion_used"] = new JsonArray("POTION.A");
        Assert.True(Assert.Single(Compare(a, b)) is { Action: "Used", Left: "POTION.A" });
        b["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_used"] = new JsonArray("POTION.A");
        b["seedline_comparison"]!["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray("POTION.A");
        Assert.Contains(Compare(a, b), r => r is { Action: "In combat", Right: "POTION.A" });
        a["seedline_comparison"]!["combat_hp_loss"] = null;
        Assert.Empty(Compare(a, b));
        stats["potion_used"] = null;
        Assert.True(Assert.Single(Compare(a, b)) is { Action: "Used", Right: "POTION.A" });
        Assert.True(Assert.Single(Compare(b, a)) is { Action: "Used", Left: "POTION.A" });
    }

    [Fact]
    public void MixedCoverageDoesNotMisclassifyDiscardingASecondCopyAfterCombat()
    {
        var run = Fire(6, "HEAL");
        var records = run["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",["POTION.A","POTION.A"]],[1,"victory",["POTION.A",null]],[2,"entry",[null,"POTION.B"]]]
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

        // B occupies the same slot in both runs. Only the second A was kept in one of them.
        legacy["seedline_comparison"]!["potion_belts"]![2]![2]![0] = "POTION.A";
        legacy["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = null;
        var difference = new Line(Section.Potions, Difference.Result, 1, "Belt · − POTION.A · + POTION.B", 1, "Belt · + POTION.B");
        Assert.Equal(difference, Assert.Single(Compare(run, legacy)));
        Assert.Equal(difference with { Left = difference.Right, Right = difference.Left }, Assert.Single(Compare(legacy, run)));
        legacy["seedline_comparison"]!["combat_hp_loss"] = records["combat_hp_loss"]!.DeepClone();
        Assert.Equal(difference with { Difference = Difference.Partial }, Assert.Single(Compare(run, legacy)));

        // Both drink the remaining A after victory. A combat discard in one run is not a second use.
        records["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray();
        legacy["seedline_comparison"]!["combat_hp_loss"] = null;
        legacy["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",["POTION.A",null]],[1,"victory",["POTION.A",null]],[2,"entry",[null,"POTION.B"]]]
            """);
        Assert.Empty(Compare(run, legacy));
        Assert.Empty(Compare(legacy, run));
    }
}
