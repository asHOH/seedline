using System.Text.Json;
using System.Text.Json.Nodes;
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

    internal bool IsSharedCopyOf(SavedRun other)
    {
        if (History.StartTime != other.History.StartTime ||
            HistoryId.Source == HistorySource.Personal && other.HistoryId.Source == HistorySource.Personal) return false;

        // The same ending can be exported with different subsets of its checkpoints.
        if (Records?["history_revision"] != null) return FloorReplay.MatchesParent(other, Records);

        // Older runs have no revision. The run ID alone can cover different endings.
        var type = JsonSerializationUtility.GetTypeInfo<RunHistory>();
        return JsonNode.DeepEquals(JsonSerializer.SerializeToNode(History, type), JsonSerializer.SerializeToNode(other.History, type));
    }

    private static bool SupportsMode(GameMode mode) => mode is GameMode.Standard or GameMode.Dread;
    internal static bool Supports(RunHistory history) => history.Players.Count == 1 && SupportsMode(history.GameMode) &&
        RunHistoryLabels.IsSeedline(history) && history.Modifiers?.All(m => m != null) == true;

    // A floor-one ending can still qualify for Play again.
    internal static bool CanInspect(RunHistory history) =>
        Supports(history) && RunBundle.Limit(history)?.HistoryOnly != true && FloorCount(history) != 1;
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
}
