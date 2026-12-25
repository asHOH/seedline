using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class CheckpointInventoryTests
{
    private static JsonObject Item(string id, int count) => new()
    {
        ["id"] = id,
        ["floor_added_to_deck"] = 1,
        ["props"] = new JsonObject { ["ints"] = new JsonArray(new JsonObject { ["name"] = "Progress", ["value"] = count }) }
    };

    private static JsonObject Card(int progress = 0) => Item("CARD.GENETIC_ALGORITHM", progress);
    private static JsonObject Relic(int counter) => Item("RELIC.PEN_NIB", counter);

    [Fact]
    public void StoredCardProjectionRemovesOnlyOccurrenceMetadata()
    {
        var saved = JsonNode.Parse("""
            {"id":"RELIC.ARCHAIC_TOOTH","props":{"cards":[{"name":"StarterCard","value":{
              "id":"CARD.GENETIC_ALGORITHM","floor_added_to_deck":3,"current_upgrade_level":1,
              "enchantment":{"id":"ENCHANTMENT.CLONE","amount":2},
              "props":{"ints":[{"name":"IncreasedBlock","value":7}],
                       "strings":[{"name":"SeedlineOccurrence","value":"address"},{"name":"Custom","value":"kept"}]}}}]}}
            """)!.AsObject();
        var expected = JsonNode.Parse("""
            {"id":"RELIC.ARCHAIC_TOOTH","props":{"cards":[{"name":"StarterCard","value":{
              "id":"CARD.GENETIC_ALGORITHM","floor_added_to_deck":3,"current_upgrade_level":1,
              "enchantment":{"id":"ENCHANTMENT.CLONE","amount":2},
              "props":{"ints":[{"name":"IncreasedBlock","value":7}],"strings":[{"name":"Custom","value":"kept"}]}}}]}}
            """);
        var projected = InventoryProjection.Clean(saved.DeepClone().AsObject());
        Assert.True(JsonNode.DeepEquals(expected, projected));
        Assert.Contains("SeedlineOccurrence", saved.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void CheckpointReaderPreservesCopiesPropertiesOrderAndBranch()
    {
        var live = new ComparisonState();
        var first = live.Copy();
        live.RecordInventory(3, "victory", [Card(), Card(), Card(4)], [Relic(8)], first);
        var json = first.ToJson();
        using var document = JsonDocument.Parse(json.ToJsonString());
        var resumed = ComparisonState.Read(document.RootElement);
        live.RecordInventory(4, "entry", [], [], live.Copy());
        resumed.RecordInventory(4, "entry", [Card(), Card(), Card(4)], [Relic(9)], resumed.Copy());
        resumed.RecordInventory(4, "victory", [Card(4), Card(1)], [Relic(9)], resumed.Copy());
        resumed.RecordInventory(5, "entry", [Card(4), Card(1)], [Relic(9)], resumed.Copy());

        var history = resumed.ToHistory(Guid.NewGuid(), 1);
        var rows = CheckpointInventories.ReadHistory(history);
        Assert.Equal(new[] { (3, "victory"), (4, "entry"), (4, "victory"), (5, "entry") }, rows.Select(r => (r.Floor, r.Kind)));
        Assert.Equal(3, rows[0].Deck.Length);
        Assert.True(JsonNode.DeepEquals(rows[0].Deck[0], rows[0].Deck[1]));
        Assert.False(JsonNode.DeepEquals(rows[0].Deck[0], rows[0].Deck[2]));
        Assert.True(JsonNode.DeepEquals(Card(4), rows[2].Deck[0]));
        Assert.True(JsonNode.DeepEquals(Card(1), rows[2].Deck[1]));
        Assert.True(JsonNode.DeepEquals(Relic(9), rows[1].Relics.Single()));
        Assert.Equal("""[4,"entry",null,[0,1,3]]""", history["inventories"]!["rows"]![1]!.ToJsonString());
        Assert.Equal("""[5,"entry"]""", history["inventories"]!["rows"]![3]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(json, first.ToJson()));
        Assert.Empty(CheckpointInventories.ReadHistory(live.ToJson())[^1].Deck);
        Assert.Empty(CheckpointInventories.ReadHistory(new JsonObject()));
    }

    [Fact]
    public void MalformedModelStateOnlyDisablesHistoryInventory()
    {
        var state = new ComparisonState();
        var relic = Relic(1);
        relic["props"]!["bools"] = JsonNode.Parse("""[{"name":"IsMelted","value":1}]""");
        state.RecordInventory(1, "entry", [Card()], [relic], state.Copy());
        var data = state.ToJson();
        using var doc = JsonDocument.Parse(data.ToJsonString());
        Assert.True(JsonNode.DeepEquals(data, ComparisonState.Read(doc.RootElement).ToJson()));
        Assert.Empty(CheckpointInventories.ReadHistory(data));
    }

    [Fact]
    public void EmptyBaselineAndSeparatedChangesUseOneEdit()
    {
        var live = new ComparisonState();
        live.RecordInventory(1, "entry", [], [], live.Copy());
        JsonObject[] Deck(int ends) => [Card(ends), .. Enumerable.Range(0, 200).Select(_ => Card()), Card(ends)];
        live.RecordInventory(1, "ancient", Deck(1), [], live.Copy());
        live.RecordInventory(2, "entry", Deck(2), [], live.Copy());
        var json = live.ToJson();
        Assert.Equal("""[1,"entry",[0,0],[0,0]]""", json["inventories"]!["rows"]![0]!.ToJsonString());
        Assert.Equal(3, json["inventories"]!["states"]!.AsArray().Count);
        Assert.Equal(204, json["inventories"]!["rows"]![2]![2]!.AsArray().Count);
        var decoded = CheckpointInventories.ReadHistory(json)[^1].Deck;
        Assert.True(decoded.Zip(Deck(2)).All(p => JsonNode.DeepEquals(p.First, p.Second)));
        Assert.Equal(202, decoded.Length);
    }

    [Theory]
    [InlineData("""[1,"victory"]""")]
    [InlineData("""[1,"entry",[0,1],[0,0]]""")]
    [InlineData("""[1,"entry",[1,0],[0,0]]""")]
    [InlineData("""[1,"entry",[0,0,1],[0,0]]""")]
    [InlineData("""[1,"entry",[0,0],[0,0,0]]""")]
    [InlineData("""[1,"entry",[0,0,-1],[0,0]]""")]
    public void InvalidEditRejectsCheckpointButOnlyHidesInventoryInHistory(string row)
    {
        var data = new ComparisonState().ToJson();
        data["inventories"] = new JsonObject { ["states"] = new JsonArray(Card()), ["rows"] = new JsonArray(JsonNode.Parse(row)) };
        Assert.Empty(CheckpointInventories.ReadHistory(data));
        using var doc = JsonDocument.Parse(data.ToJsonString());
        Assert.Throws<InvalidDataException>(() => ComparisonState.Read(doc.RootElement));
    }
}
