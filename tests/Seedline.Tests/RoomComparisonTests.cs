using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public class RoomComparisonTests
{
    private static JsonObject History() => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "boots-branch", "1796588684.run")))!.AsObject();
    private static JsonObject Stats(JsonObject run, int index) => run["map_point_history"]![0]![index]!["player_stats"]![0]!.AsObject();
    private static JsonObject Records(JsonObject run) => run["seedline_comparison"]!.AsObject();
    private static JsonObject Offer(JsonObject run, int index, string source) => Records(run)["offers"]!.AsArray().OfType<JsonObject>()
        .First(o => (int?)o["at"]![0] == 0 && (int?)o["at"]![1] == index && (string?)o["source"] == source);
    private static bool Match(JsonObject a, JsonObject b, int index = 1) =>
        RoomComparison.FromHistory(a, Records(a), 0).Compare(index, RoomComparison.FromHistory(b, Records(b), 0), index) == VisitAgreement.Match;

    [Fact]
    public void NetChangesIgnoreBaselinesAndCombatDetailsButNotDecisions()
    {
        var a = History();
        var b = History();
        Stats(b, 0)["current_hp"] = 60;
        Stats(b, 1)["current_hp"] = 59;
        Stats(b, 0)["current_gold"] = 150;
        Stats(b, 1)["current_gold"] = 157;
        Stats(b, 1)["damage_taken"] = 21;
        Stats(b, 1)["hp_healed"] = 20;
        var room = b["map_point_history"]![0]![1]!["rooms"]![0]!;
        room["turns_taken"] = 5;
        room["monster_ids"]!.AsArray().Add("MONSTER.SUMMON");
        var belts = Records(b)["potion_belts"]!;
        belts[0]![2] = new JsonArray("POTION.ENERGY_POTION", null, null);
        belts[4]![2] = new JsonArray(null, "POTION.LIQUID_BRONZE", "POTION.ENERGY_POTION");
        Assert.True(Match(a, b));
        Records(b)["combat_hp_loss"]![0]!["potion_uses"]!.AsArray().Add("POTION.ENERGY_POTION");
        Assert.False(Match(a, b));
        Records(b)["combat_hp_loss"]![0]!["potion_uses"]!.AsArray().Clear();
        Stats(b, 1)["current_hp"] = 58;
        Assert.False(Match(a, b));
        Stats(b, 1)["current_hp"] = 59;
        belts[4]![2]![1] = "POTION.OTHER";
        Assert.False(Match(a, b));
        belts[4]![2]![1] = "POTION.LIQUID_BRONZE";
        belts[4]![2]!.AsArray().Add(null);
        Assert.False(Match(a, b));
    }

    [Fact]
    public void CombatPotionGrantCoversOnePickedChoiceOnly()
    {
        var run = History();
        // Alchemize granted the same potion as the normal reward.
        var grant = Offer(run, 1, "MegaCrit.Sts2.Core.Rewards.PotionReward.OnSelect").DeepClone();
        grant["kind"] = "grant";
        grant["source"] = "CARD.ALCHEMIZE";
        grant["items"]![0]!["in_combat"] = true;
        grant["actions"]![0]!["order"] = 1;
        Records(run)["offers"]!.AsArray().Add(grant);
        var choices = Stats(run, 1)["potion_choices"]!.AsArray();
        choices.Add(choices[0]!.DeepClone());
        Assert.True(Match(run, run));
        choices.Add(choices[0]!.DeepClone());
        Assert.False(Match(run, run));
        choices.RemoveAt(2);
        grant["actions"]![0]!["result"] = "failed";
        Assert.False(Match(run, run));
        choices[1]!["was_picked"] = false;
        Assert.False(Match(run, run));
    }

    [Fact]
    public void FakeMerchantStockCoversPurchasesLootAndSkippedLootAcrossSubrooms()
    {
        var run = History();
        var records = Records(run);
        var rooms = run["map_point_history"]![0]![1]!["rooms"]!.AsArray();
        rooms.Insert(0, new JsonObject { ["room_type"] = "event", ["model_id"] = "EVENT.FAKE_MERCHANT" });
        foreach (var offer in records["offers"]!.AsArray().Where(o => (int?)o!["at"]![0] == 0 && (int?)o["at"]![1] == 1))
            offer!["at"]![2] = 1;
        records["combat_hp_loss"]![0]!["at"]![2] = 1;
        var stock = JsonNode.Parse("""
            {"kind":"fake_merchant","source":"EVENT.FAKE_MERCHANT","at":[0,1,0],"state":"closed","address":"[\"observed\",0]",
             "items":[{"type":"relic","value":{"id":"RELIC.FAKE_ANCHOR"}},
                      {"type":"relic","value":{"id":"RELIC.FAKE_MANGO"}},
                      {"type":"relic","value":{"id":"RELIC.FAKE_BLOOD_VIAL"}}],
             "actions":[{"order":1,"items":[0],"result":"bought","paid":50},{"order":5,"items":[1],"result":"combat_reward"}]}
            """)!;
        records["offers"]!.AsArray().Add(stock);
        var choices = new JsonArray();
        Stats(run, 1)["relic_choices"] = choices;
        foreach (var item in stock["items"]!.AsArray())
            choices.Add(new JsonObject { ["choice"] = (string?)item!["value"]!["id"], ["was_picked"] = choices.Count < 2 });
        Assert.True(Match(run, run));
        var other = run.DeepClone().AsObject();
        Offer(other, 1, "EVENT.FAKE_MERCHANT")["actions"]![0]!["paid"] = 40;
        Assert.False(Match(run, other));
        choices[2]!["was_picked"] = true;
        Assert.False(Match(run, run));
    }

    [Fact]
    public void OnlyAnAdditionalUnchosenCandyCardIsExempt()
    {
        var a = History();
        var b = History();
        var offer = Offer(b, 1, "CardReward.OnSelect");
        var items = offer["items"]!.AsArray();
        var card = new JsonObject { ["id"] = "CARD.INFLAME" };
        var extra = new JsonObject { ["type"] = "card", ["value"] = card };
        items.Add(extra);
        Stats(b, 1)["card_choices"]!.AsArray().Add(new JsonObject { ["card"] = card.DeepClone(), ["was_picked"] = false });
        Assert.False(Match(a, b));
        extra["entry"] = "[\"card identity\",\"Power\",\"IRONCLAD_CARD_POOL\",\"Uncommon\",0]";
        Assert.True(Match(a, b));
        Assert.True(Match(b, a));
        extra.Remove("entry");
        extra["lasting_candy"] = "yes";
        var invalid = RoomComparison.FromHistory(b, Records(b), 0);
        Assert.Equal(VisitAgreement.InsufficientEvidence, invalid.Compare(1, invalid, 1));
        extra["lasting_candy"] = true;
        // A later reward can independently offer and skip the same Power.
        foreach (var run in new[] { a, b })
        {
            var other = Offer(run, 1, "CardReward.OnSelect").DeepClone();
            other["source"] = "RELIC.PRAYER_WHEEL";
            other["items"] = new JsonArray();
            foreach (var id in new[] { "CARD.BASH", "CARD.INFLAME" })
            {
                var value = new JsonObject { ["id"] = id };
                other["items"]!.AsArray().Add(new JsonObject { ["type"] = "card", ["value"] = value });
                Stats(run, 1)["card_choices"]!.AsArray().Add(new JsonObject { ["card"] = value.DeepClone(), ["was_picked"] = false });
            }
            other["actions"] = new JsonArray();
            Records(run)["offers"]!.AsArray().Add(other);
        }
        Assert.True(Match(a, b));
        offer["actions"]![0]!["items"]![0] = 3;
        Assert.False(Match(a, b));
        offer["actions"]![0]!["items"]![0] = 2;
        items[0]!["value"]!["id"] = "CARD.DIFFERENT_UNPICKED";
        Assert.False(Match(a, b));
        items[0]!["value"]!["id"] = "CARD.TREMBLE";
        var reroll = offer.DeepClone();
        reroll["state"] = "rerolled";
        Records(b)["offers"]!.AsArray().Add(reroll);
        Assert.False(Match(a, b));
    }

    [Fact]
    public void CourierPurchasesDoNotDependOnShelfPosition()
    {
        var a = History();
        var shop = Offer(a, 4, "MerchantInventory.Setup");
        var offers = Records(a)["offers"]!.AsArray();
        var replacement = shop.DeepClone();
        replacement["source"] = "MerchantEntry.RestockAfterPurchase";
        replacement["parent"] = new JsonObject { ["offer"] = offers.IndexOf(shop), ["item"] = 5 };
        replacement["items"] = new JsonArray(shop["items"]![0]!.DeepClone());
        replacement["actions"] = new JsonArray(new JsonObject { ["order"] = 9, ["items"] = new JsonArray(0), ["result"] = "bought", ["paid"] = 40 });
        offers.Add(replacement);
        var b = a.DeepClone().AsObject();
        var other = Offer(b, 4, "MerchantInventory.Setup");
        other["items"]![1] = other["items"]![5]!.DeepClone();
        other["actions"]![0]!["items"]![0] = 1;
        Records(b)["offers"]!.AsArray().Last()!["parent"]!["item"] = 1;
        Assert.True(Match(a, b, 4));
        Records(b)["offers"]!.AsArray().Last()!["actions"]![0]!["paid"] = 41;
        Assert.False(Match(a, b, 4));
    }

    [Fact]
    public void ShopMatchesOrdinalAndActualTransactionsOnly()
    {
        var a = History();
        var b = History();
        var shop = Offer(b, 4, "MerchantInventory.Setup");
        shop["items"]![0]!["value"]!["id"] = "CARD.DIFFERENT";
        shop["items"]![0]!["initial_price"] = 999;
        Stats(b, 4)["card_choices"]![0]!["card"]!["id"] = "CARD.DIFFERENT";
        Assert.True(Match(a, b, 4));
        shop["actions"]![0]!["paid"] = 82;
        Assert.False(Match(a, b, 4));
        var rooms = RoomComparison.FromHistory(b, Records(b), 0);
        shop["items"]![0]!["initial_price"] = "unknown";
        Assert.Equal(VisitAgreement.Match, rooms.Compare(4, rooms, 4));
        shop["items"]![0]!["initial_price"] = 999;
        shop["actions"]![0]!["paid"] = "unknown";
        Assert.Equal(VisitAgreement.InsufficientEvidence, rooms.Compare(4, rooms, 4));
        shop["actions"]![0]!["paid"] = 83;
        shop["address"] = "[";
        Assert.Equal(VisitAgreement.InsufficientEvidence, rooms.Compare(4, rooms, 4));
        shop["address"] = "[\"shop\",2]";
        Assert.False(Match(a, b, 4));
        shop["address"] = "[\"shop\",0]";
        Stats(b, 4)["cards_removed"] = new JsonArray(new JsonObject { ["id"] = "CARD.STRIKE" });
        Assert.False(Match(a, b, 4));
    }

    [Fact]
    public void CampfireTargetsEventOptionsAndStartingEnemiesMatter()
    {
        var a = History();
        var b = History();
        Assert.True(Match(a, b, 5));
        Stats(b, 5)["upgraded_cards"]![0] = "CARD.BASH";
        Assert.False(Match(a, b, 5));
        Assert.True(Match(a, b, 3));
        Records(b)["event_menus"]![0]!["options"]![0] = "DIFFERENT";
        Assert.False(Match(a, b, 3));
        b["map_point_history"]![0]![1]!["rooms"]![0]!["monster_ids"]![0] = "MONSTER.OTHER";
        Assert.False(Match(a, b));
    }

    [Fact]
    public void RepeatedRoomEntryDoesNotChangeThePriorRoomsExit()
    {
        var a = History();
        var b = History();
        Records(b)["potion_belts"]!.AsArray().Insert(5, new JsonArray(3, "entry", new JsonArray(null, null)));
        var source = b.ToJsonString();
        var left = RoomComparison.FromHistory(a, Records(a), 0);
        var right = RoomComparison.FromHistory(b, Records(b), 0);
        Assert.Equal(VisitAgreement.Different, left.Compare(2, right, 2));
        Assert.Equal(VisitAgreement.Match, left.Compare(1, right, 1));
        Assert.Equal(source, b.ToJsonString());
    }

    [Fact]
    public void MalformedEvidenceCannotEstablishAgreementOrDisagreement()
    {
        var run = History();
        var damaged = History();
        var offer = Offer(damaged, 1, "CardReward.OnSelect");
        var bad = RoomComparison.FromHistory(damaged, Records(damaged), 0);
        var good = RoomComparison.FromHistory(run, Records(run), 0);
        // Potion acquisition metadata is not evidence about a card picker.
        offer["items"]![0]!["in_combat"] = 1;
        Assert.Equal(VisitAgreement.Match, good.Compare(1, bad, 1));
        offer["alternatives"] = new JsonArray(1);
        ComparisonState.ValidateRecords(Records(damaged));
        Assert.Equal(VisitAgreement.InsufficientEvidence, bad.Compare(1, bad, 1));
        Assert.Equal(VisitAgreement.InsufficientEvidence, good.Compare(1, bad, 1));
        Assert.Equal(VisitAgreement.Match, good.Compare(2, bad, 2));
    }

    [Fact]
    public void MissingEvidenceNeverEstablishesAMatch()
    {
        var a = History();
        Records(a)["potion_belts"]!.AsArray().RemoveAt(4); // No next entry, but victory belt is present.
        Assert.False(Match(a, a));
        a = History();
        Records(a)["combat_hp_loss"]![0]!.AsObject().Remove("potion_uses");
        Assert.False(Match(a, a));
        a = History();
        Records(a)["complete"] = false;
        Assert.False(Match(a, a, 4));
        a = History();
        Records(a)["offers"]!.AsArray().Remove(Offer(a, 1, "CardReward.OnSelect"));
        Assert.False(Match(a, a));
    }

    [Fact]
    public void FirstRoomAfterActTransitionUsesPriorActStatsAndAbsoluteFloorBelts()
    {
        JsonObject ActTwoRun(int priorHp, int ancientHp, string? exitPotion)
        {
            var potionJson = exitPotion == null ? "null" : $"\"{exitPotion}\"";
            return JsonNode.Parse($$$"""
            {
              "ascension": 10,
              "map_point_history": [
                [
                  {"map_point_type":"ancient","rooms":[{"room_type":"event","model_id":"EVENT.NEOW"}],
                   "player_stats":[{"player_id":1,"current_hp":70,"max_hp":80,"current_gold":99}]},
                  {"map_point_type":"boss","rooms":[{"room_type":"boss","model_id":"ENCOUNTER.BOSS"}],
                   "player_stats":[{"player_id":1,"current_hp":{{{priorHp}}},"max_hp":80,"current_gold":150}]}
                ],
                [
                  {"map_point_type":"ancient","rooms":[{"room_type":"event","model_id":"EVENT.OROBAS"}],
                   "player_stats":[{"player_id":1,"current_hp":{{{ancientHp}}},"max_hp":80,"current_gold":150}]},
                  {"map_point_type":"monster","rooms":[{"room_type":"monster","model_id":"ENCOUNTER.BUG"}],
                   "player_stats":[{"player_id":1,"current_hp":{{{ancientHp}}},"max_hp":80,"current_gold":165}]}
                ]
              ],
              "seedline_comparison": {
                "schema_version": 1,
                "complete": true,
                "environments": [{"reload":0,"from":0,"game_build":"v1.0.0/test","seedline_version":"0.2.6","mods":[]}],
                "map_coords": [[[0,0],[0,1]],[[0,0],[0,1]]],
                "potion_belts": [
                  [1,"entry",[null,null]],
                  [3,"entry",[null,null]],
                  [4,"entry",[{{{potionJson}}},null]]
                ],
                "offers": [
                  {"kind":"ancient","source":"EVENT.OROBAS","at":[1,0,0],"state":"closed","address":"[\"ancient\",1]",
                   "items":[{"type":"option","value":{"option_id":"OROBAS.A"}}],
                   "actions":[{"order":0,"items":[0],"result":"success"}]}
                ]
              }
            }
            """)!.AsObject();
        }

        var a = ActTwoRun(priorHp: 50, ancientHp: 60, exitPotion: null);
        var b = ActTwoRun(priorHp: 40, ancientHp: 50, exitPotion: null);
        var actPointsA = a["map_point_history"]![1]!.AsArray();
        var priorA = a["map_point_history"]![0]![1];
        var scopedA = new RoomComparison(act: 1, ascension: 10, firstFloor: 3, priorA, actPointsA, Records(a));
        var historyB = RoomComparison.FromHistory(b, Records(b), 1);
        // Same +10 HP delta across different Act 1 exit baselines matches.
        Assert.Equal(VisitAgreement.Match, scopedA.Compare(0, historyB, 0));

        // Changing Act 1's final HP changes Act 2 floor 0's net delta and breaks the match.
        var differentDelta = ActTwoRun(priorHp: 45, ancientHp: 50, exitPotion: null);
        Assert.Equal(VisitAgreement.Different, scopedA.Compare(0, RoomComparison.FromHistory(differentDelta, Records(differentDelta), 1), 0));

        // Changing floor 4's entry belt (Act 2 floor 0's exit boundary) breaks the match.
        var differentBelt = ActTwoRun(priorHp: 40, ancientHp: 50, exitPotion: "POTION.FIRE_POTION");
        Assert.Equal(VisitAgreement.Different, scopedA.Compare(0, RoomComparison.FromHistory(differentBelt, Records(differentBelt), 1), 0));

        Assert.Equal(VisitAgreement.InsufficientEvidence, scopedA.Compare(9, historyB, 9));
    }
}
