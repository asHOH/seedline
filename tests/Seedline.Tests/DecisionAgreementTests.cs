using System.Text.Json.Nodes;
using Xunit;
using static Seedline.DecisionComparison;

namespace Seedline.Tests;

public partial class DecisionComparisonTests
{
    private static Agreement Measure(JsonObject left, JsonObject right)
    {
        var result = Read(left, right).Agreement;
        Assert.Equal(result, Read(right, left, _ => "localized").Agreement);
        return result;
    }

    [Fact]
    public void RoutePairCountsEachWholeOfferAndOnlyComparableDecisions()
    {
        var runs = Runs("routes");
        // Two of 20 card offers differ by an upgrade. The other 18 add to five comparable prompts.
        // The three acts have 12, 11 and 10 visits, with minimum displacements of 7, 2 and 1.
        var agreement = Measure(runs[0], runs[1]);
        Assert.Equal(new Rate(22, 33), agreement.Route.Composition);
        Assert.Equal(new Rate(17, 22), agreement.Route.Order);
        Assert.Equal((7.25 + 52.0 / 7 + 4.5) / 33, agreement.Route.Score!.Value, 12);
        Assert.Equal(new Agreement(agreement.Route, new(55, 57), new(19, 23), 0, new(UpgradesOnly: 2),
            new(new(18, 20), 1, 6, 16), new(new(17, 18), new(12, 15), new(5, 5))), agreement);
        Assert.Equal(new Rate(57, 79), agreement.RewardCoverage);
        Assert.Equal(new Rate(20, 26), agreement.CardCoverage);
        Assert.Equal(new Rate(37, 37), agreement.ItemsAndGold);
    }

    [Fact]
    public void PerfectMatchesNeedNotHaveHighCoverage()
    {
        var runs = Runs("candy-gem");
        var agreement = Measure(runs[0], runs[1]);
        Assert.Equal(new Rate(57, 57), agreement.Rewards);
        Assert.Equal(new Rate(9, 9), agreement.Details.CardOffers);
        Assert.Equal(new Rate(9, 40), agreement.CardCoverage);
        Assert.Equal(1, agreement.Details.OptionOverlap);
    }

    [Fact]
    public void EachOfferHasEqualWeightEvenWhenExtraPowersChangeMenuSize()
    {
        var runs = Runs("counter-pair");
        var agreement = Measure(runs[0], runs[1]);
        Assert.Equal(new Rate(8, 21), agreement.Details.CardOffers);
        Assert.Equal(new Rate(21, 22), agreement.CardCoverage);
        Assert.Equal((8 + 13 * .75) / 21, agreement.Details.OptionOverlap);
    }

    [Fact]
    public void RouteUsesSymbolsRegardlessOfCoordinatesOrQuestionMarkOutcomesAndOmitsLongerTails()
    {
        var a = Fire(4, "HEAL", boss: true);
        var b = a.DeepClone().AsObject();
        foreach (var run in new[] { a, b })
        {
            run["seedline_comparison"]!["map_coords"] = JsonNode.Parse("[[[1,0],[2,1],[3,2],null,null]]");
            var points = run["map_point_history"]![0]!;
            points[0]!["map_point_type"] = "unknown";
            points[1]!["map_point_type"] = "elite";
            points[2]!["map_point_type"] = "monster";
            points[3]!["map_point_type"] = "rest_site";
            points[4]!["map_point_type"] = "boss";
        }
        var right = b["map_point_history"]![0]!.AsArray();
        right[0]!["rooms"]![0]!["room_type"] = "shop";
        b["seedline_comparison"]!["map_coords"]![0]![1]![0] = 4;
        b["seedline_comparison"]!["map_coords"]![0]![2] = null;
        while (right.Count > 5) right.RemoveAt(5);
        // A shared ?, a branch, a missing coordinate, then the pre-boss fire and boss.
        var route = new RouteAgreement(new(3, 3), new(3, 3), 1);
        Assert.Equal(new Agreement(route, default, default, 0), Measure(a, b));
    }

    private static JsonObject Route(params string[][] acts)
    {
        var run = Fire(0, "", length: 0);
        var history = run["map_point_history"]!.AsArray();
        history.Clear();
        foreach (var act in acts)
        {
            var points = Fire(0, "", length: act.Length + 2)["map_point_history"]![0]!.DeepClone();
            points[0]!["map_point_type"] = "ancient";
            points[1]!["map_point_type"] = "monster";
            for (int i = 0; i < act.Length; i++) points[i + 2]!["map_point_type"] = act[i];
            history.Add(points);
        }
        return run;
    }

