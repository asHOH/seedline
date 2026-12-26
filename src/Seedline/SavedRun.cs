using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

// Keep discovery cheap. Only inspected histories need their migrated items and route projected.
internal sealed class SavedRun(RunHistory history, HistoryFile? file = null)
{
    private JsonObject? json;
    private List<SerializableModifier>? settings;
    private RunComparisonData.Setup? setup;
    private RunComparisonInventory? inventory;
    private RoomRun? room;
    private HistoryPreviews? previews;
    private Dictionary<(string Relic, int Floor), int>? ancientActs;

    internal RunHistory History => history;
    internal HistoryId HistoryId { get; } = HistoryId.From(history.StartTime, file);
    internal JsonObject? Records { get; } = RunHistoryLabels.ComparisonRecords(history) is { } records &&
        RunComparisonData.KnownSchema(records) ? records : null;
    internal bool Defeated => !history.Win && !history.WasAbandoned;
    internal List<SerializableModifier> Settings => settings ??= RunModifiers.Settings(history.Modifiers);
    internal RunComparisonData.Setup Setup => setup ??= new(RunHistoryLabels.IsSeedline(history), history.Players.Count,
        history.Players[0].Character.ToString(), history.Seed, SupportsMode(history.GameMode), history.Ascension, RunComparisonData.BuildFromRecords(Records),
        JsonSerializer.SerializeToNode(Settings, JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray());

    internal JsonObject Json => json ??= DisplayHistory();
    internal HistoryView View => new(Json, Room.Records);
    internal RoomRun Room => room ??= RoomRun.FromHistory(history, RunComparisonOffer.WithEventPickup(Json, Records));
    internal RunComparisonInventory Inventory => inventory ??= new(View, HistoryId.File.Name);
    internal HistoryPreviews Previews => previews ??= new(this);
    internal CheckpointInventory? Entry(int? floor) => floor == null ? null : Inventory.Entry(floor.Value);
    internal RunComparisonPair.Side ComparisonSide() => RunComparisonPair.Side.History(Json, Room.Records);

    private static bool SupportsMode(GameMode mode) => mode is GameMode.Standard or GameMode.Dread;
    internal static bool Supports(RunHistory history) => history.Players.Count == 1 && SupportsMode(history.GameMode) &&
        RunHistoryLabels.IsSeedline(history) && history.Modifiers?.All(m => m != null) == true;

    // A floor-one ending can still qualify for Play again.
    internal static bool CanInspect(RunHistory history) => Supports(history) && FloorCount(history) != 1;
    internal static int FloorCount(RunHistory history) => history.MapPointHistory.Sum(act => act.Count);

    private JsonObject DisplayHistory()
    {
        static JsonNode Project<T>(T value) => JsonSerializer.SerializeToNode(value, JsonSerializationUtility.GetTypeInfo<T>())!;
        return new JsonObject
        {
            ["start_time"] = history.StartTime,
            ["ascension"] = history.Ascension,
            ["win"] = history.Win,
            ["was_abandoned"] = history.WasAbandoned,
            ["killed_by_encounter"] = history.KilledByEncounter?.ToString(),
            ["players"] = Project(history.Players),
            ["map_point_history"] = Project(history.MapPointHistory),
            ["modifiers"] = Setup.Modifiers
        };
    }

    internal int? AncientAct(string relic, int floor)
    {
        if (ancientActs == null)
        {
            var choices = new Dictionary<(string, int), int>();
            var visited = 0;
            for (int act = 0; act < history.MapPointHistory.Count; act++)
            {
                var points = history.MapPointHistory[act];
                for (int i = 0; act > 0 && i < points.Count; i++)
                    if (points[i].MapPointType == MapPointType.Ancient)
                    {
                        var native = points[i].GetEntry(history.Players[0].Id).AncientChoices;
                        foreach (var choice in native)
                            if (choice.WasChosen) choices.TryAdd((choice.TextKey, visited + i + 1), act);
                        // Native Ancient choices are saved only after the pickup effect finishes.
                        if (native.Count == 0)
                            foreach (var offer in RunComparisonOffer.AtPoint(Room.Records, act, i).Where(o => (string?)o["kind"] == "ancient"))
                                foreach (var (position, _) in RunComparisonOffer.AcquiredItems(offer))
                                    if ((string?)offer["items"]![position]!["value"]?["relic"]?["id"] is { } id)
                                        choices.TryAdd((id.Split('.').Last(), visited + i + 1), act);
                    }
                visited += points.Count;
            }
            ancientActs = choices;
        }
        return ancientActs.TryGetValue((relic, floor), out var found) ? found : null;
    }
}
