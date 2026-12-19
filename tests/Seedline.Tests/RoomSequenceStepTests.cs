using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public class RoomSequenceStepTests
{
    [Fact]
    public void EffectsMatchWithinFloorTypeAndActionWithoutCountingAcquisitions()
    {
        var records = JsonNode.Parse("""
            {"sequence_steps":[
              [4,"[\"potion effect\",\"ATTACK_POTION\"]",0,1,"use","advanced"],
              [5,"[\"potion effect\",\"ATTACK_POTION\"]",1,1,"use","exempt"],
              [5,"[\"potion effect\",\"ATTACK_POTION\"]",1,2,"discard-or-trade","advanced"],
              [5,"[\"potion effect\",\"ATTACK_POTION\"]",2,3,"use","advanced"]]}
            """)!.AsObject();
        var steps = RoomSequenceStep.AtFloor(records, 5);
        var uses = RoomSequenceStep.PotionActions(steps, ["ATTACK_POTION", "POWER_POTION", "ATTACK_POTION"], "use");
        Assert.Equal("exempt", uses[0]!.Detail);
        Assert.Equal(1, uses[0]!.Before);
        Assert.Equal(1, uses[0]!.After);
        Assert.Null(uses[1]);
        Assert.Equal(2, uses[2]!.Before);
        Assert.Equal(3, uses[2]!.After);
        Assert.Null(RoomSequenceStep.PotionActions(steps, ["ATTACK_POTION"], "use")[0]);
        Assert.Empty(RoomSequenceStep.AtFloor(null, 5));
    }

    [Fact]
    public void DishesKeepTheirDrawPositionsAcrossRejectionsAndFixedMenus()
    {
        static JsonObject Dish(string name) => new() { ["options"] = new JsonArray("ENDLESS_CONVEYOR.pages.ALL.options." + name) };
        var key = RandomAddress.For("dish selection").Key;
        RoomSequenceStep[] steps = [new(key, 3, 4, "accept", "CAVIAR"), new(key, 4, 5, "reject", "CLAM_ROLL"),
            new(key, 5, 6, "accept", "FRIED_EEL"), new(key, 6, 7, "accept", "CAVIAR")];
        var first = Dish("CAVIAR");
        var second = Dish("FRIED_EEL");
        var positions = RoomSequenceStep.DishPositions(steps, [first, Dish("SEAPUNK_SALAD"), second, Dish("LOCKED")]);
        Assert.Equal(2, positions.Count);
        Assert.Equal(3, positions[first]);
        Assert.Equal(5, positions[second]);
        Assert.Empty(RoomSequenceStep.DishPositions(steps, [first, Dish("JELLY_LIVER")]));
        Assert.Empty(RoomSequenceStep.DishPositions([], [first]));
    }

    [Theory]
    [InlineData("skip")]
    [InlineData("blocked")]
    public void OnlyUniqueUnclaimedRewardsCanShowAnEffect(string action)
    {
        var offer = JsonNode.Parse("""
            {"kind":"reward","state":"closed","items":[{"type":"potion","value":{"id":"POTION.ATTACK_POTION"}}],"actions":[]}
            """)!.AsObject();
        var step = new RoomSequenceStep("""["potion effect","ATTACK_POTION"]""", 3, 4, action, "advanced");
        var other = offer.DeepClone().AsObject();
        Assert.Null(RoomSequenceStep.UnclaimedPotion([step], [offer, other], offer));
        other["actions"] = JsonNode.Parse("""[{"order":1,"items":[0],"result":"success"}]""");
        Assert.Equal(step, RoomSequenceStep.UnclaimedPotion([step], [offer, other], offer));
        Assert.Null(RoomSequenceStep.UnclaimedPotion([step], [offer, other], other));
        Assert.Null(RoomSequenceStep.UnclaimedPotion([step, step], [offer], offer));
    }
}