    [Fact]
    public void OrderCanSkipARepeatedTypeButCannotPairAcrossActs()
    {
        var a = Route(["monster", "shop", "monster"], ["elite", "shop"], ["monster", "monster", "elite"]);
        var b = Route(["shop", "monster", "elite"], ["shop", "elite"], ["monster", "monster", "unknown"]);
        // Shop then fight survives the shift. Reversing the next two keeps just one.
        // The last act shares only fights. They count in the score but have no order penalty.
        var result = Measure(a, b).Route;
        Assert.Equal(new Rate(6, 8), result.Composition);
        Assert.Equal(new Rate(3, 4), result.Order);
        Assert.Equal((2 + 1.5 + 2) / 8, result.Score);
        var disjoint = Measure(Route(["shop"], ["elite"]), Route(["elite"], ["shop"])).Route;
        Assert.Equal(new Rate(0, 2), disjoint.Composition);
        Assert.Equal(default, disjoint.Order);
        Assert.Equal(0, disjoint.Score);
        var landmarks = Route(Array.Empty<string>());
        Assert.Null(Measure(landmarks, landmarks.DeepClone().AsObject()).Route.Score);
    }

    [Theory]
    [InlineData(1, .9)]
    [InlineData(2, .875)]
    [InlineData(3, .85)]
    [InlineData(4, .825)]
    public void AShopMovingPastMoreFightsCostsMoreForTheSameMixAndOrder(int position, double score)
    {
        string[] original = ["shop", "monster", "monster", "monster", "monster"];
        var other = original.ToArray();
        (other[0], other[position]) = (other[position], other[0]);
        Assert.Equal(new RouteAgreement(new(5, 5), new(4, 5), score), Measure(Route(original), Route(other)).Route);
    }

    [Fact]
    public void SurplusCopiesMinimizeDisplacementIndependentlyOfInOrderMatches()
    {
        // AABCA vs CBAAB. AABC vs CAAB keeps three in order but has distance three.
        // ABCA vs CBAA has distance two, though it keeps only two in order.
        var a = Route(["monster", "monster", "unknown", "elite", "monster"]);
        var b = Route(["elite", "unknown", "monster", "monster", "unknown"]);
        var route = Measure(a, b).Route;
        Assert.Equal(new Rate(4, 5), route.Composition);
        Assert.Equal(new Rate(3, 4), route.Order);
        Assert.Equal(2.0 / 3, route.Score!.Value, 12);
    }

    [Fact]
    public void DistanceUsesOnlySharedVisitsInThisActAndShortActsHaveProportionalWeight()
    {
        // The unmatched ? and rest do not extend the shop's two-position move.
        var a = Route(["shop", "unknown", "monster", "elite"], ["monster"], ["shop"]);
        var b = Route(["monster", "elite", "rest_site", "shop"], ["monster"], ["elite"]);
        var route = Measure(a, b).Route;
        Assert.Equal(new Rate(4, 6), route.Composition);
        Assert.Equal(new Rate(2, 3), route.Order);
        Assert.Equal((2.25 + 1 + 0) / 6, route.Score);
    }

    [Fact]
    public void MissingSymbolsDoNotStandForQuestionMarks()
    {
        var a = Fire(0, "", length: 3);
        var points = a["map_point_history"]![0]!;
        foreach (var point in points.AsArray()) point!["map_point_type"] = "unknown";
        var b = a.DeepClone().AsObject();
        points[0]!.AsObject().Remove("map_point_type");
        points[1]!["map_point_type"] = "unassigned";
        Assert.Equal(new RouteAgreement(new(1, 1), default, 1), Measure(a, b).Route);
    }

    private static JsonObject CardRun()
    {
        var run = Fire(6, "HEAL");
        var records = run["seedline_comparison"]!;
        records["environments"] = JsonNode.Parse("""[{"from":0,"reload":0,"game_build":"test","seedline_version":"0.4.3","mods":[]}]""");
        records["offers"] = JsonNode.Parse("""
            [{"at":[0,0,0],"kind":"reward","source":"CardReward.OnSelect","state":"closed",
              "address":"[\"card triple\",\"IRONCLAD\",\"non-Rare\",0]","alternatives":["Skip"],
              "actions":[{"order":0,"items":[0],"result":"success"}],
              "items":[{"type":"card","value":{"id":"CARD.A"},"entry":"[\"card triple\",\"IRONCLAD\",\"non-Rare\",0,0]"},
                       {"type":"card","value":{"id":"CARD.B"},"entry":"[\"card triple\",\"IRONCLAD\",\"non-Rare\",0,1]"}]}]
            """);
        return run;
    }

