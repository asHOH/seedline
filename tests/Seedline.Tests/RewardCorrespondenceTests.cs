using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public class RewardCorrespondenceTests
{
    private const string Triple = """["card triple","IRONCLAD","non-Rare",6]""";
    private const string Replacement = """["card triple","IRONCLAD","non-Rare",7]""";
    private const string Entry = """["card triple","IRONCLAD","non-Rare",6,0]""";
    private const string Candy = """["card identity","Power","IRONCLAD","Uncommon",0]""";

    private static JsonObject Card(string key) => new()
    {
        ["type"] = "card",
        ["entry"] = key,
        ["value"] = new JsonObject { ["id"] = "CARD.INFLAME" }
    };

    private static JsonObject Offer(string key, int point, params JsonObject[] cards) => new()
    {
        ["kind"] = "reward",
        ["source"] = "CardReward.OnSelect",
        ["address"] = key,
        ["at"] = new JsonArray(1, point, 0),
        ["items"] = new JsonArray(cards)
    };

    private static JsonObject Records(params JsonObject[] offers) => new()
    {
        ["schema_version"] = 1,
        ["offers"] = new JsonArray(offers)
    };

    [Fact]
    public void RerollsLinkIndependentlyOfDecisionsAndFinalValues()
    {
        var old = Offer(Triple, 1, Card(Entry));
        old["state"] = "rerolled";
        var next = Offer(Replacement, 1, Card(Candy));
        next["parent"] = new JsonObject { ["offer"] = 0 };
        var original = Offer(Triple, 1, Card(Entry));
        original["state"] = "closed";
        var later = Offer(Replacement, 5, Card(Candy));
        later["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        var matches = new RewardCorrespondence(Records(old, next), Records(original, later));
        Assert.True(matches.CardOffer(old)!.SameOutcome);
        Assert.Same(original, matches.CardOffer(old)!.Other.Record);
        Assert.Equal(5, matches.CardOffer(next)!.Other.Point);
        Assert.False(matches.CardOffer(next)!.SameOutcome);
        Assert.Same(next, matches.CardOffer(later)!.Other.Record);
        Assert.False(matches.Item(next["items"]![0]!.AsObject())!.SameOutcome);
    }

    [Theory]
    [InlineData("""["history","reward","CardReward.OnSelect",0]""")]
    [InlineData("unreadable")]
    [InlineData("""["card triple",0]""")]
    [InlineData("""["unknown",0]""")]
    public void FallbackOrInvalidKeysNeverEstablishCorrespondence(string key)
    {
        var item = Card(key);
        var a = Offer(key, 1, item);
        var matches = new RewardCorrespondence(Records(a), Records(Offer(key, 5, Card(key))));
        Assert.Null(matches.CardOffer(a));
        Assert.Null(matches.Item(item));
    }

    [Fact]
    public void SourceSpecificCopyGrantsRequireTheRecordedDraw()
    {
        const string key = """["card copy","DOLLYS_MIRROR",0,0]""";
        var a = Offer(key, 4, Card(key));
        var b = Offer(key, 8, Card(key));
        a["kind"] = "grant";
        b["kind"] = "grant";
        var left = Records(a);
        var right = Records(b);
        Assert.Same(b, new RewardCorrespondence(left, right).CardOffer(a)!.Other.Record);
        b["items"]![0]!.AsObject().Remove("entry");
        Assert.Null(new RewardCorrespondence(left, right).CardOffer(a));
    }

    [Fact]
    public void ReturnsAreExcludedBeforeTestingUniquenessOnEitherSide()
    {
        var a = Offer(Triple, 1, Card(Entry));
        var item = Card(Entry);
        var b = Offer(Triple, 2, item);
        var extra = Offer(Triple, 5, Card(Entry));
        var left = Records(a, extra);
        var right = Records(b);
        foreach (var pair in new[] { new RewardCorrespondence(left, right), new RewardCorrespondence(right, left) })
        {
            Assert.Null(pair.CardOffer(b));
            Assert.Null(pair.CardOffer(a));
            Assert.Null(pair.Item(item));
        }
        extra["source"] = "POWER.SWIPE_POWER";
        var clean = new RewardCorrespondence(left, right);
        Assert.Same(a, clean.CardOffer(b)!.Other.Record);
        Assert.Null(clean.CardOffer(extra));
        Assert.Same(a, clean.Item(item)!.Other.Offer.Record);
    }

    [Fact]
    public void ASharedExtraDrawDoesNotLinkItsParentOffers()
    {
        var extra = Card(Candy);
        var a = Offer(Triple, 1, Card(Entry), extra);
        var b = Offer(Replacement, 2, Card(Candy));
        var matches = new RewardCorrespondence(Records(a), Records(b));
        Assert.Null(matches.CardOffer(a));
        Assert.Same(b, matches.Item(extra)!.Other.Offer.Record);
    }

    [Fact]
    public void IndividualOffersUseTheRecordedFirstAddressEvenAfterReordering()
    {
        const string key = """["card identity","colorless","COLORLESS_CARD_POOL","Uncommon",2]""";
        var a = Offer(key, 2, Card(key), Card(Candy));
        var b = Offer(key, 4, Card(Candy), Card(key));
        var left = Records(a);
        var right = Records(b);
        Assert.Same(b, new RewardCorrespondence(left, right).CardOffer(a)!.Other.Record);
        b["at"] = null;
        Assert.Null(new RewardCorrespondence(left, right).CardOffer(a));
        Assert.Null(new RewardCorrespondence(left, null).CardOffer(a));
        b["at"] = new JsonArray(1, 4, 0);
        right["schema_version"] = 2;
        Assert.Null(new RewardCorrespondence(left, right).CardOffer(a));
    }
}
