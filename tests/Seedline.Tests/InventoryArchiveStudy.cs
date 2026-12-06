using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class InventoryArchiveStudy(ITestOutputHelper output)
{
    // Optional local measurement. Ordinary tests do not need the archived game files.
    [Fact(Explicit = true)]
    public void MeasureArchivedInventories()
    {
        var root = Environment.GetEnvironmentVariable("SEEDLINE_INVENTORY_ARCHIVE")
            ?? throw new InvalidOperationException("Set SEEDLINE_INVENTORY_ARCHIVE to the archived full-run directory.");
        var files = Directory.GetFiles(Path.Combine(root, "checkpoints"), "*.json").Order(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(files);
        var historyPath = Directory.GetFiles(root, "*.run", SearchOption.AllDirectories).Single();
        foreach (var variant in new[] { "recorded", "200 stable", "200 separated edits" })
        {
            var state = new ComparisonState();
            var expected = new List<(int Floor, string Kind, JsonObject[] Deck, JsonObject[] Relics)>();
            long largest = 0, addition = 0;
            foreach (var file in files)
            {
                var checkpoint = JsonNode.Parse(File.ReadAllBytes(file))!;
                var player = checkpoint["players"]![0]!;
                var cards = Project(player["deck"]!);
                if (variant != "recorded")
                {
                    var extra = Enumerable.Range(0, 200).Select(_ => new JsonObject { ["id"] = "CARD.STRIKE_IRONCLAD", ["floor_added_to_deck"] = 1 }).ToArray();
                    if (variant == "200 separated edits" && expected.Count % 2 != 0)
                    {
                        extra[0]["current_upgrade_level"] = 1;
                        extra[^1]["current_upgrade_level"] = 1;
                    }
                    cards = [.. extra, .. cards];
                }
                var relics = Project(player["relics"]!);
                var room = checkpoint["pre_finished_room"];
                var kind = room == null ? "entry" : (string?)room["room_type"] == "event" ? "ancient" : "victory";
                var floor = (checkpoint["map_point_history"]?.AsArray().Sum(a => a!.AsArray().Count) ?? 0) + (room == null ? 1 : 0);
                expected.Add((floor, kind, cards, relics));
                var snapshot = state.Copy();
                state.RecordInventory(floor, kind, cards, relics, snapshot);
                var saved = snapshot.ToJson();
                var bytes = FieldBytes(saved);
                var size = new FileInfo(file).Length + bytes;
                if (size > largest) (largest, addition) = (size, bytes);
            }

            var history = state.ToHistory(Guid.Empty, 0);
            var rows = CheckpointInventories.ReadHistory(history);
            Assert.Equal(expected.Count, rows.Length);
            foreach (var (row, original) in rows.Zip(expected))
            {
                Assert.Equal((original.Floor, original.Kind), (row.Floor, row.Kind));
                Assert.Equal(original.Deck, row.Deck, JsonNode.DeepEquals);
                Assert.Equal(original.Relics, row.Relics, JsonNode.DeepEquals);
            }
            output.WriteLine($"{variant}: {rows.Length} rows, history +{FieldBytes(history)} B (base {new FileInfo(historyPath).Length}), largest checkpoint +{addition} B.");
        }
    }

    private static JsonObject[] Project(JsonNode items) =>
        items.AsArray().Select(n => InventoryProjection.Clean(n!.DeepClone().AsObject())).ToArray();

    // A single additional property in a nonempty object, serialized with the history/checkpoint writer's default encoder.
    private static int FieldBytes(JsonObject comparison) =>
        Encoding.UTF8.GetByteCount(",\"inventories\":" + comparison["inventories"]!.ToJsonString());
}
