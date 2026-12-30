using System.Text.Json.Nodes;
using Xunit;
using static Seedline.DecisionComparison;

namespace Seedline.Tests;

public class DecisionComparisonTests
{
    private static JsonObject[] Runs(string set) => Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, set), "*.run")
        .Order().Select(path => JsonNode.Parse(File.ReadAllText(path))!.AsObject()).ToArray();

    private static Line[] Compare(JsonObject a, JsonObject b, Func<string, string>? name = null)
    {
        static JsonObject? Records(JsonObject run) =>
            RunComparisonOffer.WithEventPickup(run, run["seedline_comparison"] as JsonObject);
        var columns = Enumerable.Range(0, Math.Max(a["map_point_history"]!.AsArray().Count, b["map_point_history"]!.AsArray().Count))
            .Select(act => RunComparisonData.RouteColumns(a, b, act)).ToArray();
        return new DecisionComparison(name ?? (key => key)).Compare(a, b, new(Records(a), Records(b)), columns);
    }

    private static MenuOption Picked(Detail detail) => Assert.Single(Assert.Single(detail.Menus!), o => o.Picked);

    private static Line[] Differences(JsonObject a, JsonObject b) =>
        Compare(a, b).Where(r => r.Difference != Difference.Match).ToArray();

    [Fact]
    public void MatchingActionsIncludeRealChoicesButNotAutomaticResultsOrEmptyActivity()
    {
        var a = Runs("branch")[0];
        var rows = Compare(a, a.DeepClone().AsObject());
        var matches = rows.Where(r => r.Difference == Difference.Match).ToArray();
        Assert.Contains(matches, r => r.Section == Section.Campfires && r.Left.StartsWith("rest/SMITH") && r.LeftDetail.Parts != null);
        Assert.Contains(matches, r => r.Section == Section.Ancients && r.LeftDetail.Menus is [{ Length: 3 }]);
        Assert.Contains(matches, r => r.Section == Section.Events);
        Assert.Contains(matches, r => r.Section == Section.Shops && r.Left.Contains("CARD.CLUMSY"));
        Assert.Contains(matches, r => r.Section == Section.Relics && r.Left == "RELIC.BOOK_OF_FIVE_RINGS");
        Assert.Contains(matches, r => r.Section == Section.PotionUse && r.LeftDetail.Potions is [{ Verb: "Used" }]);
        Assert.Contains(matches, r => r.Section == Section.PotionRewards && r.LeftDetail.Potions is [{ Verb: "Gained" }]);
        Assert.DoesNotContain(matches, r => IsPotion(r.Section) && (r.LeftDetail.Potions == null ||
            r.LeftDetail.Potions.Any(p => p.Verb is "Drop" or "Offered" or "Capacity")));
        Assert.DoesNotContain(matches, r => IsReward(r.Section) && r.Left.Contains("→"));
        Assert.All(matches, r => Assert.Equal((r.LeftFloor, r.Left), (r.RightFloor, r.Right)));
    }

    [Fact]
    public void ToyBoxComparesOnePickupSequenceRatherThanFiveDraws()
    {
        var runs = Runs("ordinals");
        Line Box(int first = 0) => Assert.Single(Compare(runs[first], runs[1 - first]),
            r => r.Section == Section.Relics && (r.LeftFloor == 18 || r.RightFloor == 18));
        var row = Box();
        Assert.Equal(Difference.Match, row.Difference);
        Assert.True(SharedActivity(row));
        Assert.Equal("RELIC.TOY_BOX", row.LeftDetail.RelicSource);
        const string order = "RELIC.AMETHYST_AUBERGINE · RELIC.ICE_CREAM · RELIC.VAJRA · RELIC.RED_MASK · RELIC.CENTENNIAL_PUZZLE";
        Assert.Equal(order, row.Left);

        var offers = ToyBoxOffers(runs[1]);
        var ice = offers[0]["actions"]![0]!;
        var mask = offers[1]["actions"]![0]!;
        var earlier = (int)ice["order"]!;
        ice["order"] = (int)mask["order"]!;
        mask["order"] = earlier;
        row = Box();
        Assert.Equal(Difference.Choice, row.Difference);
        Assert.False(SharedActivity(row));
        Assert.Equal("RELIC.AMETHYST_AUBERGINE · RELIC.RED_MASK · RELIC.VAJRA · RELIC.ICE_CREAM · RELIC.CENTENNIAL_PUZZLE", row.Right);
        var swapped = Box(1);
        Assert.Equal((Difference.Choice, row.Right, order), (swapped.Difference, swapped.Left, swapped.Right));

        offers[0]["items"]![0]!["value"]!["props"] = null;
        Assert.Equal(Difference.Offer, Box().Difference);
    }

    private static JsonObject[] ToyBoxOffers(JsonObject run) => run["seedline_comparison"]!["offers"]!.AsArray()
        .OfType<JsonObject>().Where(o => (string?)o["source"] == "RELIC.TOY_BOX").ToArray();

    [Fact]
    public void ToyBoxKeepsUnclaimedAndUnresolvedRelicsVisible()
    {
        var runs = Runs("ordinals");
        var ice = ToyBoxOffers(runs[1])[0];
        ice["actions"]!.AsArray().Clear();
        runs[1]["map_point_history"]![1]![0]!["player_stats"]![0]!["relic_choices"]![2]!["was_picked"] = false;
        Line Box() => Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Relics && r.RightFloor == 18);
        var row = Box();
        Assert.Equal(Difference.Choice, row.Difference);
        Assert.Equal("RELIC.ICE_CREAM · Unclaimed", row.RightDetail.Parts![^1].Text);
        ice["state"] = "unresolved";
        Assert.Equal(Difference.Unknown, Box().Difference);
    }

    [Fact]
    public void ToyBoxDoesNotSplitToPairWithOrdinaryDraws()
    {
        var runs = Runs("ordinals");
        foreach (var offer in ToyBoxOffers(runs[1])) offer["source"] = "RelicReward.OnSelect";
        var rows = Compare(runs[0], runs[1]).Where(r => r.Section == Section.Relics &&
            (r.LeftFloor == 18 || r.RightFloor == 18)).ToArray();
        Assert.All(rows, r => Assert.Equal(Difference.Extra, r.Difference));
        Assert.Equal(5, Assert.Single(rows, r => r.LeftFloor == 18).LeftDetail.Parts!.Count(p => p.Item != null));
        Assert.Equal(5, rows.Count(r => r.RightFloor == 18));
    }

    [Fact]
    public void RanwidDistinguishesWaxPaymentsOnlyWhenBothCopiesAreKnown()
    {
        var wax = Runs("ordinals")[1];
        var normal = wax.DeepClone().AsObject();
        var records = normal["seedline_comparison"]!.AsObject();
        var mask = records["inventories"]!["states"]!.AsArray().Single(s => (string?)s!["id"] == "RELIC.RED_MASK")!;
        mask.AsObject().Remove("props");
        Line Ranwid() => Assert.Single(Compare(wax, normal), r => r.Section == Section.Events && r.LeftFloor == 43);
        var row = Ranwid();
        Assert.Equal(Difference.Offer, row.Difference);
        Assert.True((bool)Picked(row.LeftDetail).Parts.Last().Item!["props"]!["bools"]![0]!["value"]!);
        Assert.Null(Picked(row.RightDetail).Parts.Last().Item!["props"]);
        records.Remove("inventories");
        Assert.Equal(Difference.Match, Ranwid().Difference);
    }

    [Fact]
    public void RanwidKeepsConfirmedTradesTogetherWithoutPairingIndividualDraws()
    {
        var runs = Runs("ordinals");
        var mask = runs[1];
        var fork = runs[0];
        var rows = Compare(mask, fork);
        var trade = Assert.Single(rows, r => r.Section == Section.Events && r.LeftFloor == 43);
        Assert.Equal(45, trade.RightFloor);
        Assert.Equal(Difference.Offer, trade.Difference);
        Assert.Equal(Difference.Partial, trade.OfferChoice);
        static string[] Gains(Detail side) => side.Outcomes!.Where(p => p.Item != null).Select(p => (string)p.Item!["id"]!).ToArray();
        Assert.Equal(["RELIC.STRAWBERRY", "RELIC.BRONZE_SCALES"], Gains(trade.LeftDetail));
        Assert.Equal(["RELIC.BRONZE_SCALES", "RELIC.ODDLY_SMOOTH_STONE"], Gains(trade.RightDetail));
        Assert.DoesNotContain(rows, r => r.Section == Section.Relics && (r.LeftFloor == 43 || r.RightFloor == 45));
        Assert.Contains(rows, r => r.Section == Section.Relics && r.RightFloor == 44 && r.Right == "RELIC.STRAWBERRY");

        var addressed = mask.DeepClone().AsObject();
        foreach (var (id, position) in new[] { ("RELIC.STRAWBERRY", 11), ("RELIC.BRONZE_SCALES", 12) })
            AddRelicDraw(addressed, 2, 9, "EVENT.RANWID_THE_ELDER", id, position);
        var mixed = Compare(mask, addressed);
        var paired = Assert.Single(mixed, r => r.Section == Section.Events && r.LeftFloor == 43);
        Assert.Equal(Difference.Match, paired.Difference);
        Assert.Null(paired.RightDetail.Outcomes);
        Assert.Equal(Gains(paired.LeftDetail), mixed.Where(r => r.Section == Section.Relics && r.RightFloor == 43).Select(r => r.Right));

        var stats = mask["map_point_history"]![2]![9]!["player_stats"]![0]!;
        void Unknown()
        {
            var uncertain = Compare(mask, fork);
            Assert.Null(Assert.Single(uncertain, r => r.Section == Section.Events && r.LeftFloor == 43).LeftDetail.Outcomes);
            Assert.Equal(Difference.Unknown, Assert.Single(uncertain, r => r.Section == Section.Relics && r.LeftFloor == 43).Difference);
        }
        stats["relics_removed"]![0] = "RELIC.TUNING_FORK";
        Unknown();
        stats["relics_removed"]![0] = "RELIC.RED_MASK";
        stats["relic_choices"]!.AsArray().RemoveAt(1);
        Unknown();
    }

    private static void AddRelicDraw(JsonObject run, int act, int point, string source, string id, int position)
    {
        var address = new JsonArray("relic identity", "generic", "Common", position).ToJsonString();
        run["seedline_comparison"]!["offers"]!.AsArray().Add(new JsonObject
        {
            ["at"] = new JsonArray(act, point, 0),
            ["kind"] = "grant",
            ["source"] = source,
            ["state"] = "closed",
            ["address"] = address,
            ["items"] = new JsonArray(new JsonObject { ["type"] = "relic", ["entry"] = address, ["value"] = new JsonObject { ["id"] = id } }),
            ["actions"] = new JsonArray(new JsonObject { ["items"] = new JsonArray(0), ["order"] = 100 + position, ["result"] = "success" })
        });
    }

    [Theory]
    [InlineData(0, "potion_discarded")]
    [InlineData(1, "gold_spent")]
    public void RanwidRequiresAnActualPaymentForSingleRelicTrades(int chosen, string field)
    {
        var run = Runs("ordinals")[1];
        var menu = run["seedline_comparison"]!["event_menus"]!.AsArray().Single(m => (int)m!["at"]![0]! == 2 && (int)m["at"]![1]! == 9)!;
        menu["chosen"] = chosen;
        var stats = run["map_point_history"]![2]![9]!["player_stats"]![0]!.AsObject();
        var title = RanwidOptions + (chosen == 0 ? "POTION.title" : "GOLD.title");
        menu["history_key"] = title;
        stats["event_choices"]![0]!["title"]!["key"] = title;
        stats.Remove("relics_removed");
        stats["relic_choices"]!.AsArray().RemoveAt(1);
        Line Trade() => Assert.Single(Compare(run, run.DeepClone().AsObject()), r => r.Section == Section.Events && r.LeftFloor == 43);
        Assert.Null(Trade().LeftDetail.Outcomes);
        stats[field] = chosen == 0 ? new JsonArray("POTION.ATTACK_POTION") : JsonValue.Create(100);
        Assert.Equal("RELIC.STRAWBERRY", Assert.Single(Trade().LeftDetail.Outcomes!).Text);
    }

    [Fact]
    public void NeowsBonesKeepsMandatoryRelicsWithTheChoiceThatGrantedThem()
    {
        var runs = Runs("ordinals");
        var bones = runs[1];
        var scroll = runs[0];
        static Line Neow(Line[] rows) => Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 1);
        var rows = Compare(bones, scroll);
        var neow = Neow(rows);
        Assert.Equal(Difference.Choice, neow.Difference);
        Assert.Equal(["RELIC.NEOWS_TORMENT", "RELIC.ARCANE_SCROLL", "CARD.FEED", "CARD.NEOWS_FURY", "CARD.DOUBT"],
            neow.LeftDetail.Outcomes!.Where(p => p.Item != null).Select(p => (string)p.Item!["id"]!));
        Assert.Equal("CARD.FEED", Assert.Single(neow.RightDetail.Outcomes!).Text);
        Assert.DoesNotContain(rows, r => IsReward(r.Section) && (r.LeftFloor == 1 || r.RightFloor == 1));

        var same = Neow(Compare(bones, bones.DeepClone().AsObject()));
        Assert.Equal(Difference.Match, same.Difference);
        Assert.True(SharedActivity(same));
        Assert.Equal(neow.LeftDetail.Outcomes!.Select(p => p.Text), same.LeftDetail.Outcomes!.Select(p => p.Text));

        var interrupted = bones.DeepClone().AsObject();
        var reward = interrupted["seedline_comparison"]!["offers"]![1]!;
        reward["state"] = "unresolved";
        reward["actions"] = new JsonArray();
        var stats = interrupted["map_point_history"]![0]![0]!["player_stats"]![0]!;
        stats["relic_choices"]!.AsArray().RemoveAt(2);
        var partial = Compare(interrupted, scroll);
        Assert.Contains(partial, r => r.Section == Section.Relics && r.LeftFloor == 1 && r.Difference == Difference.Unknown &&
            r.LeftDetail.Status == "unresolved" && r.Left.Contains("RELIC.NEOWS_TORMENT"));
        Assert.DoesNotContain(Neow(partial).LeftDetail.Outcomes!,
            p => (string?)p.Item?["id"] is "RELIC.NEOWS_TORMENT" or "CARD.NEOWS_FURY");
        Assert.Contains(partial, r => r.Section == Section.Rewards && r.LeftFloor == 1 && r.Left == "CARD.NEOWS_FURY");
    }

    [Fact]
    public void ARelicMustBeTakenBeforeItCanExplainACardGrant()
    {
        var runs = Runs("ordinals");
        var bones = runs[1];
        var offers = bones["seedline_comparison"]!["offers"]!;
        var torment = offers[1]!["actions"]![0]!;
        var fury = offers[4]!["actions"]![0]!;
        (torment["order"], fury["order"]) = ((int)fury["order"]!, (int)torment["order"]!);

        var rows = Compare(bones, runs[0]);
        var neow = Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 1);
        Assert.Contains(neow.LeftDetail.Outcomes!, p => p.Text == "RELIC.NEOWS_TORMENT");
        Assert.DoesNotContain(neow.LeftDetail.Outcomes!, p => p.Text == "CARD.NEOWS_FURY");
        Assert.Contains(rows, r => r.Section == Section.Rewards && r.LeftFloor == 1 && r.Left == "CARD.NEOWS_FURY");
    }

    [Fact]
    public void MissingGrantSourceDoesNotMakeAMatchingDrawADifferentChoiceResult()
    {
        var scroll = Runs("ordinals")[0];
        var unknown = scroll.DeepClone().AsObject();
        unknown["seedline_comparison"]!["offers"]![1]!["source"] = "CardPileCmd.Add";
        var rows = Compare(scroll, unknown);
        var neow = Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 1);
        Assert.Equal(Difference.Match, neow.Difference);
        Assert.Equal("CARD.FEED", Assert.Single(neow.LeftDetail.Outcomes!).Text);
        Assert.Null(neow.RightDetail.Outcomes);
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.LeftFloor == 1);
    }

    [Fact]
    public void TinkerTimeShowsTheGrantedCardOnlyOnTheFinalChoice()
    {
        var run = Runs("candy-gem")[0];
        var rows = Compare(run, run.DeepClone().AsObject());
        var steps = rows.Where(r => r.Section == Section.Events && r.Left.Contains("TINKER_TIME")).ToArray();
        Assert.Equal(2, steps.Length);
        Assert.Null(steps[0].LeftDetail.Outcomes);
        Assert.Contains("CHOOSE_RIDER", steps[1].Left);
        Assert.Equal("CARD.MAD_SCIENCE", Assert.Single(steps[1].LeftDetail.Outcomes!).Text);
        Assert.True(SharedActivity(steps[1]));
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.LeftFloor == steps[1].LeftFloor);
    }

    [Fact]
    public void SharedScrollDrawIsComparedOnceEvenWhenTheCardChanges()
    {
        var scroll = Runs("ordinals")[0];
        var upgraded = scroll.DeepClone().AsObject();
        upgraded["seedline_comparison"]!["offers"]![1]!["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        var rows = Compare(scroll, upgraded);
        var neow = Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 1);
        Assert.Equal(Difference.Match, neow.Difference);
        Assert.Null(neow.LeftDetail.Outcomes);
        Assert.Null(neow.RightDetail.Outcomes);
        var draw = Assert.Single(rows, r => r.Section == Section.Rewards && r.LeftFloor == 1);
        Assert.Equal(Difference.Result, draw.Difference);
        Assert.Equal(("CARD.FEED", "CARD.FEED+"), (draw.Left, draw.Right));
    }

    [Fact]
    public void LargeCapsuleComparesConfirmedPayoutsSeparatelyFromCardsAndAddressedDraws()
    {
        var runs = Runs("conveyor");
        var other = runs[1];
        static Line Neow(Line[] rows) => Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 1);
        var rows = Compare(runs[0], other);
        var neow = Neow(rows);
        Assert.Equal(Difference.Match, neow.Difference);
        Assert.Equal(["CARD.STRIKE_IRONCLAD", "CARD.DEFEND_IRONCLAD", "RELIC.WHETSTONE", "RELIC.CLOAK_CLASP"],
            neow.LeftDetail.Outcomes!.Where(p => p.Item != null).Select(p => (string)p.Item!["id"]!));
        Assert.True(SharedActivity(neow));
        Assert.DoesNotContain(rows, r => r.Section == Section.Relics && (r.LeftFloor == 1 || r.RightFloor == 1));

        var pickups = other["map_point_history"]![0]![0]!["player_stats"]![0]!["relic_choices"]!;
        pickups[1]!["choice"] = "RELIC.STRAWBERRY";
        Assert.Equal(Difference.Result, Neow(Compare(runs[0], other)).Difference);
        pickups[1]!["choice"] = "RELIC.WHETSTONE";
        AddRelicDraw(other, 0, 0, "RELIC.LARGE_CAPSULE", "RELIC.WHETSTONE", 101);
        var partial = Compare(runs[0], other);
        Assert.Contains(partial, r => r.Section == Section.Relics && r.RightFloor == 1 &&
            r.Difference == Difference.Unknown && r.Right == "RELIC.CLOAK_CLASP");
        AddRelicDraw(other, 0, 0, "RELIC.LARGE_CAPSULE", "RELIC.CLOAK_CLASP", 102);
        var mixed = Compare(runs[0], other);
        Assert.Equal(Difference.Match, Neow(mixed).Difference);
        Assert.Equal(["CARD.STRIKE_IRONCLAD", "CARD.DEFEND_IRONCLAD"],
            Neow(mixed).RightDetail.Outcomes!.Where(p => p.Item != null).Select(p => (string)p.Item!["id"]!));
        Assert.Equal(2, mixed.Count(r => r.Section == Section.Relics && r.RightFloor == 1));
        other["seedline_comparison"]!["offers"]![1]!["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        Assert.Equal(Difference.Result, Neow(Compare(runs[0], other)).Difference);
    }

    [Fact]
    public void IncompleteLargeCapsuleEvidenceKeepsRoomRelicsUnknown()
    {
        var run = Runs("conveyor")[0];
        void Unknown()
        {
            var rows = Compare(run, run.DeepClone().AsObject());
            var roomOnly = Assert.Single(rows, r => r.Section == Section.Relics && r.LeftFloor == 1);
            Assert.Equal(1, roomOnly.RightFloor);
            Assert.Equal(Difference.Unknown, roomOnly.Difference);
            Assert.Null(roomOnly.LeftDetail.RelicSource);
            Assert.Null(roomOnly.RightDetail.RelicSource);
        }
        var pickups = run["map_point_history"]![0]![0]!["player_stats"]![0]!["relic_choices"]!.AsArray();
        var capsule = pickups[0];
        pickups.RemoveAt(0);
        Unknown();
        pickups.Insert(0, capsule);
        var offers = run["seedline_comparison"]!["offers"]!.AsArray();
        offers[2]!["source"] = "CardPileCmd.Add";
        Unknown();
        offers[2]!["source"] = "RELIC.LARGE_CAPSULE";
        pickups.RemoveAt(2);
        Unknown();
    }

    [Fact]
    public void AncientVisitsStaySeparateFromEventsEvenWithoutRecordedOffers()
    {
        var runs = Runs("routes");
        var rows = Compare(runs[0], runs[1]);
        int?[] floors = [1, 18, 34];
        var ancients = rows.Where(row => row.Section == Section.Ancients).ToArray();
        Assert.Equal(floors, ancients.Select(r => r.LeftFloor));
        Assert.All(ancients, row => Assert.True(row.Difference == Difference.Match && row.RightFloor == row.LeftFloor));
        Assert.DoesNotContain(rows, row => row.Section == Section.Events &&
            (floors.Contains(row.LeftFloor) || floors.Contains(row.RightFloor)));

        var offers = runs[1]["seedline_comparison"]!["offers"]!.AsArray();
        offers.Remove(offers.Single(o => (string?)o!["kind"] == "ancient" && (string?)o["source"] == "EVENT.PAEL"));
        var missing = Assert.Single(Compare(runs[0], runs[1]), row => row.Section == Section.Ancients && row.LeftFloor == 18);
        Assert.True(missing is { Difference: Difference.Unknown, Right: "EVENT.PAEL" });
    }

    [Fact]
    public void AncientEnchantmentStaysOnTheChosenRelicWithItsTarget()
    {
        var runs = Runs("natural-drift");
        var rows = Compare(runs[0], runs[1]);
        var choice = Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 18);
        Assert.Equal(Difference.Choice, choice.Difference);
        Assert.Equal("RELIC.DRIFTWOOD", choice.Left);
        Assert.Equal("RELIC.ELECTRIC_SHRYMP · CARD.FLAME_BARRIER · ENCHANTMENT.IMBUED", choice.Right);
        var card = Assert.Single(choice.RightDetail.Parts!, p => (string?)p.Item?["id"] == "CARD.FLAME_BARRIER");
        Assert.Equal("ENCHANTMENT.IMBUED", (string?)card.Item!["enchantment"]!["id"]);
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards);

        var other = runs[1].DeepClone().AsObject();
        var change = other["map_point_history"]![1]![0]!["player_stats"]![0]!["cards_enchanted"]![0]!;
        change["card"]!["id"] = "CARD.DEFEND_IRONCLAD";
        var differentTarget = Assert.Single(Differences(runs[1], other));
        Assert.True(differentTarget is { Section: Section.Ancients, Difference: Difference.Partial });
        Assert.Contains("CARD.DEFEND_IRONCLAD", differentTarget.Right);

        var offer = other["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["source"] == "EVENT.OROBAS")!;
        offer["items"]!.AsArray().Add(JsonNode.Parse("""{"type":"option","value":{"option_id":"OTHER"}}"""));
        Line Changed() => Assert.Single(Compare(runs[1], other), r => r.Section == Section.Ancients && r.LeftFloor == 18);
        Assert.True(Changed() is { Difference: Difference.Offer, OfferChoice: Difference.Partial });
        other["map_point_history"]![1]![0]!["player_stats"]![0]!.AsObject().Remove("cards_enchanted");
        Assert.True(Changed() is { Difference: Difference.Offer, OfferChoice: null });
    }

    [Theory]
    [InlineData("unresolved")]
    [InlineData("other relic")]
    [InlineData("too many")]
    [InlineData("other enchantment")]
    public void AncientDoesNotClaimUnrelatedOrAmbiguousChanges(string reason)
    {
        var runs = Runs("natural-drift");
        var offer = runs[1]["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["source"] == "EVENT.OROBAS")!;
        var changes = runs[1]["map_point_history"]![1]![0]!["player_stats"]![0]!["cards_enchanted"]!.AsArray();
        if (reason == "unresolved") offer["state"] = "unresolved";
        if (reason == "other relic") offer["actions"]![0]!["items"]![0] = 1;
        if (reason == "too many") changes.Add(changes[0]!.DeepClone());
        if (reason == "other enchantment")
        {
            changes[0]!["enchantment"] = "ENCHANTMENT.SWIFT";
            changes[0]!["card"]!["enchantment"]!["id"] = "ENCHANTMENT.SWIFT";
        }
        var rows = Compare(runs[0], runs[1]);
        var ancient = Assert.Single(rows, r => r.Section == Section.Ancients && r.RightFloor == 18);
        Assert.DoesNotContain("CARD.FLAME_BARRIER", ancient.Right);
        Assert.Null(ancient.RightDetail.Outcomes);
        var effects = Assert.Single(rows, r => r.Section == Section.Rewards && r.RightFloor == 18);
        Assert.Equal(changes.Count, effects.RightDetail.Parts!.Count(p => p.Item != null));
    }

    [Theory]
    [InlineData("RELIC.POMANDER", "upgraded_cards", "↑", true)]
    [InlineData("RELIC.PRECISE_SCISSORS", "cards_removed", null, true)]
    [InlineData("RELIC.NEOWS_TALISMAN", "upgraded_cards", "↑", false)]
    public void AncientTargetsAreChoicesAndAutomaticChangesAreResults(string id, string operation, string? mark, bool selected)
    {
        var run = Fire(6, "HEAL");
        var point = run["map_point_history"]![0]![0]!;
        point["map_point_type"] = "ancient";
        point["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.NEOW"}""");
        run["seedline_comparison"]!["offers"] = JsonNode.Parse("""
            [{"kind":"ancient","source":"EVENT.NEOW","at":[0,0,0],"state":"closed",
              "items":[{"type":"option","value":{"option_id":"OPTION","relic":{"id":"RELIC.A"}}}],
              "actions":[{"order":0,"items":[0],"result":"success"}]}]
            """);
        run["seedline_comparison"]!["offers"]![0]!["items"]![0]!["value"]!["relic"]!["id"] = id;
        var other = run.DeepClone().AsObject();
        foreach (var (history, card) in new[] { (run, "CARD.A"), (other, "CARD.B") })
            history["map_point_history"]![0]![0]!["player_stats"]![0]![operation] = operation == "cards_removed"
                ? new JsonArray(new JsonObject { ["id"] = card }) : new JsonArray(card);
        var row = Assert.Single(Differences(run, other));
        Assert.Equal(Section.Ancients, row.Section);
        Assert.Equal(selected ? Difference.Partial : Difference.Result, row.Difference);
        Assert.Contains((selected ? row.LeftDetail.Parts : row.LeftDetail.Outcomes)!,
            p => p.Prefix == mark && p.Removed == (operation == "cards_removed") && (string?)p.Item?["id"] == "CARD.A" &&
                (operation != "upgraded_cards" || (int?)p.Item?["current_upgrade_level"] == 1));
    }

    [Theory]
    [InlineData("A", "B", "B", "A", 2)]
    [InlineData("A", "B", "A", "C", 1)]
    [InlineData("A", "A", "A", "C", 1)]
    public void MultipleTargetsShareEachMatchingCopyOnce(string a, string b, string c, string d, int shared)
    {
        var run = Fire(1, "HEAL");
        run["map_point_history"]![0]![0]!["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.TRIAL"}""");
        run["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":["TRIAL.pages.MERCHANT.options.INNOCENT","GUILTY"],"chosen":0}]
            """);
        JsonObject Pick(string first, string second)
        {
            var copy = run.DeepClone().AsObject();
            copy["map_point_history"]![0]![0]!["player_stats"]![0]!["upgraded_cards"] =
                new JsonArray("CARD." + first, "CARD." + second);
            return copy;
        }
        var row = Assert.Single(Compare(Pick(a, b), Pick(c, d)));
        Assert.Equal(shared == 2 ? Difference.Match : Difference.Partial, row.Difference);
        var targets = TargetSlots(row);
        Assert.Equal(shared, targets.Count(slot => slot.Shared));
        Assert.Equal(2, targets.Count(slot => slot.Left != null));
        Assert.Equal(2, targets.Count(slot => slot.Right != null));
    }

    [Fact]
    public void EventDealsKeepTheirNameWithIconsAndTextChoices()
    {
        var runs = Runs("routes");
        var trade = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Events && r.LeftFloor == 31);
        Assert.Equal(Difference.Extra, trade.Difference);
        Assert.Equal("EVENT.RELIC_TRADER · RELIC.SELF_FORMING_CLAY → RELIC.LANTERN", trade.Left);
        Assert.Equal("EVENT.RELIC_TRADER", trade.LeftDetail.Subject);
        Assert.Equal(3, Assert.Single(trade.LeftDetail.Menus!).Length);
        Assert.True(Picked(trade.LeftDetail).Parts is [{ Item: not null }, { Text: "→" }, { Item: not null }]);
        var alternate = runs[0].DeepClone().AsObject();
        var exchange = alternate["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["kind"] == "trade")!;
        var deal = exchange["items"]![(int)exchange["actions"]![0]!["items"]![0]!]!;
        deal["original"]!["id"] = "RELIC.RED_MASK";
        Line ChangedTrade() => Assert.Single(Compare(runs[0], alternate), r => r.Section == Section.Events && r.LeftFloor == 31);
        Assert.Equal(Difference.Partial, ChangedTrade().OfferChoice);
        deal["value"]!["id"] = "RELIC.ANCHOR";
        Assert.Equal(Difference.Choice, ChangedTrade().OfferChoice);

        var wongos = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.WELCOME_TO_WONGOS"}],"player_stats":[{}]}]],
             "seedline_comparison":{"schema_version":1,"complete":true,"offers":[
               {"kind":"shop","source":"EVENT.WELCOME_TO_WONGOS","address":"A","at":[0,0,0],"state":"closed",
                "items":[{"type":"option","value":{"option_id":"WELCOME_TO_WONGOS.pages.INITIAL.options.LEAVE"}}],
                "actions":[{"order":1,"items":[0],"result":"success"}]}]}}
            """)!.AsObject();
        var leave = Assert.Single(Compare(wongos, wongos.DeepClone().AsObject()), r => r.Section == Section.Events);
        Assert.Equal("EVENT.WELCOME_TO_WONGOS · WELCOME_TO_WONGOS.pages.INITIAL.options.LEAVE", leave.Left);
        Assert.Equal(leave.Left, leave.Right);
        Assert.DoesNotContain(Picked(leave.LeftDetail).Parts, p => p.Item != null);
        var items = wongos["seedline_comparison"]!["offers"]![0]!["items"]!.AsArray();
        items.Add(JsonNode.Parse("""
            {"type":"option","value":{"option_id":"WELCOME_TO_WONGOS.pages.INITIAL.options.BARGAIN_BIN"},"initial_price":37}
            """));
        var changed = wongos.DeepClone().AsObject();
        changed["seedline_comparison"]!["offers"]![0]!["items"]![1]!["initial_price"] = 39;
        var prices = Assert.Single(Differences(wongos, changed));
        Assert.Equal(Difference.Offer, prices.Difference);
        Assert.Equal(Difference.Match, prices.OfferChoice);
        Assert.EndsWith(" (37)", prices.LeftDetail.Menus![0][1].Parts[0].Text);
        Assert.EndsWith(" (39)", prices.RightDetail.Menus![0][1].Parts[0].Text);
    }

    [Fact]
    public void DifferentPotionsForTheSameCardTypePartlyMatchRegardlessOfOtherOffers()
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.THE_FUTURE_OF_POTIONS"}],"player_stats":[{}]}]],
             "seedline_comparison":{"schema_version":1,"complete":true,"event_menus":[
               {"at":[0,0,0],"options":[["POTION.FIRE_POTION","Attack"],["POTION.BLOCK_POTION","Attack"],
                 ["POTION.DEXTERITY_POTION","Skill"]],"chosen":0}]}}
            """)!.AsObject();
        var other = run.DeepClone().AsObject();
        var prompt = other["seedline_comparison"]!["event_menus"]![0]!;
        prompt["chosen"] = 1;
        Line Row() => Assert.Single(Differences(run, other), r => r.Section == Section.Events);
        Assert.Equal(Difference.Partial, Row().Difference);
        prompt["options"]![2]![1] = "Power";
        Assert.True(Row() is { Difference: Difference.Offer, OfferChoice: Difference.Partial });
        prompt["options"]![1]![1] = "Skill";
        Assert.Equal(Difference.Choice, Row().OfferChoice);
    }

    [Fact]
    public void InterruptedEventGrantNeedsAnUnambiguousNativePickup()
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.HUNGRY_FOR_MUSHROOMS"}],
              "player_stats":[{"relic_choices":[{"choice":"RELIC.FRAGRANT_MUSHROOM","was_picked":true}]}]}]],
             "seedline_comparison":{"complete":true,"schema_version":1,
               "event_menus":[{"at":[0,0,0],"options":["BIG","FRAGRANT"],"chosen":1}],
               "offers":[{"kind":"grant","source":"EVENT.HUNGRY_FOR_MUSHROOMS","address":"A","at":[0,0,0],
                "state":"unresolved","items":[{"type":"relic","value":{"id":"RELIC.FRAGRANT_MUSHROOM"}}],"actions":[]}]}}
            """)!.AsObject();
        var offers = run["seedline_comparison"]!["offers"]!.AsArray();
        var grant = offers[0]!;
        var pickup = run["map_point_history"]![0]![0]!["player_stats"]![0]!["relic_choices"]![0]!;
        Line[] Rows() => Compare(run, run.DeepClone().AsObject());
        var row = Assert.Single(Rows());
        Assert.True(row is { Section: Section.Events, Difference: Difference.Match });
        Assert.Equal("RELIC.FRAGRANT_MUSHROOM", Assert.Single(row.LeftDetail.Outcomes!).Text);
        Assert.False(RunComparisonOffer.ForItem(grant.AsObject(), 0).Taken);

        pickup["was_picked"] = false;
        Assert.Null(Assert.Single(Rows()).LeftDetail.Outcomes);
        pickup["was_picked"] = true;
        pickup["choice"] = "RELIC.BIG_MUSHROOM";
        var other = Rows();
        Assert.Null(Assert.Single(other, r => r.Section == Section.Events).LeftDetail.Outcomes);
        Assert.Contains(other, r => r is { Section: Section.Relics, Difference: Difference.Unknown });
        pickup["choice"] = "RELIC.FRAGRANT_MUSHROOM";
        offers.Add(grant.DeepClone());
        Assert.Contains(Rows(), r => r is { Section: Section.Relics, Difference: Difference.Unknown });
        offers.RemoveAt(1);
        grant["items"]![0]!["entry"] = """["relic identity","generic","Common",0]""";
        Assert.Contains(Rows(), r => r is { Section: Section.Relics, Difference: Difference.Unknown });
    }

    [Fact]
    public void InterruptedAncientPickupNeedsOneMatchingOptionAndDoesNotInventEffects()
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"map_point_type":"ancient","rooms":[{"room_type":"event","model_id":"EVENT.VAKUU"}],
              "player_stats":[{"relic_choices":[{"choice":"RELIC.SERE_TALON","was_picked":true}]}]}]],
             "seedline_comparison":{"complete":true,"schema_version":1,
               "offers":[{"kind":"ancient","source":"EVENT.VAKUU","address":"A","at":[0,0,0],
                "state":"unresolved","actions":[],"items":[
                  {"type":"option","value":{"option_id":"VAKUU.pages.INITIAL.options.MUSIC_BOX","relic":{"id":"RELIC.MUSIC_BOX"}}},
                  {"type":"option","value":{"option_id":"VAKUU.pages.INITIAL.options.SERE_TALON","relic":{"id":"RELIC.SERE_TALON"}}}]}]}}
            """)!.AsObject();
        var records = run["seedline_comparison"]!.AsObject();
        var original = records.DeepClone();
        var row = Assert.Single(Compare(run, run.DeepClone().AsObject()));
        Assert.True(row is { Section: Section.Ancients, Difference: Difference.Match });
        Assert.Null(row.LeftDetail.Outcomes);
        Assert.True(JsonNode.DeepEquals(original, records));
        var projected = RunComparisonOffer.WithEventPickup(run, records)!;
        Assert.Equal(1, Assert.Single(RunComparisonOffer.AcquiredItems(projected["offers"]![0]!.AsObject())).Position);
        Assert.Same(projected, RunComparisonOffer.WithEventPickup(run, projected));

        var offer = records["offers"]![0]!;
        offer["source"] = "EVENT.PAEL";
        Assert.Same(records, RunComparisonOffer.WithEventPickup(run, records));
        offer["source"] = "EVENT.VAKUU";
        var items = offer["items"]!.AsArray();
        items.Add(items[1]!.DeepClone());
        items[2]!["value"]!["option_id"] = "OTHER_OPTION";
        Assert.Same(records, RunComparisonOffer.WithEventPickup(run, records));
        items.RemoveAt(2);
        offer["actions"] = JsonNode.Parse("""[{"order":0,"items":[0],"result":"failed"}]""");
        Assert.Same(records, RunComparisonOffer.WithEventPickup(run, records));

        offer["actions"] = new JsonArray();
        offer["source"] = "EVENT.OROBAS";
        run["map_point_history"]![0]![0]!["rooms"]![0]!["model_id"] = "EVENT.OROBAS";
        items[1]!["value"]!["relic"]!["id"] = "RELIC.SEA_GLASS";
        items[1]!["value"]!["option_id"] = "SEA_GLASS";
        run["map_point_history"]![0]![0]!["player_stats"]![0]!["relic_choices"]![0]!["choice"] = "RELIC.SEA_GLASS";
        records["offers"]!.AsArray().Add(JsonNode.Parse("""
            {"kind":"reward","source":"RELIC.SEA_GLASS","address":"B","at":[0,0,0],"state":"unresolved",
             "actions":[],"items":[{"type":"card","value":{"id":"CARD.STRIKE_IRONCLAD"}}]}
            """));
        var interrupted = RunComparisonOffer.WithEventPickup(run, records)!["offers"]!;
        Assert.True(RunComparisonOffer.ForItem(interrupted[0]!.AsObject(), 1).Taken);
        Assert.True(JsonNode.DeepEquals(records["offers"]![1], interrupted[1]));
        records["offers"]![1]!["source"] = "RELIC.OTHER";
        Assert.Same(records, RunComparisonOffer.WithEventPickup(run, records));
    }

    [Fact]
    public void WongosLeaveOwnsOneRandomDowngradeButNotAmbiguousChanges()
    {
        var run = Wongos();
        var comparison = run.DeepClone().AsObject();
        var changed = comparison["map_point_history"]![0]![0]!["player_stats"]![0]!["downgraded_cards"]!.AsArray();
        Line Event() => Assert.Single(Compare(run, comparison), r => r.Section == Section.Events);
        var same = Event();
        Assert.True(SharedActivity(same));
        Assert.Equal("↓", Assert.Single(same.LeftDetail.Outcomes!).Prefix);
        changed[0] = "CARD.BASH";
        var different = Assert.Single(Differences(run, comparison));
        Assert.True(different is { Section: Section.Events, Difference: Difference.Result, ResultAfterMatch: true });
        Assert.Equal("CARD.BASH", (string?)Assert.Single(different.RightDetail.Outcomes!).Item!["id"]);
        changed.Add("CARD.DEFEND_IRONCLAD");
        Assert.Null(Event().RightDetail.Outcomes);
        Assert.Contains(Compare(run, comparison), r => r.Section == Section.Rewards && r.Right.Contains("CARD.BASH"));
    }

    private static JsonObject Wongos() => JsonNode.Parse("""
        {"map_point_history":[[
          {"rooms":[{"room_type":"event","model_id":"EVENT.WELCOME_TO_WONGOS"}],"player_stats":[{"downgraded_cards":["CARD.STRIKE_IRONCLAD"]}]},
          {"rooms":[{"room_type":"elite","model_id":"ENCOUNTER.A"}],"player_stats":[{}]}]],
         "seedline_comparison":{"schema_version":1,"complete":true,"offers":[
          {"kind":"shop","source":"EVENT.WELCOME_TO_WONGOS","address":"A","at":[0,0,0],"state":"closed",
           "items":[{"type":"option","value":{"option_id":"WELCOME_TO_WONGOS.pages.INITIAL.options.LEAVE"}},
                    {"type":"option","value":{"option_id":"WELCOME_TO_WONGOS.pages.INITIAL.options.MYSTERY_BOX"}}],
           "actions":[{"order":0,"items":[0],"result":"success"}]}]}}
        """)!.AsObject();

    [Fact]
    public void MysteryTicketLinksOnlyItsOffersAndComparesClaimsOnceOnTheRewardFloor()
    {
        var run = Wongos();
        run["map_point_history"]![0]![0]!["player_stats"]![0]!.AsObject().Remove("downgraded_cards");
        var offers = run["seedline_comparison"]!["offers"]!.AsArray();
        offers[0]!["actions"]![0]!["items"]![0] = 1;
        offers[0]!["actions"]![0]!["result"] = "bought";
        offers.Add(JsonNode.Parse("""
            {"kind":"grant","source":"EVENT.WELCOME_TO_WONGOS","address":"B","at":[0,0,0],"state":"closed",
             "parent":{"offer":0,"item":1},"items":[{"type":"relic","value":{"id":"RELIC.WONGOS_MYSTERY_TICKET"}}],
             "actions":[{"order":1,"items":[0],"result":"success"}]}
            """));
        var before = run.DeepClone().AsObject();
        for (int i = 0; i < 4; i++)
        {
            var offer = JsonNode.Parse("""
                {"kind":"reward","source":"RELIC.WONGOS_MYSTERY_TICKET","at":[0,1,0],"state":"closed",
                 "items":[{"type":"relic","value":{}}],"actions":[{"order":2,"items":[0],"result":"success"}]}
                """)!;
            if (i == 0) offer["source"] = "RelicReward.OnSelect";
            var address = $"[\"relic identity\",\"generic\",\"Common\",{i}]";
            offer["address"] = address;
            offer["items"]![0]!["entry"] = address;
            offer["items"]![0]!["value"]!["id"] = $"RELIC.R{i}";
            offers.Add(offer);
        }
        var other = run.DeepClone().AsObject();
        other["map_point_history"]![0]!.AsArray().Add(JsonNode.Parse("""
            {"rooms":[{"room_type":"event","model_id":"EVENT.FIGHT"},{"room_type":"monster","model_id":"ENCOUNTER.B"}],
             "player_stats":[{}]}
            """));
        foreach (var offer in other["seedline_comparison"]!["offers"]!.AsArray().Skip(3))
            offer!["at"] = new JsonArray(0, 2, 1);
        offers[3]!["actions"]!.AsArray().Clear();
        var rows = Compare(run, other);
        var choice = Assert.Single(rows, r => r.Section == Section.Events && r.LeftFloor == 1);
        Assert.Equal(Difference.Match, choice.Difference);
        Assert.True(choice.LeftDetail.Ticket is { Floor: 2, Offers.Length: 3 });
        Assert.True(choice.RightDetail.Ticket is { Floor: 3, Room: 1, Offers.Length: 3 });
        Assert.Equal("RELIC.R1", (string?)choice.LeftDetail.Ticket.Offers[0].Item!["id"]);
        Assert.Equal(4, rows.Count(r => r.Section == Section.Relics));
        Assert.True(Assert.Single(rows, r => r.Section == Section.Relics && r.Difference != Difference.Match) is
        { LeftFloor: 2, RightFloor: 3, LeftDetail.Status: "Unclaimed" });
        offers[4]!["items"]![0]!["value"]!["id"] = "RELIC.DIFFERENT";
        Assert.Equal(Difference.Match, Assert.Single(Compare(other, run), r => r.Section == Section.Events && r.LeftFloor == 1).Difference);
        Assert.True(Assert.Single(Compare(before, run), r => r.Section == Section.Events) is
        { Difference: Difference.Match, LeftDetail.Ticket: null, RightDetail.Ticket: not null });
        offers[0]!["actions"]!.AsArray().Clear();
        Assert.Null(Assert.Single(Compare(run, other), r => r.Section == Section.Events && r.LeftFloor == 1).LeftDetail.Ticket);
    }

    [Fact]
    public void WongosFeaturedRelicStaysWithItsOptionButBlindDrawsKeepTheEventSource()
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.WELCOME_TO_WONGOS"}],
              "player_stats":[{"relic_choices":[{"choice":"RELIC.A","was_picked":true}]}]}]],
             "seedline_comparison":{"schema_version":1,"complete":true,"offers":[
               {"kind":"shop","source":"EVENT.WELCOME_TO_WONGOS","address":"A","at":[0,0,0],"state":"closed",
                "items":[{"type":"option","value":{"option_id":"WELCOME_TO_WONGOS.pages.INITIAL.options.FEATURED_ITEM",
                         "relic":{"id":"RELIC.A"}}},
                         {"type":"option","value":{"option_id":"WELCOME_TO_WONGOS.pages.INITIAL.options.BARGAIN_BIN"}}],
                "actions":[{"order":0,"items":[0],"result":"bought"}]},
               {"kind":"grant","source":"EVENT.WELCOME_TO_WONGOS","address":"B","at":[0,0,0],"state":"closed",
                "parent":{"offer":0,"item":0},"items":[{"type":"relic","value":{"id":"RELIC.A"},
                "entry":"[\"relic identity\",\"generic\",\"Rare\",3]"}],"actions":[{"order":1,"items":[0],"result":"success"}]}]}}
            """)!.AsObject();
        var featured = Assert.Single(Compare(run, run.DeepClone().AsObject()));
        Assert.Equal("RELIC.A", (string?)Assert.Single(Picked(featured.LeftDetail).Parts).Item!["id"]);
        Assert.Null(featured.LeftDetail.Outcomes);
        var offers = run["seedline_comparison"]!["offers"]!;
        offers[0]!["items"]![0]!["initial_price"] = 200;
        var changed = run.DeepClone().AsObject();
        var otherOffers = changed["seedline_comparison"]!["offers"]!;
        otherOffers[0]!["items"]![0]!["value"]!["relic"]!["id"] = "RELIC.B";
        otherOffers[1]!["items"]![0]!["value"]!["id"] = "RELIC.B";
        changed["map_point_history"]![0]![0]!["player_stats"]![0]!["relic_choices"]![0]!["choice"] = "RELIC.B";
        Assert.True(Assert.Single(Differences(run, changed), r => r.Section == Section.Events) is
        { Difference: Difference.Offer, OfferChoice: Difference.Partial });

        offers[0]!["actions"]![0]!["items"]![0] = 1;
        offers[1]!["parent"]!["item"] = 1;
        offers[1]!["items"]![0]!["entry"] = """["relic identity","generic","Common",3]""";
        var blind = Assert.Single(Compare(run, run.DeepClone().AsObject()), r => r.Section == Section.Relics);
        Assert.True(blind is { Difference: Difference.Match, Left: "RELIC.A", LeftDetail.RelicSource: "EVENT.WELCOME_TO_WONGOS" });
    }

    [Fact]
    public void BranchDecisionsUseTheOpportunityNotItsFloorOrChosenCard()
    {
        var runs = Runs("branch");
        var rows = Compare(runs[0], runs[1]);
        var cards = rows.Where(r => r.Section == Section.Cards).ToArray();
        Assert.Equal(23, cards.Length);
        Assert.Equal(13, cards.Count(r => r.Difference == Difference.Match));
        Assert.Equal(6, cards.Count(r => r.Difference == Difference.Choice));
        Assert.Equal(2, cards.Count(r => r.Difference == Difference.Offer));
        Assert.Equal(2, cards.Count(r => r.Difference == Difference.Extra));
        var different = Assert.Single(cards, r => r.LeftFloor == 5 && r.RightFloor == 7);
        Assert.Equal(Difference.Choice, different.Difference);
        Assert.Equal(["CARD.HEADBUTT", "CARD.EVIL_EYE", "CARD.STAMPEDE", "Skipped"],
            different.LeftDetail.Cards!.Select(c => c.Text));
        Assert.Equal("CARD.HEADBUTT", Assert.Single(different.LeftDetail.Cards!, c => c.Picked).Text);
        Assert.Equal("CARD.EVIL_EYE", Assert.Single(different.RightDetail.Cards!, c => c.Picked).Text);
        var reordered = Assert.Single(cards, r => r.LeftFloor == 13 && r.RightFloor == 15);
        Assert.Equal(Difference.Match, reordered.Difference);
        Assert.True(CardSlots(reordered) is [
        { Shared: true, Left.Text: "CARD.THUNDERCLAP" },
        { Shared: true, Left: { Text: "CARD.IMPERVIOUS", Picked: true }, Right.Picked: true },
        { Shared: true, Left.Text: "CARD.PERFECTED_STRIKE" }]);
        var upgraded = Assert.Single(cards, r => r.RightFloor == 19);
        Assert.Contains(upgraded.LeftDetail.Cards!, o => o.Skip && o.Picked);
        Assert.True(CardSlots(upgraded) is [
        { Shared: true, Left.Text: "CARD.SECOND_WIND" },
        { Shared: false, Left: { Text: "CARD.BURNING_PACT", Picked: false }, Right: { Text: "CARD.BURNING_PACT+", Picked: true } },
        { Shared: true, Left.Text: "CARD.THUNDERCLAP" }]);
        var pact = CardSlots(upgraded)[1];
        Assert.Equal(0, (int?)Assert.Single(pact.Left!.Faces!)["current_upgrade_level"] ?? 0);
        Assert.Equal(1, (int?)Assert.Single(pact.Right!.Faces!)["current_upgrade_level"]);
        Assert.Contains(rows, r => r.Section == Section.Shops && r.LeftFloor == 15 && r.RightFloor == 4 && r.Difference == Difference.Partial);
        var third = Assert.Single(rows, r => r.Section == Section.Shops && r.LeftFloor == 37);
        Assert.Equal(("POTION.CURE_ALL (36)", "CARD.BLOODLETTING (36)"), (third.Left, third.Right));
        Assert.Contains(rows, r => r is
        {
            Section: Section.Relics, Difference: Difference.Match,
            LeftFloor: 7, RightFloor: 10, Left: "RELIC.BOOK_OF_FIVE_RINGS"
        });
        Assert.DoesNotContain(rows, r => IsReward(r.Section) && r.LeftFloor == 19 && r.Difference != Difference.Match);
        var mirrors = Assert.Single(rows, r => r.Section == Section.Events && r.LeftFloor == 39);
        Assert.Equal(Difference.Result, mirrors.Difference);
        Assert.True(mirrors.ResultAfterMatch);
        Assert.Equal(mirrors.Left, mirrors.Right);
        Assert.NotNull(mirrors.LeftDetail.Outcomes);
        Assert.DoesNotContain(rows, r => IsReward(r.Section) && r.LeftFloor == 39);
        var fires = rows.Where(r => r.Section == Section.Campfires && (r.LeftFloor ?? r.RightFloor) <= 16).ToArray();
        Assert.Equal(4, fires.Count(r => r.Difference != Difference.Match));
        Assert.Single(fires, r => r.Difference == Difference.Match);
        Assert.Contains(fires, r => r.LeftFloor == 12 && r.RightFloor == 11);
        Assert.Contains(fires, r => r.LeftFloor == 16 && r.RightFloor == 16);
        Assert.Equal([6, 13], fires.Where(r => r.LeftFloor == null).Select(r => r.RightFloor));
        var smith = Assert.Single(fires, r => r.RightFloor == 6).RightDetail;
        var target = Assert.Single(smith.Parts!, p => p.Item != null);
        Assert.Equal("CARD.FLASH_OF_STEEL", (string?)target.Item!["id"]);
        Assert.Equal("CARD.FLASH_OF_STEEL+", target.Text);
        Assert.DoesNotContain(rows, r => r.Difference == Difference.Unknown);
    }

    [Fact]
    public void ShopModifiersDoNotChangeStockOrPurchasesAndKeepTheActualFaces()
    {
        var runs = Runs("natural-drift");
        var first = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Shops && r.LeftFloor == 4);
        Assert.NotEqual(Difference.Offer, first.Difference);

        var a = ShopRun(77);
        var b = a.DeepClone().AsObject();
        var card = b["seedline_comparison"]!["offers"]![0]!["items"]![0]!["value"]!;
        card["current_upgrade_level"] = 1;
        card["enchantment"] = JsonNode.Parse("""{"id":"ENCHANTMENT.NIMBLE","amount":2}""");
        var same = Assert.Single(Compare(a, b), r => r.Section == Section.Shops);
        Assert.Equal(Difference.Match, same.Difference);
        Assert.Same(card, Assert.Single(same.RightDetail.Parts!).Item);
        Assert.False(SameFace(same.LeftDetail.Shop!.Items.Single().Value, same.RightDetail.Shop!.Items.Single().Value));
        Assert.False(SharedActivity(same));
        Assert.Equal(1, (int?)card["current_upgrade_level"]);
        var items = b["seedline_comparison"]!["offers"]![0]!["items"]!.AsArray();
        items.Add(JsonNode.Parse("""{"type":"card","value":{"id":"CARD.ANGER"},"slot":1,"initial_price":50}"""));
        var changed = Compare(a, b).Where(r => r.Section == Section.Shops).ToArray();
        Assert.Equal("CARD.ANGER (50)", Assert.Single(changed, r => r.Difference == Difference.Offer).Right);
        Assert.Same(card, Assert.Single(changed, r => r.Difference == Difference.Match).RightDetail.Parts!.Single().Item);
        var visit = Assert.Single(ShopRows(changed));
        Assert.Null(visit.OfferChoice);
        Assert.Equal(Difference.Match, visit.ShopPurchases!.Difference);
        Assert.Equal([true, false], visit.RightDetail.Shop!.Items.Select(i => i.Bought));
        items.RemoveAt(1);
        card["id"] = "CARD.ANGER";
        Assert.Contains(Differences(a, b), r => r.Section == Section.Shops && r.Difference == Difference.Offer);
    }

    [Fact]
    public void OnlyIdenticalOrderedShopReceiptsCanShareOneDisplay()
    {
        var run = ShopRun(77);
        var other = run.DeepClone().AsObject();
        var offer = other["seedline_comparison"]!["offers"]![0]!;
        Line Shop() => Assert.Single(Compare(run, other), row => row.Section == Section.Shops);
        offer["items"]![0]!["value"]!["floor_added_to_deck"] = 2;
        Assert.True(SharedActivity(Shop()));
        offer["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        Assert.False(SharedActivity(Shop()));
        offer["items"]![0]!["value"]!.AsObject().Remove("current_upgrade_level");
        offer["items"]![0]!["value"]!["enchantment"] = JsonNode.Parse("""{"id":"ENCHANTMENT.NIMBLE","amount":1}""");
        Assert.False(SharedActivity(Shop()));
        offer["items"]![0]!["value"]!.AsObject().Remove("enchantment");

        foreach (var history in new[] { run, other })
        {
            var shelf = history["seedline_comparison"]!["offers"]![0]!;
            shelf["items"]!.AsArray().Add(JsonNode.Parse("""
                {"type":"card","value":{"id":"CARD.BASH"},"slot":1,"initial_price":32}
                """));
            shelf["actions"]!.AsArray().Add(JsonNode.Parse("""{"order":3,"result":"bought","items":[1],"paid":32}"""));
        }
        Assert.True(SharedActivity(Shop()));
        offer["actions"]![0]!["order"] = 4;
        Assert.Equal(Difference.Match, Shop().Difference);
        Assert.False(SharedActivity(Shop()));

        var pair = Runs("natural-drift");
        var removal = Assert.Single(Compare(pair[0], pair[1]), r => r.Section == Section.Shops && r.Difference == Difference.Match &&
            r.LeftDetail.Parts is [{ Removed: true }] && r.Left != r.Right);
        Assert.False(SharedActivity(removal));
    }

    [Fact]
    public void SharedPotionActionsRequireTheSameVerbOrderAndExchange()
    {
        var pair = Runs("routes");
        var pickup = Assert.Single(Compare(pair[1], pair[0]), r =>
            r.Section == Section.PotionRewards && r.LeftFloor == 7 && r.RightFloor == 5);
        Assert.True(SharedActivity(pickup));
        var gain = Assert.Single(pickup.RightDetail.Potions!);
        var other = new Part("Cure All", new JsonObject { ["id"] = "POTION.CURE_ALL" });
        bool Shared(PotionAction a, PotionAction b) => SharedActivity(pickup with
        {
            LeftDetail = new(0, Potions: [a]),
            RightDetail = new(0, Potions: [b])
        });
        Assert.False(Shared(gain, gain with { Verb = "Skip" }));
        Assert.False(Shared(gain, gain with { Replaced = [other] }));
        Assert.False(Shared(gain with { Parts = [.. gain.Parts!, other] }, gain with { Parts = [other, .. gain.Parts!] }));
        Assert.True(Shared(gain with { Replaced = [other] }, gain with { Replaced = [other] }));
        Assert.False(SharedActivity(pickup with { Difference = Difference.Unknown }));
    }

    private static void EntryRelics(JsonObject run, int floor, params string[] relics) =>
        new CheckpointInventories(run["seedline_comparison"]!.AsObject()).Record(floor, "entry", [],
            relics.Select(id => new JsonObject { ["id"] = id }), new());

    private static JsonObject ShopRun(int price, params string[] relics)
    {
        var run = Fire(6, "HEAL");
        run["map_point_history"]![0]![1]!["rooms"]![0]!["room_type"] = "shop";
        EntryRelics(run, 2, relics);
        run["seedline_comparison"]!["offers"] = JsonNode.Parse($$"""
            [{"kind":"shop","at":[0,1,0],"address":"A","state":"closed","source":"MerchantInventory.Setup",
              "items":[{"type":"card","value":{"id":"CARD.FLAME_BARRIER"},"slot":0,"initial_price":{{price}}}],
              "actions":[{"order":2,"result":"bought","items":[0],"paid":{{price}}}]}]
            """);
        return run;
    }

    [Theory]
    [InlineData("RELIC.MEMBERSHIP_CARD", 38)]
    [InlineData("RELIC.THE_COURIER", 61)]
    public void CarriedDiscountsShowTheirIconOnceAndKeepUnrelatedSaleDifferences(string relic, int price)
    {
        var normal = ShopRun(77);
        var discounted = ShopRun(price, relic);
        foreach (var swap in new[] { false, true })
        {
            var rows = swap ? Compare(discounted, normal) : Compare(normal, discounted);
            var receipt = Assert.Single(rows, r => r.Section == Section.Shops && r.Difference == Difference.Match);
            var full = Assert.Single((swap ? receipt.RightDetail : receipt.LeftDetail).Parts!);
            var reduced = Assert.Single((swap ? receipt.LeftDetail : receipt.RightDetail).Parts!);
            Assert.Equal(("CARD.FLAME_BARRIER", " (77)"), ((string?)full.Item!["id"], full.Suffix));
            Assert.Equal(("CARD.FLAME_BARRIER", $" ({price})"), ((string?)reduced.Item!["id"], reduced.Suffix));
            var row = Assert.Single(rows, r => r.Difference != Difference.Match);
            Assert.Equal(Difference.Offer, row.Difference);
            Assert.Equal("—", swap ? row.Right : row.Left);
            Assert.Equal(relic, (string?)Assert.Single((swap ? row.LeftDetail : row.RightDetail).Parts!).Item!["id"]);
        }
        var sale = Assert.Single(Differences(ShopRun(38), discounted), r => r.Difference == Difference.Offer);
        Assert.Contains("CARD.FLAME_BARRIER", sale.Left);
        Assert.Contains(relic, sale.Right);
    }

    [Fact]
    public void APriceDifferenceAloneKeepsTheMatchingPurchase()
    {
        var rows = Compare(ShopRun(77), ShopRun(38)).Where(r => r.Section == Section.Shops).ToArray();
        Assert.DoesNotContain(rows, r => r.Difference == Difference.Match);
        var payment = Assert.Single(rows, r => r.Difference == Difference.Result);
        Assert.True(payment.ResultAfterMatch);
        Assert.False(Assert.Single(rows, r => r.Difference == Difference.Offer).ResultAfterMatch);
        Assert.Same(payment, Assert.Single(ShopRows(rows)).ShopPurchases);
    }

    [Fact]
    public void ShopShelfSeparatesFailedPurchasesAndCombatLootFromPayments()
    {
        var run = ShopRun(77);
        var offer = run["seedline_comparison"]!["offers"]![0]!;
        offer["kind"] = "fake_merchant";
        offer["source"] = "EVENT.FAKE_MERCHANT";
        offer["items"]!.AsArray().Add(JsonNode.Parse("""
            {"type":"card","value":{"id":"CARD.ANGER"},"slot":1,"initial_price":50}
            """));
        offer["actions"] = JsonNode.Parse("""
            [{"order":1,"result":"failed","items":[0]},{"order":2,"result":"combat_reward","items":[1]}]
            """);
        var other = run.DeepClone().AsObject();
        other["seedline_comparison"]!["offers"] = new JsonArray();
        var line = Assert.Single(Compare(run, other), r => r.Section == Section.Shops);
        Assert.Equal(Difference.Unknown, line.Difference);
        Assert.True(line.RightDetail.Shop!.Incomplete);
        Assert.Empty(line.RightDetail.Shop.Items);
        var shop = line.LeftDetail.Shop!;
        Assert.All(shop.Items, item => Assert.False(item.Bought));
        Assert.Equal(["stock", "combat_reward"], shop.Items.Select(i => i.Outcome.State));
        Assert.Equal("CARD.ANGER (Combat reward)", shop.Receipt);
    }

    [Fact]
    public void BuyingMembershipChangesTheReceiptButNotTheOfferOrLaterSharedPurchases()
    {
        var a = ShopRun(61, "RELIC.THE_COURIER");
        var stock = a["seedline_comparison"]!["offers"]![0]!;
        stock["items"]!.AsArray().Add(JsonNode.Parse("""
            {"type":"relic","value":{"id":"RELIC.MEMBERSHIP_CARD"},"slot":9,"initial_price":160}
            """));
        var b = a.DeepClone().AsObject();
        stock["actions"]![0]!["paid"] = 30;
        stock["actions"]!.AsArray().Add(JsonNode.Parse("""{"order":1,"items":[1],"result":"bought","paid":160}"""));
        foreach (var (run, price) in new[] { (a, 30), (b, 61) })
            run["seedline_comparison"]!["offers"]!.AsArray().Add(JsonNode.Parse($$"""
                {"kind":"shop","at":[0,1,0],"address":"B","state":"closed","source":"MerchantEntry.RestockAfterPurchase",
                 "parent":{"offer":0,"item":0},"actions":[],
                 "items":[{"type":"card","value":{"id":"CARD.BURNING_PACT"},"slot":0,"initial_price":{{price}}}]}
                """));
        var row = Assert.Single(Differences(a, b));
        Assert.Equal((Difference.Partial, "RELIC.MEMBERSHIP_CARD (160)", "—"), (row.Difference, row.Left, row.Right));
        var left = row.LeftDetail.Shop!;
        Assert.Equal("RELIC.MEMBERSHIP_CARD (160) · CARD.FLAME_BARRIER (30)", left.Receipt);
        Assert.Equal((61, 30), (left.Items[0].InitialPrice, left.Items[0].Price));
        Assert.Equal(30, Assert.Single(left.Items, item => item.Restock).Price);
        Assert.Equal(61, Assert.Single(row.RightDetail.Shop!.Items, item => item.Restock).Price);
    }

    [Fact]
    public void ReceiptsKeepPurchasesInOrderAndShowRemovalLast()
    {
        var runs = Runs("routes");
        var receipt = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Shops &&
            r.LeftFloor == 36 && r.RightFloor == 37 && r.Difference == Difference.Partial);
        foreach (var side in new[] { receipt.LeftDetail, receipt.RightDetail })
            Assert.True(side.Parts is [{ Removed: false, Item: not null }, { Text: "·" }, { Removed: true }]);
        var full = Assert.Single(Compare(runs[0], runs[0].DeepClone().AsObject()), r =>
            r.Section == Section.Shops && r.LeftFloor == 36);
        Assert.Equal([" (77)", " (143)", " (82)", " (85)", " (25)", " (36)", " (25)", " (75)"],
            full.LeftDetail.Parts!.Where(p => p.Item != null).Select(p => p.Suffix));
    }

    [Fact]
    public void RemovalFeesDoNotChangeShopDecisionsOrStock()
    {
        var a = Runs("branch")[0];
        var b = a.DeepClone().AsObject();
        var offers = b["seedline_comparison"]!["offers"]!.AsArray().OfType<JsonObject>().ToArray();
        var removals = offers.Where(o => (string?)o["kind"] == "shop_removal").ToArray();
        var paid = removals[^1];
        var item = paid["items"]![0]!;
        Line[] Shops() => Differences(a, b).Where(r => r.Section == Section.Shops).ToArray();
        removals[0]["items"]![0]!["initial_price"] = 75;
        item["initial_price"] = 50;
        paid["actions"]![0]!["paid"] = 50;
        Assert.Empty(Shops());
        Assert.Contains(Compare(a, b), r => r.Section == Section.Shops && r.Difference == Difference.Match &&
            r.Left.Contains("− CARD.CLUMSY (75)") && r.Right.Contains("− CARD.CLUMSY (50)"));
        item["value"]!["id"] = "CARD.INJURY";
        var targets = Assert.Single(Shops());
        Assert.Equal(Difference.Partial, targets.Difference);
        Assert.Equal(("− CARD.CLUMSY (75)", "− CARD.INJURY (50)"), (targets.Left, targets.Right));
        paid["actions"] = new JsonArray();
        item["value"] = null;
        Assert.Equal("− CARD.CLUMSY (75)", Assert.Single(Shops()).Left);
        var stock = offers.Last(o => (string?)o["kind"] == "shop")["items"]![0]!;
        stock["initial_price"] = (int)stock["initial_price"]! + 1;
        Assert.Contains(Shops(), r => r.Difference == Difference.Offer);
    }

    [Fact]
    public void OvercomeShowsOneRemovedCardWithItsRecordedUpgrade()
    {
        var run = Fire(6, "HEAL");
        var other = run.DeepClone().AsObject();
        var point = run["map_point_history"]![0]![0]!;
        point["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.SLIPPERY_BRIDGE"}""");
        point["player_stats"]![0]!["cards_removed"] = JsonNode.Parse("""[{"id":"CARD.ANGER","current_upgrade_level":1}]""");
        run["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":[["SLIPPERY_BRIDGE.pages.INITIAL.options.OVERCOME","CARD.ANGER"],
             "SLIPPERY_BRIDGE.pages.INITIAL.options.HOLD_ON_0"],"chosen":0}]
            """);
        var row = Assert.Single(Differences(run, other));
        Assert.Null(row.LeftDetail.Outcomes);
        var part = Assert.Single(Picked(row.LeftDetail).Parts, p => p.Item != null);
        Assert.Equal("− CARD.ANGER+", part.Text);
        Assert.True(part.Removed);
        Assert.Equal(1, (int?)part.Item!["current_upgrade_level"]);
        var match = Assert.Single(Compare(run, run.DeepClone().AsObject()), r => r.Section == Section.Events);
        Assert.Equal(Difference.Match, match.Difference);
        Assert.Null(match.LeftDetail.Outcomes);
        Assert.Equal(part.Text, Assert.Single(Picked(match.LeftDetail).Parts, p => p.Item != null).Text);
        var plain = run.DeepClone().AsObject();
        plain["map_point_history"]![0]![0]!["player_stats"]![0]!["cards_removed"]![0]!["current_upgrade_level"] = 0;
        var split = Assert.Single(Differences(run, plain));
        var slots = MenuSlots(split.LeftDetail.Menus![0], split.RightDetail.Menus![0]);
        Assert.False(slots[0].Shared);
        Assert.True(slots[1].Shared);
    }

    [Fact]
    public void SlipperyBridgeKeepsChosenAndUnchosenCardTargetsSeparate()
    {
        var a = Runs("natural-drift")[0];
        var b = a.DeepClone().AsObject();
        var pages = b["seedline_comparison"]!["event_menus"]!.AsArray().OfType<JsonObject>()
            .Where(page => page["options"]![0] is JsonArray pair && ((string)pair[0]!).StartsWith("SLIPPERY_BRIDGE.")).ToArray();
        pages[0]["options"]![0]![1] = "CARD.BASH";
        pages[1]["options"]![0]![1] = "CARD.ANGER";
        var rows = Compare(a, b).Where(r => r.Section == Section.Events && r.Difference == Difference.Offer).ToArray();
        static string? Target(Part[]? parts) => (string?)Assert.Single(parts!, p => p.Item != null).Item!["id"];
        var unpicked = Assert.Single(rows, r => !r.LeftDetail.Menus![0][0].Picked);
        Assert.Equal(Difference.Match, unpicked.OfferChoice);
        Assert.DoesNotContain(Picked(unpicked.LeftDetail).Parts, p => p.Item != null);
        Assert.Equal("CARD.EXPECT_A_FIGHT", Target(unpicked.LeftDetail.Menus![0][0].Parts));
        Assert.Equal("CARD.BASH", Target(unpicked.RightDetail.Menus![0][0].Parts));
        var picked = Assert.Single(rows, r => r.LeftDetail.Menus![0][0].Picked);
        Assert.Equal(Difference.Partial, picked.OfferChoice);
        Assert.Equal("CARD.DEFEND_IRONCLAD", Target(Picked(picked.LeftDetail).Parts));
        Assert.Equal("CARD.ANGER", Target(Picked(picked.RightDetail).Parts));
        pages[0]["locked"] = new JsonArray(0);
        Assert.Null(Assert.Single(Compare(a, b), r => r.Section == Section.Events &&
            r.Difference == Difference.Offer && !r.LeftDetail.Menus![0][0].Picked).OfferChoice);
    }

    [Fact]
    public void MenusUseTheRecordedIndexForDuplicatesAndKeepLockedAndUnresolvedOptions()
    {
        var run = Fire(1, "HEAL");
        run["map_point_history"]![0]![0]!["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.TRIAL"}""");
        run["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":["A","A","B"],"chosen":1,"locked":[2]}]
            """);
        var other = run.DeepClone().AsObject();
        other["seedline_comparison"]!["event_menus"]![0]!.AsObject().Remove("chosen");
        var row = Assert.Single(Differences(run, other));
        Assert.Equal(Difference.Unknown, row.Difference);
        var slots = MenuSlots(row.LeftDetail.Menus![0], row.RightDetail.Menus![0]);
        Assert.Equal([false, true, false], slots.Select(s => s.Left!.Picked));
        Assert.All(slots, s => Assert.True(s.Shared && !s.Right!.Picked));
        Assert.Equal("Unresolved", row.RightDetail.Status);
        Assert.Equal("B (Locked)", slots[2].Left!.Parts[0].Text);

        var localized = Assert.Single(Compare(run, other, key => key is "B" or "Locked" ? "锁定" : key),
            r => r.Section == Section.Events);
        Assert.Equal("锁定", localized.LeftDetail.Menus![0][2].Parts[0].Text);
    }

    [Theory]
    [InlineData("branch")]
    [InlineData("routes")]
    [InlineData("conveyor")]
    [InlineData("natural-drift")]
    [InlineData("ordinals")]
    public void SwapReversesEveryDifference(string set)
    {
        var runs = Runs(set);
        var forward = Compare(runs[0], runs[1]);
        var reverse = Compare(runs[1], runs[0]);
        Assert.NotEmpty(forward);
        static string Side(int? floor, string text, Detail detail) =>
            $"{floor}/{text}/{detail.Room}/{detail.Subject}/{detail.Status}/{string.Join(",", (detail.Cards ?? []).Select(c => c.ToString()).Order())}" +
            $"/{string.Join("/", (detail.Menus ?? []).Select(step => string.Join(",", step.Select(o => (o.Key, o.Picked)))))}" +
            $"/{string.Join(",", (detail.Potions ?? []).Select(p => p.ToString()))}" +
            $"/{string.Join(",", (detail.Parts ?? []).Select(p => p.ToString()))}" +
            $"/{string.Join(",", (detail.Outcomes ?? []).Select(p => p.ToString()))}";
        static string Summary(Line r, bool swap)
        {
            var a = Side(r.LeftFloor, r.Left, r.LeftDetail);
            var b = Side(r.RightFloor, r.Right, r.RightDetail);
            var shift = r.Shift == null ? "" :
                $"/{r.Shift.LeftEarly != swap}/{string.Join("/", r.Shift.Following.Select(next => Summary(next, swap)))}";
            return $"{r.Section}/{r.Difference}/{r.OfferChoice}/" + (swap ? $"{b}/{a}" : $"{a}/{b}") + shift;
        }
        Assert.Equal(forward.Select(r => Summary(r, false)).Order(), reverse.Select(r => Summary(r, true)).Order());
    }

    private static (string Verb, string Text)[] Actions(IEnumerable<PotionAction> actions) =>
        actions.Select(action =>
        {
            var ids = action.Parts!.Select(p => (string?)p.Item?["id"]);
            Assert.Equal(action.Text, string.Join(" · ", ids));
            return (action.Verb, action.Text);
        }).ToArray();

    [Fact]
    public void PotionRowsShowActionsNotSlotNumbers()
    {
        var runs = Runs("branch");
        var rows = Differences(runs[0], runs[1]).Where(r => IsPotion(r.Section)).ToArray();
        var elite = Assert.Single(rows, r => r.LeftFloor == 7 && r.RightFloor == 12);
        Assert.Equal(("Used", "POTION.RADIANT_TINCTURE"), Assert.Single(Actions(elite.LeftDetail.Potions!)));
        Assert.True(elite is { Right: "—", RightDetail.Potions: null });
        var pair = Assert.Single(rows, r => r is { RightFloor: 29, RightDetail.Potions: [{ Verb: "Used" }] });
        Assert.Equal(("Used", "POTION.CURE_ALL · POTION.ATTACK_POTION"), Assert.Single(Actions(pair.RightDetail.Potions!)));
        Assert.Contains(rows, r => r is
        {
            Section: Section.PotionUse, LeftFloor: 14, RightFloor: 14,
            LeftDetail.Potions: [{ Verb: "Used", Text: "POTION.ATTACK_POTION" }],
            RightDetail.Potions: [{ Verb: "Used", Text: "POTION.RADIANT_TINCTURE" }]
        });
        Assert.Contains(rows, r => r is
        {
            Section: Section.PotionRewards, LeftFloor: 14, RightFloor: 19, Difference: Difference.Result,
            LeftDetail.Potions: [{ Verb: "Gained", Early: true, Text: "POTION.STABLE_SERUM" }], Right: "No drop", RightDetail.Potions: null,
            Shift:
            {
                LeftEarly: true, Following: [
                {
                    LeftFloor: 17, RightFloor: 21, Difference: Difference.Choice,
                    RightDetail.Potions: [{ Verb: "Skip", Early: false, Text: "POTION.STABLE_SERUM" }]
                }, ..]
            }
        });
        Assert.DoesNotContain(rows, r => r is { Section: Section.PotionRewards, LeftFloor: 14, RightFloor: 21 });
        Assert.Contains(rows, r => r is
        {
            Section: Section.PotionRewards, LeftFloor: 37, RightFloor: 37,
            LeftDetail.Potions: [
            { Verb: "Gained", Text: "POTION.POWER_POTION · POTION.CURE_ALL", Replaced: null },
            { Verb: "Discarded", Text: "POTION.BLOCK_POTION" }],
            RightDetail.Potions: [{ Verb: "Gained", Text: "POTION.POWER_POTION", Replaced: null }]
        });
    }

    [Fact]
    public void FullShopBeltsGroupOnlyConfirmedReplacementsByVisit()
    {
        var runs = Runs("routes");
        Line ShopPotions() => Assert.Single(Compare(runs[0], runs[1]), r =>
            r.Section == Section.PotionRewards && r.LeftFloor == 36 && r.RightFloor == 37);
        var row = ShopPotions();
        Assert.Equal(Difference.Partial, row.Difference);
        var older = Assert.Single(row.LeftDetail.Potions!);
        Assert.Equal(["POTION.DUPLICATOR", "POTION.CURE_ALL"],
            older.Replaced!.Select(p => (string?)p.Item?["id"]));
        Assert.Equal(("Gained", "POTION.CURE_ALL · POTION.POWER_POTION"), Assert.Single(Actions([older])));
        var newer = Assert.Single(row.RightDetail.Potions!);
        Assert.Equal("POTION.CURE_ALL", (string?)Assert.Single(newer.Replaced!).Item!["id"]);
        Assert.Equal(("Gained", "POTION.POWER_POTION"), Assert.Single(Actions([newer])));

        var incomplete = runs[1].DeepClone().AsObject();
        var belts = incomplete["seedline_comparison"]!["potion_belts"]!.AsArray();
        belts.Remove(belts.Single(b => (int)b![0]! == 38 && (string?)b[1] == "entry"));
        var uncertain = Assert.Single(Compare(runs[1], incomplete), r => r.Section == Section.PotionRewards && r.LeftFloor == 37);
        Assert.Equal(Difference.Unknown, uncertain.Difference);
        Assert.True(uncertain.RightDetail.Potions is
            [{ Verb: "Gained", Text: "POTION.POWER_POTION", Replaced: null }, { Verb: "Discarded" }]);

        runs[0]["seedline_comparison"]!["potion_belts"] = null;
        var shelf = runs[1]["seedline_comparison"]!["offers"]!.AsArray().Last(o => (string?)o!["kind"] == "shop")!;
        shelf["actions"]!.AsArray().Single(a => (int)a!["order"]! == 75)!["result"] = "failed";
        var unconfirmed = ShopPotions();
        Assert.True(unconfirmed.LeftDetail.Potions is
            [{ Verb: "Gained", Text: "POTION.CURE_ALL · POTION.POWER_POTION", Replaced: null }, { Verb: "Discarded" }]);
        Assert.True(unconfirmed.RightDetail.Potions is [{ Verb: "Discarded", Replaced: null }]);
    }

    [Fact]
    public void MissingShopStockDoesNotInventPotionActivity()
    {
        var run = Fire(6, "HEAL");
        run["map_point_history"]![0]![0]!["rooms"]![0]!["room_type"] = "shop";
        Assert.DoesNotContain(Compare(run, run.DeepClone().AsObject()), r => r.Section == Section.PotionRewards);
    }

    [Fact]
    public void AShopPurchaseDoesNotShowAgainAmongCauldronRewards()
    {
        var run = Fire(6, "HEAL");
        run["map_point_history"]![0]![0]!["rooms"]![0]!["room_type"] = "shop";
        var records = run["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"entry",[null]],[2,"entry",["POTION.FIRE_POTION"]]]""");
        var offers = records["offers"]!.AsArray();
        offers.Add(JsonNode.Parse("""
            {"kind":"shop","at":[0,0,0],"address":"A","state":"closed","items":[
             {"type":"relic","slot":0,"value":{"id":"RELIC.CAULDRON"}},
             {"type":"potion","slot":1,"value":{"id":"POTION.FIRE_POTION"}}],
             "actions":[{"order":1,"items":[0],"result":"bought"},{"order":2,"items":[1],"result":"bought"}]}
            """));
        for (int i = 0; i < 5; i++)
            offers.Add(JsonNode.Parse($$"""
                {"kind":"reward","at":[0,0,0],"source":"PotionReward.OnSelect","address":"B{{i}}","state":"closed",
                 "items":[{"type":"potion","value":{"id":"POTION.OTHER_{{i}}"} }],"actions":[]}
                """));
        var other = run.DeepClone().AsObject();
        other["seedline_comparison"]!["offers"]![0]!["actions"]!.AsArray().RemoveAt(1);
        other["seedline_comparison"]!["potion_belts"]![1]![2]![0] = null;
        var rows = Compare(run, other).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.Contains(rows, r => r.LeftDetail.Potions is [{ Verb: "Left" }]);
        Assert.Single(rows.SelectMany(r => r.LeftDetail.Potions ?? []), p => p.Verb == "Gained" && p.Text == "POTION.FIRE_POTION");
    }

    [Fact]
    public void SplitPotionDrawsUseEachConfirmedDispositionAndPreferAWholePhase()
    {
        var (grouped, separate) = SplitPotionRewards();
        var records = grouped["seedline_comparison"]!;
        var stats = grouped["map_point_history"]![0]![3]!["player_stats"]![0]!;
        // A combat use is already reflected in the victory belt.
        stats["potion_used"] = new JsonArray("POTION.C");
        foreach (var run in new[] { grouped, separate })
            run["seedline_comparison"]!["combat_hp_loss"] = JsonNode.Parse("""
                [{"at":[0,3,0],"potion_uses":[]}]
                """);
        records["combat_hp_loss"]![0]!["potion_uses"] = stats["potion_used"]!.DeepClone();

        var together = Assert.Single(Compare(grouped, grouped.DeepClone().AsObject()), r => r.Section == Section.PotionRewards);
        Assert.True(together is { Difference: Difference.Match, LeftDetail.Potions: [{ Verb: "Gained", Parts.Length: 2 }] });
        foreach (var swap in new[] { false, true })
        {
            var rows = (swap ? Compare(separate, grouped) : Compare(grouped, separate)).Where(r => r.Section == Section.PotionRewards).ToArray();
            Assert.Equal(2, rows.Length);
            Assert.All(rows, row => Assert.Equal(Difference.Match, row.Difference));
            Assert.Equal([1, 2], rows.Select(row => swap ? row.LeftFloor : row.RightFloor));
            Assert.All(rows, row => Assert.Equal(4, swap ? row.RightFloor : row.LeftFloor));
        }

        var offers = records["offers"]!.AsArray();
        offers[0]!["actions"]![0]!["result"] = "skipped";
        records["potion_belts"]![1]![2]![1] = null;
        var mixed = Compare(grouped, separate).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.True(mixed is [{ Difference: Difference.Choice, LeftDetail.Potions: [{ Verb: "Skip" }] },
        { Difference: Difference.Match, LeftDetail.Potions: [{ Verb: "Gained" }] }]);
        offers[1]!["actions"]![0]!["result"] = "skipped";
        records["potion_belts"]![1]![2]![0] = null;
        Assert.Equal(2, Compare(grouped, separate).Count(r => r.Section == Section.PotionRewards && r.Difference == Difference.Choice));
    }

    [Fact]
    public void SozuBlocksMatchSkipsEvenWhenTheDrawsAreOfferedSeparatelyWithoutEffectSteps()
    {
        var (grouped, separate) = SplitPotionRewards();
        var choices = JsonNode.Parse("""[{"choice":"RELIC.SOZU","was_picked":false}]""")!;
        grouped["map_point_history"]![0]![2]!["player_stats"]![0]!["relic_choices"] = choices;
        foreach (var run in new[] { grouped, separate })
        {
            var records = run["seedline_comparison"]!;
            foreach (var offer in records["offers"]!.AsArray())
                offer!["actions"]![0]!["result"] = run == grouped ? "failed" : "skipped";
            foreach (var belt in records["potion_belts"]!.AsArray())
                if (belt is JsonArray { Count: 3 }) belt[2] = new JsonArray("POTION.C", "POTION.D");
        }

        Line[] Draws() => Compare(grouped, separate).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.Equal([Difference.Unknown, Difference.Unknown], Draws().Select(row => row.Difference));
        choices[0]!["was_picked"] = true;
        var draws = Draws();
        Assert.Equal([1, 2], draws.Select(row => row.RightFloor));
        Assert.All(draws, row => Assert.True(row is
        {
            Difference: Difference.Match, LeftFloor: 4,
            LeftDetail.Potions: [{ Verb: "Blocked" }], RightDetail.Potions: [{ Verb: "Skip" }]
        }));
    }

    private static (JsonObject Grouped, JsonObject Separate) SplitPotionRewards()
    {
        var separate = DropRun("11");
        var records = separate["seedline_comparison"]!.AsObject();
        records.Remove("potion_drops");
        foreach (var offer in records["offers"]!.AsArray())
            offer!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        records["potion_belts"] = JsonNode.Parse("""
            [[1,"victory",[null,null]],[2,"entry",["POTION.A",null]],[2,"victory"],[3,"entry",["POTION.A","POTION.B"]]]
            """);
        var grouped = separate.DeepClone().AsObject();
        records = grouped["seedline_comparison"]!.AsObject();
        foreach (var offer in records["offers"]!.AsArray()) offer!["at"]![1] = 3;
        records["potion_belts"] = JsonNode.Parse("""[[4,"victory",[null,null]],[5,"entry",["POTION.B","POTION.A"]]]""");
        return (grouped, separate);
    }

    private static (JsonObject Grouped, JsonObject Separate) OneOfTwoPotions(int picked, bool identical, string? discard)
    {
        var (grouped, separate) = SplitPotionRewards();
        var records = grouped["seedline_comparison"]!;
        var offers = records["offers"]!.AsArray();
        if (identical)
        {
            var other = separate["seedline_comparison"]!;
            offers[1]!["items"]![0]!["value"]!["id"] = "POTION.A";
            other["offers"]![1]!["items"]![0]!["value"]!["id"] = "POTION.A";
            other["potion_belts"]![3]![2]![1] = "POTION.A";
        }
        var stats = grouped["map_point_history"]![0]![3]!["player_stats"]![0]!;
        var skipped = offers[1 - picked]!;
        skipped["actions"] = new JsonArray();
        stats["potion_choices"] = new JsonArray(new JsonObject
        {
            ["choice"] = skipped["items"]![0]!["value"]!["id"]!.DeepClone(),
            ["was_picked"] = false
        });
        if (discard != null) stats["potion_discarded"] = new JsonArray(discard);
        records["potion_belts"]![0]![2] = new JsonArray(discard);
        records["potion_belts"]![1]![2] = new JsonArray(offers[picked]!["items"]![0]!["value"]!["id"]!.DeepClone());
        return (grouped, separate);
    }

    [Theory]
    [InlineData(0, "POTION.C")]
    [InlineData(1, "POTION.C")]
    [InlineData(1, "POTION.A")]
    [InlineData(1, null)]
    public void IdenticalPotionRewardsCompareThePickupFirstRegardlessOfClickOrder(int picked, string? discard)
    {
        var (grouped, separate) = OneOfTwoPotions(picked, true, discard);
        // Display order need not be draw order.
        if (picked == 0)
        {
            var offers = grouped["seedline_comparison"]!["offers"]!.AsArray();
            var first = offers[0]!;
            offers.RemoveAt(0);
            offers.Add(first);
        }
        var original = grouped.DeepClone();
        foreach (var swap in new[] { false, true })
        {
            var rows = (swap ? Compare(separate, grouped) : Compare(grouped, separate)).Where(r => r.Section == Section.PotionRewards).ToArray();
            Assert.Equal([1, 2], rows.Select(row => swap ? row.LeftFloor : row.RightFloor));
            Assert.Equal(discard == null ? Difference.Match : Difference.Partial, rows[0].Difference);
            var first = Assert.Single((swap ? rows[0].RightDetail : rows[0].LeftDetail).Potions!);
            Assert.Equal("Gained", first.Verb);
            Assert.Equal(discard, (string?)first.Replaced?.Single().Item!["id"]);
            Assert.Equal(Difference.Choice, rows[1].Difference);
            Assert.True((swap ? rows[1].RightDetail : rows[1].LeftDetail).Potions is [{ Verb: "Skip", Replaced: null }]);
        }
        Assert.True(JsonNode.DeepEquals(original, grouped));
        Assert.True(Assert.Single(Compare(grouped, grouped.DeepClone().AsObject()), r => r.Section == Section.PotionRewards)
            is { Difference: Difference.Match, LeftDetail.Potions: [{ Verb: "Gained" }, { Verb: "Skip" }] });
    }

    [Fact]
    public void OnlyTheAcceptedTypeCarriesAForcedExchangeAndOnlyWhenShown()
    {
        var (grouped, separate) = OneOfTwoPotions(1, false, "POTION.C");
        Line[] Rows() => Compare(grouped, separate).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.True(Rows() is [
        { Difference: Difference.Choice, LeftDetail.Potions: [{ Verb: "Skip", Text: "POTION.A" }] },
        { Difference: Difference.Partial, LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.B", Replaced: [{ Text: "POTION.C" }] }] }
        ]);
        var other = separate["seedline_comparison"]!;
        other["offers"]![1]!["items"]![0]!["value"]!["id"] = "POTION.D";
        other["potion_belts"]![3]![2]![1] = "POTION.D";
        var changed = Rows();
        Assert.Single(changed, r => r.LeftDetail.Potions is [{ Verb: "Discarded", Text: "POTION.C" }]);
        Assert.DoesNotContain(changed, r => r.LeftDetail.Potions is [{ Replaced: not null }]);
    }

    [Fact]
    public void AShiftedCombatDropAndAnIdenticalEventRewardShareTheSamePickupOrdering()
    {
        var (grouped, separate) = OneOfTwoPotions(1, true, "POTION.C");
        var records = grouped["seedline_comparison"]!;
        records["offers"]![1]!["source"] = "EVENT.PUNCH_OFF";
        records["potion_drops"] = JsonNode.Parse("""[[[0,2,0],0,false],[[0,3,0],1,true]]""");
        separate["seedline_comparison"]!["potion_drops"] = JsonNode.Parse("""[[[0,0,0],0,true],[[0,1,0],1,false]]""");
        var rows = Compare(grouped, separate).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, row => row.Shift?.Following is [
            { Difference: Difference.Partial, LeftDetail.Potions: [{ Verb: "Gained", Replaced: [{ Text: "POTION.C" }] }] }
        ]);
        Assert.Contains(rows, row => row is { Difference: Difference.Choice, LeftDetail.Potions: [{ Verb: "Skip" }] });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnforcedDiscardOrMultipleExchangesStaySeparateFromSplitDraws(bool multiple)
    {
        var (grouped, separate) = SplitPotionRewards();
        var records = grouped["seedline_comparison"]!;
        var stats = grouped["map_point_history"]![0]![3]!["player_stats"]![0]!;
        stats["potion_discarded"] = multiple ? new JsonArray("POTION.C", "POTION.D") : new JsonArray("POTION.C");
        records["potion_belts"]![0]![2] = new JsonArray("POTION.C", multiple ? "POTION.D" : null);
        if (!multiple)
        {
            records["offers"]![1]!["actions"]![0]!["result"] = "skipped";
            records["potion_belts"]![1]![2]![0] = null;
        }
        var rows = Compare(grouped, separate).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.Equal(2, rows.Count(r => r.Difference == Difference.Unknown));
        Assert.Single(rows, r => r.LeftDetail.Potions is [{ Verb: "Discarded" }]);
        Assert.DoesNotContain(rows, r => r.LeftDetail.Potions is [{ Replaced: not null }]);
    }

    [Fact]
    public void AFirstDrawWithoutAPartnerShowsTheExchangeOnceWithinTheSharedRange()
    {
        var (grouped, separate) = OneOfTwoPotions(1, true, "POTION.C");
        var other = separate["seedline_comparison"]!;
        other["offers"]!.AsArray().RemoveAt(0);
        other["potion_belts"]![1]![2]![0] = null;
        other["potion_belts"]![3]![2]![0] = null;
        Line[] Rows() => Compare(grouped, separate).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.True(Rows() is [
        { Difference: Difference.Choice, RightFloor: 2, LeftDetail.Potions: [{ Verb: "Skip" }] },
        { Difference: Difference.Extra, LeftDetail.Potions: [{ Verb: "Gained", Replaced: [{ Text: "POTION.C" }] }] }
        ]);
        var points = separate["map_point_history"]![0]!.AsArray();
        while (points.Count > 3) points.RemoveAt(points.Count - 1);
        Assert.True(Assert.Single(Rows()) is { Difference: Difference.Choice, LeftDetail.Potions: [{ Verb: "Skip" }] });
    }

    [Theory]
    [InlineData("missing exit")]
    [InlineData("unexplained copy")]
    [InlineData("failed")]
    [InlineData("unresolved")]
    [InlineData("used")]
    [InlineData("discarded")]
    [InlineData("incomplete")]
    public void CoupledOrIncompletePotionGroupsDoNotProveIndividualRetention(string reason)
    {
        var (grouped, separate) = SplitPotionRewards();
        var records = grouped["seedline_comparison"]!;
        var belts = records["potion_belts"]!.AsArray();
        var stats = grouped["map_point_history"]![0]![3]!["player_stats"]![0]!;
        switch (reason)
        {
            case "missing exit": belts.RemoveAt(1); break;
            case "unexplained copy": belts[1]![2]![0] = "POTION.C"; break;
            case "failed": records["offers"]![0]!["actions"]![0]!["result"] = "failed"; break;
            case "unresolved": records["offers"]![0]!["state"] = "unresolved"; break;
            case "used": stats["potion_used"] = new JsonArray("POTION.C"); break;
            case "discarded": stats["potion_discarded"] = new JsonArray("POTION.A"); belts[1]![2]![1] = null; break;
            case "incomplete": records["complete"] = false; break;
        }
        Assert.Equal(2, Compare(grouped, separate).Count(r => r.Section == Section.PotionRewards && r.Difference == Difference.Unknown));
    }

    [Fact]
    public void ShiftedPickupComparesThePotionGivenUpAsPartOfOneChoice()
    {
        var take = Fire(6, "HEAL");
        var records = take["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null]],[2,"entry",["POTION.B"]]]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","entry":"[\"potion identity\",\"generic\",\"Common\",0]","value":{"id":"POTION.B"}}],
              "actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        var swap = take.DeepClone().AsObject();
        var shifted = swap["seedline_comparison"]!;
        shifted["potion_belts"] = JsonNode.Parse("""[[2,"victory",["POTION.A"]],[3,"entry",["POTION.B"]]]""");
        shifted["offers"]![0]!["at"]![1] = 1;
        var stats = swap["map_point_history"]![0]![1]!["player_stats"]![0]!;
        stats["potion_discarded"] = new JsonArray("POTION.A");
        foreach (var reverse in new[] { false, true })
        {
            var row = Assert.Single(reverse ? Compare(take, swap) : Compare(swap, take), r => IsPotion(r.Section));
            Assert.Equal(Difference.Partial, row.Difference);
            var replacement = Assert.Single((reverse ? row.RightDetail : row.LeftDetail).Potions!);
            Assert.Equal("POTION.A", (string?)Assert.Single(replacement.Replaced!).Item!["id"]);
            Assert.Equal("POTION.B", (string?)Assert.Single(replacement.Parts!).Item!["id"]);
            Assert.Null(Assert.Single((reverse ? row.LeftDetail : row.RightDetail).Potions!).Replaced);
        }
        stats["potion_discarded"] = null;
        Assert.Equal(Difference.Match, Assert.Single(Compare(swap, take), r => IsPotion(r.Section)).Difference);
    }

    [Fact]
    public void ReplacingAnIdenticalCopyOnAFullBeltDoesNotMatchSkipping()
    {
        var take = Fire(6, "HEAL");
        var records = take["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",["POTION.A"]],[2,"entry",["POTION.A"]]]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.A"}}],"actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        var skip = take.DeepClone().AsObject();
        skip["seedline_comparison"]!["offers"]![0]!["actions"] = new JsonArray();
        skip["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_choices"] =
            JsonNode.Parse("""[{"choice":"POTION.A","was_picked":false}]""");
        take["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.A");
        var row = Assert.Single(Differences(take, skip));
        Assert.True(row is
        {
            Difference: Difference.Choice, LeftDetail.Potions: [{ Verb: "Gained", Replaced: [_] }],
            RightDetail.Potions: [{ Verb: "Skip" }]
        });
        // A second, declined offer does not change what had to happen to the first copy.
        var takeOne = take.DeepClone().AsObject();
        var skipBoth = skip.DeepClone().AsObject();
        foreach (var run in new[] { takeOne, skipBoth })
        {
            run["seedline_comparison"]!["offers"]!.AsArray().Add(JsonNode.Parse("""
                {"kind":"reward","source":"PotionReward.OnSelect","address":"B","at":[0,0,0],"state":"closed",
                 "items":[{"type":"potion","value":{"id":"POTION.B"}}],"actions":[]}
                """));
            var choices = run["map_point_history"]![0]![0]!["player_stats"]![0]!;
            choices["potion_choices"] ??= new JsonArray();
            choices["potion_choices"]!.AsArray().Add(JsonNode.Parse("""{"choice":"POTION.B","was_picked":false}"""));
        }
        Assert.True(Assert.Single(Differences(takeOne, skipBoth)).LeftDetail.Potions is [{ Replaced: [_] }, { Verb: "Skip" }]);
        // With a spare slot the new copy could have been discarded after pickup.
        foreach (var belt in records["potion_belts"]!.AsArray()) belt![2]!.AsArray().Add(null);
        Assert.Empty(Differences(take, skip));
        // A later refill can make the final belt look full without requiring an earlier discard.
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",["POTION.ENTROPIC_BREW",null]],[2,"entry",["POTION.A","POTION.B"]]]""");
        records["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,0],"potion_uses":[]}]""");
        take["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_used"] = new JsonArray("POTION.ENTROPIC_BREW");
        foreach (var id in new[] { "POTION.A", "POTION.B" })
            records["offers"]!.AsArray().Add(JsonNode.Parse($$"""
                {"kind":"grant","source":"POTION.ENTROPIC_BREW","address":"{{id}}","at":[0,0,0],"state":"closed",
                 "items":[{"type":"potion","value":{"id":"{{id}}"} }],"actions":[{"order":2,"items":[0],"result":"success"}]}
                """));
        var refill = Assert.Single(Compare(take, take.DeepClone().AsObject()), r => r.Section == Section.PotionRewards);
        Assert.All(refill.LeftDetail.Potions!, action => Assert.Null(action.Replaced));
    }

    [Fact]
    public void NativePotionSkipsMustAccountForAllUntakenCopies()
    {
        var a = Fire(1, "HEAL");
        var b = a.DeepClone().AsObject();
        var point = a["map_point_history"]![0]![0]!;
        var choices = JsonNode.Parse("""[{"choice":"POTION.DUPLICATOR","was_picked":false}]""")!.AsArray();
        point["player_stats"]![0]!["potion_choices"] = choices;
        var offers = a["seedline_comparison"]!["offers"]!.AsArray();
        for (int i = 0; i < 2; i++)
            offers.Add(JsonNode.Parse($$"""
                {"kind":"reward","source":"RELIC.TINY_MAILBOX","address":"{{i}}","at":[0,0,0],"state":"closed",
                 "items":[{"type":"potion","value":{"id":"POTION.DUPLICATOR"} }],"actions":[]}
                """));
        string[] Outcomes() => Compare(a, b).Where(r => r.Section == Section.PotionRewards)
            .SelectMany(r => r.LeftDetail.Potions ?? []).Select(p => p.Verb).ToArray();

        Assert.Equal(["Left", "Left"], Outcomes());
        choices.Add(JsonNode.Parse("""{"choice":"POTION.DUPLICATOR","was_picked":true}"""));
        foreach (var offer in offers)
        {
            offer!["actions"] = JsonNode.Parse("""[{"order":0,"items":[0],"result":"success"}]""");
            Assert.Equal(["Gained", "Skip"], Outcomes().Order());
            offer["actions"] = new JsonArray();
        }
        choices[1]!["was_picked"] = false;
        Assert.Equal(["Skip", "Skip"], Outcomes());
        offers[1]!["state"] = "unresolved";
        Assert.DoesNotContain("Skip", Outcomes());
        offers[1]!["state"] = "closed";
        point["rooms"]![0]!["room_type"] = "shop";
        Assert.Equal(["Left", "Left"], Outcomes());

        var stock = JsonNode.Parse("""
            {"kind":"shop","source":"MerchantInventory.Setup","address":"S","at":[0,0,0],"state":"closed","actions":[],
             "items":[{"type":"potion","slot":10,"value":{"id":"POTION.DUPLICATOR"}},
                      {"type":"potion","slot":11,"value":{"id":"POTION.SWIFT_POTION"}},
                      {"type":"potion","slot":12,"value":{"id":"POTION.CLARITY"}}]}
            """)!;
        offers.Add(stock);
        Assert.Equal(["Left", "Left"], Outcomes());
        choices.Add(choices[0]!.DeepClone());
        Assert.Equal(["Skip", "Skip"], Outcomes());
        stock["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"failed"}]""");
        Assert.Equal(["Skip", "Skip"], Outcomes());
        stock["actions"] = JsonNode.Parse("""[{"order":2,"items":[0],"result":"bought","paid":50}]""");
        Assert.DoesNotContain("Skip", Outcomes());
        choices.RemoveAt(2);
        Assert.Equal(2, Outcomes().Count(v => v == "Skip"));
        choices.Add(choices[0]!.DeepClone());
        offers.Add(JsonNode.Parse("""
            {"kind":"shop","source":"MerchantInventory.Setup","address":"T","at":[0,0,0],"state":"closed",
             "parent":{"offer":2,"item":0},"actions":[],"items":[{"type":"potion","slot":10,"value":{"id":"POTION.DUPLICATOR"}}]}
            """));
        Assert.Equal(2, Outcomes().Count(v => v == "Skip"));
        stock["state"] = "unresolved";
        Assert.DoesNotContain("Skip", Outcomes());
        choices.Clear();
        offers[0]!["actions"] = JsonNode.Parse("""[{"order":3,"items":[0],"result":"failed"},{"order":4,"items":[0],"result":"skipped"}]""");
        Assert.Single(Outcomes(), v => v == "Skip");
    }

    [Fact]
    public void ShiftedPotionDrawDistinguishesKeepingPassingAndFailedAttempts()
    {
        var keep = Fire(6, "HEAL");
        var records = keep["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null]],[2,"entry",["POTION.BLOCK_POTION"]]]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","entry":"[\"potion identity\",\"generic\",\"Common\",0]","value":{"id":"POTION.BLOCK_POTION"}}],
              "actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        var pass = keep.DeepClone().AsObject();
        var other = pass["seedline_comparison"]!;
        other["potion_belts"] = JsonNode.Parse("""[[2,"victory",["POTION.A"]],[3,"entry",["POTION.A"]]]""");
        var offer = other["offers"]![0]!;
        offer["at"]![1] = 1;
        offer["actions"]![0]!["result"] = "failed";
        var stats = pass["map_point_history"]![0]![1]!["player_stats"]![0]!;
        stats["potion_choices"] = JsonNode.Parse("""[{"choice":"POTION.BLOCK_POTION","was_picked":false}]""");
        Assert.True(Assert.Single(Differences(keep, pass)) is
        {
            LeftFloor: 1, RightFloor: 2,
            LeftDetail.Potions: [{ Verb: "Gained" }], RightDetail.Potions: [{ Verb: "Skip" }]
        });
        stats["potion_choices"] = null;
        Assert.True(Assert.Single(Differences(keep, pass)) is
        {
            Difference: Difference.Unknown,
            LeftDetail.Potions: [{ Verb: "Gained" }], RightDetail.Potions: [{ Verb: "Failed" }]
        });
        var failed = keep.DeepClone().AsObject();
        failed["seedline_comparison"]!["offers"]![0]!["actions"]![0]!["result"] = "failed";
        failed["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[1,"victory",["POTION.A"]],[2,"entry",["POTION.A"]]]""");
        Assert.True(Assert.Single(Differences(keep, failed)) is { RightDetail.Potions: [{ Verb: "Failed", Text: "POTION.BLOCK_POTION" }] });
        var skipped = failed.DeepClone().AsObject();
        skipped["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_choices"] =
            JsonNode.Parse("""[{"choice":"POTION.BLOCK_POTION","was_picked":false}]""");
        Assert.DoesNotContain(Compare(failed, skipped), r => IsPotion(r.Section) && r.Difference == Difference.Match);
        Assert.Contains(Compare(skipped, skipped.DeepClone().AsObject()), r => r is
        {
            Section: Section.PotionRewards, Difference: Difference.Match, LeftDetail.Potions: [{ Verb: "Skip" }]
        });

        other["potion_belts"] = JsonNode.Parse("""[[2,"victory",[null]],[3,"entry",[null]]]""");
        offer["actions"]![0]!["result"] = "success";
        stats["potion_discarded"] = new JsonArray("POTION.BLOCK_POTION");
        Assert.True(Assert.Single(Differences(keep, pass)) is
        {
            Section: Section.PotionRewards, LeftFloor: 1, RightFloor: 2,
            LeftDetail.Potions: [{ Verb: "Gained" }], RightDetail.Potions: [{ Verb: "Discarded" }]
        });
        records["offers"]![0]!["actions"] = new JsonArray();
        records["potion_belts"]![1]![2]![0] = null;
        keep["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_choices"] =
            JsonNode.Parse("""[{"choice":"POTION.BLOCK_POTION","was_picked":false}]""");
        Assert.Empty(Differences(keep, pass));
    }

    [Fact]
    public void RerollIsAnAlternativeAndDoesNotDuplicateTheReplacement()
    {
        var runs = Runs("natural-drift");
        var cards = Compare(runs[0], runs[1]).Where(r => r.Section == Section.Cards).ToArray();
        var row = Assert.Single(cards, r => r.LeftFloor == 19 && r.RightFloor == 19);
        Assert.Equal(Difference.Choice, row.Difference);
        Assert.Contains("Rerolled", row.Left);
        Assert.True(CardSlots(row) is [{ Shared: true }, { Shared: true }, { Shared: true }]);
        Assert.True(row.LeftDetail.RelicAction is { Text: "Rerolled", Picked: true });
        Assert.Null(row.RightDetail.RelicAction);
        Assert.Contains("TAUNT", row.Right);
        var replacement = Assert.Single(cards, r => r.RightFloor == 23);
        Assert.True(replacement is { LeftFloor: 19, Difference: Difference.Match, Left: "Skipped", Right: "Skipped" });
        Assert.Same(row.LeftDetail.CardOffer, replacement.LeftDetail.RerollParent);
        Assert.Null(replacement.RightDetail.RerollParent);
        Assert.True(Assert.Single(cards, r => r.LeftFloor == 33) is
        { Difference: Difference.Match, LeftDetail.RelicAction: { Reroll: true, Picked: false }, RightDetail.RelicAction: null });
    }

    [Fact]
    public void APlainSkipMatchesRerollWithoutMergingTheReplacement()
    {
        var runs = Runs("natural-drift");
        // Keep the plain skip opposite the reroll on floor 29, but take a card opposite its replacement.
        var later = RunComparisonOffer.AtPoint(runs[1]["seedline_comparison"]!.AsObject(), 1, 13)
            .Single(o => (string?)o["items"]?[0]?["type"] == "card");
        later["actions"]![0]!.AsObject().Remove("alternative");
        later["actions"]![0]!["items"] = new JsonArray(0);
        foreach (var swapped in new[] { false, true })
        {
            var rows = swapped ? Compare(runs[1], runs[0]) : Compare(runs[0], runs[1]);
            var cards = rows.Where(r => r.Section == Section.Cards).ToArray();
            var link = Assert.Single(RerollLinks(cards), l => cards[l.From] is { LeftFloor: 29, RightFloor: 29 });
            var original = cards[link.From];
            Assert.Equal(Difference.Match, original.Difference);
            Assert.True((swapped ? original.RightDetail : original.LeftDetail).Rerolled);
            Assert.True(Assert.Single((swapped ? original.LeftDetail : original.RightDetail).Cards!, c => c.Skip).Picked);
            Assert.Equal(Difference.Choice, cards[link.To].Difference);
            var filtered = cards.Where(c => c.Difference != Difference.Match).ToArray();
            Assert.DoesNotContain(RerollLinks(filtered), l => filtered[l.To] == cards[link.To]);
        }
    }

    [Fact]
    public void BothRerollsShareOneLinkOnlyWhenTheirReplacementsPair()
    {
        var run = Runs("natural-drift")[0];
        var other = run.DeepClone().AsObject();
        var cards = Compare(run, other).Where(r => r.Section == Section.Cards).ToArray();
        var shared = RerollLinks(cards).First();
        Assert.True(shared is { Left: true, Right: true, Separate: false } && shared.From + 1 == shared.To);
        Assert.Empty(RerollLinks([cards[shared.To]]));
        // A different replacement branches the arrows. A different original makes them converge.
        foreach (var change in new[] { shared.To, shared.From })
        {
            var offer = cards[change].RightDetail.CardOffer!;
            var address = (string)offer["address"]!;
            offer["address"] = """["card triple","IRONCLAD_CARD_POOL","rare-bearing",98]""";
            var rows = Compare(run, other).Where(r => r.Section == Section.Cards && (r.LeftFloor ?? r.RightFloor) >= 19)
                .Take(3).ToArray();
            offer["address"] = address;
            var links = RerollLinks(rows).ToArray();
            Assert.All(rows, row => Assert.Equal(19, row.LeftFloor ?? row.RightFloor));
            Assert.Equal(2, links.Length);
            Assert.All(links, link => Assert.True(link.Separate && link.Left != link.Right));
            Assert.NotEqual(links[0].Left, links[1].Left);
            Assert.Equal(change == shared.To, links[0].From == links[1].From);
            Assert.Equal(change == shared.From, links[0].To == links[1].To);
        }
    }

    [Fact]
    public void RerollKeepsItsOwnReplacementWhenOtherOffersIntervene()
    {
        var runs = Runs("natural-drift");
        var offers = runs[0]["seedline_comparison"]!["offers"]!.AsArray();
        var parent = offers.First(o => (string?)o!["state"] == "rerolled")!;
        var replacement = offers.First(o => (int?)o!["parent"]?["offer"] == offers.IndexOf(parent))!;
        var other = replacement.DeepClone().AsObject();
        other["address"] = """["card triple","IRONCLAD_CARD_POOL","Rare",99]""";
        other.Remove("parent");
        offers.Insert(offers.IndexOf(replacement), other);
        foreach (var o in offers.Skip(offers.IndexOf(replacement) + 1))
            if (o!["parent"]?["offer"] is { } index) o["parent"]!["offer"] = (int)index + 1;
        foreach (var swap in new[] { false, true })
        {
            var rows = swap ? Compare(runs[1], runs[0]) : Compare(runs[0], runs[1]);
            var details = rows.Where(r => r.Section == Section.Cards).Select(r => swap ? r.RightDetail : r.LeftDetail).ToArray();
            int i = Array.FindIndex(details, d => d.CardOffer == parent);
            Assert.True(i >= 0);
            Assert.Same(replacement, details[i + 1].CardOffer);
            Assert.Same(parent, details[i + 1].RerollParent);
            Assert.Null(Assert.Single(details, d => d.CardOffer == other).RerollParent);
        }
        replacement.AsObject().Remove("parent");
        Assert.Null(Assert.Single(Compare(runs[0], runs[1]), r => r.RightFloor == 23 && r.Section == Section.Cards).LeftDetail.RerollParent);
    }

    [Fact]
    public void ChangedOffersKeepTheVerdictWhenBothRunsPickCorrespondingCards()
    {
        var runs = Runs("unclaimed");
        foreach (var swap in new[] { false, true })
        {
            var rows = Differences(runs[swap ? 1 : 0], runs[swap ? 0 : 1]);
            foreach (var (left, right) in new[] { (28, 35), (29, 36), (31, 37) })
            {
                var row = Assert.Single(rows, r => r.Section == Section.Cards &&
                    r.LeftFloor == (swap ? right : left) && r.RightFloor == (swap ? left : right));
                Assert.True(row is { Difference: Difference.Offer, OfferChoice: Difference.Match });
            }
        }
    }

    [Fact]
    public void AChangedThirdOptionDoesNotMakeTwoSharedVersionsInterchangeable()
    {
        var a = Fire(6, "HEAL");
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone();
        a["seedline_comparison"]!["offers"] = new JsonArray(offer);
        offer["items"]![1]!["value"] = offer["items"]![0]!["value"]!.DeepClone();
        offer["items"]![1]!["value"]!["current_upgrade_level"] = 1;
        offer["actions"]![0]!["items"] = new JsonArray(0);
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!["offers"]![0]!;
        other["actions"]![0]!["items"] = new JsonArray(1);
        other["items"]![2]!["value"]!["id"] = "CARD.ANGER";
        Assert.True(Assert.Single(Differences(a, b)) is { Difference: Difference.Offer, OfferChoice: Difference.Partial });
    }

    [Fact]
    public void CardMenusPreserveBundlesAndTheNumberOfPicks()
    {
        var a = Fire(6, "HEAL");
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone();
        a["seedline_comparison"]!["offers"] = new JsonArray(offer);
        offer["items"]!.AsArray().Add(offer["items"]![0]!.DeepClone());
        offer["actions"]![0]!["items"] = new JsonArray(0, 1);
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!["offers"]![0]!;
        other["actions"]![0]!["items"] = new JsonArray(0, 3);
        var row = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.Equal(Difference.Partial, row.Difference);
        Assert.Equal(1, row.LeftDetail.Cards!.Count(o => o.Picked && o.Text == "CARD.RAMPAGE"));
        Assert.Equal(2, row.RightDetail.Cards!.Count(o => o.Picked && o.Text == "CARD.RAMPAGE"));
        // The bundle picker opens directly and has no combat reward alternatives.
        offer.AsObject().Remove("alternatives");
        other.AsObject().Remove("alternatives");
        offer["bundles"] = new JsonArray(new JsonArray(0, 1), new JsonArray(2, 3));
        other["bundles"] = new JsonArray(new JsonArray(3, 2), new JsonArray(1, 0));
        other["actions"]![0]!["items"] = new JsonArray(1, 0);
        row = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.Equal(Difference.Match, row.Difference);
        var bundle = Assert.Single(row.LeftDetail.Cards!, c => c.Picked);
        Assert.Equal("CARD.RAMPAGE · CARD.RUPTURE", bundle.Text);
        Assert.Equal(["CARD.RAMPAGE", "CARD.RUPTURE"], bundle.Faces!.Select(f => (string)f["id"]!));
        Assert.True(CardSlots(row) is [
        { Shared: true, Left.Picked: true, Right.Picked: true },
        { Shared: true, Left.Picked: false, Right.Picked: false }]);
        Line Changed() => Assert.Single(Compare(a, b), r => r.Section == Section.Cards && r.Difference == Difference.Offer);
        other["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        Assert.Equal(Difference.Match, Changed().OfferChoice);
        other["actions"]![0]!["items"] = new JsonArray(2, 3);
        Assert.Equal(Difference.Partial, Changed().OfferChoice);
        other.AsObject().Remove("bundles");
        other["actions"]![0]!["items"] = new JsonArray(0, 1);
        Assert.Equal(Difference.Partial, Changed().OfferChoice);
        other["actions"]![0]!["items"] = new JsonArray(2);
        Assert.Equal(Difference.Choice, Changed().OfferChoice);
        other["actions"] = new JsonArray();
        Assert.Null(Changed().OfferChoice);
        other["bundles"] = offer["bundles"]!.DeepClone();
        other["items"] = offer["items"]!.DeepClone();
        Assert.Equal(Difference.Result, Assert.Single(Compare(a, b), r => r.Section == Section.Cards).Difference);
    }

    [Fact]
    public void UnequalMenusReserveEveryExactCopyBeforePairingChangedVersions()
    {
        CardOption Card(string id, string key) => new(id, key, "same localized title", false);
        var a = Card("A", "A");
        var b = Card("B", "B");
        var upgraded = Card("A", "A+");
        var line = new Line(Section.Cards, Difference.Offer, 1, "", 2, "",
            new(0, Cards: [upgraded, b, a, a]), new(0, Cards: [a, a, b, Card("C", "C"), b]));
        Assert.True(CardSlots(line) is [
        { Shared: false, Left.Key: "A+", Right.Key: "C" }, { Shared: true, Left.Key: "B" },
        { Shared: true, Left.Key: "A" }, { Shared: true, Left.Key: "A" }, { Left: null, Right.Key: "B" }]);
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
    public void PotionUseDropsAndBeltChangesKeepTheFightWithinTheEvent()
    {
        var a = Fire(6, "HEAL");
        var point = a["map_point_history"]![0]![0]!;
        point["rooms"] = JsonNode.Parse("""[{"room_type":"event","model_id":"EVENT.PUNCH_OFF"},{"room_type":"monster"}]""");
        var rec = a["seedline_comparison"]!;
        rec["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,1],"potion_uses":[]}]""");
        rec["potion_drops"] = JsonNode.Parse("""[[[0,0,1],0,true]]""");
        rec["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null]],[2,"entry",["POTION.B"]]]""");
        rec["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","at":[0,0,1],"state":"closed","address":"B",
              "items":[{"type":"potion","value":{"id":"POTION.B"}}],"actions":[{"order":0,"items":[0],"result":"success"}]}]
            """);
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!;
        other["potion_belts"]![1]![2]![0] = null;
        rec["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray("POTION.A");
        point["player_stats"]![0]!["potion_used"] = new JsonArray("POTION.A");
        var potions = Compare(a, b).Where(row => IsPotion(row.Section)).ToArray();
        Assert.Equal([("Used", "POTION.A"), ("Gained", "POTION.B")],
            Actions(potions.Select(row => Assert.Single(row.LeftDetail.Potions!))));
        Assert.All(potions, row => Assert.True(row is { LeftDetail.Room: 1, RightDetail.Room: 1 }));
        rec["potion_belts"]![0]![2]![0] = "POTION.C";
        point["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.C");
        Assert.Contains(Compare(a, b), row => row.LeftDetail is
        { Room: 1, Potions: [{ Verb: "Gained", Text: "POTION.B", Replaced: [{ Text: "POTION.C" }] }] });
        other["potion_belts"]!.AsArray().RemoveAt(1);
        Assert.Contains(Compare(a, b), row => row is
        {
            Section: Section.PotionRewards, Difference: Difference.Unknown, LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.B" }],
            RightDetail.Potions: [{ Verb: "Gained", Text: "POTION.B", Replaced: null }]
        });
        other["potion_drops"]![0]![2] = false;
        other["offers"] = new JsonArray();
        Assert.Contains(Compare(a, b), row => row is
        {
            Section: Section.PotionRewards, Right: "No drop", RightDetail.Potions: null,
            LeftDetail.Room: 1, RightDetail.Room: 1
        });
    }

    [Fact]
    public void EventPickersCompareTheTargetAndKeepAmbiguousChangesSeparate()
    {
        var runs = Runs("natural-drift");
        var row = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Events && r.LeftFloor == 20);
        Assert.Equal(Difference.Partial, row.Difference);
        Assert.Null(row.LeftDetail.Outcomes);
        Assert.Equal("↑ CARD.FLAME_BARRIER+", row.LeftDetail.Parts![^1].Text);
        Assert.Equal("↑ CARD.TAUNT+", row.RightDetail.Parts![^1].Text);

        var other = runs[0].DeepClone().AsObject();
        other["map_point_history"]![1]![2]!["player_stats"]![0]!["upgraded_cards"]!.AsArray().Add("CARD.BASH");
        var changes = Assert.Single(Compare(runs[0], other), r => r.Section == Section.Rewards && r.RightFloor == 20);
        Assert.Equal("↑ CARD.FLAME_BARRIER+ · ↑ CARD.BASH+", changes.Right);
    }

    [Fact]
    public void AForcedOptionOrALaterPromptCanStillHaveAChosenTarget()
    {
        var run = Fire(6, "HEAL");
        var point = run["map_point_history"]![0]![0]!;
        var stats = point["player_stats"]![0]!;
        point["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.LUMINOUS_CHOIR"}""");
        run["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":["LUMINOUS_CHOIR.pages.INITIAL.options.REACH_INTO_THE_FLESH","LOCKED"],"locked":[1],"chosen":0}]
            """);
        stats["cards_removed"] = JsonNode.Parse("""[{"id":"CARD.STRIKE_IRONCLAD"},{"id":"CARD.STRIKE_IRONCLAD"}]""");
        var other = run.DeepClone().AsObject();
        stats["cards_removed"]![0]!["current_upgrade_level"] = 1;
        var removal = Assert.Single(Differences(run, other));
        Assert.Equal(Difference.Partial, removal.Difference);
        Assert.Contains("− CARD.STRIKE_IRONCLAD+", removal.Left);

        stats.AsObject().Remove("cards_removed");
        point["rooms"]![0]!["model_id"] = "EVENT.TRIAL";
        run["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":["TRIAL.pages.INITIAL.options.ACCEPT","REJECT"],"chosen":0},
             {"at":[0,0,0],"options":["TRIAL.pages.MERCHANT.options.INNOCENT","GUILTY"],"chosen":0}]
            """);
        stats["upgraded_cards"] = new JsonArray("CARD.ANGER", "CARD.BASH");
        other = run.DeepClone().AsObject();
        stats["upgraded_cards"]![0] = "CARD.TAUNT";
        Assert.Equal(Difference.Partial, Assert.Single(Differences(run, other)).Difference);
    }

    [Theory]
    [InlineData("MERCHANT", "GUILTY", "REGRET")]
    [InlineData("NOBLE", "INNOCENT", "REGRET")]
    [InlineData("NONDESCRIPT", "GUILTY", "DOUBT")]
    public void TrialKeepsTheCurseWithTheVerdictAfterRejecting(string subject, string verdict, string curse)
    {
        var run = JsonNode.Parse($$$"""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.TRIAL"}],"player_stats":[{}]}]],
             "seedline_comparison":{"complete":true,"schema_version":1,"event_menus":[
              {"at":[0,0,0],"options":["ACCEPT","TRIAL.pages.INITIAL.options.REJECT"],"chosen":1},
              {"at":[0,0,0],"options":["TRIAL.pages.REJECT.options.ACCEPT","DOUBLE_DOWN"],"chosen":0},
              {"at":[0,0,0],"options":["TRIAL.pages.{{{subject}}}.options.{{{verdict}}}","OTHER"],"chosen":0}],
              "offers":[{"kind":"grant","source":"EVENT.TRIAL","at":[0,0,0],"state":"closed","address":"curse",
                 "items":[{"type":"card","value":{"id":"CARD.{{{curse}}}"}}],
                 "actions":[{"order":0,"items":[0],"result":"success"}]}]}}
            """)!.AsObject();
        var rows = Compare(run, run.DeepClone().AsObject());
        Assert.Equal(3, rows.Length);
        Assert.Null(rows[1].LeftDetail.Outcomes);
        Assert.Equal("CARD." + curse, Assert.Single(rows[2].LeftDetail.Outcomes!).Text);
    }

    [Fact]
    public void MushroomUpgradesAreResultsNotTargets()
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.HUNGRY_FOR_MUSHROOMS"}],
              "player_stats":[{"upgraded_cards":["CARD.A","CARD.B"]}]}]],
             "seedline_comparison":{"complete":true,"schema_version":1,"offers":[],"event_menus":[
               {"at":[0,0,0],"options":["HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.FRAGRANT_MUSHROOM","BIG"],"chosen":0}]}}
            """)!.AsObject();
        var other = run.DeepClone().AsObject();
        run["map_point_history"]![0]![0]!["player_stats"]![0]!["upgraded_cards"]![1] = "CARD.C";
        var result = Assert.Single(Compare(run, other));
        Assert.True(result is { Section: Section.Events, Difference: Difference.Result, ResultAfterMatch: true });
        Assert.Equal("↑ CARD.C+", Assert.Single(result.LeftDetail.Outcomes!).Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RepyConsumesOnlyTheKeys(int choice)
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.WAR_HISTORIAN_REPY"}],
              "player_stats":[{"cards_removed":[{"id":"CARD.LANTERN_KEY"},{"id":"CARD.LANTERN_KEY"},{"id":"CARD.A"}]}]}]],
             "seedline_comparison":{"complete":true,"schema_version":1,"offers":[],"event_menus":[
               {"at":[0,0,0],"options":["WAR_HISTORIAN_REPY.pages.INITIAL.options.UNLOCK_CAGE",
                                       "WAR_HISTORIAN_REPY.pages.INITIAL.options.UNLOCK_CHEST"]}]}}
            """)!.AsObject();
        run["seedline_comparison"]!["event_menus"]![0]!["chosen"] = choice;
        var rows = Compare(run, Fire(1, "HEAL"));
        var repy = Assert.Single(rows, r => r.Section == Section.Events);
        Assert.Equal(["− CARD.LANTERN_KEY", "− CARD.LANTERN_KEY"],
            repy.LeftDetail.Outcomes!.Where(p => p.Item != null).Select(p => p.Text));
        Assert.Equal("− CARD.A", Assert.Single(rows, r => r.Section == Section.Rewards).Left);
    }

    [Fact]
    public void DecipherKeepsUpgradesWithTheirStepAcrossDifferentStoppingPoints()
    {
        var run = JsonNode.Parse("""
            {"map_point_history":[[{"rooms":[{"room_type":"event","model_id":"EVENT.TABLET_OF_TRUTH"}],
              "player_stats":[{"upgraded_cards":["CARD.A"]}]}]],
             "seedline_comparison":{"complete":true,"schema_version":1,"offers":[],"event_menus":[
               {"at":[0,0,0],"options":["TABLET_OF_TRUTH.pages.INITIAL.options.DECIPHER_1","SMASH"],"chosen":0},
               {"at":[0,0,0],"options":["TABLET_OF_TRUTH.pages.DECIPHER_1.options.DECIPHER","TABLET_OF_TRUTH.pages.DECIPHER.options.GIVE_UP"],"chosen":1}]}}
            """)!.AsObject();
        var other = run.DeepClone().AsObject();
        var upgrades = other["map_point_history"]![0]![0]!["player_stats"]![0]!["upgraded_cards"]!.AsArray();
        upgrades[0] = "CARD.B";
        var rows = Compare(run, other);
        Assert.True(rows is [{ Section: Section.Events, Difference: Difference.Result, ResultAfterMatch: true },
        { Section: Section.Events, Difference: Difference.Match, LeftDetail.Outcomes: null }]);
        Assert.Equal("CARD.A", (string?)Assert.Single(rows[0].LeftDetail.Outcomes!).Item!["id"]);

        var prompts = other["seedline_comparison"]!["event_menus"]!.AsArray();
        prompts.Add(prompts[1]!.DeepClone());
        prompts[1]!["chosen"] = 0;
        prompts[2]!["options"]![0] = "TABLET_OF_TRUTH.pages.DECIPHER_2.options.DECIPHER";
        upgrades[0] = "CARD.A";
        Assert.Equal(Difference.Match, Compare(run, other)[0].Difference);
        upgrades.Add("CARD.B");
        var repeated = Compare(other, run);
        Assert.True(repeated is [{ Difference: Difference.Match }, { Difference: Difference.Choice },
        { Difference: Difference.Extra, LeftDetail.Outcomes: null }]);
        Assert.Equal("CARD.B", (string?)Assert.Single(repeated[1].LeftDetail.Outcomes!).Item!["id"]);

        for (int step = 2; step <= 4; step++)
        {
            if (step > 2) prompts.Add(prompts[1]!.DeepClone());
            prompts[step]!["options"]![0] = $"TABLET_OF_TRUTH.pages.DECIPHER_{step}.options.DECIPHER";
            prompts[step]!["chosen"] = 0;
        }
        foreach (var id in new[] { "CARD.C", "CARD.D", "CARD.E", "CARD.F" }) upgrades.Add(id);
        var full = Compare(other, run);
        Assert.Equal(["CARD.E", "CARD.F"], full[4].LeftDetail.Outcomes!.Where(p => p.Item != null).Select(p => (string)p.Item!["id"]!));
    }

    [Fact]
    public void ColossalFlowerSharesAHeadingWithoutHidingALaterFork()
    {
        var runs = Runs("natural-drift");
        Line[] Flower() => EventRows(Compare(runs[0], runs[1]).Where(r => r.Section == Section.Events && r.LeftFloor == 21)).ToArray();
        var same = Flower();
        Assert.Equal(2, same.Length);
        var steps = same.SelectMany(s => s.LeftDetail.Menus!).ToArray();
        Assert.Equal(["REACH_DEEPER_1", "REACH_DEEPER_2", "POLLINOUS_CORE"],
            steps.Select(s => Assert.Single(s, o => o.Picked).Parts[0].Text.Split('.')[^1]));
        Assert.All(steps, s => Assert.Equal(2, s.Length));
        Assert.Equal("RELIC.POLLINOUS_CORE", Assert.Single(same[1].LeftDetail.Outcomes!).Text);
        Assert.DoesNotContain(Compare(runs[0], runs[1]), r => r.Section == Section.Relics && r.LeftFloor == 21);
        var last = runs[1]["seedline_comparison"]!["event_menus"]!.AsArray().Last(p =>
            p!["options"]![0]!.ToString() == "COLOSSAL_FLOWER.pages.REACH_DEEPER_2.options.EXTRACT_INSTEAD")!;
        last.AsObject().Remove("chosen");
        last.AsObject().Remove("history_key");
        Assert.Contains(Compare(runs[0], runs[1]), r => r is
        { Section: Section.Relics, RightFloor: 21, Right: "RELIC.POLLINOUS_CORE", RightDetail.RelicSource: "EVENT.COLOSSAL_FLOWER" });
        last["chosen"] = 0;
        last["history_key"] = last["options"]![0] + ".title";
        var offers = runs[1]["seedline_comparison"]!["offers"]!.AsArray();
        offers.Remove(offers.Single(o => (string?)o!["source"] == "EVENT.COLOSSAL_FLOWER"));
        runs[1]["map_point_history"]![1]![3]!["player_stats"]![0]!.AsObject().Remove("relic_choices");
        Assert.True(Flower() is [{ Difference: Difference.Match },
        { Difference: Difference.Choice, LeftDetail.Outcomes: { Length: 1 }, RightDetail.Outcomes: null }]);
        Assert.DoesNotContain(Compare(runs[0], runs[1]), r => r.Section == Section.Relics && r.LeftFloor == 21);
    }

    [Fact]
    public void SlipperyBridgeKeepsEachMatchingDecisionAndItsCardOnOneRow()
    {
        var runs = Runs("natural-drift");
        var rows = EventRows(Compare(runs[0], runs[1]).Where(l => l.LeftDetail.Subject == "EVENT.SLIPPERY_BRIDGE")).ToArray();
        Assert.Equal(["CARD.EXPECT_A_FIGHT", "CARD.DEFEND_IRONCLAD"], rows.Select(row =>
        {
            Assert.Equal(Difference.Match, row.Difference);
            var first = Assert.Single(row.LeftDetail.Menus!)[0];
            var card = Assert.Single(first.Parts, p => p.Item != null);
            Assert.Equal(first.Picked, card.Removed);
            return (string)card.Item!["id"]!;
        }));
    }

    [Fact]
    public void AbyssalBathsKeepsIdenticalLingerDecisionsSeparate()
    {
        var run = Fire(6, "HEAL");
        run["map_point_history"]![0]![0]!["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.ABYSSAL_BATHS"}""");
        run["seedline_comparison"]!["event_menus"] = JsonNode.Parse("""
            [{"at":[0,0,0],"options":["ABYSSAL_BATHS.pages.INITIAL.options.IMMERSE","ABYSSAL_BATHS.pages.INITIAL.options.ABSTAIN"],"chosen":0},
             {"at":[0,0,0],"options":["ABYSSAL_BATHS.pages.ALL.options.LINGER","ABYSSAL_BATHS.pages.ALL.options.EXIT_BATHS"],"chosen":0},
             {"at":[0,0,0],"options":["ABYSSAL_BATHS.pages.ALL.options.LINGER","ABYSSAL_BATHS.pages.ALL.options.EXIT_BATHS"],"chosen":1}]
            """);
        var steps = EventRows(Compare(run, run.DeepClone().AsObject()).Where(l => l.Section == Section.Events));
        Assert.Equal(["IMMERSE", "LINGER", "EXIT_BATHS"], steps.Select(s => Picked(s.LeftDetail).Parts[0].Text.Split('.')[^1]));
    }

    [Fact]
    public void ConveyorComparesTheForkOnceAndGivesEachDishItsOwnRow()
    {
        var r = Runs("conveyor");
        Line[] Dishes(JsonObject other) => EventRows(Compare(r[0], other)
            .Where(l => l.Section == Section.Events && l.LeftFloor == 4)).ToArray();
        var rows = Dishes(r[1]);
        Assert.Equal(6, rows.Length);
        Assert.Equal(Difference.Choice, rows[0].Difference);
        Assert.All(rows.Skip(1), row => Assert.Equal(Difference.Extra, row.Difference));
        var same = Dishes(r[0].DeepClone().AsObject());
        Assert.All(same, row => Assert.Equal(Difference.Match, row.Difference));
        Assert.Equal(rows.Select(row => Picked(row.LeftDetail).Key), same.Select(row => Picked(row.LeftDetail).Key));
    }

    [Fact]
    public void ConveyorKeepsSelectedCardsAndAutomaticGrantsWithTheirDishes()
    {
        var run = Runs("conveyor")[0];
        var other = run.DeepClone().AsObject();
        var item = other["seedline_comparison"]!["offers"]!.AsArray().Single(o =>
            (string?)o!["kind"] == "transform" && (string?)o["source"] == "EVENT.ENDLESS_CONVEYOR")!["items"]![0]!;
        var rows = Compare(run, other);
        Line Dish(string name) => Assert.Single(rows, r => r.Section == Section.Events && r.Left.EndsWith(name));
        Assert.True(Assert.Single(TargetSlots(Dish("JELLY_LIVER"))).Shared);
        var salad = Dish("SEAPUNK_SALAD");
        Assert.True(SharedActivity(salad));
        Assert.Equal("CARD.FEEDING_FRENZY", Assert.Single(salad.LeftDetail.Outcomes!).Text);

        item["original"]!["id"] = "CARD.DEFEND_IRONCLAD";
        rows = Differences(run, other);
        var jelly = Dish("JELLY_LIVER");
        Assert.Equal(Difference.Partial, jelly.Difference);
        Assert.Equal("Transform · CARD.STRIKE_IRONCLAD", Assert.Single(jelly.LeftDetail.Outcomes!).Text);
        Assert.Equal("Transform · CARD.DEFEND_IRONCLAD", Assert.Single(jelly.RightDetail.Outcomes!).Text);
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.LeftFloor == 4);

        item["original"]!["id"] = "CARD.STRIKE_IRONCLAD";
        item["value"]!["id"] = "CARD.ANGER";
        rows = Compare(run, other);
        Assert.Equal(Difference.Match, Dish("JELLY_LIVER").Difference);
        var draw = Assert.Single(rows, r => r.Section == Section.Rewards && r.LeftFloor == 4);
        Assert.Equal(("CARD.STOKE", "CARD.ANGER"), (draw.Left, draw.Right));
    }

    [Fact]
    public void ConveyorAssignsUpgradesInOrderOnlyWhenEveryUpgradingStepHasOne()
    {
        foreach (var run in Runs("conveyor"))
        {
            var other = run.DeepClone().AsObject();
            var upgrades = other["map_point_history"]![0]![3]!["player_stats"]![0]!["upgraded_cards"]!.AsArray();
            upgrades[0] = "CARD.BASH";
            var change = Assert.Single(Differences(run, other), r => r.LeftFloor == 4);
            Assert.True(change is { Section: Section.Events, Difference: Difference.Result, ResultAfterMatch: true });
            Assert.Equal("↑ CARD.BASH+", Assert.Single(change.RightDetail.Outcomes!).Text);
            if (change.Left.EndsWith("OBSERVE_CHEF")) continue;
            var menus = other["seedline_comparison"]!["event_menus"]!.AsArray();
            var dish = menus.Single(m => (string?)m!["options"]![0] == "ENDLESS_CONVEYOR.pages.ALL.options.CAVIAR")!;
            dish["options"]![0] = "ENDLESS_CONVEYOR.pages.ALL.options.SPICY_SNAPPY";
            var rows = Compare(other, run);
            Assert.All(rows.Where(r => r.Left.EndsWith("SPICY_SNAPPY")), r => Assert.Null(r.LeftDetail.Outcomes));
            Assert.Contains(rows, r => r.Section == Section.Rewards && r.Left.Contains("BASH"));
            upgrades.Add("CARD.ANGER");
            rows = Compare(other, run);
            Assert.Equal(["↑ CARD.BASH+", "↑ CARD.ANGER+"], rows.Where(r => r.Left.EndsWith("SPICY_SNAPPY"))
                .Select(r => Assert.Single(r.LeftDetail.Outcomes!).Text));
        }
    }

    [Fact]
    public void RepeatedDaggerUpgradesAdvanceOnlyWhenTheCopyIsKnown()
    {
        const string dagger = "CARD.DINGY_DAGGER";
        var runs = Runs("conveyor");
        var run = runs[0];
        var records = run["seedline_comparison"]!.AsObject();
        var menus = records["event_menus"]!.AsArray();
        var dish = menus.Single(m => (string?)m!["options"]![0] == "ENDLESS_CONVEYOR.pages.ALL.options.CAVIAR")!;
        dish["options"]![0] = "ENDLESS_CONVEYOR.pages.ALL.options.SPICY_SNAPPY";
        run["map_point_history"]![0]![3]!["player_stats"]![0]!["upgraded_cards"] = new JsonArray(dagger, dagger);
        int[] Levels(params int[] levels)
        {
            records.Remove("inventories");
            new CheckpointInventories(records).Record(4, "entry", levels.Select(n =>
                new JsonObject { ["id"] = dagger, ["current_upgrade_level"] = n }).ToArray(), [], new());
            return Compare(run, runs[1]).Where(r => r.Left.EndsWith("SPICY_SNAPPY"))
                .Select(r => (int)Assert.Single(r.LeftDetail.Outcomes!).Item!["current_upgrade_level"]!).ToArray();
        }
        Assert.Equal([3, 4], Levels(2));
        Assert.Equal([3, 1], Levels(2, 2));
        Assert.Equal([1, 1], Levels(1, 2));
        Assert.Equal([1, 1], Levels());
    }

    [Fact]
    public void OnlySeparateUpgradeSelectionsCanHitOneDaggerTwice()
    {
        const string dagger = "CARD.DINGY_DAGGER";
        string[] targets = [dagger, "CARD.BASH", dagger, "CARD.ANGER", dagger, dagger];
        Assert.Equal(1, new RunComparisonInventory.UpgradeStep("EVENT.ENDLESS_CONVEYOR", targets, 2, 0).EarlierHits(2));
        Assert.Equal(2, new RunComparisonInventory.UpgradeStep("EVENT.TABLET_OF_TRUTH", targets, 4, 0).EarlierHits(2));
        Assert.Equal(2, new RunComparisonInventory.UpgradeStep("EVENT.TABLET_OF_TRUTH", targets, 5, 0).EarlierHits(2));
        var before = new CheckpointInventory(1, "entry", [new JsonObject { ["id"] = dagger, ["current_upgrade_level"] = 2 }], []);
        // War Hammer on elite victory followed by Whetstone can hit the same Dagger twice.
        Assert.Equal(4, RunComparisonInventory.ChangedLevel(dagger, true, before, 0, new(null, [dagger, dagger], 1, 0)));
        var two = before with { Deck = [.. before.Deck, .. before.Deck] };
        Assert.Equal(1, RunComparisonInventory.ChangedLevel(dagger, true, two, 0, new(null, [dagger, dagger, dagger], 2, 0)));
        // A shop can copy the Dagger with Dolly's Mirror before Whetstone upgrades both.
        Assert.Equal(3, RunComparisonInventory.ChangedLevel(dagger, true, before, 0, new(null, [dagger, dagger], 1, 1)));
    }

    [Fact]
    public void RepeatedJellyLiverNeedsOneTransformPerPurchase()
    {
        var run = Runs("conveyor")[0];
        var records = run["seedline_comparison"]!;
        var dishes = records["event_menus"]!.AsArray().OfType<JsonObject>().Where(m => (int)m["at"]![1]! == 3).ToArray();
        dishes[0]["options"]![0] = dishes[3]["options"]![0]!.DeepClone();
        dishes[2]["options"]![0] = "ENDLESS_CONVEYOR.pages.ALL.options.FRIED_EEL";
        var offers = records["offers"]!.AsArray();
        var second = offers.Single(o => (string?)o!["kind"] == "transform")!;
        var first = second.DeepClone();
        first["items"]![0]!["original"]!["id"] = "CARD.DEFEND_IRONCLAD";
        second["items"]![0]!["entry"] = """["permanent card identity","IRONCLAD_CARD_POOL",1]""";
        offers.Insert(offers.IndexOf(second), first);
        offers.Insert(offers.IndexOf(second), JsonNode.Parse("""
            {"kind":"grant","source":"EVENT.ENDLESS_CONVEYOR","at":[0,3,0],"state":"closed","address":"Eel",
             "items":[{"type":"card","entry":"[\"permanent card identity\",\"COLORLESS_CARD_POOL\",0]","value":{"id":"CARD.DISCOVERY"}}],
             "actions":[{"order":8,"items":[0],"result":"success"}]}
            """));
        var other = run.DeepClone().AsObject();
        var changes = other["seedline_comparison"]!["offers"]!.AsArray().Where(o => (string?)o!["kind"] == "transform").ToArray();
        changes[1]!["items"]![0]!["original"]!["id"] = "CARD.BASH";
        var rows = Compare(run, other);
        Line[] Jelly() => rows.Where(r => r.Section == Section.Events && r.Left.EndsWith("JELLY_LIVER")).ToArray();
        Assert.Equal([Difference.Match, Difference.Partial], Jelly().Select(r => r.Difference));
        var eel = Assert.Single(rows, r => r.Section == Section.Events && r.Left.EndsWith("FRIED_EEL"));
        Assert.Equal("CARD.DISCOVERY", Assert.Single(eel.LeftDetail.Outcomes!).Text);

        changes[1]!["items"]![0]!["original"]!["id"] = "CARD.STRIKE_IRONCLAD";
        offers.Remove(first);
        rows = Compare(run, other);
        Assert.Equal([Difference.Unknown, Difference.Unknown], Jelly().Select(r => r.Difference));
        Assert.All(Jelly(), row =>
        {
            Assert.Null(row.LeftDetail.Parts);
            Assert.Null(row.LeftDetail.Outcomes);
        });
        Assert.Contains(rows, r => r.Section == Section.Rewards && r.Left.Contains("STRIKE_IRONCLAD"));
    }

    private static JsonObject Fire(int floor, string action, int hp = 0, string? target = null, bool boss = false, int length = 10)
    {
        var points = new JsonArray();
        var run = new JsonObject
        {
            ["map_point_history"] = new JsonArray(points),
            ["seedline_comparison"] = JsonNode.Parse("""{"schema_version":1,"complete":true,"offers":[]}""")
        };
        for (var i = 1; i <= length; i++)
        {
            var type = i == floor ? "rest_site" : boss && i == floor + 1 ? "boss" : "monster";
            var stats = new JsonObject { ["hp_healed"] = hp };
            if (type == "rest_site")
            {
                stats["rest_site_choices"] = new JsonArray(action);
                if (target != null) stats["upgraded_cards"] = new JsonArray(target);
            }
            points.Add(new JsonObject
            {
                ["rooms"] = new JsonArray(new JsonObject { ["room_type"] = type }),
                ["player_stats"] = new JsonArray(stats)
            });
        }
        return run;
    }

    [Fact]
    public void SmithShowsTheResultWithoutChangingTheChoice()
    {
        var plain = Fire(6, "SMITH", target: "CARD.BASH");
        var smith = Assert.Single(Compare(plain, plain.DeepClone().AsObject()));
        var part = Assert.Single(smith.LeftDetail.Parts!);
        Assert.Equal("CARD.BASH+", part.Text);
        Assert.Equal(1, (int?)part.Item!["current_upgrade_level"]);

        JsonObject Dagger(int level)
        {
            var run = Fire(6, "SMITH", target: "CARD.DINGY_DAGGER");
            new CheckpointInventories(run["seedline_comparison"]!.AsObject()).Record(6, "entry",
                [new JsonObject { ["id"] = "CARD.DINGY_DAGGER", ["current_upgrade_level"] = level }], [], new());
            return run;
        }
        var row = Assert.Single(Compare(Dagger(2), Dagger(5)));
        Assert.Equal(Difference.Match, row.Difference);
        Assert.False(Assert.Single(TargetSlots(row)).Shared);
        Assert.Equal(3, (int?)row.LeftDetail.Parts![0].Item!["current_upgrade_level"]);
        Assert.Equal(6, (int?)row.RightDetail.Parts![0].Item!["current_upgrade_level"]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ReflectionsCanUpgradeTheDaggersItJustDowngraded(int copies)
    {
        var runs = Runs("routes");
        var stats = runs[1]["map_point_history"]!.AsArray().SelectMany(act => act!.AsArray()).ElementAt(38)!["player_stats"]![0]!;
        const string id = "CARD.DINGY_DAGGER";
        stats["downgraded_cards"] = new JsonArray(Enumerable.Repeat(id, copies).Select(s => (JsonNode?)s).ToArray());
        stats["upgraded_cards"] = stats["downgraded_cards"]!.DeepClone();
        var records = runs[1]["seedline_comparison"]!.AsObject();
        records.Remove("inventories");
        new CheckpointInventories(records).Record(39, "entry", Enumerable.Range(0, copies)
            .Select(_ => new JsonObject { ["id"] = id, ["current_upgrade_level"] = 3 }).ToArray(), [], new());
        var row = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Events && r.RightFloor == 39);
        Assert.Equal(copies, row.RightDetail.Outcomes!.Count(p => p.Prefix == "↓" && (int?)p.Item?["current_upgrade_level"] == 2));
        Assert.Equal(copies, row.RightDetail.Outcomes!.Count(p => p.Prefix == "↑" && (int?)p.Item?["current_upgrade_level"] == 3));
    }

    [Fact]
    public void CookingAndSmithingTheSameCardKeepSeparateTargets()
    {
        var cook = Fire(6, "COOK");
        cook["map_point_history"]![0]![5]!["player_stats"]![0]!["cards_removed"] = JsonNode.Parse("""[{"id":"CARD.BASH"}]""");
        var row = Assert.Single(Compare(cook, Fire(6, "SMITH", target: "CARD.BASH")), r => r.Section == Section.Campfires);
        Assert.True(Assert.Single(row.LeftDetail.Parts!).Removed);
        Assert.False(Assert.Single(row.RightDetail.Parts!).Removed);
        Assert.False(Assert.Single(TargetSlots(row)).Shared);
    }

    [Fact]
    public void OptionalFiresPairAcrossFloorsButNotWithThePreBossFire()
    {
        var a = Fire(6, "HEAL", 12);
        var b = Fire(8, "HEAL", 24);
        var match = Assert.Single(Compare(a, b));
        Assert.True(match is
        {
            Section: Section.Campfires, Difference: Difference.Match,
            LeftFloor: 6, Left: "rest/HEAL", RightFloor: 8, Right: "rest/HEAL"
        });
        Assert.Equal("rest/HEAL", Picked(match.LeftDetail).Parts[0].Text);
        Assert.Equal(Difference.Match, Assert.Single(Compare(a, Fire(8, "HEAL", 12))).Difference);
        Assert.Equal(Difference.Partial, Assert.Single(Compare(Fire(6, "SMITH", target: "CARD.A"), Fire(8, "SMITH", target: "CARD.B"))).Difference);
        var boss = Compare(a, Fire(8, "HEAL", boss: true));
        Assert.Equal(2, boss.Length);
        Assert.All(boss, r => Assert.Equal(Difference.Extra, r.Difference));
        Assert.Equal(Difference.Unknown, Assert.Single(Compare(Fire(6, "SMITH"), Fire(8, "SMITH", target: "CARD.B"))).Difference);
    }

    [Fact]
    public void EndingAtTheGuaranteedFireReservesItForTheOtherFinalFire()
    {
        var final = Fire(16, "HEAL", length: 16);
        var optional = Fire(13, "HEAL", length: 13);
        final["acts"] = new JsonArray("ACT.UNDERDOCKS");
        optional["acts"] = new JsonArray("ACT.UNDERDOCKS");
        var extra = Assert.Single(Compare(final, optional), row => row.Section == Section.Campfires);
        Assert.Equal(Difference.Extra, extra.Difference);
        Assert.Null(extra.LeftFloor);
        Assert.Equal(13, extra.RightFloor);
        Assert.True(RunComparisonData.RouteColumns(final, final.DeepClone().AsObject(), 0)[^1].Shared);
        Assert.False(RunComparisonData.RouteColumns(optional, optional.DeepClone().AsObject(), 0)[^1].Shared);
    }

    [Fact]
    public void RestMenusUseEntryButtonsWithoutChangingTheDecision()
    {
        var plain = Fire(6, "HEAL");
        var midas = Fire(6, "HEAL");
        midas["modifiers"] = new JsonArray(new JsonObject { ["id"] = "MODIFIER.MIDAS" });
        var noSmith = Assert.Single(Compare(midas, midas.DeepClone().AsObject()));
        Assert.Equal("rest/HEAL", Assert.Single(noSmith.LeftDetail.Menus![0]).Key);

        JsonObject WithCounters(int lifts, int swoops)
        {
            var run = Fire(6, "HEAL");
            var deck = JsonNode.Parse("""
                [{"id":"CARD.BYRDONIS_EGG"},{"id":"CARD.BASH","enchantment":{"id":"ENCHANTMENT.CLONE"}},
                 {"id":"CARD.BASH","enchantment":{"id":"ENCHANTMENT.CLONE"}}]
                """)!.AsArray();
            var relics = JsonNode.Parse($$$"""
                [{"id":"RELIC.GIRYA","props":{"ints":[{"name":"TimesLifted","value":{{{lifts}}}}]}},
                 {"id":"RELIC.BYRDPIP","props":{"ints":[{"name":"SwoopsPlayed","value":{{{swoops}}}}]}},
                 {"id":"RELIC.SHOVEL"},{"id":"RELIC.MEAT_CLEAVER"},{"id":"RELIC.PUMPKIN_CANDLE"},{"id":"RELIC.WUPPY"}]
                """)!.AsArray();
            new CheckpointInventories(run["seedline_comparison"]!.AsObject()).Record(6, "entry",
                deck.Select(c => c!.DeepClone().AsObject()), relics.Select(r => r!.DeepClone().AsObject()), new());
            return run;
        }

        var match = Assert.Single(Compare(WithCounters(2, 5), plain));
        Assert.Equal(Difference.Match, match.Difference);
        Assert.Equal(["rest/HEAL", "rest/SMITH"], match.RightDetail.Menus![0].Select(o => o.Key));
        Assert.Equal(["rest/HEAL", "rest/SMITH", "rest/HATCH", "rest/CLONE", "rest/LIFT", "rest/DIG", "rest/COOK",
            "rest/KINDLE", "rest/RESTORE"], match.LeftDetail.Menus![0].Select(o => o.Key));
        Assert.Equal("rest/HEAL", Picked(match.LeftDetail).Key);
        var later = Assert.Single(Compare(WithCounters(3, 6), plain)).LeftDetail.Menus![0];
        Assert.DoesNotContain(later, o => o.Key == "rest/LIFT");
        Assert.Contains(later, o => o.Key == "rest/EVOLVE" && !o.Picked);
    }

    [Fact]
    public void MeltedRelicsStayInHistoryWithoutAddingButtonsBonusesOrDiscounts()
    {
        static void Melt(JsonObject run)
        {
            foreach (var relic in run["seedline_comparison"]!["inventories"]!["states"]!.AsArray())
                relic!["props"] = JsonNode.Parse("""{"bools":[{"name":"IsWax","value":true},{"name":"IsMelted","value":true}]}""");
        }
        var wax = Fire(6, "HEAL", 35);
        var plain = Fire(6, "HEAL", 24);
        foreach (var run in new[] { wax, plain }) run["map_point_history"]![0]![5]!["player_stats"]![0]!["max_hp"] = 80;
        EntryRelics(wax, 6, "RELIC.SHOVEL", "RELIC.REGAL_PILLOW");
        EntryRelics(plain, 6);
        Melt(wax);
        var row = Assert.Single(Compare(wax, plain));
        Assert.Equal(Difference.Match, row.Difference);
        Assert.DoesNotContain(row.LeftDetail.Menus![0], o => o.Key == "rest/DIG");

        var shop = ShopRun(77, "RELIC.THE_COURIER");
        Melt(shop);
        Assert.Empty(Differences(shop, ShopRun(77)));
    }

    [Fact]
    public void ASecondRestActionConfirmsAnEarlierButtonAndConsumesTheFirst()
    {
        var run = Fire(6, "HEAL");
        run["map_point_history"]![0]![5]!["player_stats"]![0]!["rest_site_choices"] = new JsonArray("HEAL", "DIG");
        var rows = Compare(run, run.DeepClone().AsObject()).Where(r => r.Section == Section.Campfires).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal(["rest/HEAL", "rest/SMITH", "rest/DIG"], rows[0].LeftDetail.Menus![0].Select(o => o.Key));
        Assert.Equal(["rest/SMITH", "rest/DIG"], rows[1].LeftDetail.Menus![0].Select(o => o.Key));
        Assert.Equal("rest/DIG", Picked(rows[1].LeftDetail).Key);
    }

    [Fact]
    public void RestComparesEffectiveBonusesInsteadOfFloorTotals()
    {
        var runs = Runs("natural-drift");
        var fires = Compare(runs[0], runs[1]).Where(r => r.Section == Section.Campfires).ToArray();
        var capped = Assert.Single(fires, r => r.LeftFloor == 16);
        Assert.Equal(Difference.Result, capped.Difference);
        Assert.True(capped.ResultAfterMatch);
        Assert.Equal("rest/HEAL · +34 HP (RELIC.REGAL_PILLOW)", capped.Left);
        Assert.Equal("rest/HEAL · +28 HP", capped.Right);
        Assert.Equal(Difference.Match, Assert.Single(fires, r => r.LeftFloor == 43).Difference);

        JsonObject Rest(int amount, params string[] relics)
        {
            var run = Fire(6, "HEAL", amount);
            EntryRelics(run, 6, relics);
            run["map_point_history"]![0]![5]!["player_stats"]![0]!["max_hp"] = 83;
            return run;
        }
        Difference CompareRest(JsonObject a, JsonObject b) =>
            Assert.Single(Compare(a, b), r => r.Section == Section.Campfires).Difference;
        var ordinary = Rest(12);
        var pillow = Rest(24, "RELIC.REGAL_PILLOW");
        Assert.Equal(Difference.Match, CompareRest(ordinary, pillow));
        var bonus = Rest(25, "RELIC.REGAL_PILLOW");
        Assert.Equal(Difference.Result, CompareRest(pillow, bonus));
        foreach (var run in new[] { pillow, bonus })
        {
            var stats = run["map_point_history"]![0]![5]!["player_stats"]![0]!;
            stats["rest_site_choices"]!.AsArray().Add("SMITH");
            stats["upgraded_cards"] = new JsonArray("CARD.BASH");
        }
        Assert.Equal(Difference.Result, Assert.Single(Differences(pillow, bonus)).Difference);
        foreach (var run in new[] { pillow, bonus })
            run["modifiers"] = JsonNode.Parse("""[{"id":"MODIFIER.NIGHT_TERRORS"}]""");
        Assert.Empty(Differences(pillow, bonus));

        var humidifier = Rest(28, "RELIC.STONE_HUMIDIFIER", "RELIC.REGAL_PILLOW");
        humidifier["map_point_history"]![0]![5]!["player_stats"]![0]!["max_hp_gained"] = 5;
        var row = Assert.Single(Differences(ordinary, humidifier));
        Assert.Equal("rest/HEAL · +28 HP (RELIC.STONE_HUMIDIFIER)", row.Right);
        humidifier["map_point_history"]![0]![5]!["player_stats"]![0]!["hp_healed"] = 35;
        var both = Assert.Single(Differences(humidifier, ordinary));
        Assert.Equal(["+35 HP", "(", "RELIC.REGAL_PILLOW", "RELIC.STONE_HUMIDIFIER", ")"],
            both.LeftDetail.Outcomes!.Select(p => p.Text));
    }

    [Fact]
    public void HealingOnEntryAndFromPotionsDoesNotProveAPillowBonus()
    {
        var run = Fire(6, "HEAL", 30);
        var stats = run["map_point_history"]![0]![5]!["player_stats"]![0]!;
        stats["max_hp"] = 80;
        var other = run.DeepClone().AsObject();
        EntryRelics(other, 6);
        new CheckpointInventories(run["seedline_comparison"]!.AsObject()).Record(6, "entry",
            Enumerable.Repeat(new JsonObject { ["id"] = "CARD.BASH" }, 10),
            [new JsonObject { ["id"] = "RELIC.REGAL_PILLOW" }, new JsonObject { ["id"] = "RELIC.ETERNAL_FEATHER" }], new());
        Assert.Empty(Differences(run, other));
        stats["hp_healed"] = 40;
        stats["potion_used"] = new JsonArray("POTION.BLOOD_POTION");
        Assert.DoesNotContain(Differences(run, other), r => r.Section == Section.Campfires);
        var states = run["seedline_comparison"]!["inventories"]!["states"]!.AsArray();
        states.Single(s => (string?)s!["id"] == "RELIC.REGAL_PILLOW")!["id"] = "RELIC.STONE_HUMIDIFIER";
        stats["max_hp_gained"] = 5;
        var mixed = Assert.Single(Differences(run, other), r => r.Section == Section.Campfires);
        Assert.Equal("rest/HEAL · (RELIC.STONE_HUMIDIFIER)", mixed.Left);
        stats.AsObject().Remove("potion_used");
        stats["hp_healed"] = 7;
        Assert.Equal("rest/HEAL · +5 HP (RELIC.STONE_HUMIDIFIER)", Assert.Single(Differences(run, other)).Left);
    }

    [Fact]
    public void EarlierEndSilentlySuppressesOnlyUnpairedOpportunitiesBeyondIt()
    {
        var longer = Fire(8, "HEAL");
        var shorter = longer.DeepClone().AsObject();
        var visits = shorter["map_point_history"]![0]!.AsArray();
        while (visits.Count > 5) visits.RemoveAt(visits.Count - 1);
        Assert.Empty(Compare(shorter, longer));
        Assert.Empty(Compare(longer, shorter));
        var picker = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone();
        shorter["seedline_comparison"]!["offers"]!.AsArray().Add(picker.DeepClone());
        picker["at"]![1] = 7;
        var extra = picker.DeepClone();
        extra["address"] = """["card triple","IRONCLAD_CARD_POOL","non-Rare",1]""";
        extra["at"]![1] = 8;
        longer["seedline_comparison"]!["offers"] = new JsonArray(picker, extra);
        Assert.True(Assert.Single(Compare(shorter, longer), row => row.Section == Section.Cards)
            is { Difference: Difference.Match, LeftFloor: 2, RightFloor: 8 });
    }

    [Fact]
    public void FormatterFailuresAreNotMissingEvidence()
    {
        var run = Runs("branch")[0];
        var error = new InvalidOperationException("Broken label");
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() =>
            Compare(run, run.DeepClone().AsObject(), key => key == "Incomplete history" ? key : throw error)));
    }

    [Fact]
    public void DuplicateOfferCannotEstablishAChoiceOrAnExtraPicker()
    {
        var run = Runs("branch")[0];
        var other = run.DeepClone().AsObject();
        var offers = other["seedline_comparison"]!["offers"]!.AsArray();
        offers.Add(offers[2]!.DeepClone());
        var rows = Differences(run, other);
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
        var line = Assert.Single(Compare(runs[0], other), r => r.Difference != Difference.Match);
        Assert.Equal(Difference.Unknown, line.Difference);
        Assert.Equal("Unresolved", line.Right);
        Assert.Equal("Unresolved", line.RightDetail.Status);
        Assert.False(line.RightDetail.Unopened);
        Assert.DoesNotContain(line.RightDetail.Cards!, c => c.Picked);
        other.Remove("seedline_comparison");
        Assert.Contains(Compare(runs[0], other), r => r.Section == Section.Coverage && r.Difference == Difference.Unknown);
    }

    [Theory]
    [InlineData("SACRIFICE", "Sacrificed")]
    [InlineData("REROLL", "Rerolled")]
    public void RelicActionsNeverChangeTheOfferAndMatchOnlyPlainSkips(string action, string text)
    {
        var a = Fire(6, "HEAL");
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone();
        a["seedline_comparison"]!["offers"] = new JsonArray(offer);
        var b = a.DeepClone().AsObject();
        var special = b["seedline_comparison"]!["offers"]![0]!;
        special["alternatives"]!.AsArray().Add(action);
        Line Cards() => Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.True(Cards() is { Difference: Difference.Match, LeftDetail.RelicAction: null, RightDetail.RelicAction.Picked: false });

        var pick = offer["actions"];
        var skip = JsonNode.Parse("""[{"items":[],"result":"success","order":1,"alternative":"Skip"}]""")!;
        offer["actions"] = skip;
        special["actions"] = skip.DeepClone();
        var skipped = Cards();
        Assert.True(skipped is { Difference: Difference.Match, LeftDetail.RelicAction: null, RightDetail.RelicAction.Picked: false });
        Assert.True(Assert.Single(skipped.LeftDetail.Cards!, c => c.Skip).Picked);
        Assert.True(Assert.Single(skipped.RightDetail.Cards!, c => c.Skip).Picked);

        offer["actions"] = pick;
        special["actions"] = JsonNode.Parse($$"""[{"items":[],"result":"success","order":1,"alternative":"{{action}}"}]""");
        if (action == "REROLL") special["state"] = "rerolled";
        Assert.Equal(Difference.Choice, Cards().Difference);
        offer["actions"] = new JsonArray();
        Assert.True(Cards() is { Difference: Difference.Match, LeftDetail.Unopened: true, RightDetail.RelicAction.Picked: true });
        offer["actions"] = skip;
        var row = Cards();
        Assert.True(row is { Difference: Difference.Match, Left: "Skipped", RightDetail.RelicAction.Picked: true });
        Assert.Equal(text, row.Right);
        Assert.False(Assert.Single(row.RightDetail.Cards!, c => c.Skip).Picked);
        Assert.Equal(action == "REROLL", row.RightDetail.Rerolled);

        // An action omitted from both menus still belongs only to the player who used it.
        special["alternatives"] = offer["alternatives"]!.DeepClone();
        Assert.True(Cards() is { LeftDetail.RelicAction: null, RightDetail.RelicAction.Picked: true });
        special["alternatives"]!.AsArray().Add(action);

        special["items"]![0]!["value"]!["current_upgrade_level"] = 2;
        Assert.True(Cards() is { Difference: Difference.Offer, OfferChoice: Difference.Match });
        special["items"] = offer["items"]!.DeepClone();
        offer["alternatives"]!.AsArray().Add(action);
        Assert.Equal(Difference.Choice, Cards().Difference);
        offer["actions"] = new JsonArray();
        Assert.True(Cards() is { Difference: Difference.Choice, LeftDetail.Unopened: true });

        offer["actions"] = special["actions"]!.DeepClone();
        offer["state"] = special["state"]!.DeepClone();
        Assert.True(Cards() is { Difference: Difference.Match, LeftDetail.RelicAction.Picked: true, RightDetail.RelicAction.Picked: true });
    }

    [Fact]
    public void TakingACardDisagreesWithUnopenedButOtherUnclaimedRewardsOnlyDifferInResult()
    {
        var docks = Runs("unclaimed");
        Line Floor19() => Assert.Single(Compare(docks[0], docks[1]), r => r.Section == Section.Cards && r.LeftFloor == 19);
        var row = Floor19();
        Assert.Equal(Difference.Choice, row.Difference);
        Assert.False(row.ResultAfterMatch);
        Assert.Equal("CARD.UPPERCUT", row.Left);
        Assert.Equal("Unclaimed", row.Right);
        Assert.False(row.LeftDetail.Unopened);
        Assert.True(row.RightDetail.Unopened);
        Assert.Null(row.RightDetail.Status);
        Assert.DoesNotContain(row.RightDetail.Cards!, c => c.Picked);

        var offers = docks[1]["seedline_comparison"]!["offers"]!.AsArray();
        var menu = offers.Single(o => (string?)o!["source"] == "CardReward.OnSelect" &&
            (int)o["at"]![0]! == 1 && (int)o["at"]![1]! == 1)!;
        menu["state"] = "unresolved";
        Assert.Equal(Difference.Unknown, Floor19().Difference);
        menu["state"] = "closed";
        menu["actions"] = JsonNode.Parse("""[{"items":[0],"result":"failed","order":1}]""");
        Assert.True(Floor19() is { Difference: Difference.Result, RightDetail: { Unopened: false, Status: "Unclaimed" } });
        menu["actions"] = new JsonArray();
        menu["parent"] = new JsonObject { ["offer"] = 0 };
        Assert.True(Floor19() is { Difference: Difference.Result, RightDetail: { Unopened: false, Status: "Unclaimed" } });
        menu.AsObject().Remove("parent");
        menu["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        Assert.True(Floor19() is { Difference: Difference.Offer, OfferChoice: Difference.Choice });
        menu["items"]![0]!["value"]!.AsObject().Remove("current_upgrade_level");
        row.LeftDetail.CardOffer!.Remove("alternatives");
        menu.AsObject().Remove("alternatives");
        Assert.True(Floor19() is { Difference: Difference.Result, RightDetail: { Unopened: false, Status: "Unclaimed" } });
    }

    [Theory]
    [InlineData("RELIC.HEFTY_TABLET")]
    [InlineData("RELIC.LEAD_PAPERWEIGHT")]
    public void RelicPickersShowSkipWithoutInferringItWasChosen(string source)
    {
        var a = Fire(6, "HEAL");
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone().AsObject();
        a["seedline_comparison"]!["offers"] = new JsonArray(offer);
        offer["source"] = source;
        offer.Remove("alternatives");
        offer["actions"] = JsonNode.Parse("""[{"order":0,"result":"success","items":[0]}]""");
        var b = a.DeepClone().AsObject();
        b["seedline_comparison"]!["offers"]![0]!["actions"] = new JsonArray();
        var row = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.False(Assert.Single(row.LeftDetail.Cards!, c => c.Skip).Picked);
        Assert.False(Assert.Single(row.RightDetail.Cards!, c => c.Skip).Picked);
        Assert.True(row.RightDetail is { Unopened: false, Status: "Unclaimed" });
    }

    [Theory]
    [InlineData("RELIC.HEFTY_TABLET", true)]
    [InlineData("RELIC.LEAD_PAPERWEIGHT", true)]
    [InlineData("RELIC.SEA_GLASS", false)]
    public void ConfirmedEmptyPicksCompareAsChoicesWithoutInventingSkip(string source, bool skip)
    {
        var a = Fire(6, "HEAL");
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone().AsObject();
        a["seedline_comparison"]!["offers"] = new JsonArray(offer);
        offer["source"] = source;
        offer.Remove("alternatives");
        offer["actions"] = JsonNode.Parse("""[{"order":0,"result":"success","items":[]}]""");
        if (skip) offer["actions"]![0]!["alternative"] = "Skip";
        var b = a.DeepClone().AsObject();
        b["seedline_comparison"]!["offers"]![0]!["actions"]![0] = JsonNode.Parse("""{"order":0,"result":"success","items":[0]}""");
        var row = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.Equal(Difference.Choice, row.Difference);
        var chosen = Assert.Single(row.LeftDetail.Cards!, c => c.Picked);
        Assert.Equal(skip, chosen.Skip);
        Assert.Equal(!skip, chosen.ConfirmedEmpty);
        Assert.False(chosen.InCardGrid || row.LeftDetail.Unopened);
        var confirmed = a.DeepClone().AsObject();
        Assert.Equal(Difference.Match, Assert.Single(Compare(a, confirmed), r => r.Section == Section.Cards).Difference);
        offer["actions"] = new JsonArray();
        var legacy = Assert.Single(Compare(a, confirmed), r => r.Section == Section.Cards);
        Assert.DoesNotContain(legacy.LeftDetail.Cards!, c => c.Picked);
        Assert.Equal("Unclaimed", legacy.LeftDetail.Status);
        Assert.Equal(Difference.Unknown, legacy.Difference);
        offer["state"] = "unresolved";
        var pending = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.DoesNotContain(pending.LeftDetail.Cards!, c => c.Picked);
        Assert.Equal("Unresolved", pending.LeftDetail.Status);
    }

    [Fact]
    public void LanternKeyIsAFixedOfferEvenAfterReload()
    {
        var run = Fire(6, "HEAL");
        var other = run.DeepClone().AsObject();
        var records = run["seedline_comparison"]!;
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"EVENT.THE_LANTERN_KEY","address":"[\"history\",\"reward\",\"EVENT.THE_LANTERN_KEY\",0]",
              "at":[0,1,0],"state":"closed","items":[{"type":"card","value":{"id":"CARD.LANTERN_KEY"} }],
              "actions":[{"order":0,"items":[0],"result":"success"}]}]
            """);
        Line Key() => Assert.Single(Compare(run, other), r => r.Section == Section.Cards);
        Assert.True(Key() is { Difference: Difference.Extra, Left: "CARD.LANTERN_KEY" });
        other["seedline_comparison"]!["complete"] = false;
        Assert.Equal(Difference.Unknown, Key().Difference);
        other["seedline_comparison"] = records.DeepClone();
        var reward = other["seedline_comparison"]!["offers"]![0]!;
        reward["source"] = "SpecialCardReward.OnSelect";
        reward["address"] = """["history","reward","SpecialCardReward.OnSelect",1]""";
        Assert.Equal(Difference.Match, Key().Difference);
        reward["actions"] = new JsonArray();
        Assert.True(Key() is { Difference: Difference.Result, Right: "Unclaimed" });
        reward["state"] = "unresolved";
        Assert.Equal(Difference.Unknown, Key().Difference);
    }

    [Fact]
    public void UnopenedMatchesSkipAndItselfWithoutSelectingSkip()
    {
        var a = Fire(6, "HEAL");
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone();
        a["seedline_comparison"]!["offers"] = new JsonArray(offer);
        offer["actions"] = new JsonArray();
        var b = a.DeepClone().AsObject();
        var both = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.Equal(Difference.Match, both.Difference);
        Assert.Equal("Unclaimed", both.Left);
        Assert.True(both.LeftDetail.Unopened);
        Assert.True(both.RightDetail.Unopened);
        Assert.DoesNotContain(both.LeftDetail.Cards!, c => c.Picked || c.Text == "Unclaimed");
        offer["actions"] = JsonNode.Parse("""[{"items":[],"result":"success","order":1,"alternative":"Skip"}]""");
        var skipped = Assert.Single(Compare(a, b), r => r.Section == Section.Cards);
        Assert.Equal(Difference.Match, skipped.Difference);
        Assert.Contains(skipped.LeftDetail.Cards!, o => o.Skip && o.Picked);
        Assert.False(skipped.LeftDetail.Unopened);
        Assert.True(skipped.RightDetail.Unopened);
        Assert.Equal("Unclaimed", skipped.Right);
        Assert.DoesNotContain(Differences(b, a), r => r.Section == Section.Cards);
        skipped.RightDetail.CardOffer!["actions"] = JsonNode.Parse("""[{"items":[0],"result":"failed","order":1}]""");
        Assert.Equal(Difference.Unknown, Assert.Single(Compare(a, b), r => r.Section == Section.Cards).Difference);
    }

    [Fact]
    public void UnpairedUnopenedRewardRequiresUniqueCompleteCoverageForExtra()
    {
        var a = Fire(6, "HEAL");
        var b = a.DeepClone().AsObject();
        var offer = Runs("branch")[0]["seedline_comparison"]!["offers"]![2]!.DeepClone();
        offer["actions"] = new JsonArray();
        var offers = new JsonArray(offer);
        a["seedline_comparison"]!["offers"] = offers;
        Line[] Cards() => Compare(a, b).Where(r => r.Section == Section.Cards).ToArray();
        Assert.True(Assert.Single(Cards()) is { Difference: Difference.Extra, LeftDetail.Unopened: true });
        b["seedline_comparison"]!["complete"] = false;
        Assert.Equal(Difference.Unknown, Assert.Single(Cards()).Difference);
        b["seedline_comparison"]!["complete"] = true;
        offers.Add(offer.DeepClone());
        Assert.Equal(2, Cards().Length);
        Assert.All(Cards(), row => Assert.Equal(Difference.Unknown, row.Difference));
    }

    [Fact]
    public void EventConsequencesStayWithTheChoiceAndDoNotRepeatTheSelectedRelic()
    {
        var runs = Runs("routes");
        foreach (var reverse in new[] { false, true })
        {
            var rows = reverse ? Compare(runs[1], runs[0]) : Compare(runs[0], runs[1]);
            Detail Choice(int floor, bool older)
            {
                var left = older != reverse;
                var row = Assert.Single(rows, r => (r.Section == Section.Events || IsReward(r.Section)) &&
                    (left ? r.LeftFloor : r.RightFloor) == floor);
                Assert.True(row is { Section: Section.Events, Difference: Difference.Extra });
                return left ? row.LeftDetail : row.RightDetail;
            }
            var museum = Choice(30, true);
            Assert.Single(Picked(museum).Parts, p => (string?)p.Item?["id"] == "RELIC.OBSIDIAN_VICE");
            Assert.Equal("CARD.INJURY", (string?)Assert.Single(museum.Outcomes!).Item!["id"]);
            var mirrors = Choice(39, false);
            Assert.Contains(mirrors.Outcomes!, p => p.Text == "↑ CARD.MOLTEN_FIST+" && (int?)p.Item?["current_upgrade_level"] == 1);
            Assert.Contains(mirrors.Outcomes!, p => p.Text == "↓ CARD.AGGRESSION" && (int?)p.Item?["current_upgrade_level"] == 0);
            Assert.Equal(6, mirrors.Outcomes!.Count(p => p.Item != null));
            Assert.Equal("RELIC.FORGOTTEN_SOUL", (string?)Assert.Single(Choice(42, false).Outcomes!).Item!["id"]);
        }
    }

    [Fact]
    public void EventGroupingNeedsAConfirmedChoiceAndDoesNotAbsorbOtherSources()
    {
        var runs = Runs("routes");
        var records = runs[0]["seedline_comparison"]!;
        var injury = records["offers"]!.AsArray().Single(o => (string?)o!["source"] == "EVENT.MUSEUM_OF_TORTURE" &&
            (string?)o["items"]![0]!["type"] == "card")!;
        injury["source"] = "RELIC.OTHER";
        Assert.Contains(Differences(runs[0], runs[1]), r => r is { Section: Section.Rewards, LeftFloor: 30, Left: "CARD.INJURY" });
        injury["source"] = "EVENT.MUSEUM_OF_TORTURE";
        records["event_menus"]!.AsArray().Single(m => (string?)m!["history_key"] ==
            "MUSEUM_OF_TORTURE.pages.DISPLAY.options.TAKE.title")!.AsObject().Remove("chosen");
        foreach (var reverse in new[] { true, false })
        {
            var rows = reverse ? Differences(runs[1], runs[0]) : Differences(runs[0], runs[1]);
            var rewards = rows.Where(r => IsReward(r.Section) && (reverse ? r.RightFloor : r.LeftFloor) == 30);
            Assert.Equal([(Section.Relics, "RELIC.OBSIDIAN_VICE"), (Section.Rewards, "CARD.INJURY")],
                rewards.Select(r => (r.Section, reverse ? r.Right : r.Left)));
        }
    }

    [Fact]
    public void UnmatchedRewardsOmitCollectedFightAndChestGold()
    {
        var runs = Runs("routes");
        var rows = Compare(runs[0], runs[1]).Where(r => IsReward(r.Section)).ToArray();
        Assert.Equal(10, rows.Length);
        Assert.All(rows, row => Assert.Equal(Section.Relics, row.Section));
        Assert.Equal(["RELIC.BRONZE_SCALES", "RELIC.STURDY_CLAMP"],
            rows.Where(r => r.Difference == Difference.Extra).Select(r => r.Left));
        var chest = runs[1]["seedline_comparison"]!["offers"]!.AsArray().Last(o =>
            (string?)o!["kind"] == "grant" && (string?)o["items"]![0]!["type"] == "gold")!;
        var other = runs[1].DeepClone().AsObject();
        chest["items"]![0]!["value"] = 40;
        Assert.Equal(new Line(Section.Rewards, Difference.Result, 45, "39 Gold", 45, "40 Gold"),
            Assert.Single(Differences(other, runs[1])));
        chest["items"]![0]!["value"] = 39;
        chest["actions"] = new JsonArray();
        chest["state"] = "unresolved";
        Assert.Contains(Differences(runs[0], runs[1]), r => r is { Right: "39 Gold", Difference: Difference.Unknown });
    }

    [Fact]
    public void AnUnpairedTransformRetainsBothCardTargetsAndUnclaimedGoldKeepsItsStatus()
    {
        var a = Fire(6, "HEAL");
        var b = Fire(6, "HEAL");
        a["map_point_history"]![0]![0]!["rooms"]![0]!["model_id"] = "ENCOUNTER.OTHER";
        a["seedline_comparison"]!["offers"] = JsonNode.Parse("""
            [{"kind":"transform","source":"RELIC.LEAFY_POULTICE","at":[0,0,0],"state":"closed","address":"A",
              "items":[{"type":"card","original":{"id":"CARD.STRIKE_IRONCLAD"},"value":{"id":"CARD.STOKE"}}],
              "actions":[{"order":0,"items":[0],"result":"success"}]},
             {"kind":"reward","source":"GoldReward.OnSelect","at":[0,0,0],"state":"closed","address":"G",
              "items":[{"type":"gold","value":12}],"actions":[]}]
            """);
        var rows = Differences(a, b);
        Assert.Contains(rows, r => r is { Difference: Difference.Extra, Left: "12 Gold · Unclaimed" });
        Assert.Contains(rows, r => r is
        {
            Difference: Difference.Extra, Left: "CARD.STRIKE_IRONCLAD → CARD.STOKE",
            LeftDetail.Parts: [{ Item: not null }, { Text: "→" }, { Item: not null }]
        });
        b["seedline_comparison"]!["complete"] = false;
        Assert.Equal([Difference.Unknown, Difference.Unknown],
            Differences(a, b).Where(r => r.Section == Section.Rewards).Select(r => r.Difference));
        b["seedline_comparison"]!["complete"] = true;
        a["seedline_comparison"]!["offers"]![1]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        Assert.True(Assert.Single(Differences(b, a), r => r.Section == Section.Rewards) is
        { Right: "CARD.STRIKE_IRONCLAD → CARD.STOKE" });
    }

    [Fact]
    public void EctoplasmMakesSubsequentManualGoldClaimsCompareAsPasses()
    {
        var clicked = Fire(6, "HEAL");
        clicked["map_point_history"]![0]![1]!["player_stats"]![0]!["relic_choices"] =
            JsonNode.Parse("""[{"choice":"RELIC.ECTOPLASM","was_picked":true}]""");
        var offers = clicked["seedline_comparison"]!["offers"]!.AsArray();
        foreach (var point in new[] { 0, 2 })
            offers.Add(JsonNode.Parse($$"""
                {"kind":"reward","source":"GoldReward.OnSelect","at":[0,{{point}},0],"state":"closed","address":"G{{point}}",
                 "items":[{"type":"gold","value":14}],"actions":[{"order":{{point}},"items":[0],"result":"success"}]}
                """));
        var other = clicked.DeepClone().AsObject();
        var rewards = other["seedline_comparison"]!["offers"]!.AsArray();
        foreach (var reward in rewards) reward!["actions"] = new JsonArray();
        Line[] Gold() => Compare(clicked, other).Where(r => r.Section == Section.Rewards).ToArray();
        Assert.True(Gold() is [{ Difference: Difference.Choice, LeftFloor: 1 }]);

        other["map_point_history"]![0]![1]!["player_stats"]![0]!["relic_choices"]![0]!["was_picked"] = false;
        rewards[1]!["actions"] = offers[1]!["actions"]!.DeepClone();
        var row = Assert.Single(Gold(), r => r.LeftFloor == 3);
        Assert.True(row is { Difference: Difference.Choice, LeftDetail.Status: "Blocked", RightDetail.Status: null });
        Assert.False(row.LeftDetail.Menus![0][0].Picked);
        Assert.True(row.RightDetail.Menus![0][0].Picked);
        rewards[1]!["items"]![0]!["value"] = 12;
        Assert.True(Assert.Single(Gold(), r => r.LeftFloor == 3) is
            { Difference: Difference.Offer, OfferChoice: null, Left: "14 Gold · Blocked", Right: "12 Gold" });
        rewards.RemoveAt(1);
        Assert.True(Assert.Single(Gold(), r => r.LeftFloor == 3) is { Difference: Difference.Extra, LeftDetail.Status: "Blocked" });
    }

    [Fact]
    public void GoldShowsOnlyChangedAmountsOrClaims()
    {
        var run = Runs("branch")[0];
        var other = run.DeepClone().AsObject();
        var offer = other["seedline_comparison"]!["offers"]!.AsArray().First(o =>
            (string?)o!["source"] == "GoldReward.OnSelect")!;
        Assert.DoesNotContain(Compare(run, other), r => r.Section == Section.Rewards && r.Left.EndsWith(" Gold"));
        var actions = offer["actions"];
        offer["actions"] = new JsonArray();
        var claim = Assert.Single(Differences(run, other));
        Assert.True(claim is
        {
            Section: Section.Rewards, Difference: Difference.Choice,
            LeftFloor: 2, Left: "14 Gold", RightFloor: 2, Right: "14 Gold · Unclaimed"
        });
        Assert.Equal("14 Gold", Picked(claim.LeftDetail).Parts[0].Text);
        Assert.False(claim.RightDetail.Menus![0][0].Picked);
        Assert.DoesNotContain(Compare(other, other.DeepClone().AsObject()), r => r.Section == Section.Rewards &&
            r.Left.Contains(" Gold"));
        offer["state"] = "unresolved";
        Assert.Equal(Difference.Unknown, Assert.Single(Differences(run, other)).Difference);
        offer["state"] = "closed";
        offer["actions"] = actions;
        offer["items"]![0]!["value"] = 12;
        Assert.True(Assert.Single(Differences(run, other)) is
        {
            Section: Section.Rewards, Difference: Difference.Offer, OfferChoice: Difference.Match,
            LeftFloor: 2, Left: "14 Gold", RightFloor: 2, Right: "12 Gold"
        });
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
        Assert.Equal([0, 1], row.LeftDetail.Parts!.Where(p => p.Item != null)
            .Select(p => (int?)p.Item!["current_upgrade_level"] ?? 0));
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

    private static Line[] Recoveries(JsonObject left, JsonObject right) => Differences(left, right)
        .Where(r => r.Section == Section.Rewards && r.LeftFloor == 19).ToArray();

    [Fact]
    public void UnclaimedHopperReturnIsAResultDifferenceNotAnEscape()
    {
        var docks = Runs("unclaimed");
        var rows = Recoveries(docks[0], docks[1]);
        Assert.DoesNotContain(rows, row => row.Right.Contains(RunComparisonOffer.HopperEscape));
        var unclaimed = Assert.Single(rows, row => row.Left.Contains("PILLAGE"));
        Assert.Equal(Difference.Result, unclaimed.Difference);
        Assert.Contains("Unclaimed", unclaimed.Right);
    }

    [Fact]
    public void HopperEscapeIdentifiesTheLostCardOnlyWhenUnambiguous()
    {
        var recovered = Runs("routes")[0];
        var wing = Assert.Single(Runs("wing"));
        var escape = Assert.Single(Recoveries(recovered, wing), row => row.Left.Contains("FLASH_OF_STEEL"));
        Assert.Equal(Difference.Result, escape.Difference);
        Assert.Contains(RunComparisonOffer.HopperEscape, escape.Right);
        Assert.Contains("Lost", escape.Right);
        Assert.Equal("CARD.FLASH_OF_STEEL", (string?)Assert.Single(escape.RightDetail.Parts!, p => p.Item != null).Item!["id"]);

        var stats = wing["map_point_history"]![1]![1]!["player_stats"]![0]!;
        stats["cards_removed"]!.AsArray().Add(new JsonObject { ["id"] = "CARD.GUILTY" });
        var ambiguous = Assert.Single(Recoveries(recovered, wing), row => row.Left.Contains("FLASH_OF_STEEL"));
        Assert.Equal(Difference.Unknown, ambiguous.Difference);
        Assert.Contains(RunComparisonOffer.HopperEscape, ambiguous.Right);
        Assert.DoesNotContain("FLASH_OF_STEEL", ambiguous.Right);
        stats["stolen_loot"] = 0;
        var noTheft = Assert.Single(Recoveries(recovered, wing), row => row.Left.Contains("FLASH_OF_STEEL"));
        Assert.Equal(RunComparisonOffer.HopperEscape, noTheft.Right);
    }

    [Fact]
    public void HopperEscapeRequiresVictoryOrARecordedRewardScreen()
    {
        Assert.False(RunComparisonOffer.HopperEscaped([], stolen: true, won: false, complete: true));
        Assert.True(RunComparisonOffer.HopperEscaped([], stolen: true, won: true, complete: false));
        Assert.False(RunComparisonOffer.HopperEscaped([], stolen: false, won: true, complete: true));
        var card = new JsonObject { ["kind"] = "reward", ["source"] = "CardReward.OnSelect" };
        Assert.True(RunComparisonOffer.HopperEscaped([card], stolen: true, won: false, complete: false));
        var gold = new JsonObject
        {
            ["kind"] = "reward",
            ["source"] = "MODIFIER.MIDAS",
            ["items"] = new JsonArray(new JsonObject { ["type"] = "gold" })
        };
        Assert.False(RunComparisonOffer.HopperEscaped([card], stolen: false, won: true, complete: false));
        Assert.False(RunComparisonOffer.HopperEscaped([card, gold], stolen: false, won: true, complete: true));
        gold["source"] = "RELIC.AMETHYST_AUBERGINE";
        Assert.True(RunComparisonOffer.HopperEscaped([card, gold], stolen: false, won: true, complete: true));
        gold["source"] = "GoldReward.OnSelect";
        gold["address"] = """["history","reward","GoldReward.OnSelect",0]""";
        Assert.True(RunComparisonOffer.HopperEscaped([card, gold], stolen: false, won: true, complete: true));
        gold["address"] = """["gold reward","normal",7]""";
        Assert.False(RunComparisonOffer.HopperEscaped([card, gold], stolen: false, won: true, complete: true));
    }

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
        Assert.DoesNotContain(Differences(runs[0], runs[1]), l => l.Section == Section.Rewards &&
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
        var unresolved = Assert.Single(Recoveries(runs[0], right));
        Assert.Equal(Difference.Unknown, unresolved.Difference);
        Assert.EndsWith(" (Unknown)", unresolved.Right);
        offer["state"] = "closed";
        Assert.EndsWith(" (Unclaimed)", Assert.Single(Recoveries(runs[0], right)).Right);
        offers.Remove(offer);
        offers.Remove(offers.Single(o => (string?)o!["address"] == """["gold reward","normal",7]"""));
        right["map_point_history"]![1]![1]!["player_stats"]![0]!["stolen_loot"] = 1;
        Assert.EndsWith(" (Lost)", Assert.Single(Recoveries(runs[0], right)).Right);
        right["map_point_history"]![1]![1]!["player_stats"]![0]!["cards_removed"] = new JsonArray();
        var missing = Assert.Single(Recoveries(runs[0], right));
        Assert.Equal(Difference.Unknown, missing.Difference);
        Assert.Contains("Unknown", missing.Right);
    }

    [Fact]
    public void RelicClaimsFollowTheDrawAcrossElitesChestsAndGrants()
    {
        var runs = Runs("branch");
        var chest = runs[1]["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["address"] == """["chest",0]""")!;
        var elite = runs[0]["seedline_comparison"]!["offers"]!.AsArray().Single(o => (string?)o!["address"] ==
            """["relic identity","generic","Common",0]""")!;
        Line[] Claims() => Differences(runs[0], runs[1]).Where(r => r.Section == Section.Relics &&
            (r.LeftFloor is 7 or 10 || r.RightFloor is 10 or 12)).ToArray();
        var pickup = runs[1]["map_point_history"]![0]![9]!["player_stats"]![0]!["relic_choices"]![0]!;
        pickup["was_picked"] = false;
        chest["actions"] = new JsonArray();
        var choice = Assert.Single(Claims());
        Assert.True(choice is
        {
            Difference: Difference.Choice, LeftFloor: 7, Left: "RELIC.BOOK_OF_FIVE_RINGS",
            RightFloor: 10, Right: "RELIC.BOOK_OF_FIVE_RINGS · Unclaimed"
        });
        Assert.Equal(choice.Left, (string?)Assert.Single(choice.LeftDetail.Parts!).Item!["id"]);
        Assert.True(SharedActivity(choice));
        Assert.Null(choice.LeftDetail.Status);
        Assert.Equal("Unclaimed", choice.RightDetail.Status);
        elite["kind"] = "grant";
        elite["source"] = "RELIC.PAELS_WING";
        var grant = Assert.Single(Claims());
        Assert.Equal(Difference.Result, grant.Difference);
        Assert.False(grant.ResultAfterMatch);
        Assert.True(SharedActivity(grant));
        pickup["was_picked"] = true;
        chest["actions"] = elite["actions"]!.DeepClone();
        Assert.Empty(Claims());
        foreach (var reverse in new[] { false, true })
        {
            var rows = reverse ? Compare(runs[1], runs[0]) : Compare(runs[0], runs[1]);
            var match = Assert.Single(rows, r => r.Section == Section.Relics && r.Left == "RELIC.BOOK_OF_FIVE_RINGS");
            Assert.Equal(Difference.Match, match.Difference);
            Assert.True(SharedActivity(match));
            Assert.Equal("RELIC.PAELS_WING", (reverse ? match.RightDetail : match.LeftDetail).RelicSource);
            Assert.Null((reverse ? match.LeftDetail : match.RightDetail).RelicSource);
        }
        pickup["choice"] = "RELIC.OTHER";
        chest["items"]![0]!["value"]!["id"] = "RELIC.OTHER";
        var different = Assert.Single(Claims());
        Assert.True(different is { LeftFloor: 7, RightFloor: 10, Right: "RELIC.OTHER" });
        Assert.False(SharedActivity(different));
    }

    [Fact]
    public void RemainingPotionDrawsShowOnceWhileBothRunsAreStillPlaying()
    {
        var runs = Runs("routes");
        var rewards = Compare(runs[0], runs[1]).Where(r => r.Section == Section.PotionRewards).ToArray();
        var extras = rewards.Where(r => r.Difference == Difference.Extra).ToArray();
        Assert.Equal([35, 40, 45], extras.Select(r => r.LeftFloor));
        Assert.All(extras, r => Assert.Null(r.RightFloor));
        Assert.Equal(["POTION.DUPLICATOR", "POTION.FIRE_POTION", "POTION.COLORLESS_POTION"], extras.Select(r =>
        {
            var action = Assert.Single(r.LeftDetail.Potions!);
            Assert.Equal("Gained", action.Verb);
            Assert.False(action.Early);
            return action.Text;
        }));
        Assert.True(Assert.Single(rewards, r => r.LeftFloor == 21) is
        {
            Difference: Difference.Choice, RightFloor: 20, Right: "—",
            LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.DEXTERITY_POTION", Replaced: null }]
        });
    }

    [Fact]
    public void PotionLinksFollowConfirmedCopiesIncludingShiftedDropsAndBothEndsOfAReplacement()
    {
        var runs = Runs("routes");
        foreach (var olderOnLeft in new[] { true, false })
        {
            var rows = Compare(runs[olderOnLeft ? 0 : 1], runs[olderOnLeft ? 1 : 0])
                .SelectMany(r => (r.Shift?.Following ?? []).Prepend(r)).ToArray();
            IEnumerable<(int? Floor, string Verb, Part Item)> Endpoints(bool older)
            {
                var left = older == olderOnLeft;
                foreach (var row in rows)
                    foreach (var action in (left ? row.LeftDetail : row.RightDetail).Potions ?? [])
                    {
                        var floor = left ? row.LeftFloor : row.RightFloor;
                        foreach (var item in action.Parts ?? []) yield return (floor, action.Verb, item);
                        foreach (var item in action.Replaced ?? []) yield return (floor, "Discarded", item);
                    }
            }
            void Check(bool older, string id, int from, int to, string verb = "Used")
            {
                var parts = Endpoints(older).Where(e => (string?)e.Item.Item?["id"] == "POTION." + id).ToArray();
                var a = Assert.Single(parts, e => e.Floor == from && e.Verb == "Gained");
                var b = Assert.Single(parts, e => e.Floor == to && e.Verb == verb);
                var trace = Assert.IsType<PotionTrace>(a.Item.Trace);
                Assert.Equal((from, to, verb), (trace.Gained, trace.Spent, trace.Action));
                Assert.Same(trace, b.Item.Trace);
                Assert.Equal(2, Endpoints(older).Concat(Endpoints(!older)).Count(e => e.Item.Trace == trace));
            }
            Check(true, "FIRE_POTION", 40, 44);
            Check(true, "STABLE_SERUM", 14, 17);
            Check(true, "DEXTERITY_POTION", 21, 22);
            Check(true, "DEXTERITY_POTION", 25, 27);
            Check(true, "DUPLICATOR", 35, 36, "Discarded");
            Check(true, "POWER_POTION", 36, 40);
            Check(false, "CURE_ALL", 12, 37, "Discarded");
            Check(false, "ATTACK_POTION", 17, 38, "Discarded");
            Check(false, "BLOOD_POTION", 38, 49);
            // Two slots changed and either copy of Cure All could have been discarded.
            Assert.All(Endpoints(true).Where(e => e.Item.Text == "POTION.CURE_ALL"), e => Assert.Null(e.Item.Trace));
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("disappeared")]
    [InlineData("incomplete")]
    public void UncertainBeltContinuityBreaksOnlyThatRunsLink(string reason)
    {
        var a = Runs("routes")[0];
        var b = a.DeepClone().AsObject();
        var records = a["seedline_comparison"]!;
        var belts = records["potion_belts"]!.AsArray();
        var entry = belts.Single(belt => (int)belt![0]! == 42 && (string?)belt[1] == "entry")!.AsArray();
        if (reason == "missing") belts.Remove(entry);
        if (reason == "duplicate") entry.Add(new JsonArray("POTION.FIRE_POTION", "POTION.FIRE_POTION"));
        if (reason == "disappeared") entry.Add(new JsonArray(null, "POTION.CURE_ALL"));
        if (reason == "incomplete") records["complete"] = false;
        var rows = Compare(a, b);
        var use = Assert.Single(rows, r => r.Section == Section.PotionUse && r.LeftFloor == 44);
        Assert.True(SharedActivity(use));
        Assert.Null(use.LeftDetail.Potions![0].Parts![0].Trace);
        Assert.True(use.RightDetail.Potions![0].Parts![0].Trace is { Gained: 40, Spent: 44 });
    }

    [Fact]
    public void PotionUsedInTheLosingFightNeedsNoVictoryCheckpoint()
    {
        var runs = Runs("routes");
        var run = runs[1];
        var records = run["seedline_comparison"]!;
        var belts = records["potion_belts"]!.AsArray();
        belts.Remove(belts.Single(b => (int)b![0]! == 49 && (string?)b[1] == "victory"));
        run["win"] = false;
        run["map_point_history"]![2]![15]!["player_stats"]![0]!["potion_used"] = null;
        var row = Assert.Single(Compare(runs[0], run), r => r.Section == Section.PotionUse && r.RightFloor == 49);
        Assert.True(row.RightDetail.Potions![0].Parts![0].Trace is { Gained: 38, Spent: 49, Action: "Used" });
    }

    [Fact]
    public void FullBeltSwapTracesEachIdenticalCopyToItsOwnDestination()
    {
        var run = Fire(6, "HEAL");
        var records = run["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",[null]],[1,"victory"],[2,"entry",["POTION.A"]],[2,"victory"],[3,"entry"],[3,"victory",[null]]]
            """);
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.A"}}],"actions":[{"order":1,"items":[0],"result":"success"}]},
             {"kind":"reward","source":"PotionReward.OnSelect","address":"B","at":[0,1,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.A"}}],"actions":[{"order":2,"items":[0],"result":"success"}]}]
            """);
        run["map_point_history"]![0]![1]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.A");
        run["map_point_history"]![0]![2]!["player_stats"]![0]!["potion_used"] = new JsonArray("POTION.A");
        var rows = Compare(run, run.DeepClone().AsObject());
        var swap = Assert.Single(rows, r => r.LeftDetail.Potions is [{ Replaced: [_] }]);
        var action = swap.LeftDetail.Potions![0];
        Assert.True(action.Replaced![0].Trace is { Gained: 1, Spent: 2, Action: "Discarded" });
        Assert.True(action.Parts![0].Trace is { Gained: 2, Spent: 3, Action: "Used" });
        Assert.NotSame(action.Parts[0].Trace, swap.RightDetail.Potions![0].Parts![0].Trace);
    }

    [Fact]
    public void PotionGrantedAndUsedInOneFightCanBeTraced()
    {
        var run = Fire(6, "HEAL");
        var records = run["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"entry",["POTION.ENTROPIC_BREW"]],[1,"victory",[null]],[2,"entry"]]""");
        records["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,0],"potion_uses":["POTION.ENTROPIC_BREW","POTION.A"]}]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"grant","source":"POTION.ENTROPIC_BREW","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","in_combat":true,"value":{"id":"POTION.A"}}],
              "actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        var rows = Compare(run, Fire(6, "HEAL"));
        var grant = Assert.Single(rows, r => r.LeftDetail.Potions is [{ Verb: "Gained", Text: "POTION.A" }]);
        var use = Assert.Single(rows, r => r.Section == Section.PotionUse);
        var trace = grant.LeftDetail.Potions![0].Parts![0].Trace;
        Assert.True(trace is { Gained: 1, Spent: 1, Action: "Used" });
        Assert.Same(trace, use.LeftDetail.Potions![0].Parts![1].Trace);
    }

    [Fact]
    public void FixedEventRewardsKeepTheirOwnActionWhenOnlyOneRunReceivesTheOffer()
    {
        var a = Fire(6, "HEAL");
        var b = Fire(6, "HEAL");
        var visit = a["map_point_history"]![0]![0]!;
        visit["rooms"]![0] = JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.DROWNING_BEACON"}""");
        var records = a["seedline_comparison"]!;
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"EVENT.DROWNING_BEACON","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.GLOWWATER_POTION"}}],
              "actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        Line[] Rewards(JsonObject left, JsonObject right) =>
            Compare(left, right).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.True(Assert.Single(Rewards(a, b)) is
        {
            Difference: Difference.Extra, LeftFloor: 1, RightFloor: null,
            LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.GLOWWATER_POTION" }]
        });
        b["map_point_history"]![0]![0]!["rooms"] = visit["rooms"]!.DeepClone();
        records["potion_belts"] = JsonNode.Parse("""[[1,"entry",["POTION.B"]],[2,"entry",["POTION.GLOWWATER_POTION"]]]""");
        visit["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.B");
        Assert.True(Assert.Single(Rewards(b, a)) is
        {
            Difference: Difference.Extra, RightDetail.Potions:
            [{ Verb: "Gained", Replaced: [{ Text: "POTION.B" }] }]
        });
        Assert.Equal(Difference.Match, Assert.Single(Rewards(a, a.DeepClone().AsObject())).Difference);
        records["offers"]![0]!["actions"] = new JsonArray();
        records["potion_belts"]![1]![2]![0] = null;
        Assert.Equal([("Discarded", "POTION.B"), ("Left", "POTION.GLOWWATER_POTION")],
            Actions(Rewards(a, b).SelectMany(r => r.LeftDetail.Potions!)));
    }

    [Fact]
    public void FixedOffersSurviveWhenPotionCourierOffersADrawOnTheOtherSide()
    {
        var a = DropRun("1");
        var b = DropRun("1");
        foreach (var run in new[] { a, b })
        {
            run["map_point_history"]![0]![0]!["rooms"]![0] =
                JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.POTION_COURIER"}""");
            run["seedline_comparison"]!["potion_drops"] = null;
        }
        var offers = a["seedline_comparison"]!["offers"]!.AsArray();
        var fixedItem = offers[0]!["items"]![0]!.AsObject();
        fixedItem.Remove("entry");
        fixedItem["value"]!["id"] = "POTION.FOUL_POTION";
        offers.Add(offers[0]!.DeepClone());
        var rows = Compare(a, b).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.Equal(2, rows.Count(r => r.LeftDetail.Potions is [{ Verb: "Left", Text: "POTION.FOUL_POTION" }]));
        Assert.Single(rows, r => r.RightDetail.Potions is [{ Verb: "Left", Text: "POTION.A" }]);
        b["seedline_comparison"]!["offers"]![0]!["items"]![0]!.AsObject().Remove("entry");
        Assert.True(Assert.Single(Differences(a, b), r => r.Section == Section.PotionRewards) is
        { Difference: Difference.Result, LeftDetail.Potions: [{ Verb: "Offered" }] });
    }

    [Fact]
    public void DifferentMenusDuringAShiftStillShowTheIndependentDiscard()
    {
        var a = DropRun("110");
        var b = DropRun("011");
        a["map_point_history"]![0]![1]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.C");
        a["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[2,"victory",["POTION.C"]],[3,"entry",[null]]]""");
        var rows = Compare(a, b).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, r => r.Shift?.Following.Length == 2);
        Assert.Contains(rows, r => r is { LeftFloor: 2, LeftDetail.Potions: [{ Verb: "Discarded", Text: "POTION.C" }] });
    }

    [Fact]
    public void FatalFightHasPotionUsesButNoPostVictoryCapacityPhase()
    {
        var winner = Fire(0, "HEAL", boss: true);
        winner["map_point_history"]![0]![0]!["rooms"]![0]!["model_id"] = "ENCOUNTER.WATERFALL_GIANT_BOSS";
        winner["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",[null,null]],[1,"victory"],[2,"entry",[null,null,null,null]]]
            """);
        var lost = winner.DeepClone().AsObject();
        var points = lost["map_point_history"]![0]!.AsArray();
        while (points.Count > 1) points.RemoveAt(points.Count - 1);
        points[0]!["player_stats"]![0]!["potion_used"] = new JsonArray("POTION.WEAK_POTION");
        lost["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[1,"entry",[null,"POTION.WEAK_POTION"]]]""");
        lost["win"] = false;
        lost["was_abandoned"] = false;
        lost["killed_by_encounter"] = "ENCOUNTER.WATERFALL_GIANT_BOSS";

        Line Capacity() => Assert.Single(Compare(winner, lost), r => r.Section == Section.PotionRewards);
        Assert.True(Capacity() is { Difference: Difference.Extra, Left: "×4", RightFloor: null });
        var reversed = Compare(lost, winner);
        Assert.Contains(reversed, r => r is { Section: Section.PotionRewards, Difference: Difference.Extra, Right: "×4", LeftFloor: null });
        Assert.Contains(reversed, r => r is { Section: Section.PotionUse, LeftDetail.Potions: [{ Verb: "Used", Text: "POTION.WEAK_POTION" }] });

        lost["was_abandoned"] = true;
        Assert.Equal(Difference.Unknown, Capacity().Difference);
        lost["was_abandoned"] = false;
        lost["killed_by_encounter"] = "ENCOUNTER.OTHER";
        Assert.Equal(Difference.Unknown, Capacity().Difference);
        lost["killed_by_encounter"] = "ENCOUNTER.WATERFALL_GIANT_BOSS";
        lost["seedline_comparison"]!["potion_belts"]!.AsArray().Add(new JsonArray(1, "victory"));
        Assert.Equal(Difference.Unknown, Capacity().Difference);
    }

    [Fact]
    public void AShopWithoutAnExitCheckpointDoesNotProveAnExtraCapacityChange()
    {
        var a = Fire(6, "HEAL");
        a["map_point_history"]![0]![0]!["rooms"]![0]!["room_type"] = "shop";
        var records = a["seedline_comparison"]!;
        records["offers"] = JsonNode.Parse("""
            [{"kind":"shop","at":[0,0,0],"address":"A","state":"closed","items":[
              {"type":"relic","slot":0,"value":{"id":"RELIC.POTION_BELT"}}],
              "actions":[{"order":1,"items":[0],"result":"bought"}]}]
            """);
        records["potion_belts"] = JsonNode.Parse("""[[1,"entry",[null,null]],[2,"entry",[null,null,null,null]]]""");
        var b = a.DeepClone().AsObject();
        b["seedline_comparison"]!["potion_belts"]!.AsArray().RemoveAt(1);
        var points = b["map_point_history"]![0]!.AsArray();
        while (points.Count > 1) points.RemoveAt(points.Count - 1);
        Assert.True(Assert.Single(Differences(a, b), r => r.Section == Section.PotionRewards) is
        { Difference: Difference.Unknown, Left: "×4", Right: "Unknown", LeftFloor: 1, RightFloor: 1 });
        records["potion_belts"]![1]![2] = new JsonArray(null, null);
        Assert.DoesNotContain(Differences(a, b), r => IsPotion(r.Section));
    }

    [Fact]
    public void UnpairedBeltChangesKeepOnlyActionsNotAlreadyShownByTheDrop()
    {
        var a = DropRun("1");
        var b = DropRun("0");
        var records = a["seedline_comparison"]!;
        var visit = a["map_point_history"]![0]![0]!;
        visit["rooms"]![0]!["model_id"] = "ENCOUNTER.OTHER";
        visit["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.B");
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",["POTION.B"]],[2,"entry",[null,null]]]""");
        void Check()
        {
            var rows = Differences(a, b).Where(r => r.Section == Section.PotionRewards).ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Contains(rows, r => r is { Right: "No drop", LeftDetail.Potions: [{ Verb: "Left", Text: "POTION.A" }] });
            Assert.Contains(rows, r => r is { Difference: Difference.Extra, LeftDetail.Potions: [{ Verb: "Discarded", Text: "POTION.B" }] });
            Assert.Contains(rows, r => r is { Difference: Difference.Extra, LeftDetail.Potions: [{ Verb: "Capacity", Text: "×2" }] });
        }
        Check();
        records["offers"]![0]!["items"]![0]!.AsObject().Remove("entry");
        Check();
        b["map_point_history"]![0]![0] = visit.DeepClone();
        b["seedline_comparison"]!["potion_belts"] = records["potion_belts"]!.DeepClone();
        void CheckSharedDiscard()
        {
            var paired = Compare(a, b).Where(r => r.Section == Section.PotionRewards).ToArray();
            Assert.Equal(2, paired.Length);
            Assert.Contains(paired, r => r.Right == "No drop");
            Assert.Contains(paired, r => r is { Difference: Difference.Match, Left: "POTION.B", Right: "POTION.B" });
        }
        CheckSharedDiscard();
        // The same discard can happen before victory instead.
        foreach (var run in new[] { a, b })
            run["seedline_comparison"]!["potion_belts"]![0]![2]![0] = null;
        CheckSharedDiscard();
    }

    [Fact]
    public void AnExtraPotionCheckIsNotAMissOrASecondCopyOfAnExistingDrop()
    {
        var a = DropRun("0101");
        var b = DropRun("0");
        var rows = Differences(a, b);
        Assert.True(rows is [
        { Difference: Difference.Extra, LeftFloor: 2, RightFloor: null, LeftDetail.Potions: [{ Verb: "Left" }] },
        { Difference: Difference.Extra, LeftFloor: 4, RightFloor: null, LeftDetail.Potions: [{ Verb: "Left" }] }
        ]);
        b["seedline_comparison"]!["complete"] = false;
        var uncertain = Differences(a, b).Where(r => r.Section == Section.PotionRewards);
        Assert.Equal([Difference.Unknown, Difference.Unknown], uncertain.Select(r => r.Difference));
        b["seedline_comparison"]!["complete"] = true;
        var visits = b["map_point_history"]![0]!.AsArray();
        while (visits.Count > 2) visits.RemoveAt(visits.Count - 1);
        Assert.Equal(2, Assert.Single(Differences(a, b), r => r.Section == Section.PotionRewards).LeftFloor);
        a["seedline_comparison"]!["offers"]![0]!["state"] = "unresolved";
        Assert.True(Assert.Single(Differences(a, b), r => r.Section == Section.PotionRewards) is
        { Difference: Difference.Unknown, LeftDetail.Potions: [{ Verb: "Unknown" }] });
    }

    [Fact]
    public void AnExtraCopyCannotMatchTheOtherRunsEarlierDrawAgain()
    {
        var a = DropRun("11");
        var b = DropRun("1");
        foreach (var (run, floor) in new[] { (a, 2), (b, 1) })
        {
            run["map_point_history"]![0]![floor - 1]!["rooms"]![0]!["room_type"] = "elite";
            var records = run["seedline_comparison"]!;
            foreach (var offer in records["offers"]!.AsArray())
            {
                offer!["items"]![0]!["value"]!["id"] = "POTION.A";
                offer["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
            }
            records["potion_belts"] = JsonNode.Parse("""
                [[1,"victory",[null]],[2,"entry",["POTION.A"]],[2,"victory",[null]],[3,"entry",["POTION.A"]]]
                """);
        }
        var rewards = Compare(a, b).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.True(rewards is [
        { LeftFloor: 1, RightFloor: 1, Difference: Difference.Match },
        { LeftFloor: 2, RightFloor: null, Difference: Difference.Extra, LeftDetail.Potions: [{ Verb: "Gained" }] }
        ]);
    }

    [Fact]
    public void ADeclinedPotionInABeltComparisonDoesNotAlsoAppearAsAnExtraDraw()
    {
        var a = DropRun("1");
        var b = DropRun("1");
        a["seedline_comparison"]!["offers"]![0]!["items"]![0]!["entry"] = """["potion identity","generic","Common",1]""";
        a["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[1,"victory",["POTION.B"]],[2,"entry",[null]]]""");
        b["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null]],[2,"entry",[null]]]""");
        a["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.B");
        Assert.True(Assert.Single(Differences(a, b)) is
        { LeftDetail.Potions: [{ Verb: "Discarded" }, { Verb: "Left" }], RightDetail.Potions: [{ Verb: "Left" }] });
    }

    [Fact]
    public void EarlyDropsNeedTheCorrespondingDrawEvenIfThePotionNameRepeats()
    {
        var early = DropRun("10");
        var late = DropRun("01");
        var other = late["seedline_comparison"]!;
        other["offers"]![0]!["items"]![0]!["entry"] = """["potion identity","generic","Common",1]""";
        Assert.True(Differences(early, late) is [{ Shift: null, Right: "No drop" }, { Shift: null, Left: "No drop" }]);
        other["offers"]![0]!["items"]![0]!["entry"] = """["potion identity","generic","Common",0]""";
        other["potion_drops"]![1]![1] = null;
        Assert.True(Differences(early, late) is [{ Shift: null, Right: "No drop" }]);
        other["offers"]![0]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        var forced = Differences(early, late);
        Assert.Equal(2, forced.Length);
        Assert.Contains(forced, r => r.Right == "No drop");
        Assert.Contains(forced, r => r is
        {
            Difference: Difference.Unknown, LeftDetail.Potions: null, RightDetail.Potions: [{ Verb: "Gained" }]
        });

        // Even if both pickups pair by fight, only the rolled drop appears opposite the miss.
        foreach (var (run, floor) in new[] { (early, 1), (late, 2) })
        {
            run["map_point_history"]![0]![floor - 1]!["rooms"]![0]!["room_type"] = "elite";
            var records = run["seedline_comparison"]!;
            records["offers"]![0]!["actions"] = other["offers"]![0]!["actions"]!.DeepClone();
            records["potion_belts"] = JsonNode.Parse($$"""[[{{floor}},"victory",[null]],[{{floor + 1}},"entry",["POTION.A"]]]""");
        }
        var pickups = Compare(early, late).Where(r => r.Section == Section.PotionRewards).ToArray();
        Assert.True(Assert.Single(pickups, r => r.Right == "No drop").LeftDetail.Potions is [{ Verb: "Gained" }]);
        var match = Assert.Single(pickups, r => r.Difference == Difference.Match);
        Assert.True(match is { LeftDetail.Potions: null, RightDetail.Potions: [{ Verb: "Gained" }] });

        // An unrelated discard keeps the belt comparison together. Don't repeat its actions on the check.
        var stats = late["map_point_history"]![0]![1]!["player_stats"]![0]!;
        stats["potion_choices"] = JsonNode.Parse("""[{"choice":"POTION.A","was_picked":false}]""");
        stats["potion_discarded"] = new JsonArray("POTION.B");
        other["offers"]![0]!["actions"] = new JsonArray();
        other["potion_belts"] = JsonNode.Parse("""[[2,"victory",["POTION.B"]],[3,"entry",[null]]]""");
        var mixed = Differences(early, late);
        Assert.Contains(mixed, r => r is { Left: "Dropped", Right: "No drop" });
        Assert.Equal([("Gained", "POTION.A")], Actions(mixed.SelectMany(r => r.LeftDetail.Potions ?? [])));
        Assert.Equal([("Discarded", "POTION.B"), ("Skip", "POTION.A")], Actions(mixed.SelectMany(r => r.RightDetail.Potions ?? [])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingCheckEvidenceDoesNotProveTheOtherRunStopped(bool incomplete)
    {
        var a = DropRun(incomplete ? "1" : "100");
        var records = a["seedline_comparison"]!;
        if (incomplete) records["complete"] = false;
        else records["potion_drops"]!.AsArray().RemoveAt(1);
        var rewards = Differences(a, DropRun("01")).Where(r => r.Section == Section.PotionRewards);
        Assert.True(Assert.Single(rewards) is { LeftDetail.Potions: [{ Verb: "Left", Early: false }], Shift: null });
    }

    [Fact]
    public void AnUnmatchedDropAfterTheLastPairIsItsOwnOpportunity()
    {
        var early = DropRun("111");
        var late = DropRun("011");
        foreach (var reverse in new[] { false, true })
        {
            var rows = (reverse ? Compare(late, early) : Compare(early, late)).Where(r => r.Section == Section.PotionRewards).ToArray();
            var band = Assert.Single(rows, r => r.Shift != null);
            var end = band.Shift!.Following[^1];
            Assert.Equal("POTION.B", reverse ? end.Left : end.Right);
            Assert.Null(reverse ? end.RightFloor : end.LeftFloor);
            Assert.Equal("", reverse ? end.Right : end.Left);
            var extra = Assert.Single(rows, r => r.Difference == Difference.Extra);
            Assert.Equal(3, reverse ? extra.RightFloor : extra.LeftFloor);
            Assert.Equal("POTION.C", Assert.Single((reverse ? extra.RightDetail : extra.LeftDetail).Potions!).Text);
            Assert.Equal(2, rows.Length);
        }
        early["seedline_comparison"]!["offers"]!.AsArray().RemoveAt(2);
        var unknown = Assert.Single(Compare(early, late), r => r.Section == Section.PotionRewards && r.Shift == null);
        Assert.True(unknown is { Difference: Difference.Unknown, LeftFloor: 3, Left: "Unknown", RightFloor: null });
    }

    [Fact]
    public void ConsecutiveShiftsCanChangeDirectionWithoutReusingACheck()
    {
        Assert.True(Differences(DropRun("1001"), DropRun("0110")) is [
        { LeftFloor: 1, Shift: { LeftEarly: true, Following: [{ RightFloor: 2, Right: "POTION.A" }] } },
        { RightFloor: 3, Shift: { LeftEarly: false, Following: [{ LeftFloor: 4, Left: "POTION.B" }] } }
        ]);
    }

    [Theory]
    [InlineData("10", "01", 2)]
    [InlineData("1000", "0001", 4)]
    [InlineData("1", "01", 2)]
    [InlineData("1", "0001", 4)]
    [InlineData("10", "00", 0)]
    [InlineData("1", "0", 0)]
    public void EarlyDropsKeepMissesDistinctFromAnEndedRun(string first, string second, int laterFloor)
    {
        var a = DropRun(first);
        var b = DropRun(second);
        foreach (var (x, y, leftEarly) in new[] { (a, b, true), (b, a, false) })
        {
            var row = Assert.Single(Differences(x, y), r => r.Section == Section.PotionRewards);
            var drop = Assert.Single((leftEarly ? row.LeftDetail : row.RightDetail).Potions!);
            Assert.Equal("No drop", leftEarly ? row.Right : row.Left);
            if (laterFloor == 0)
            {
                Assert.Null(row.Shift);
                Assert.False(drop.Early);
                Assert.Equal("Left", drop.Verb);
                continue;
            }
            Assert.True(drop.Early);
            Assert.Equal("Left", drop.Verb);
            Assert.Equal(leftEarly, row.Shift!.LeftEarly);
            var later = Assert.Single(row.Shift.Following);
            Assert.Equal(laterFloor, leftEarly ? later.RightFloor : later.LeftFloor);
            Assert.Equal(drop.Text, leftEarly ? later.Right : later.Left);
            Assert.Equal(laterFloor > first.Length ? null : (int?)laterFloor, leftEarly ? later.LeftFloor : later.RightFloor);
            Assert.Equal(laterFloor > first.Length ? "" : "No drop", leftEarly ? later.Left : later.Right);
        }
    }

    [Fact]
    public void LinkedDropsKeepKnownActionsWithoutInferringAnUnrecordedChoice()
    {
        var early = DropRun("1");
        var late = DropRun("01");
        var first = early["seedline_comparison"]!;
        var second = late["seedline_comparison"]!;
        first["offers"]![0]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        var offer = second["offers"]![0]!;
        offer["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"failed"}]""");
        Line Band() => Assert.Single(Compare(early, late), r => r.Section == Section.PotionRewards);
        Assert.True(Band() is
        {
            LeftDetail.Potions: [{ Verb: "Gained", Early: true }],
            Shift.Following: [{ Difference: Difference.Unknown, LeftFloor: null, RightDetail.Potions: [{ Verb: "Failed" }] }]
        });
        var stats = late["map_point_history"]![0]![1]!["player_stats"]![0]!;
        stats["potion_choices"] = JsonNode.Parse("""[{"choice":"POTION.A","was_picked":false}]""");
        Assert.True(Band().Shift!.Following is [{ RightDetail.Potions: [{ Verb: "Skip" }] }]);
        first["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null]],[2,"entry",["POTION.A"]]]""");
        second["potion_belts"] = JsonNode.Parse("""[[2,"victory",[null]],[3,"entry",[null]]]""");
        Assert.Equal(Difference.Choice, Assert.Single(Band().Shift!.Following).Difference);
        stats["potion_choices"] = null;
        offer["actions"]![0]!["result"] = "success";
        second["potion_belts"]![1]![2]![0] = "POTION.A";
        Assert.Equal(Difference.Match, Assert.Single(Band().Shift!.Following).Difference);
    }

    [Fact]
    public void RepeatedPotionsCompareByDrawWithoutAnExtraMiddleCheck()
    {
        var early = DropRun("110");
        var late = DropRun("011");
        foreach (var (run, floor) in new[] { (early, 1), (late, 2) })
        {
            var records = run["seedline_comparison"]!;
            var offers = records["offers"]!;
            offers[0]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
            offers[1]!["items"]![0]!["value"]!["id"] = "POTION.A";
            run["map_point_history"]![0]![floor]!["player_stats"]![0]!["potion_choices"] =
                JsonNode.Parse("""[{"choice":"POTION.A","was_picked":false}]""");
            records["potion_belts"] = JsonNode.Parse($$"""
                [[{{floor}},"victory",[null]],[{{floor + 1}},"entry",["POTION.A"]],
                 [{{floor + 1}},"victory",["POTION.A"]],[{{floor + 2}},"entry",["POTION.A"]]]
                """);
        }
        foreach (var (a, b) in new[] { (early, late), (late, early) })
        {
            var band = Assert.Single(Compare(a, b), r => r.Section == Section.PotionRewards);
            Assert.True(band.Shift!.Following is [{ Difference: Difference.Match }, { Difference: Difference.Match }]);
        }
    }

    [Fact]
    public void AShiftedDropDoesNotReplaceAnUnrelatedBeltLoss()
    {
        var early = DropRun("10");
        var late = DropRun("01");
        foreach (var (run, point) in new[] { (early, 0), (late, 1) })
        {
            var records = run["seedline_comparison"]!;
            run["map_point_history"]![0]![point]!["rooms"]![0]!["room_type"] = "elite";
            records["combat_hp_loss"] = JsonNode.Parse($$"""[{"at":[0,{{point}},0],"potion_uses":[]}]""");
            records["offers"]![0]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        }
        var stats = early["map_point_history"]![0]![0]!["player_stats"]![0]!;
        stats["potion_discarded"] = new JsonArray("POTION.B");
        stats["potion_used"] = new JsonArray("POTION.A");
        early["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[1,"victory",["POTION.B"]],[2,"entry",[null]]]""");
        late["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""[[2,"victory",[null]],[3,"entry",["POTION.A"]]]""");
        var rewards = Compare(early, late).Where(r => r.Section == Section.PotionRewards);
        Assert.Contains(rewards, r => r.LeftDetail.Potions is [{ Verb: "Discarded", Text: "POTION.B" }]);
        Assert.Contains(rewards, r => r.LeftDetail.Potions is [{ Verb: "Gained", Text: "POTION.A", Early: true }]);
    }

    private static JsonObject DropRun(string bits)
    {
        var run = Fire(6, "HEAL");
        var records = run["seedline_comparison"]!;
        var checks = new JsonArray();
        var offers = records["offers"]!.AsArray();
        records["potion_drops"] = checks;
        for (var i = 0; i < bits.Length; i++)
        {
            var at = new JsonArray(0, i, 0);
            checks.Add(new JsonArray(at, (long)i, bits[i] == '1'));
            if (bits[i] == '0') continue;
            var id = (char)('A' + offers.Count);
            offers.Add(new JsonObject
            {
                ["kind"] = "reward",
                ["source"] = "PotionReward.OnSelect",
                ["at"] = at.DeepClone(),
                ["state"] = "closed",
                ["address"] = id.ToString(),
                ["actions"] = new JsonArray(),
                ["items"] = new JsonArray(new JsonObject
                {
                    ["type"] = "potion",
                    ["entry"] = new JsonArray("potion identity", "generic", "Common", offers.Count).ToJsonString(),
                    ["value"] = new JsonObject { ["id"] = $"POTION.{id}" }
                })
            });
        }
        return run;
    }

    [Fact]
    public void PotionChecksAndDrawsCanMoveIndependently()
    {
        var a = DropRun("110");
        var b = DropRun("011");
        var other = b["seedline_comparison"]!;
        var drops = Differences(a, b);
        Assert.All(drops, r => Assert.True(r is { Section: Section.PotionRewards, Difference: Difference.Result }));
        Assert.True(Assert.Single(drops) is
        {
            LeftFloor: 1, LeftDetail.Potions: [{ Verb: "Left", Early: true, Text: "POTION.A" }], RightFloor: 1, Right: "No drop",
            Shift:
            {
                LeftEarly: true, Following: [
                { LeftFloor: 2, Left: "POTION.B", RightFloor: 2, Right: "POTION.A" },
                { LeftFloor: 3, Left: "No drop", RightFloor: 3, RightDetail.Potions: [{ Verb: "Left", Early: false, Text: "POTION.B" }] }
            ]
            }
        });
        other["offers"]![0]!["items"]![0]!["value"]!["id"] = "POTION.C";
        Assert.Contains(Differences(a, b), r => r is
        {
            Section: Section.PotionRewards, Difference: Difference.Result,
            LeftFloor: 1, LeftDetail.Potions: [{ Verb: "Offered", Text: "POTION.A" }],
            RightFloor: 2, RightDetail.Potions: [{ Verb: "Offered", Text: "POTION.C" }]
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PotionGrantsIgnoreCombatTimingWithOrWithoutADraw(bool drawn)
    {
        var a = Fire(6, "HEAL");
        var records = a["seedline_comparison"]!;
        records["offers"] = JsonNode.Parse("""
            [{"kind":"grant","source":"POTION.ENTROPIC_BREW","at":[0,0,0],"address":"A",
              "items":[{"type":"potion","in_combat":true,"value":{"id":"POTION.A"}}],
              "actions":[{"order":0,"items":[0],"result":"success"}]}]
            """);
        if (drawn) records["offers"]![0]!["items"]![0]!["entry"] = """["potion identity","generated","Common",0]""";
        var otherRoute = Fire(6, "HEAL");
        otherRoute["map_point_history"]![0]![0]!["rooms"]![0]!["model_id"] = "ENCOUNTER.OTHER";
        Assert.True(Assert.Single(Differences(a, otherRoute)) is
        { Difference: Difference.Extra, LeftFloor: 1, RightFloor: null, LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.A" }] });
        var b = a.DeepClone().AsObject();
        var item = b["seedline_comparison"]!["offers"]![0]!["items"]![0]!;
        item.AsObject().Remove("in_combat");
        Assert.Empty(Differences(a, b));
        item["value"]!["id"] = "POTION.B";
        Assert.True(Assert.Single(Differences(a, b)) is
        {
            Section: Section.PotionRewards, Difference: Difference.Result,
            LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.A" }], RightDetail.Potions: [{ Verb: "Gained", Text: "POTION.B" }]
        });
    }

    [Fact]
    public void SharedPotionDrawsDistinguishPickingUpFromReceivingAutomatically()
    {
        var runs = Runs("candy-gem");
        var run = runs[0];
        var coffer = runs[1];
        foreach (var reverse in new[] { false, true })
        {
            var rows = reverse ? Differences(coffer, run) : Differences(run, coffer);
            var offers = rows.Where(r => r.Section == Section.PotionRewards && r.Difference == Difference.Offer &&
                (reverse ? r.LeftFloor : r.RightFloor) == 18).ToArray();
            Assert.Equal([19, 20, 27, 30], offers.Select(r => reverse ? r.RightFloor : r.LeftFloor).Order());
            Assert.All(offers, r => Assert.Null(r.OfferChoice));
            var cure = offers.Single(r => (reverse ? r.RightFloor : r.LeftFloor) == 19);
            var dexterity = offers.Single(r => (reverse ? r.RightFloor : r.LeftFloor) == 20);
            Assert.True((reverse ? cure.RightDetail : cure.LeftDetail).Potions is
                [{ Verb: "Gained", Parts: [{ Trace: { Gained: 19, Spent: 20 } }] }]);
            Assert.True((reverse ? dexterity.LeftDetail : dexterity.RightDetail).Potions is
                [{ Verb: "Gained", Parts: [{ Trace: { Gained: 18, Spent: 19 } }] }]);
        }

        // Decline Cure All instead and remove its later use.
        var records = run["seedline_comparison"]!;
        var offer = records["offers"]!.AsArray().Single(o => (string?)o!["items"]?[0]?["type"] == "potion" &&
            (string?)o["items"]![0]!["value"]!["id"] == "POTION.CURE_ALL");
        offer!["actions"] = new JsonArray();
        run["map_point_history"]![1]![1]!["player_stats"]![0]!["potion_choices"]![0]!["was_picked"] = false;
        run["map_point_history"]![1]![2]!["player_stats"]![0]!["potion_used"] = new JsonArray();
        records["combat_hp_loss"]!.AsArray().Single(f => (int)f!["at"]![0]! == 1 && (int)f["at"]![1]! == 2)!["potion_uses"] = new JsonArray();
        records["potion_belts"]!.AsArray().Single(b => (int)b![0]! == 20 && (string)b[1]! == "entry")![2]![0] = null;
        Assert.Contains(Differences(run, coffer), r => r is
        {
            LeftFloor: 19, RightFloor: 18, Difference: Difference.Result, ResultAfterMatch: false,
            LeftDetail.Potions: [{ Verb: "Skip" }], RightDetail.Potions: [{ Verb: "Gained" }]
        });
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
        Assert.DoesNotContain(Differences(run, other), r => IsPotion(r.Section));
        preview["actions"]![0]!["result"] = "success";
        var duplicates = Differences(run, other).Where(r => IsPotion(r.Section)).ToArray();
        Assert.Equal(2, duplicates.Length);
        Assert.All(duplicates, row => Assert.Equal(Difference.Unknown, row.Difference));
    }

    private static JsonObject ToothGrant(string id, string entry, int point, string source = "RELIC.PAELS_TOOTH") =>
        new()
        {
            ["kind"] = "grant",
            ["source"] = source,
            ["address"] = entry,
            ["at"] = new JsonArray(1, point, 0),
            ["state"] = "closed",
            ["actions"] = JsonNode.Parse("""[{"order":50,"items":[0],"result":"success"}]"""),
            ["items"] = new JsonArray(new JsonObject
            {
                ["type"] = "card",
                ["entry"] = entry,
                ["value"] = new JsonObject { ["id"] = id, ["current_upgrade_level"] = 1 }
            })
        };

    [Fact]
    public void ToothPairsByCombatAfterPaelEvenWithAMissingEarlierGrant()
    {
        var runs = Runs("routes");
        var grants = new[] { ToothGrant("CARD.ANGER", "a", 7), ToothGrant("CARD.ANGER", "b", 6) };
        for (var i = 0; i < runs.Length; i++)
        {
            var offers = runs[i]["seedline_comparison"]!["offers"]!.AsArray();
            var pael = offers.Single(o => (string?)o!["source"] == "EVENT.PAEL")!;
            pael["items"]![0]!["value"]!["relic"]!["id"] = "RELIC.PAELS_TOOTH";
            runs[i]["map_point_history"]![1]![0]!["player_stats"]![0]!["cards_removed"] =
                JsonNode.Parse("""[{"id":"CARD.ANGER"},{"id":"CARD.BASH"},{"id":"CARD.SHRUG_IT_OFF"},{"id":"CARD.CLEAVE"}]""");
            if (i == 0) offers.Add(ToothGrant("CARD.BASH", "c", 1));
            offers.Add(grants[i]);
        }
        Line[] Returns(int left = 0) => Compare(runs[left], runs[1 - left]).Where(r => r.Section == Section.Rewards &&
            (r.Left.Contains("CARD.ANGER+") || r.Right.Contains("CARD.ANGER+"))).ToArray();
        // The fourth fight is an elite on 25 versus a normal fight on 24.
        Assert.Empty(Returns());
        grants[1]["items"]![0]!["value"]!["enchantment"] = JsonNode.Parse("""{"id":"ENCHANTMENT.NIMBLE","amount":1}""");
        var changed = Assert.Single(Returns());
        Assert.True(changed is { Difference: Difference.Result, LeftFloor: 25, RightFloor: 24, ResultAfterMatch: false });
        Assert.Contains("ENCHANTMENT.NIMBLE", changed.Right);
        var swapped = Assert.Single(Returns(1));
        Assert.Equal((changed.Right, changed.Left, 24, 25), (swapped.Left, swapped.Right, swapped.LeftFloor, swapped.RightFloor));
        // An event fight still advances Tooth, and its return belongs to the combat subroom.
        foreach (var (run, point) in new[] { (runs[0], 5), (runs[1], 6) })
            run["map_point_history"]![1]![point]!["rooms"]!.AsArray().Insert(0,
                JsonNode.Parse("""{"room_type":"event","model_id":"EVENT.FAKE_MERCHANT"}"""));
        grants[1]["at"]![2] = 1;
        Assert.True(Assert.Single(Returns()) is { Difference: Difference.Result, RightDetail.Room: 1 });
        grants[1]["state"] = "unresolved";
        grants[1]["actions"] = new JsonArray();
        Assert.Equal(Difference.Unknown, Assert.Single(Returns()).Difference);
    }

    [Fact]
    public void LegacyToothReturnDoesNotCompeteWithTheOriginalDrawOrClaimAnotherCopy()
    {
        var run = Runs("routes")[0];
        var records = run["seedline_comparison"]!.AsObject();
        var offers = records["offers"]!.AsArray();
        const string entry = """["permanent card identity","IRONCLAD_CARD_POOL",0]""";
        var draw = ToothGrant("CARD.ANGER", entry, 0, "CardPileCmd.Add");
        draw["at"] = new JsonArray(0, 2, 0);
        draw["items"]![0]!["value"]!.AsObject().Remove("current_upgrade_level");
        offers.Insert(0, draw);
        var returned = ToothGrant("CARD.ANGER", entry, 1, "CardPileCmd.Add");
        offers.Add(returned);
        offers.Add(ToothGrant("CARD.ANGER", "other", 1, "CardPileCmd.Add"));
        offers.Add(ToothGrant("CARD.ANGER", "copy", 1, "RELIC.BING_BONG"));
        JsonObject Project() => RunComparisonOffer.WithToothSources(records, (act, point) =>
        {
            Assert.Equal((1, 0), (act, point));
            return [entry];
        })!;
        Assert.Same(records, Project());
        var pael = offers.Single(o => (string?)o!["source"] == "EVENT.PAEL")!;
        pael["items"]![0]!["value"]!["relic"]!["id"] = "RELIC.PAELS_TOOTH";
        var projected = Project();
        var resolved = Assert.Single(projected["offers"]!.AsArray().OfType<JsonObject>(), RunComparisonOffer.IsToothReturn);
        Assert.Equal(1, (int)resolved["at"]![0]!);
        Assert.Equal("CardPileCmd.Add", (string?)returned["source"]);
        var original = projected["offers"]![0]!.AsObject();
        var pair = new RewardCorrespondence(projected, Project());
        Assert.NotNull(pair.CardOffer(original));
        Assert.NotNull(pair.Item(original["items"]![0]!.AsObject()));
        Assert.False(pair.UniqueDraw(resolved["items"]![0]!.AsObject()));
        Assert.Null(pair.CardOffer(resolved));
    }

    [Fact]
    public void DowsingPairsItsCompletionAcrossDifferentRoomsAndKeepsTheResultingUpgrade()
    {
        var early = Runs("ordinals")[0];
        var late = early.DeepClone().AsObject();
        // The fourth ? can be Wellspring in one run and Brain Leech in the other.
        var completion = JsonNode.Parse("""
            {"kind":"transform","source":"CARD.DOWSING","at":[0,11,0],"state":"closed","address":"Dowsing",
             "items":[{"type":"card","original":{"id":"CARD.DOWSING"},"value":{"id":"CARD.ABUNDANCE"}}],
             "actions":[{"order":19,"items":[0],"result":"success"}]}
            """)!;
        early["seedline_comparison"]!["offers"]!.AsArray().Add(completion);
        Line[] Results() => Compare(early, late).Where(r => r.Section == Section.Rewards).ToArray();
        Assert.True(Assert.Single(Results()) is { Difference: Difference.Extra, LeftFloor: 12, RightFloor: null });

        var later = completion.DeepClone();
        later["at"]![1] = 13;
        late["seedline_comparison"]!["offers"]!.AsArray().Add(later);
        Assert.Empty(Results());

        later["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        var row = Assert.Single(Results());
        Assert.True(row is { Difference: Difference.Result, LeftFloor: 12, RightFloor: 14, ResultAfterMatch: false });
        Assert.Equal(("CARD.DOWSING → CARD.ABUNDANCE", "CARD.DOWSING → CARD.ABUNDANCE+"), (row.Left, row.Right));

        later["actions"] = new JsonArray();
        later["state"] = "unresolved";
        Assert.Equal(Difference.Unknown, Assert.Single(Results()).Difference);
    }

    [Fact]
    public void WoodCarvingsShowsTheOriginalAndComparesTheSelectedBasicCard()
    {
        var runs = Runs("candy-gem");
        JsonObject Transform(JsonObject run) => run["seedline_comparison"]!["offers"]!.AsArray().OfType<JsonObject>()
            .Single(o => (string?)o["kind"] == "transform" && (int)o["at"]![0]! == 0 && (int)o["at"]![1]! == 5);
        Line Carving(Line[] rows) => Assert.Single(rows, r => r.Section == Section.Events && r.LeftFloor == 6);
        var transform = Transform(runs[1]);
        // The selected card is identified by its snapshot, not the original draw position.
        transform["items"]![0]!.AsObject().Remove("original_entry");
        var shared = Carving(Compare(runs[0], runs[1]));
        Assert.Equal(Difference.Match, shared.Difference);
        var target = Assert.Single(TargetSlots(shared));
        Assert.True(target.Shared);
        Assert.Equal("CARD.DEFEND_IRONCLAD", (string?)target.Left!.Parts.Single().Item!["id"]);
        Assert.Null(shared.LeftDetail.Outcomes);

        transform["items"]![0]!["original"]!["id"] = "CARD.STRIKE_IRONCLAD";
        void CheckTargets()
        {
            var rows = Differences(runs[0], runs[1]);
            var row = Carving(rows);
            Assert.Equal(Difference.Partial, row.Difference);
            Assert.Empty(TargetSlots(row));
            Assert.Equal("CARD.DEFEND_IRONCLAD", row.LeftDetail.Outcomes![0].Text);
            Assert.Equal("CARD.STRIKE_IRONCLAD", row.RightDetail.Outcomes![0].Text);
            Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.LeftFloor == 6);
        }
        CheckTargets();
        foreach (var run in runs)
        {
            var menu = run["seedline_comparison"]!["event_menus"]!.AsArray().Single(m =>
                (int)m!["at"]![0]! == 0 && (int)m["at"]![1]! == 5)!;
            menu["chosen"] = 0;
            menu["history_key"] = "WOOD_CARVINGS.pages.INITIAL.options.BIRD.title";
            run["map_point_history"]![0]![5]!["player_stats"]![0]!["event_choices"]![0]!["title"]!["key"] = menu["history_key"]!.DeepClone();
            Transform(run)["items"]![0]!["value"]!["id"] = "CARD.PECK";
        }
        CheckTargets();
        foreach (var run in runs)
        {
            var unrelated = Transform(run);
            unrelated["address"] = """["card occurrence","OTHER",0,0]""";
            unrelated["items"]![0]!["entry"] = unrelated["address"]!.DeepClone();
        }
        var separate = Compare(runs[0], runs[1]);
        Assert.Equal(Difference.Match, Carving(separate).Difference);
        Assert.Contains(separate, r => r.Section == Section.Rewards && r.LeftFloor == 6);
    }

    [Fact]
    public void DifferentClawsTargetsAreAPartialChoiceWithOnlyChangedMappingsShown()
    {
        var runs = Runs("candy-gem");
        var row = Assert.Single(Compare(runs[0], runs[1]), r => r.Section == Section.Ancients && r.LeftFloor == 34);
        Assert.Equal(Difference.Partial, row.Difference);
        Assert.Equal("RELIC.CLAWS", row.Left);
        Assert.Equal(row.Left, row.Right);
        Assert.Equal(["CARD.STRIKE_IRONCLAD", "→", "CARD.MAUL"], row.LeftDetail.Outcomes!.Select(p => p.Text));
        Assert.Equal(["CARD.DEFEND_IRONCLAD", "→", "CARD.MAUL"], row.RightDetail.Outcomes!.Select(p => p.Text));
    }

    [Fact]
    public void PairedLeafyPoulticeDrawKeepsTheOriginalAndShowsTheScrollGrant()
    {
        var runs = Runs("leaf-draw");
        var rows = Compare(runs[0], runs[1]);
        var ancient = Assert.Single(rows, r => r.Section == Section.Ancients && r.LeftFloor == 1);
        Assert.Equal("RELIC.LEAFY_POULTICE", ancient.Left);
        Assert.Equal(["Transform · CARD.STRIKE_IRONCLAD", "·", "CARD.DEFEND_IRONCLAD", "→", "CARD.ANGER"],
            ancient.LeftDetail.Outcomes!.Select(p => p.Text));
        Assert.Equal("CARD.PYRE", Assert.Single(ancient.RightDetail.Outcomes!).Text);
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.LeftFloor == 1);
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
        grant["items"]![0]!["value"]!["floor_added_to_deck"] = 2;
        Assert.DoesNotContain(Compare(a, b), r => r.Left.Contains("STOKE") || r.Right.Contains("STOKE"));
        grant["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        var row = Assert.Single(Compare(a, b), r => r.Left == "CARD.STOKE");
        Assert.True(row is { Section: Section.Rewards, Difference: Difference.Result, LeftFloor: 1, RightFloor: 2, Right: "CARD.STOKE+" });
        Assert.Equal(1, (int?)Assert.Single(row.RightDetail.Parts!).Item!["current_upgrade_level"]);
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
        Assert.Contains(Compare(a, b), r => r is
        {
            Section: Section.Relics, Difference: Difference.Result,
            LeftFloor: 8, Left: "RELIC.A", RightFloor: 8, Right: "RELIC.B"
        });
    }

    [Fact]
    public void FixedGrantsKeepSharedRelicsEvenWhenOnlySomeResultsDiffer()
    {
        var a = Fire(8, "DIG");
        a["seedline_comparison"]!["offers"] = JsonNode.Parse("""
            [{"kind":"grant","source":"RELIC.LARGE_CAPSULE","at":[0,7,0],
              "items":[{"type":"relic","value":{"id":"RELIC.A"}},{"type":"relic","value":{"id":"RELIC.B"}}],
              "actions":[{"order":0,"items":[0,1],"result":"success"}]}]
            """);
        var b = a.DeepClone().AsObject();
        Line Grants() => Assert.Single(Compare(a, b), r => r.Section == Section.Relics);
        var same = Grants();
        Assert.True(same is { Difference: Difference.Match, Left: "RELIC.A · RELIC.B" } && SharedActivity(same));
        b["seedline_comparison"]!["offers"]![0]!["items"]![1]!["value"]!["id"] = "RELIC.C";
        Assert.True(Grants() is { Difference: Difference.Result, Left: "RELIC.A · RELIC.B", Right: "RELIC.A · RELIC.C" });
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
        Assert.Empty(Differences(a, b));
        var keepA = a.DeepClone().AsObject();
        keepA["seedline_comparison"]!["potion_belts"]![1]![2]![0] = "POTION.A";
        keepA["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.B");
        var kept = Assert.Single(Differences(keepA, b));
        Assert.Equal(Section.PotionRewards, kept.Section);
        Assert.Equal(Section.PotionRewards, Assert.Single(Differences(b, keepA)).Section);
        Assert.Equal([("Gained", "POTION.A"), ("Discarded", "POTION.B")], Actions(kept.LeftDetail.Potions!));
        Assert.Equal([("Gained", "POTION.B"), ("Left", "POTION.A")], Actions(kept.RightDetail.Potions!));
        // Only one player picked up Blood Potion. The other can drink a carried copy instead.
        const string blood = "POTION.BLOOD_POTION";
        foreach (var run in new[] { a, b })
            run["seedline_comparison"]!["offers"]![0]!["items"]![0]!["value"]!["id"] = blood;
        var other = b["map_point_history"]![0]![0]!["player_stats"]![0]!;
        other["potion_choices"] = JsonNode.Parse("""[{"choice":"POTION.BLOOD_POTION","was_picked":false}]""");
        stats["potion_discarded"] = null;
        stats["potion_used"] = new JsonArray(blood);
        var rows = Differences(a, b);
        var use = Assert.Single(rows, r => r.Section == Section.PotionUse);
        Assert.True(use.LeftDetail.Potions is [{ Verb: "Used", Text: blood }]);
        var gain = Assert.Single(rows, r => r.Section == Section.PotionRewards);
        Assert.Equal([("Gained", "POTION.B · " + blood)], Actions(gain.LeftDetail.Potions!));
        Assert.Equal([("Gained", "POTION.B"), ("Skip", blood)], Actions(gain.RightDetail.Potions!));
        other["potion_used"] = new JsonArray(blood);
        b["seedline_comparison"]!["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray(blood);
        Assert.Equal(Section.PotionRewards, Assert.Single(Differences(a, b)).Section);
        records["combat_hp_loss"] = null;
        Assert.Equal(Section.PotionRewards, Assert.Single(Differences(a, b)).Section);
    }

    [Fact]
    public void MissingBeltsLeaveRetentionUnknownButKeepRecordedPotionActions()
    {
        var runs = Runs("comparison-histories");
        var rows = Differences(runs[0], runs[1]);
        foreach (var (left, right, id) in new[] { (7, 5, "POTION.RADIANT_TINCTURE"), (12, 7, "POTION.CURE_ALL") })
        {
            var row = Assert.Single(rows, r => r.Section == Section.PotionRewards && r.LeftFloor == left && r.RightFloor == right);
            Assert.Equal(Difference.Unknown, row.Difference);
            Assert.Equal([("Gained", id)], Actions(row.LeftDetail.Potions!));
            Assert.Equal([("Gained", id)], Actions(row.RightDetail.Potions!));
        }
        var run = runs[1];
        run["map_point_history"]![0]![4]!["player_stats"]![0]!["potion_choices"]![0]!["was_picked"] = false;
        run["seedline_comparison"]!["offers"]!.AsArray().Single(o => (int)o!["at"]![1]! == 4 &&
            (string?)o["items"]?[0]?["type"] == "potion")!["actions"] = new JsonArray();
        Assert.Contains(Differences(runs[0], run), r => r is
        {
            LeftFloor: 7, RightFloor: 5, Difference: Difference.Unknown,
            RightDetail.Potions: [{ Verb: "Skip", Text: "POTION.RADIANT_TINCTURE" }]
        });
    }

    [Fact]
    public void DollRoomShowsTheDollAsEitherAChoiceOrARandomOutcome()
    {
        var runs = Runs("boots-branch");
        var random = runs[1];
        var menus = random["seedline_comparison"]!["event_menus"]!.AsArray();
        var steps = menus.Where(m => (int)m!["at"]![0]! == 1 && (int)m["at"]![1]! == 9).ToArray();
        steps[0]!["chosen"] = 0;
        steps[0]!["history_key"] = "DOLL_ROOM.pages.INITIAL.options.RANDOM.title";
        menus.Remove(steps[1]);
        var stats = random["map_point_history"]![1]![9]!["player_stats"]![0]!;
        stats["event_choices"]![0]!["title"]!["key"] = "DOLL_ROOM.pages.INITIAL.options.RANDOM.title";
        stats["event_choices"]!.AsArray().RemoveAt(1);
        stats["damage_taken"] = 0;
        stats["current_hp"] = 70;

        var rows = Compare(runs[0], random);
        const string doll = "RELIC.DAUGHTER_OF_THE_WIND";
        var choices = rows.Where(r => r.Section == Section.Events && r.LeftFloor == 27).ToArray();
        Assert.Equal(Difference.Extra, Assert.Single(choices, r => r.RightFloor == null).Difference);
        var picked = Assert.Single(choices.SelectMany(r => r.LeftDetail.Menus ?? []).SelectMany(m => m),
            o => o.Picked && (string?)o.Parts[0].Item?["id"] == doll);
        Assert.Single(picked.Parts);
        Assert.All(choices, r => Assert.Null(r.LeftDetail.Outcomes));
        var result = Assert.Single(rows, r => r.Section == Section.Events && r.RightFloor == 27);
        Assert.Equal(Difference.Choice, result.Difference);
        Assert.Equal(doll, (string?)Assert.Single(result.RightDetail.Outcomes!).Item!["id"]);
        Assert.DoesNotContain(rows, r => r.Section == Section.Relics && (r.LeftFloor == 27 || r.RightFloor == 27));
    }

    [Theory]
    [InlineData("branch")]
    [InlineData("routes")]
    [InlineData("conveyor")]
    [InlineData("natural-drift")]
    [InlineData("candy-gem")]
    [InlineData("boots-branch")]
    public void RelicAcquisitionsAppearOnceInRoomsAndRewards(string set)
    {
        var runs = Runs(set);
        var rows = Compare(runs[0], runs[1]);
        var end = runs.Take(2).Min(run => run["map_point_history"]!.AsArray().Sum(a => a!.AsArray().Count));
        foreach (var (run, left) in new[] { (runs[0], true), (runs[1], false) })
        {
            var stats = run["map_point_history"]!.AsArray().SelectMany(act => act!.AsArray()).Take(end)
                .Select(v => v!["player_stats"]![0]!);
            // Native picked relics include purchases, event and Ancient choices, and direct gains.
            var relics = stats.SelectMany((s, i) => (s["relic_choices"] as JsonArray ?? [])
                .Where(c => (bool?)c!["was_picked"] == true).Select(c => (Floor: i + 1, Id: (string)c!["choice"]!)));
            var displayedRelics = from row in ShopRows(rows.Where(r => r.Section == Section.Shops))
                                      .Concat(rows.Where(r => r.Section is Section.Ancients or Section.Events or Section.Relics))
                                  let floor = left ? row.LeftFloor : row.RightFloor
                                  where floor <= end
                                  let side = left ? row.LeftDetail : row.RightDetail
                                  from item in Relics(side, row.Section)
                                  where ((string)item["id"]!).StartsWith("RELIC.", StringComparison.Ordinal)
                                  select (Floor: floor!.Value, Id: (string)item["id"]!);
            Assert.Equal(relics.Order(), displayedRelics.Order());

            static IEnumerable<JsonNode> Relics(Detail side, Section section)
            {
                if (section == Section.Shops)
                    return side.Shop!.Items.Where(i => i.Bought && i.Type == "relic").Select(i => i.Value!);
                if (section == Section.Relics)
                    return side.Status == null ? side.Parts!.Select(p => p.Item).OfType<JsonNode>() : [];
                return (side.Menus ?? []).SelectMany(m => m).Where(o => o.Picked)
                    .SelectMany(o => o.Parts is [_, { Text: "→" }, _] ? o.Parts[2..] : o.Parts)
                    .Concat(side.Outcomes ?? []).Select(p => p.Item).OfType<JsonNode>();
            }
        }
    }

    [Theory]
    [InlineData("branch")]
    [InlineData("routes")]
    [InlineData("conveyor")]
    [InlineData("natural-drift")]
    [InlineData("candy-gem")]
    public void RecordedActionsAppearOnceAcrossDifferentRoutes(string set)
    {
        var runs = Runs(set);
        var rows = Compare(runs[0], runs[1]);
        var potions = rows.Where(r => IsPotion(r.Section)).SelectMany(r => (r.Shift?.Following ?? []).Prepend(r)).ToArray();
        var end = runs.Take(2).Min(run => run["map_point_history"]!.AsArray().Sum(a => a!.AsArray().Count));
        Assert.DoesNotContain(rows, r => r.Difference == Difference.Extra && (IsReward(r.Section) || IsPotion(r.Section)) &&
            (r.LeftFloor != null ? r.Left : r.Right) is "" or "None" or "—");
        foreach (var row in rows.Where(r => IsReward(r.Section)))
            foreach (var part in (row.LeftDetail.Parts ?? []).Concat(row.RightDetail.Parts ?? []).Where(p => p.Item != null))
                Assert.Equal(row.Section == Section.Relics, ((string)part.Item!["id"]!).StartsWith("RELIC.", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Section == Section.Rewards && r.Difference is Difference.Match or Difference.Extra &&
            (r.Left.EndsWith(" Gold") || r.Right.EndsWith(" Gold")));
        Assert.DoesNotContain(rows, r => r.Section is not (Section.Events or Section.Ancients or Section.Campfires) &&
            (r.LeftDetail.Outcomes != null || r.RightDetail.Outcomes != null));
        foreach (var (run, left) in new[] { (runs[0], true), (runs[1], false) })
        {
            var acts = run["map_point_history"]!.AsArray();
            var stats = acts.SelectMany(act => act!.AsArray()).Take(end).Select(v => v!["player_stats"]![0]!).ToArray();
            IEnumerable<(int Floor, string Id)> Displayed(Section section, string verb) =>
                from row in potions
                let floor = left ? row.LeftFloor : row.RightFloor
                where row.Section == section && floor <= end
                from action in (left ? row.LeftDetail : row.RightDetail).Potions ?? []
                where action.Verb == verb
                from part in action.Parts!
                select (floor!.Value, (string)part.Item!["id"]!);

            var uses = stats.SelectMany((s, i) => (s["potion_used"] as JsonArray ?? [])
                .Select(id => (Floor: i + 1, Id: (string)id!)));
            Assert.Equal(uses, Displayed(Section.PotionUse, "Used").OrderBy(p => p.Floor));
            // These histories include shop purchases in potion_choices and no transient free pickups.
            var gains = stats.SelectMany((s, i) => (s["potion_choices"] as JsonArray ?? [])
                .Where(p => (bool?)p!["was_picked"] == true).Select(p => (Floor: i + 1, Id: (string)p!["choice"]!)));
            Assert.Equal(gains.Order(), Displayed(Section.PotionRewards, "Gained").Order());

            var fires = stats.SelectMany((s, i) => (s["rest_site_choices"] as JsonArray ?? [])
                .Select(choice => (Floor: i + 1, Action: "rest/" + (string)choice!)));
            var actions = rows.Where(r => r.Section == Section.Campfires)
                .Select(r => (Floor: left ? r.LeftFloor : r.RightFloor, Text: left ? r.Left : r.Right))
                .Where(r => r.Floor <= end && r.Text.StartsWith("rest/"))
                .Select(r => (Floor: r.Floor!.Value, Action: r.Text.Split(" · ")[0]));
            Assert.Equal(fires, actions.OrderBy(p => p.Floor));
            static string Menu(IEnumerable<JsonNode> cards) => string.Join("/", cards.Select(c =>
                $"{c["id"]}:{(int?)c["current_upgrade_level"] ?? 0}").Order());
            var offers = run["seedline_comparison"]!["offers"]!.AsArray().OfType<JsonObject>()
                .Where(o => (string?)o["kind"] == "reward" && (string?)o["items"]?[0]?["type"] == "card" &&
                    !RunComparisonOffer.IsReturnedCard(o))
                .Select(o => (Floor: acts.Take((int)o["at"]![0]!).Sum(a => a!.AsArray().Count) + (int)o["at"]![1]! + 1,
                    Cards: Menu(o["items"]!.AsArray().Select(i => i!["value"]!))));
            var menus = rows.Where(r => r.Section == Section.Cards && (left ? r.LeftDetail : r.RightDetail).Cards != null)
                .Select(r => (Floor: (left ? r.LeftFloor : r.RightFloor)!.Value,
                    Cards: Menu((left ? r.LeftDetail : r.RightDetail).Cards!.SelectMany(o => o.Faces ?? []))));
            Assert.Equal(offers.Where(o => o.Floor <= end).Order(), menus.Where(o => o.Floor <= end).Order());
        }
    }

    [Fact]
    public void UnmatchedEncountersKeepTheirRecordedUses()
    {
        var runs = Runs("routes");
        var uses = Compare(runs[0], runs[1]).Where(r => r.Section == Section.PotionUse);
        Assert.True(uses.Where(r => r.Difference == Difference.Extra).ToArray() is [
        { LeftFloor: 11, RightFloor: null, LeftDetail.Potions: [{ Verb: "Used", Text: "POTION.BLOCK_POTION" }] },
        { LeftFloor: 44, RightFloor: null, LeftDetail.Potions: [{ Verb: "Used", Text: "POTION.FIRE_POTION" }] }
        ]);
    }

    [Theory]
    [InlineData("monster")]
    [InlineData("shop")]
    public void UnpairedVisitsKeepRealPotionActivityButNotEmptyRowsOrUnvisitedFloors(string type)
    {
        var a = Fire(6, "HEAL");
        var b = Fire(6, "HEAL");
        var visit = a["map_point_history"]![0]![2]!;
        visit["rooms"]![0] = new JsonObject { ["room_type"] = type, ["model_id"] = "ENCOUNTER.OTHER" };
        if (type == "shop")
            a["seedline_comparison"]!["offers"] = JsonNode.Parse("""
                [{"kind":"shop","at":[0,2,0],"address":"S","state":"closed","items":[
                 {"type":"potion","slot":0,"value":{"id":"POTION.C"}}],"actions":[]}]
                """);
        Line[] Potions() => Compare(a, b).Where(r => IsPotion(r.Section)).ToArray();
        Assert.Empty(Potions());
        var stats = visit["player_stats"]![0]!;
        stats["potion_discarded"] = new JsonArray("POTION.B");
        if (type == "monster")
            a["seedline_comparison"]!["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,2,0],"potion_uses":["POTION.A"]}]""");
        else stats["potion_used"] = new JsonArray("POTION.A");
        Assert.True(Potions() is [
        { Difference: Difference.Extra, LeftFloor: 3, RightFloor: null, LeftDetail.Potions: [{ Verb: "Used", Text: "POTION.A" }] },
        { Difference: Difference.Extra, LeftFloor: 3, RightFloor: null, LeftDetail.Potions: [{ Verb: "Discarded", Text: "POTION.B" }] }
        ]);
        b["seedline_comparison"]!["complete"] = false;
        Assert.Equal([Difference.Unknown, Difference.Unknown], Potions().Select(r => r.Difference));
        var points = b["map_point_history"]![0]!.AsArray();
        while (points.Count > 2) points.RemoveAt(points.Count - 1);
        Assert.Empty(Potions());
    }

    [Fact]
    public void ManualEventDiscardsStayVisibleButPotionPaymentsStayWithTheEvent()
    {
        var a = Fire(6, "HEAL");
        var b = Fire(6, "HEAL");
        var visit = a["map_point_history"]![0]![0]!;
        var room = visit["rooms"]![0]!;
        room["room_type"] = "event";
        room["model_id"] = "EVENT.REFLECTIONS";
        visit["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.A");
        Assert.True(Assert.Single(Compare(a, b), r => r.Section == Section.PotionRewards) is
        { Difference: Difference.Extra, LeftDetail.Potions: [{ Verb: "Discarded", Text: "POTION.A" }] });
        foreach (var payment in new[] { "RANWID_THE_ELDER", "STONE_OF_ALL_TIME", "THE_FUTURE_OF_POTIONS" })
        {
            room["model_id"] = "EVENT." + payment;
            Assert.DoesNotContain(Compare(a, b), r => r.Section == Section.PotionRewards);
        }
    }

    [Fact]
    public void PotionUseComparesOneOrderedListPerVisitRegardlessOfTiming()
    {
        var a = Fire(6, "HEAL");
        var stats = a["map_point_history"]![0]![0]!["player_stats"]![0]!;
        stats["potion_used"] = new JsonArray("POTION.A", "POTION.B", "POTION.A");
        a["seedline_comparison"]!["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,0],"potion_uses":["POTION.A","POTION.B"]}]""");
        var b = a.DeepClone().AsObject();
        b["seedline_comparison"]!["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray("POTION.A");
        Assert.Empty(Differences(a, b));

        var other = b["map_point_history"]![0]![0]!["player_stats"]![0]!;
        other["potion_used"] = new JsonArray("POTION.A", "POTION.A", "POTION.B");
        Assert.True(Assert.Single(Differences(a, b)) is
        {
            Difference: Difference.Partial,
            LeftDetail.Potions: [{ Verb: "Used", Text: "POTION.A · POTION.B · POTION.A" }],
            RightDetail.Potions: [{ Verb: "Used", Text: "POTION.A · POTION.A · POTION.B" }]
        });
        other["potion_used"] = new JsonArray("POTION.A", "POTION.B");
        Assert.True(Assert.Single(Differences(a, b)) is { Difference: Difference.Partial, Right: "POTION.A · POTION.B" });
        // The combat record can include a last use that never reached the floor history.
        b["seedline_comparison"]!["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray("POTION.A", "POTION.B", "POTION.A");
        Assert.Empty(Differences(a, b));
    }

    [Theory]
    [InlineData("BLOOD_POTION")]
    [InlineData("ENTROPIC_BREW")]
    public void UsingAPotionBeforeOrAfterVictoryDoesNotChangeThePickup(string type)
    {
        var a = Fire(6, "HEAL");
        var records = a["seedline_comparison"]!;
        var used = "POTION." + type;
        a["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_used"] = new JsonArray(used);
        records["combat_hp_loss"] = JsonNode.Parse("""[{"at":[0,0,0],"potion_uses":[]}]""");
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null]],[2,"entry",["POTION.BLOOD_POTION"]]]""");
        records["potion_belts"]![0]![2]![0] = used;
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","value":{"id":"POTION.BLOOD_POTION"}}],"actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        if (type == "ENTROPIC_BREW")
        {
            records["offers"]![0]!["actions"] = new JsonArray();
            records["offers"]![0]!["items"]![0]!["value"]!["id"] = "POTION.BLOCK_POTION";
            records["offers"]!.AsArray().Add(JsonNode.Parse("""
                {"kind":"grant","source":"POTION.ENTROPIC_BREW","address":"B","at":[0,0,0],"state":"closed",
                 "items":[{"type":"potion","entry":"[\"potion identity\",\"effects\",\"Common\",0]","value":{"id":"POTION.BLOOD_POTION"}}],
                 "actions":[{"order":1,"items":[0],"result":"success"}]}
                """));
        }
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!;
        other["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray(used);
        other["potion_belts"]![0]![2]![0] = type == "ENTROPIC_BREW" ? "POTION.BLOOD_POTION" : null;
        if (type == "ENTROPIC_BREW") other["offers"]![1]!["items"]![0]!["in_combat"] = true;
        Assert.Empty(Differences(a, b));
        Assert.Empty(Differences(b, a));

        if (type == "BLOOD_POTION")
        {
            other["offers"]![0]!["actions"] = new JsonArray();
            other["potion_belts"]![1]![2]![0] = null;
            Assert.True(Assert.Single(Differences(a, b)) is { LeftDetail.Potions: [{ Verb: "Gained", Text: "POTION.BLOOD_POTION" }] });
        }
        else
        {
            // Both players discard the refill to make room for the same drop.
            foreach (var run in new[] { a, b })
            {
                run["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.BLOOD_POTION");
                var rec = run["seedline_comparison"]!;
                rec["offers"]![0]!["actions"] = JsonNode.Parse("""[{"order":2,"items":[0],"result":"success"}]""");
                rec["potion_belts"]![1]![2]![0] = "POTION.BLOCK_POTION";
            }
            Assert.Empty(Differences(a, b));
        }
    }

    [Fact]
    public void PotionPlacementIsIrrelevantButCountsAndCapacityStillMatter()
    {
        var a = Fire(6, "HEAL");
        var records = a["seedline_comparison"]!;
        records["potion_belts"] = JsonNode.Parse("""[[1,"victory",[null,null]],[2,"entry",["POTION.ATTACK_POTION",null]]]""");
        records["offers"] = JsonNode.Parse("""
            [{"kind":"reward","source":"PotionReward.OnSelect","address":"A","at":[0,0,0],"state":"closed",
              "items":[{"type":"potion","entry":"[\"potion identity\",\"generic\",\"Common\",0]","value":{"id":"POTION.ATTACK_POTION"}}],
              "actions":[{"order":1,"items":[0],"result":"success"}]}]
            """);
        var b = a.DeepClone().AsObject();
        var other = b["seedline_comparison"]!;
        var next = other["potion_belts"]![1]![2]!.AsArray();
        next[0] = null;
        next[1] = "POTION.ATTACK_POTION";
        Assert.Empty(Differences(a, b));
        next.Add(null);
        Assert.True(Assert.Single(Differences(a, b)) is
        {
            Difference: Difference.Result, Left: "—", LeftDetail.Potions: null,
            RightDetail.Potions: [{ Verb: "Capacity", Text: "×3" }]
        });
        next.RemoveAt(2);
        next[0] = "POTION.ATTACK_POTION";
        Assert.True(Assert.Single(Differences(a, b)) is
        {
            Difference: Difference.Partial,
            RightDetail.Potions: [{ Verb: "Gained", Text: "POTION.ATTACK_POTION · POTION.ATTACK_POTION" }]
        });
        next[0] = next[1] = null;
        other["offers"]![0]!["actions"] = new JsonArray();
        Assert.True(Assert.Single(Differences(a, b)) is { RightDetail.Potions: [{ Verb: "Left", Text: "POTION.ATTACK_POTION" }] });
        var stats = b["map_point_history"]![0]![0]!["player_stats"]![0]!;
        stats["potion_choices"] = JsonNode.Parse("""[{"choice":"POTION.ATTACK_POTION","was_picked":false}]""");
        Assert.True(Assert.Single(Differences(a, b)) is { RightDetail.Potions: [{ Verb: "Skip", Text: "POTION.ATTACK_POTION" }] });
        var skipped = b.DeepClone().AsObject();
        stats["potion_choices"] = null;
        other["sequence_steps"] = JsonNode.Parse("""[[1,"[\"potion effect\",\"ATTACK_POTION\"]",3,4,"blocked","advanced"]]""");
        Assert.True(Assert.Single(Differences(a, b)) is
            { Difference: Difference.Choice, RightDetail.Potions: [{ Verb: "Blocked", Text: "POTION.ATTACK_POTION" }] });
        other["offers"]![0]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"failed"}]""");
        var match = Assert.Single(Compare(skipped, b), r => r.Section == Section.PotionRewards);
        Assert.True(match is
        {
            Difference: Difference.Match, LeftDetail.Potions: [{ Verb: "Skip" }], RightDetail.Potions: [{ Verb: "Blocked" }]
        });
        Assert.False(SharedActivity(match));
        Assert.Equal(Difference.Match, Assert.Single(Compare(b, b.DeepClone().AsObject()), r => IsPotion(r.Section)).Difference);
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
        Assert.Empty(Differences(run, legacy));
        Assert.Empty(Differences(legacy, run));

        // If only one fight offers B, no belt comparison covers the second A.
        var miss = legacy.DeepClone().AsObject();
        miss["seedline_comparison"]!["offers"] = new JsonArray();
        miss["seedline_comparison"]!["potion_belts"]![2]![2]![1] = null;
        Assert.Contains(Compare(run, miss), r => r is
        {
            Difference: Difference.Match, LeftDetail.Potions: [{ Verb: "Discarded", Text: "POTION.A" }]
        });

        // B occupies the same slot in both runs. Only the second A was kept in one of them.
        legacy["seedline_comparison"]!["potion_belts"]![2]![2]![0] = "POTION.A";
        legacy["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = null;
        var difference = Assert.Single(Differences(run, legacy));
        Assert.Equal(Difference.Result, difference.Difference);
        Assert.Equal([("Lost", "POTION.A"), ("Gained", "POTION.B")], Actions(difference.LeftDetail.Potions!));
        Assert.Equal([("Gained", "POTION.B")], Actions(difference.RightDetail.Potions!));
        var reverse = Assert.Single(Differences(legacy, run));
        Assert.Equal(Actions(difference.LeftDetail.Potions!), Actions(reverse.RightDetail.Potions!));
        Assert.Equal(Actions(difference.RightDetail.Potions!), Actions(reverse.LeftDetail.Potions!));
        legacy["seedline_comparison"]!["combat_hp_loss"] = records["combat_hp_loss"]!.DeepClone();
        var known = Assert.Single(Differences(run, legacy));
        Assert.Equal(Difference.Partial, known.Difference);
        var replaced = Assert.Single(known.LeftDetail.Potions!);
        Assert.Equal("POTION.A", (string?)Assert.Single(replaced.Replaced!).Item!["id"]);
        Assert.Equal([("Gained", "POTION.B")], Actions(known.LeftDetail.Potions!));

        // Both drink the remaining A after victory. A combat discard in one run is not a second use.
        records["combat_hp_loss"]![0]!["potion_uses"] = new JsonArray();
        legacy["seedline_comparison"]!["combat_hp_loss"] = null;
        legacy["seedline_comparison"]!["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",["POTION.A",null]],[1,"victory",["POTION.A",null]],[2,"entry",[null,"POTION.B"]]]
            """);
        Assert.Empty(Differences(run, legacy));
        Assert.Empty(Differences(legacy, run));
    }

    [Fact]
    public void CombatDiscardDoesNotChangeASharedPickup()
    {
        var a = DropRun("1");
        var records = a["seedline_comparison"]!;
        records["offers"]![0]!["items"]![0]!["value"]!["id"] = "POTION.BLOOD_POTION";
        records["offers"]![0]!["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        records["potion_belts"] = JsonNode.Parse("""
            [[1,"entry",["POTION.FIRE_POTION",null]],[1,"victory",[null,null]],[2,"entry",[null,"POTION.BLOOD_POTION"]]]
            """);
        var b = a.DeepClone().AsObject();
        foreach (var i in new[] { 1, 2 }) b["seedline_comparison"]!["potion_belts"]![i]![2]![0] = "POTION.FIRE_POTION";
        a["map_point_history"]![0]![0]!["player_stats"]![0]!["potion_discarded"] = new JsonArray("POTION.FIRE_POTION");
        var rows = Compare(a, b).Where(r => r.Section == Section.PotionRewards).ToArray();
        var pickup = Assert.Single(rows, r => r.Difference == Difference.Match);
        var discard = Assert.Single(rows, r => r.Difference != Difference.Match);
        Assert.True(pickup.LeftDetail.Potions is [{ Verb: "Gained", Text: "POTION.BLOOD_POTION", Replaced: null }]);
        Assert.True(discard is { LeftDetail.Potions: [{ Verb: "Discarded", Text: "POTION.FIRE_POTION" }], Right: "—" });
    }
}