    [Fact]
    public void AWholeMenuPairsOnceAcrossFloorsEvenWithoutAResolvedChoice()
    {
        var a = CardRun();
        var b = CardRun();
        var offers = b["seedline_comparison"]!["offers"]!.AsArray();
        var card = offers[0]!;
        card["at"]![1] = 7;
        var items = card["items"]!.AsArray();
        var first = items[0]!;
        items.RemoveAt(0);
        items.Add(first);
        Assert.Equal(new Agreement(default, new(1, 1), new(0, 1), 0, Details: new(new(1, 1), 1),
            Choices: new(new(1, 1), new(0, 1), default)), Measure(a, b));
        card["actions"]![0]!["items"]![0] = 1;
        Assert.Equal(new Rate(1, 1), Measure(a, b).Decisions);
        Assert.Equal(new DecisionDetails(new(1, 1), new(1, 1), default), Measure(a, b).Choices);
        card["actions"] = new JsonArray();
        Assert.Equal(new Rate(0, 1), Measure(a, b).Decisions); // Unopened counts as Skip.
        Assert.Equal(new DecisionDetails(new(0, 1), default, default), Measure(a, b).Choices);
        card["state"] = "unresolved";
        Assert.Equal(new Agreement(default, new(1, 1), default, 0, Details: new(new(1, 1), 1)), Measure(a, b));
        offers.Add(card.DeepClone());
        Assert.Equal(new Agreement(default, default, default, 0), Measure(a, b));
    }

    [Fact]
    public void AChangedOfferExcludesEvenMatchingChoicesAndOnlyIdentifiableConflictsAreFlagged()
    {
        var a = CardRun();
        var b = CardRun();
        var records = b["seedline_comparison"]!;
        var items = records["offers"]![0]!["items"]!;
        items[1]!["value"]!["current_upgrade_level"] = 1;
        var changed = new Agreement(default, new(0, 1), default, 0, new(DifferentCards: 1), new(new(0, 1), .5));
        Assert.Equal(changed with { Breakdown = new(UpgradesOnly: 1), Details = new(new(0, 1), 1) }, Measure(a, b));
        items[1]!["value"]!["id"] = "CARD.C";
        var conflict = changed with { Unexplained = 1, Breakdown = default };
        Assert.Equal(conflict, Measure(a, b));
        items[0]!["value"]!["id"] = "CARD.D";
        Assert.Equal(conflict with { Details = new(new(0, 1), 0) }, Measure(a, b));
        items[0]!["value"]!["id"] = "CARD.A";
        records["complete"] = false;
        Assert.Equal(changed with { Details = new(new(0, 1), .5, Incomplete: true) }, Measure(a, b));
        Assert.Equal(default, Measure(a, b).RewardCoverage);
        records["complete"] = true;
        records["environments"]![0]!["game_build"] = "another";
        Assert.Equal(changed, Measure(a, b));
        records["environments"]![0]!["game_build"] = "test";
        items[1]!.AsObject().Remove("entry");
        Assert.Equal(changed, Measure(a, b));
        var rug = new JsonArray("Rug colorless identity", (string)a["seedline_comparison"]!["offers"]![0]!["items"]![1]!["entry"]!).ToJsonString();
        a["seedline_comparison"]!["offers"]![0]!["items"]![1]!["entry"] = rug;
        items[1]!["entry"] = rug;
        Assert.Equal(changed, Measure(a, b));
    }

