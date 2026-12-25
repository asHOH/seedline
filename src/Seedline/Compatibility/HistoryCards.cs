using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

internal static class HistoryCards
{
    private static Type? generated;
    private static Func<RunHistory?, string?, IDisposable?>? bind;

    internal static void Register(Type cardType, Func<CardModel, string?> snapshot, Func<RunHistory?, string?, IDisposable?> enter)
    {
        generated = cardType;
        bind = enter;
        InventoryProjection.CaptureCard = item =>
        {
            if ((string?)item["id"] is not { } id || !id.StartsWith("CARD.", StringComparison.Ordinal)) return;
            if (ModelDb.GetByIdOrNull<CardModel>(ModelId.Deserialize(id)) is { } card && NeedsBinding(card) &&
                snapshot(card) is { } definition) item["definition"] = definition;
        };
    }

    internal static bool NeedsBinding(CardModel card) => generated?.IsInstanceOfType(card) == true;

    internal static IDisposable? Enter(RunHistory? history, JsonNode? item = null) =>
        bind?.Invoke(history, item?["definition"]?.GetValueKind() == JsonValueKind.String ? (string?)item["definition"] : null);

    internal static CardModel Read(JsonNode value, RunHistory? history = null, Floor? floor = null)
    {
        var saved = value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
        var definition = value["definition"] == null && floor is { } at ? Find(at.Run, at.Number, saved.Id) : value;
        using var scope = Enter(history, definition);
        return CardModel.FromSerializable(saved);
    }

    // Native room actions and lost inventory copies have no attached definition. Match the
    // slot on that floor, keeping the native instance's upgrades, enchantments and properties.
    private static readonly ConditionalWeakTable<RoomRun, Dictionary<(int, string), JsonObject>> floors = new();

    internal static JsonObject? Find(RoomRun run, int floor, ModelId? id) =>
        bind == null || id == null ? null : floors.GetValue(run, Index).GetValueOrDefault((floor, id.ToString()));

    private static Dictionary<(int, string), JsonObject> Index(RoomRun run)
    {
        var result = new Dictionary<(int, string), JsonObject>();
        void Add(int floor, JsonNode? value)
        {
            if (value is JsonObject card && card["definition"]?.GetValueKind() == JsonValueKind.String &&
                card["id"] is JsonValue key && key.TryGetValue<string>(out var id))
                result[(floor, id)] = card;
        }
        foreach (var row in CheckpointInventories.ReadHistory(run.Records))
            foreach (var card in row.Deck) Add(row.Floor, card);
        foreach (var offer in run.Records?["offers"] as JsonArray ?? [])
        {
            if (offer?["at"] is not JsonArray { Count: 3 } at || offer["items"] is not JsonArray items) continue;
            var floor = run.MapPointHistory.Take((int)at[0]!).Sum(a => a.Count) + (int)at[1]! + 1;
            foreach (var item in items)
            {
                Add(floor, item?["original"]);
                Add(floor, item?["value"]);
            }
        }
        return result;
    }

    internal readonly record struct Floor(RoomRun Run, int Number)
    {
        internal CardModel Read(SerializableCard saved)
        {
            using var scope = Enter(null, Find(Run, Number, saved.Id));
            return CardModel.FromSerializable(saved);
        }

        internal CardModel Changed(ModelId id, bool upgrade, int downgrades = 0)
        {
            var entry = id.Entry == "DINGY_DAGGER" ? CheckpointInventories.Entries(Run.Records).GetValueOrDefault(Number) : null;
            return Read(new SerializableCard
            {
                Id = id,
                CurrentUpgradeLevel = RunComparisonInventory.ChangedLevel(id.ToString(), upgrade, entry, downgrades)
            });
        }
    }
}
