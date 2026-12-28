using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class RunComparisonPairTests
{
    private static JsonObject History(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "natural-drift", name + ".run")))!.AsObject();

    private static JsonObject Records(JsonObject run) => run["seedline_comparison"]!.AsObject();
    private static RunComparisonPair.Side Side(JsonObject run) => RunComparisonPair.Side.History(run, Records(run));
    private static JsonObject[] Cards(JsonObject run, int point) => RunComparisonOffer.AtPoint(Records(run), 1, point)
        .Where(o => (string?)o["source"] == "CardReward.OnSelect").ToArray();

    private static void AssertExactPair(RewardCorrespondence rewards, JsonObject left, JsonObject right)
    {
        var match = rewards.CardOffer(left)!;
        Assert.Equal(RewardCorrespondence.MatchKind.Exact, match.Kind);
        Assert.Same(right, match.Other.Record);
        Assert.Same(left, rewards.CardOffer(right)!.Other.Record);
    }

    [Fact]
    public void ACombatDropNeedsOneIdentifiablePotionInTheSameSubroom()
    {
        static JsonObject Potion(string source, int room) => new()
        {
            ["kind"] = "reward",
            ["source"] = source,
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
        check[2] = false;
        Assert.Null(RunComparisonOffer.PotionDropReward([combat], check));
    }

    [Fact]
    public void RecordedRerollAndLaterOfferHaveIndependentRoomAndRewardEvidence()
    {
        var a = History("1796629169");
        var b = History("1796629186");
        var first = Cards(a, 1);
        var pair = new RunComparisonPair(Side(a), Side(b));

        // Floor 19. Same initial offer, different decision. Only A rerolled.
        Assert.Equal(VisitAgreement.Different, pair.CompareVisit(1, 1, 1));
        AssertExactPair(pair.Rewards, first[0], Cards(b, 1).Single());
        // B saw the replacement on floor 23 and A's next offer on floor 25.
        AssertExactPair(pair.Rewards, first[1], Cards(b, 5).Single());
        AssertExactPair(pair.Rewards, Cards(a, 9).First(), Cards(b, 7).Single());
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
        AssertExactPair(pair.Rewards, Cards(a, 1)[0], Cards(b, 1)[0]);
        Assert.Equal(0, projections);
        Assert.Equal(VisitAgreement.InsufficientEvidence, pair.CompareVisit(1, 1, 1));
        Assert.Equal(VisitAgreement.InsufficientEvidence, pair.CompareVisit(1, 9, 9));
        Assert.Equal(1, projections);
    }
}