    [Fact]
    public void CoverageCountsKnownMenusBeforeFilteringButExcludesTailsAndAmbiguousDraws()
    {
        var a = CardRun();
        var b = Fire(0, "", length: 2);
        var menu = a["seedline_comparison"]!["offers"]![0]!;
        menu["actions"] = new JsonArray();
        menu["state"] = "unresolved";
        Assert.Equal(new Rate(0, 1), Measure(a, b).CardCoverage);
        menu["at"]![1] = 7;
        Assert.Equal(default, Measure(a, b).CardCoverage);
        var offers = b["seedline_comparison"]!["offers"]!.AsArray();
        offers.Add(menu.DeepClone());
        offers[0]!["at"]![1] = 0;
        Assert.Equal(new Rate(1, 1), Measure(a, b).CardCoverage);
        AddRelicDraw(a, 0, 1, "RELIC.TEST", "RELIC.A", 0);
        Assert.Equal(new Rate(1, 2), Measure(a, b).RewardCoverage);
        AddRelicDraw(b, 0, 1, "RELIC.TEST", "RELIC.A", 0);
        offers.Add(offers[1]!.DeepClone());
        Assert.Equal(new Rate(1, 1), Measure(a, b).RewardCoverage);
    }

    [Fact]
    public void LegacyPickerGrantDoesNotProveAnExtraMenu()
    {
        var a = CardRun();
        var offer = a["seedline_comparison"]!["offers"]![0]!;
        offer["source"] = "RELIC.HEFTY_TABLET";
        offer["address"] = """["card triple","IRONCLAD","Rare",0]""";
        offer["items"]![1]!["entry"] = """["card triple","IRONCLAD","Rare",0,1]""";
        var b = a.DeepClone().AsObject();
        var grant = b["seedline_comparison"]!["offers"]![0]!;
        grant["kind"] = "grant";
        grant["items"]!.AsArray().RemoveAt(0);
        grant["address"] = grant["items"]![0]!["entry"]!.DeepClone();
        Assert.Equal(default, Measure(a, b).CardCoverage);

        // A skip could leave just the native receipt for the relic.
        b["seedline_comparison"]!["offers"] = new JsonArray();
        b["map_point_history"]![0]![0]!["player_stats"]![0]!["relic_choices"] =
            JsonNode.Parse("""[{"choice":"RELIC.HEFTY_TABLET","was_picked":true}]""");
        Assert.True(Measure(a, b).Details.Incomplete);
        Assert.Equal(default, Measure(a, b).CardCoverage);
    }

