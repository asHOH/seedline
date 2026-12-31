using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline;

internal sealed class HistoryPreviews(SavedRun run)
{
    private Player? owner;
    private SerializableCard[]? finalDeck;
    private SerializableRelic[]? finalRelics;
    // Checkpoints share state nodes across floors. Cache by that state, not by the displayed floor.
    private readonly Dictionary<JsonNode, CardModel> cardModels = new();
    private readonly Dictionary<(JsonNode State, int Occurrence), RelicModel> relicModels = [];

    internal Player Owner => owner ??= CreateOwner(run.History.Players[0].Character);

    // NCard discovers cards owned by the local player, even on the run-end screen.
    // Display models need a character for their text, but must never count as local.
    internal static Player CreateOwner(ModelId character) =>
        CreateOwner(character, LocalContext.NetId == 0 ? 1UL : 0UL);

    internal static Player CreateOwner(ModelId character, ulong playerId) =>
        Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(character), UnlockState.all, playerId);

    internal CardModel Card(RunComparisonInventory.Copy copy)
    {
        if (cardModels.TryGetValue(copy.Value, out var model)) return model;
        var saved = copy.FinalIndex is int i ? (finalDeck ??= run.History.Players[0].Deck.ToArray())[i]
            : copy.Value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
        var state = copy.Lost is int floor ? HistoryCards.Find(run.Room, floor, saved.Id) : copy.Value;
        using (HistoryCards.Enter(run.History, state))
            model = CardModel.FromSerializable(saved);
        model.Owner = Owner;
        return cardModels[copy.Value] = model;
    }

    internal RelicModel Relic(RunComparisonInventory.Copy copy, int occurrence)
    {
        var key = (copy.Value, occurrence);
        if (relicModels.TryGetValue(key, out var model)) return model;
        var saved = copy.FinalIndex is int i ? (finalRelics ??= run.History.Players[0].Relics.ToArray())[i]
            : copy.Value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!;
        model = RelicModel.FromSerializable(saved);
        model.Owner = Owner;
        // Lost relics are reconstructed separately at each checkpoint, not shared state-table entries.
        if (copy.Lost == null) relicModels[key] = model;
        return model;
    }
}
