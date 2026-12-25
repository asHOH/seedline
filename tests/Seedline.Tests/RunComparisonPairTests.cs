using System.Text.Json.Nodes;
using Xunit;
using static Seedline.RewardCorrespondence.Outcome;

namespace Seedline.Tests;

public sealed class RunComparisonPairTests
{
    private static JsonObject History(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "natural-drift", name + ".run")))!.AsObject();

    private static JsonObject Records(JsonObject run) => run["seedline_comparison"]!.AsObject();
    private static RunComparisonPair.Side Side(JsonObject run) => RunComparisonPair.Side.History(run, Records(run));
    private static JsonObject[] Cards(JsonObject run, int point) => RunComparisonOffer.AtPoint(Records(run), 1, point)
        .Where(o => (string?)o["source"] == "CardReward.OnSelect").ToArray();

    [Fact]
    public void ACombatDropNeedsOneIdentifiablePotionInTheSameSubroom()
    {
        static JsonObject Potion(string source, int room) => new()
        {
            ["kind"] = "reward",
            ["source"] = source,
            ["items"] = new JsonArray(new JsonObject { ["type"] = "potion" }),
            ["at"] = new JsonArray(0, 6, room)
        };
        var check = new JsonArray(new JsonArray(0, 6, 1), 2, true);
        var combat = Potion("PotionReward.OnSelect", 1);
        var extra = Potion("EVENT.PUNCH_OFF", 1);
        var earlier = Potion("PotionReward.OnSelect", 0);
        Assert.Same(combat, RunComparisonOffer.PotionDropReward([earlier, extra, combat], check));
        extra["source"] = "PotionReward.OnSelect";
        Assert.Null(RunComparisonOffer.PotionDropReward([earlier, extra, combat], check));
        Assert.Null(RunComparisonOffer.PotionDropReward([combat, extra], check));
        combat["items"]![0]!["type"] = "relic";
        Assert.Null(RunComparisonOffer.PotionDropReward([combat], check));
        combat["items"]![0]!["type"] = "potion";
        check[2] = false;
        Assert.Null(RunComparisonOffer.PotionDropReward([combat], check));
    }

    [Fact]
    public void RecordedRerollAndLaterOfferHaveIndependentRoomAndRewardEvidence()
    {
        var a = History("1796629169");
        var b = History("1796629186");
        var first = Cards(a, 1);
        var original = Cards(b, 1).Single();
        var later = Cards(b, 5).Single();
        var current = Cards(a, 9).First();
        var pair = new RunComparisonPair(Side(a), Side(b));

        // Floor 19. Same initial offer, different decision. Only A rerolled.
        Assert.Equal(VisitAgreement.Different, pair.CompareVisit(1, 1, 1));
        Assert.Equal(Match, pair.Rewards.CompareCards(first[0], original).Result);
        Assert.Same(later, pair.Rewards.CardOffer(first[1])!.Other.Record);
        Assert.Equal(Match, pair.Rewards.CompareCards(first[1], later).Result);
        Assert.Equal(7, RewardCorrespondence.SequencePosition(first[1])!.Index);

        var shift = pair.Rewards.CompareCards(current, later);
        Assert.Equal(ExplainedDifference, shift.Result);
        Assert.Same(first[1], shift.EarlierReroll!.Record);
        Assert.Equal(shift, new RunComparisonPair(Side(b), Side(a)).Rewards.CompareCards(later, current));
        Assert.Equal(InsufficientEvidence, pair.Rewards.CompareCards(null, later).Result);
        Assert.Equal(InsufficientEvidence, pair.Rewards.CompareCards(current.DeepClone().AsObject(), later).Result);
    }

    [Theory]
    [InlineData("missing link")]
    [InlineData("item parent")]
    [InlineData("mixed offer")]
    [InlineData("different upgrade")]
    public void AGapAloneDoesNotProveAReroll(string change)
    {
        var a = History("1796629169");
        var b = History("1796629186");
        var reroll = Cards(a, 1)[1];
        var current = Cards(a, 9).First();
        var later = Cards(b, 5).Single();
        switch (change)
        {
            case "missing link": reroll.Remove("parent"); break;
            case "item parent": reroll["parent"]!["item"] = 0; break;
            case "mixed offer":
                current["items"]![0]!["entry"] = reroll["items"]![0]!["entry"]!.DeepClone();
                Assert.Null(RewardCorrespondence.SequencePosition(current));
                break;
            case "different upgrade": later["items"]![0]!["value"]!.AsObject().Remove("current_upgrade_level"); break;
        }
        var result = new RunComparisonPair(Side(a), Side(b)).Rewards.CompareCards(current, later);
        Assert.Equal(UnexplainedDifference, result.Result);
        Assert.Null(result.EarlierReroll);
    }

    [Fact]
    public void EarlierRunEndLeavesTheOtherActsUnknownInEitherOrder()
    {
        var shorter = History("1796629169");
        var longer = History("1796629186");
        var acts = shorter["map_point_history"]!.AsArray();
        while (acts.Count > 1) acts.RemoveAt(1);
        Assert.Equal(VisitAgreement.InsufficientEvidence, new RunComparisonPair(Side(shorter), Side(longer)).CompareVisit(1, 0, 0));
        Assert.Equal(VisitAgreement.InsufficientEvidence, new RunComparisonPair(Side(longer), Side(shorter)).CompareVisit(1, 0, 0));
    }

    [Fact]
    public void IncompleteVisitDoesNotEraseRecordedOffersOrRequireOtherActs()
    {
        var a = History("1796629169");
        var b = History("1796629169");
        var left = Records(a);
        left["potion_belts"] = new JsonArray();
        int projections = 0;
        var pair = new RunComparisonPair(new(left, act =>
        {
            projections++;
            Assert.Equal(1, act);
            return RoomComparison.FromHistory(a, left, act);
        }), Side(b));
        Assert.Equal(Match, pair.Rewards.CompareCards(Cards(a, 1)[0], Cards(b, 1)[0]).Result);
        Assert.Equal(0, projections);
        Assert.Equal(VisitAgreement.InsufficientEvidence, pair.CompareVisit(1, 1, 1));
        Assert.Equal(VisitAgreement.InsufficientEvidence, pair.CompareVisit(1, 9, 9));
        Assert.Equal(1, projections);
    }
}