    [Fact]
    public void OverlapPreservesBundlesAndCopiesButIgnoresActionsAndCardVariants()
    {
        var a = CardRun();
        var b = CardRun();
        var first = a["seedline_comparison"]!["offers"]![0]!;
        var second = b["seedline_comparison"]!["offers"]![0]!;
        second["alternatives"] = new JsonArray("REROLL");
        second["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        second["items"]![0]!["value"]!["enchantment"] = JsonNode.Parse("""{"id":"ENCHANTMENT.GLAM"}""");
        Assert.Equal(1, Measure(a, b).Details.OptionOverlap);
        first["bundles"] = JsonNode.Parse("[[0,1]]");
        Assert.Equal(0, Measure(a, b).Details.OptionOverlap);
        second["bundles"] = JsonNode.Parse("[[1,0]]");
        Assert.Equal(1, Measure(a, b).Details.OptionOverlap);
        first.AsObject().Remove("bundles");
        second.AsObject().Remove("bundles");
        first["items"]![1]!["value"]!["id"] = "CARD.A";
        Assert.Equal(.5, Measure(a, b).Details.OptionOverlap);
        foreach (var offer in new[] { first, second })
            offer["items"]!.AsArray().Add(JsonNode.Parse("""{"type":"card","value":{"id":"CARD.A"}}"""));
        Assert.Equal(2.0 / 3, Measure(a, b).Details.OptionOverlap);
    }

    [Fact]
    public void UpgradeAndEnchantmentCountsRequireOneUnambiguousDifferencePerOffer()
    {
        var a = CardRun();
        var b = CardRun();
        var first = a["seedline_comparison"]!["offers"]![0]!["items"]!;
        var second = b["seedline_comparison"]!["offers"]![0]!["items"]!;
        var enchantment = JsonNode.Parse("""{"id":"ENCHANTMENT.NIMBLE","amount":1}""")!;
        second[0]!["value"]!["enchantment"] = enchantment;
        second[1]!["value"]!["enchantment"] = enchantment.DeepClone();
        Assert.Equal(new RewardBreakdown(EnchantmentsOnly: 1), Measure(a, b).Breakdown);
        second[0]!["value"]!["current_upgrade_level"] = 1;
        Assert.Equal(1, Measure(a, b).Other);

        // [A+, enchanted A] versus [enchanted A+, A] matches after either omission.
        foreach (var items in new[] { first, second }) items[1]!["value"]!["id"] = "CARD.A";
        first[0]!["value"]!["current_upgrade_level"] = 1;
        first[1]!["value"]!["enchantment"] = enchantment.DeepClone();
        second[1]!["value"]!.AsObject().Remove("enchantment");
        Assert.Equal(1, Measure(a, b).Other);
    }

    [Fact]
    public void ChangedMenusKeepBundleBoundariesDuplicateCountsAndSkip()
    {
        var a = CardRun();
        var b = CardRun();
        var first = a["seedline_comparison"]!["offers"]![0]!;
        var second = b["seedline_comparison"]!["offers"]![0]!;
        first["bundles"] = JsonNode.Parse("[[0,1]]");
        second["bundles"] = JsonNode.Parse("[[1,0]]");
        second["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        second["alternatives"] = new JsonArray("Skip", "REROLL", "SACRIFICE");
        Assert.Equal(new RewardBreakdown(UpgradesOnly: 1), Measure(a, b).Breakdown);
        second["alternatives"] = new JsonArray("REROLL");
        Assert.Equal(1, Measure(a, b).Other);
        second["alternatives"] = new JsonArray("Skip");
        second["bundles"] = JsonNode.Parse("[[0],[1]]");
        Assert.Equal(1, Measure(a, b).Other);
        second["bundles"] = JsonNode.Parse("[[0,1,2]]");
        second["items"]!.AsArray().Add(JsonNode.Parse("""{"type":"card","value":{"id":"CARD.A"}}"""));
        Assert.Equal(new RewardBreakdown(DifferentCards: 1), Measure(a, b).Breakdown);
    }

    [Fact]
    public void IndividualPermanentCardDrawsUseTheSameStateChecks()
    {
        var a = CardRun();
        var draw = ToothGrant("CARD.ANGER", """["permanent card identity","IRONCLAD_CARD_POOL",0]""", 0, "CardPileCmd.Add");
        draw["at"] = new JsonArray(0, 1, 0);
        a["seedline_comparison"]!["offers"] = new JsonArray(draw);
        var b = a.DeepClone().AsObject();
        var card = b["seedline_comparison"]!["offers"]![0]!["items"]![0]!["value"]!.AsObject();
        card.Remove("current_upgrade_level");
        Assert.Equal(new RewardBreakdown(UpgradesOnly: 1), Measure(a, b).Breakdown);
        card["enchantment"] = JsonNode.Parse("""{"id":"ENCHANTMENT.NIMBLE"}""");
        Assert.Equal(1, Measure(a, b).Other);
        card["current_upgrade_level"] = 1;
        Assert.Equal(new RewardBreakdown(EnchantmentsOnly: 1), Measure(a, b).Breakdown);
    }

    [Fact]
    public void OptionalPicksRequireSkipAndExcludeSpecialMenusFromBothCardRates()
    {
        var a = CardRun();
        var b = CardRun();
        var first = a["seedline_comparison"]!["offers"]![0]!.AsObject();
        var second = b["seedline_comparison"]!["offers"]![0]!.AsObject();
        first["alternatives"] = new JsonArray("Skip", "SACRIFICE");
        Assert.Equal(default, Measure(a, b).Choices);
        first["actions"] = JsonNode.Parse("""[{"items":[],"alternative":"SACRIFICE","order":0,"result":"success"}]""");
        second["actions"] = JsonNode.Parse("""[{"items":[],"alternative":"Skip","order":0,"result":"success"}]""");
        var skipped = Measure(a, b);
        Assert.Equal(new Rate(1, 1), skipped.Decisions);
        Assert.Equal(default, skipped.Choices);

        first.Remove("alternatives");
        second.Remove("alternatives");
        first["actions"] = JsonNode.Parse("""[{"items":[0],"order":0,"result":"success"}]""");
        second["actions"] = first["actions"]!.DeepClone();
        Assert.Equal(new Rate(1, 1), Measure(a, b).Decisions);
        Assert.Equal(default, Measure(a, b).Choices);
        first["source"] = "RELIC.LEAD_PAPERWEIGHT";
        second["source"] = "RELIC.LEAD_PAPERWEIGHT";
        second["actions"] = JsonNode.Parse("""[{"items":[],"alternative":"Skip","order":0,"result":"success"}]""");
        Assert.Equal(new DecisionDetails(new(0, 1), default, default), Measure(a, b).Choices);
    }

    [Fact]
    public void MultiPickCountsPartialAgreementOnceAndNeedsTheSameSelectionRules()
    {
        var a = CardRun();
        var first = a["seedline_comparison"]!["offers"]![0]!.AsObject();
        first["source"] = "RELIC.SEA_GLASS";
        first.Remove("alternatives");
        var b = a.DeepClone().AsObject();
        var single = Measure(a, b);
        Assert.Equal(new Rate(1, 1), single.Decisions);
        Assert.Equal(default, single.Choices);
        var second = b["seedline_comparison"]!["offers"]![0]!;
        second["actions"]![0]!["items"] = new JsonArray(0, 1);
        Assert.Equal(new Agreement(default, new(1, 1), new(0, 1), 0, Details: new(new(1, 1), 1)), Measure(a, b));
        first["source"] = "RELIC.HEFTY_TABLET";
        Assert.Equal(new Agreement(default, new(1, 1), default, 0, Details: new(new(1, 1), 1)), Measure(a, b));
    }

    [Fact]
    public void ARealRerollAndItsCrossFloorReplacementAreEachOneOpportunity()
    {
        static JsonObject Sample(JsonObject run, params int[] points)
        {
            var records = run["seedline_comparison"]!.AsObject();
            var cards = points.SelectMany(point => RunComparisonOffer.AtPoint(records, 1, point))
                .Where(o => (string?)o["source"] == "CardReward.OnSelect");
            var sample = Fire(6, "HEAL");
            var offers = sample["seedline_comparison"]!["offers"]!.AsArray();
            foreach (var card in cards)
            {
                var copy = card.DeepClone();
                copy["at"]![0] = 0;
                if (copy["parent"] is { } parent) parent["offer"] = 0;
                offers.Add(copy);
            }
            return sample;
        }
        var runs = Runs("natural-drift");
        var a = Sample(runs[0], 1);
        var b = Sample(runs[1], 1, 5);
        Assert.Equal(new Agreement(default, new(2, 2), new(1, 2), 0, Details: new(new(2, 2), 1),
            Choices: new(new(1, 1), default, default)), Measure(a, b));
        a["seedline_comparison"]!["offers"]![1]!["actions"] = new JsonArray();
        Assert.Equal(new Agreement(default, new(2, 2), new(0, 1), 0, Details: new(new(2, 2), 1)), Measure(a, b));
    }

    [Fact]
    public void DrawsAndGoldCountBeforeHidingMatchesOrResolvingClaimsAndBelts()
    {
        var a = DropRun("10");
        AddRelicDraw(a, 0, 1, "RELIC.TEST", "RELIC.A", 0);
        var offers = a["seedline_comparison"]!["offers"]!.AsArray();
        offers.Add(JsonNode.Parse("""
            {"at":[0,1,0],"kind":"reward","source":"GoldReward.OnSelect","state":"closed",
             "address":"[\"gold reward\",\"normal\",0]","items":[{"type":"gold","value":14}],
             "actions":[{"order":2,"items":[0],"result":"success"}]}
            """));
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!["offers"]!;
        other.AsArray().RemoveAt(2);
        Assert.Equal(new Rate(2, 3), Measure(a, b).RewardCoverage);
        other.AsArray().Add(offers[2]!.DeepClone());
        other[0]!["kind"] = "grant";
        other[0]!["actions"] = other[1]!["actions"]!.DeepClone();
        other[1]!["kind"] = "reward";
        other[1]!["actions"] = new JsonArray();
        Assert.Equal(new Agreement(default, new(3, 3), default, 0), Measure(a, b));
        other[2]!["items"]![0]!["value"] = 15;
        Assert.Equal(new RewardBreakdown(GoldAmount: 1), Measure(a, b).Breakdown);
        other[2]!["items"]![0]!["value"] = 14;
        other[2]!["actions"] = new JsonArray();
        other[0]!["items"]![0]!["value"]!["id"] = "POTION.B";
        Assert.Equal(new Rate(2, 3), Measure(a, b).Rewards);
        other[0]!["actions"] = new JsonArray();
        Assert.Equal(new Rate(2, 2), Measure(a, b).Rewards);
        foreach (var side in new[] { offers, other }) side[2]!["address"] = "[\"history\",\"reward\",\"GoldReward\",0]";
        Assert.Equal(new Rate(1, 1), Measure(a, b).Rewards);
    }

    [Fact]
    public void ToyBoxCountsEachSharedDrawEvenAgainstOrdinaryRewards()
    {
        var runs = Runs("ordinals");
        Agreement Score() => Measure(runs[0], runs[1]);
        Assert.Equal(new Rate(77, 77), Score().Rewards);
        var offers = ToyBoxOffers(runs[1]);
        var ice = offers[0]["items"]![0]!["value"]!;
        ice["props"] = null;
        var changed = Score();
        Assert.Equal(new Rate(76, 77), changed.Rewards);
        Assert.Equal(1, changed.Unchecked);
        Assert.Equal(new RewardBreakdown(RelicState: 1), changed.Breakdown);
        var mask = offers[1]["items"]![0]!["value"]!;
        var wax = mask["props"];
        mask["props"] = null;
        var two = Score();
        Assert.Equal(new Rate(75, 77), two.Rewards);
        Assert.Equal((2, 2, 0), (two.Unchecked, two.Breakdown.RelicState, two.Other));
        mask["props"] = wax;
        ice["id"] = "RELIC.STRAWBERRY";
        var conflict = changed with { Unexplained = 1, Breakdown = default };
        Assert.Equal(conflict, Score());
        foreach (var offer in offers) offer["source"] = "RelicReward.OnSelect";
        Assert.Equal(conflict, Score());
        runs[1]["seedline_comparison"]!["environments"]![0]!["game_build"] = "another";
        Assert.Equal(changed with { Breakdown = default }, Score());
        Assert.Equal(1, Score().Other);
    }

    [Fact]
    public void RelicTraderCountsOfferedReplacementsNotPaymentsOrJustTheSelectedTrade()
    {
        var trade = Runs("routes")[0]["seedline_comparison"]!["offers"]!.AsArray()
            .Single(o => (string?)o!["kind"] == "trade")!.DeepClone();
        var a = Fire(6, "HEAL");
        a["map_point_history"]![0]![0]!["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.RELIC_TRADER"}""");
        trade["at"] = new JsonArray(0, 0, 0);
        a["seedline_comparison"]!["offers"]!.AsArray().Add(trade);
        var b = a.DeepClone().AsObject();
        var items = trade["items"]!;
        items[0]!["original"]!["id"] = "RELIC.STRAWBERRY";
        Assert.Equal(new Rate(3, 3), Measure(a, b).Rewards);
        items[0]!["value"]!["id"] = "RELIC.STRAWBERRY";
        Assert.Equal(new Rate(2, 3), Measure(a, b).Rewards);
        items[1]!["entry"] = items[0]!["entry"]!.DeepClone();
        Assert.Equal(new Rate(1, 1), Measure(a, b).Rewards);
    }

