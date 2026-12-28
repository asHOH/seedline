using System.Text.Json.Nodes;
using Xunit;
using static Seedline.RewardCorrespondence.MatchKind;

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

    private static RewardCorrespondence.Position? Group(JsonObject offer, int slot) =>
        RewardCorrespondence.ReadCardDraw(offer["items"]![slot])?.Group(RewardCorrespondence.ReadCardGroup(offer));

    [Fact]
    public void CardsKeepTheirGroupRegardlessOfPresentationOrder()
    {
        var offer = Offer(Triple, 1, Card("""["card triple","IRONCLAD","non-Rare",6,2]"""), Card(Entry));
        Assert.Equal(new RewardCorrespondence.Position(new("IRONCLAD", "non-Rare"), 6), Group(offer, 0));
        Assert.Equal(Group(offer, 0), Group(offer, 1));

        var boxes = Offer("""["card offer","SCROLL_BOXES",0]""", 1, Card("""["card offer","SCROLL_BOXES",0,3]"""));
        Assert.Equal(new RewardCorrespondence.Position(new("SCROLL_BOXES", null), 0), Group(boxes, 0));
    }

    private static string Rug(string draw) => RandomAddress.For("Rug colorless identity").With(draw).Key;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RugKeepsTheOriginalGroupWithoutChangingTheRecordedDraw(bool replaceAll)
    {
        var other = """["card triple","IRONCLAD","non-Rare",6,1]""";
        var offer = Offer(Triple, 1, Card(Rug(Entry)), Card(replaceAll ? Rug(other) : other));
        var draw = RewardCorrespondence.ReadCardDraw(offer["items"]![0])!;
        Assert.True(draw.Rug);
        var group = draw.Group(RewardCorrespondence.ReadCardGroup(offer));
        Assert.Equal(6, group!.Index);
        Assert.Equal(group, Group(offer, 1));
        Assert.Equal(Rug(Entry), (string?)offer["items"]![0]!["entry"]);
        var pair = new RewardCorrespondence(Records(offer), Records(Offer(Triple, 1, Card(Entry))));
        Assert.Null(pair.Item(offer["items"]![0]!.AsObject()));
    }

    [Fact]
    public void LegacyTabletDrawCanIdentifyItsGroupWithoutInventingAnOffer()
    {
        const string entry = """["card triple","IRONCLAD","Rare",2,1]""";
        var offer = Offer(entry, 1, Card(entry));
        offer["kind"] = "grant";
        offer["source"] = "RELIC.HEFTY_TABLET";
        var draw = RewardCorrespondence.ReadCardDraw(offer["items"]![0])!;
        Assert.Equal(2, draw.Group(RewardCorrespondence.ReadCardGroup(offer))!.Index);
        offer["address"] = """["card triple","IRONCLAD","Rare",2,0]""";
        Assert.Null(draw.Group(RewardCorrespondence.ReadCardGroup(offer)));
        offer["address"] = entry;
        offer["source"] = "POWER.SWIPE_POWER";
        Assert.Null(draw.Group(RewardCorrespondence.ReadCardGroup(offer)));
    }

    [Fact]
    public void MixedRewardsKeepIndividualDrawsOutsideTheCardGroup()
    {
        var offer = Offer(Triple, 1, Card(Entry), Card(Candy), Card(Rug("""["card identity","extra Rare","IRONCLAD","Rare",3]""")));
        var draws = offer["items"]!.AsArray().Select(i => RewardCorrespondence.ReadCardDraw(i)!).ToArray();
        var group = RewardCorrespondence.ReadCardGroup(offer);
        Assert.Equal(6, draws[0].Group(group)!.Index);
        Assert.Null(draws[1].Group(group));
        Assert.Equal("Power", draws[1].Source);
        Assert.Equal(0, draws[1].Index);
        Assert.True(draws[2].Rug);
        Assert.Equal("extra Rare", draws[2].Source);
        Assert.Equal(3, draws[2].Index);
        Assert.Null(draws[2].Group(group));
    }

    [Theory]
    [InlineData("""["card triple","IRONCLAD","Rare",0]""")]
    [InlineData("""["card triple","","Rare",0,1]""")]
    [InlineData("""["card triple",null,"Rare",0,1]""")]
    [InlineData("""["card triple",{},"Rare",0,1]""")]
    [InlineData("""["card triple","IRONCLAD","Rare","0",1]""")]
    [InlineData("""["card triple","IRONCLAD","Rare",-1,1]""")]
    [InlineData("""["card triple","IRONCLAD","Rare",1.5,1]""")]
    [InlineData("""["card triple","IRONCLAD","Rare",0,9223372036854775808]""")]
    public void InvalidDrawPartsDoNotEstablishAPosition(string address)
    {
        Assert.Null(RewardCorrespondence.ReadCardAddress(address));
        Assert.Null(RewardCorrespondence.ReadCardAddress(Rug(address)));
    }

    [Fact]
    public void OfferAndDrawOrdinalsPreserveTheFullRecordedRange()
    {
        const string offer = """["card triple","IRONCLAD","Rare",9223372036854775807]""";
        const string draw = """["card triple","IRONCLAD","Rare",9223372036854775807,0]""";
        Assert.Equal(long.MaxValue, Group(Offer(offer, 1, Card(draw)), 0)!.Index);
        Assert.Null(RewardCorrespondence.ReadCardGroup(Offer(draw, 1, Card(draw))));
    }

    [Theory]
    [InlineData("""["card triple","IRONCLAD","non-Rare",7,0]""")]
    [InlineData("unreadable")]
    [InlineData(null)]
    public void MissingOrUnrelatedEntriesCannotBorrowTheOfferNumber(string? extra)
    {
        var item = Card(Entry);
        item["entry"] = extra;
        var offer = Offer(Triple, 1, item, Card(Entry));
        Assert.Null(Group(offer, 0));
        Assert.Equal(6, Group(offer, 1)!.Index);
        Assert.Null(RewardCorrespondence.ReadCardDraw(Card(Rug(Rug(Entry)))));
        Assert.Null(RewardCorrespondence.ReadCardDraw(Card(Rug("unreadable"))));
    }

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
        Assert.Equal(Exact, matches.CardOffer(old)!.Kind);
        Assert.Same(original, matches.CardOffer(old)!.Other.Record);
        Assert.Equal(5, matches.CardOffer(next)!.Other.Point);
        Assert.Equal(CardVariant, matches.CardOffer(next)!.Kind);
        Assert.Same(next, matches.CardOffer(later)!.Other.Record);
        Assert.Equal(CardVariant, matches.CardOffer(later)!.Kind);
        Assert.Equal(CardVariant, matches.Item(next["items"]![0]!.AsObject())!.Kind);
    }

    [Fact]
    public void CardVariantsPreserveTheWholeOfferAndEachIndependentDraw()
    {
        var plain = Card(Candy);
        var enchanted = Card(Candy);
        enchanted["value"]!["enchantment"] = new JsonObject { ["id"] = "ENCHANTMENT.GLAM", ["amount"] = 1 };
        var a = Offer(Triple, 1, Card(Entry), plain);
        var b = Offer(Triple, 5, Card(Entry), enchanted);
        var left = Records(a);
        var right = Records(b);
        var pair = new RewardCorrespondence(left, right);
        Assert.Equal(CardVariant, pair.CardOffer(a)!.Kind);
        Assert.Equal(CardVariant, pair.Item(enchanted)!.Kind);
        Assert.Equal(Exact, pair.Item(a["items"]![0]!.AsObject())!.Kind);
        Assert.Null(plain["value"]!["enchantment"]);
        Assert.NotNull(enchanted["value"]!["enchantment"]);

        b["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        Assert.Equal(CardVariant, new RewardCorrespondence(left, right).CardOffer(b)!.Kind);
    }

    [Theory]
    [InlineData("""{"id":"CARD.BARRICADE"}""")]
    [InlineData("""{"id":"CARD.INFLAME","props":{"ints":[{"name":"Progress","value":1}]}}""")]
    public void ACardVariantCannotMaskOtherRewardDifferences(string changed)
    {
        var plain = Card(Candy);
        var other = Card(Candy);
        other["value"] = JsonNode.Parse(changed);
        var a = Offer(Triple, 1, Card(Entry), plain);
        var b = Offer(Triple, 5, Card(Entry), other);
        b["items"]![0]!["value"]!["current_upgrade_level"] = 1;
        var pair = new RewardCorrespondence(Records(a), Records(b));
        Assert.Equal(Different, pair.CardOffer(a)!.Kind);
        Assert.Equal(Different, pair.Item(plain)!.Kind);
    }

    [Fact]
    public void ACardMatchIsSymmetricAndIndependentOfTheRerollLink()
    {
        var old = Offer(Triple, 1, Card(Entry));
        old["state"] = "rerolled";
        var replacement = Offer(Replacement, 1, Card(Candy));
        replacement["parent"] = new JsonObject { ["offer"] = 0 };
        var later = Offer(Replacement, 5, Card(Candy));
        var left = Records(old, replacement);
        var right = Records(later);
        var matches = new RewardCorrespondence(left, right);
        Assert.Same(old, RunComparisonOffer.RerollParent(replacement));
        Assert.True(matches.CardOffer(later) is { Kind: Exact, Other.Point: 1 });
        Assert.True(matches.CardOffer(replacement) is { Kind: Exact, Other.Point: 5 });

        replacement["parent"]!["item"] = 0;
        Assert.Null(RunComparisonOffer.RerollParent(replacement));
        replacement["parent"]!.AsObject().Remove("item");
        old["at"]![2] = 1;
        Assert.Null(RunComparisonOffer.RerollParent(replacement));
        Assert.Equal(Exact, new RewardCorrespondence(left, right).CardOffer(later)!.Kind);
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
    public void ReloadedReturnDoesNotInvalidateTheOriginalDrawOrHideLanternKey()
    {
        const string key = """["permanent card identity","IRONCLAD_CARD_POOL",0]""";
        var original = Offer(key, 0, Card(key));
        original["kind"] = "grant";
        var restored = Offer("after reload", 3, Card(key));
        restored["source"] = "SpecialCardReward.OnSelect";
        var links = new RewardCorrespondence(Records(original, restored), Records(original.DeepClone().AsObject()));
        Assert.NotNull(links.Item(original["items"]![0]!.AsObject()));
        Assert.Null(links.Item(restored["items"]![0]!.AsObject()));
        restored["items"]![0]!["value"]!["id"] = "CARD.LANTERN_KEY";
        Assert.False(RunComparisonOffer.IsReturnedCard(restored));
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
        Assert.Null(RewardCorrespondence.ReadCardGroup(extra));
        var clean = new RewardCorrespondence(left, right);
        Assert.True(clean.UniqueCardOffer(a));
        Assert.False(clean.UniqueCardOffer(a.DeepClone().AsObject()));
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
        Assert.Null(RewardCorrespondence.ReadCardGroup(b));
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