    [Fact]
    public void MatchingDrawAddressesDoNotTurnFailedGrantsOrShopStockIntoRewards()
    {
        var a = Fire(6, "HEAL");
        AddRelicDraw(a, 0, 1, "RELIC.TEST", "RELIC.A", 0);
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!["offers"]![0]!;
        Assert.Equal(new Rate(1, 1), Measure(a, b).Rewards);
        other["actions"]![0]!["result"] = "failed";
        Assert.Equal(default, Measure(a, b).Rewards);
        other["kind"] = "shop";
        other["items"]![0]!["slot"] = 0;
        other["actions"]![0]!["result"] = "bought";
        Assert.Equal(default, Measure(a, b).Rewards);
    }

    [Fact]
    public void EventsCountIndividualPromptsBeforeGroupingButNotForcedOrChangedMenus()
    {
        var a = Fire(6, "HEAL");
        a["map_point_history"]![0]![0]!["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.TEST"}""");
        a["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":["A","B"],"chosen":0},
             {"at":[0,0,0],"options":["C","D"],"chosen":0},
             {"at":[0,0,0],"options":["E","F"],"chosen":0,"locked":[1]}]
            """);
        var b = a.DeepClone().AsObject();
        var page = b["seedline_comparison"]!["event_menus"]![1]!;
        Assert.Equal(new Rate(2, 2), Measure(a, b).Decisions);
        page["chosen"] = 1;
        Assert.Equal(new Rate(1, 2), Measure(a, b).Decisions);
        Assert.Equal(new DecisionDetails(default, default, new(1, 2)), Measure(a, b).Choices);
        page["options"]![0] = "X";
        Assert.Equal(new Rate(1, 1), Measure(a, b).Decisions);
        Assert.Equal(new Rate(1, 1), Measure(a, b).Choices.Prompts);
    }
}
