using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Exceptions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

// Different endings can share both a run ID and a history filename.
internal readonly record struct FloorReference(Guid Run, Guid Revision, Guid Id, ReplayPoint Point = ReplayPoint.Entry)
{
    internal static FloorReference? Find(JsonObject? records, int floor, ReplayPoint point = ReplayPoint.Entry)
    {
        if (!RunComparisonData.KnownSchema(records) ||
            records!["run_id"] is not JsonValue run || !run.TryGetValue<string>(out var runText) ||
            !Guid.TryParse(runText, out var runId) || runId == Guid.Empty ||
            records["history_revision"] is not JsonValue revision || !revision.TryGetValue<string>(out var revisionText) ||
            !Guid.TryParse(revisionText, out var revisionId) || revisionId == Guid.Empty) return null;
        foreach (var entry in ComparisonState.FloorEntries(records, point))
            if (entry.Floor == floor) return new(runId, revisionId, entry.Id, point);
        return null;
    }
}

internal static class FloorReplay
{
    // Profile zero was relative to the fork's owner when it was saved. HistoryLibrary
    // interprets it relative to whoever is looking at the fork now.
    internal static SavedRun? Parent(JsonNode link, int owner)
    {
        try
        {
            if (link["history"]?.Deserialize<HistoryId>() is not { Source: HistorySource.Personal } id) return null;
            var file = id.File.Rebase(owner, SaveManager.Instance.CurrentProfileId);
            var parent = HistoryLibrary.Current.LoadInspectable(file, id.StartTime);
            return parent != null && MatchesParent(parent, link) ? parent : null;
        }
        catch (Exception error)
        {
            MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: could not load replay parent: {error.Message}");
            return null;
        }
    }

    internal static bool MatchesParent(SavedRun parent, JsonNode link) =>
        parent.Records?["run_id"] is { } run && JsonNode.DeepEquals(run, link["run_id"]) &&
        parent.Records["history_revision"] is { } revision && JsonNode.DeepEquals(revision, link["history_revision"]);

    internal static (SerializableRun Save, Guid Revision) Resolve(SavedRun selected, int floor, ReplayPoint point = ReplayPoint.Entry)
    {
        var saves = SaveManager.Instance;
        var file = selected.HistoryId.File;
        var profile = file.Profile == 0 ? saves.CurrentProfileId : file.Profile;
        if (file.Source != HistorySource.Personal || !ProfileSlots.ForHistory.Numbers.Contains(profile) ||
            FloorReference.Find(selected.Records, floor, point) is not { } reference ||
            ProfileReadStore.For(saves) is not { } store)
            throw new InvalidDataException("No local entry for this visit.");

        // The active history reader can write a repair copy. Even a failed launch must be read-only.
        var histories = new RunHistorySaveManager(profile, store, store.Migrations);
        // LoadHistory can fall back to a backup even after the primary disappears.
        // Only aliases need an exact match against the profile's own listing.
        var present = selected.HistoryId.Alias == null
            ? store.FileExists(Path.Combine(RunHistorySaveManager.GetHistoryPath(profile), file.Name))
            : histories.LoadAllRunHistoryNames().Contains(file.Name, StringComparer.Ordinal);
        if (!present ||
            histories.LoadHistory(file.Name) is not { Success: true, SaveData: { } history } ||
            history.StartTime != selected.HistoryId.StartTime || !SavedRun.CanInspect(history) ||
            !HistoryReplay.CanReplay(history) || FloorReference.Find(RunHistoryLabels.ComparisonRecords(history), floor, point) != reference)
            throw new InvalidDataException("The selected floor history is unavailable or changed.");

        var bytes = FloorArchive.Open(reference.Run).Read(reference.Id)
            ?? throw new InvalidDataException("The archived floor entry is unavailable.");
        return (Decode(new(history, file), floor, reference, bytes), reference.Revision);
    }

    internal static bool CanLeave(RunState run)
    {
        try
        {
            // Travel animates before RunManager begins changing rooms.
            return RunManager.Instance is { ShouldSave: true, HasRunEnded: false, IsChangingRooms: false } &&
                NMapScreen.Instance?.IsTraveling != true && SaveManager.Instance.CurrentRunSaveTask is not { IsCompleted: false } &&
                RunCheckpoints.CurrentCheckpoint(run)?.IsCurrent() == true;
        }
        catch (Exception error) when (error is SaveException or IOException or UnauthorizedAccessException)
        {
            MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: could not verify Continue: {error.Message}");
            return false;
        }
    }

    internal readonly record struct LiveCheckpoint(Guid Run, long StartTime, Guid Id);

    private static int ForkFloor(JsonObject records) =>
        records["replay_source"] is JsonObject link && link["floor"] is JsonValue number &&
        number.TryGetValue<int>(out var floor) ? floor : 0;

    // Older replays lack archive IDs for previous rooms.
    internal static JsonArray? LegacyPrefix(JsonObject records, int owner, JsonArray? known = null)
    {
        var floor = ForkFloor(records);
        if (floor <= 1) return null;
        var link = records["replay_source"]!;
        // An inherited checkpoint's relative history path may belong to another profile.
        if (known?.OfType<JsonObject>().FirstOrDefault(s => JsonNode.DeepEquals(s["run_id"], link["run_id"])) is { } prior)
            return new JsonArray(prior.DeepClone());
        if (Parent(link, owner) is not { Records: { } parent } original) return null;
        var point = link["victory"] == null ? ReplayPoint.Entry : ReplayPoint.Victory;
        if (FloorReference.Find(parent, floor, point) is not { } reference) return null;
        var source = ComparisonState.EarlierRooms(parent, reference.Run, original.History.StartTime, floor);
        return source == null ? null : new JsonArray(source);
    }

    internal static Dictionary<(int Floor, ReplayPoint Point), LiveCheckpoint> LiveCheckpoints(RunState run)
    {
        var state = RunCheckpoints.Require(run);
        var records = state.Comparison.Records;
        var entries = new Dictionary<(int, ReplayPoint), LiveCheckpoint>();
        void Add(JsonObject source, Guid id, long startTime, int before = int.MaxValue)
        {
            foreach (var kind in Enum.GetValues<ReplayPoint>())
                foreach (var entry in ComparisonState.FloorEntries(source, kind))
                    if (entry.Floor < before) entries[(entry.Floor, kind)] = new(id, startTime, entry.Id);
        }

        if ((records["replay_prefix"] ?? LegacyPrefix(records, 0)) is JsonArray prefix)
        {
            foreach (var source in prefix.OfType<JsonObject>())
                if (source["run_id"] is JsonValue value && value.TryGetValue<string>(out var text) &&
                    Guid.TryParse(text, out var id) && id != Guid.Empty &&
                    source["start_time"] is JsonValue start && start.TryGetValue<long>(out var time))
                    Add(source, id, time, ForkFloor(records));
        }
        Add(records, state.RunId, RunCheckpoints.CurrentCheckpoint(run)!.StartTime);
        return entries;
    }

    internal static SerializableRun Resolve(RunState run, int floor, ReplayPoint point = ReplayPoint.Entry)
    {
        if (!LiveCheckpoints(run).TryGetValue((floor, point), out var entry) ||
            FloorArchive.Open(entry.Run).Read(entry.Id) is not { } bytes)
            throw new InvalidDataException("No local entry for this visit.");
        return Decode(bytes, floor, entry.Run, entry.Id, point, entry.StartTime,
            run.MapPointHistory, RunCheckpoints.Require(run).Comparison.Records);
    }

    internal static SerializableRun Decode(SavedRun source, int floor, FloorReference reference, byte[] bytes)
    {
        var history = source.History;
        var save = Decode(bytes, floor, reference.Run, reference.Id, reference.Point, history.StartTime,
            history.MapPointHistory, source.Records, source.HistoryId.Profile);
        var settings = JsonSerializer.SerializeToNode(RunModifiers.Settings(save.Modifiers),
            JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray();
        if (RunCheckpoints.Require(save).Seed != history.Seed || save.Players[0].CharacterId != history.Players[0].Character ||
            save.GameMode != history.GameMode || save.Ascension != history.Ascension ||
            !save.Acts.Select(a => a.Id).SequenceEqual(history.Acts) ||
            !RunComparisonData.SameModifiers(settings, source.Setup.Modifiers))
            throw new InvalidDataException("The archived run settings do not match the selected history.");
        return save;
    }

    private static SerializableRun Decode(byte[] bytes, int floor, Guid runId, Guid entryId, ReplayPoint checkpoint, long startTime,
        IReadOnlyList<IReadOnlyList<MapPointHistoryEntry>> route, JsonObject? coordinates, int owner = 0)
    {
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        var save = RunCheckpoints.Decode(root, SaveManager.Instance.GetLatestSchemaVersion<SerializableRun>(), allowUnmarked: false);
        var state = RunCheckpoints.Require(save);
        var records = state.Comparison.Records;
        if (root.GetProperty("seedline").GetProperty("game_build").GetString() != ModEntry.GameBuild ||
            records["environments"]!.AsArray().LastOrDefault() is not { } capture ||
            !RunComparisonData.CompatibleVersions([(string)capture["seedline_version"]!, ModEntry.Version]))
            throw new InvalidDataException("The archived floor entry is incompatible with this build.");

        if (save.WinTime > 0 || state.RunId != runId || save.StartTime != startTime ||
            ComparisonState.FloorEntries(records, checkpoint).LastOrDefault() != (floor, entryId) ||
            RunCheckpoints.Location(save) != (floor, checkpoint == ReplayPoint.Entry ? "entry" : "victory"))
            throw new InvalidDataException("The archive does not contain the selected checkpoint.");

        var act = save.CurrentActIndex;
        var visit = floor - 1 - route.Take(act).Sum(points => points.Count);
        if (route.ElementAtOrDefault(act)?.ElementAtOrDefault(visit) is not { } point ||
            save.VisitedMapCoords is not [.., var destination] ||
            RunComparisonData.RecordedCoordinate(coordinates, act, visit) != (destination.col, destination.row) ||
            save.Acts[act].SavedMap is not { } map || new SavedActMap(map).GetPoint(destination)?.PointType != point.MapPointType)
            throw new InvalidDataException("The archived destination does not match the selected visit.");
        if (save.PreFinishedRoom is { } combat &&
            (combat.EncounterId == null || ModelDb.GetByIdOrNull<EncounterModel>(combat.EncounterId)?.RoomType != combat.RoomType ||
             !point.Rooms.Any(r => r.RoomType == combat.RoomType && r.ModelId == combat.EncounterId) ||
             combat.ParentEventId != point.Rooms.FirstOrDefault(r => r.RoomType == RoomType.Event)?.ModelId ||
             combat.ParentEventId is { } parent && ModelDb.GetByIdOrNull<EventModel>(parent) == null))
            throw new InvalidDataException("The archived victory does not match a playable combat.");

        var player = save.Players[0];
        if (!Enum.GetValues<RunRngType>().All(save.SerializableRng.Rngs.ContainsKey) ||
            !Enum.GetValues<PlayerRngType>().All(player.Rng.Rngs.ContainsKey) ||
            !CompleteStreams(root) || !CompleteStreams(root.GetProperty("players")[0]))
            throw new InvalidDataException("The archived entry has incomplete random streams.");
        CheckModels(save);
        // Resolve relative history links before a profile change or a new fork replaces them.
        if (records["replay_prefix"] == null && LegacyPrefix(records, owner, coordinates?["replay_prefix"] as JsonArray) is { } prefix)
            records["replay_prefix"] = prefix;
        return save;
    }

    // Missing state words deserialize as zero. Check presence before accepting those defaults.
    private static bool CompleteStreams(JsonElement owner)
    {
        var rng = owner.GetProperty("rng");
        return rng.TryGetProperty("seed", out _) && rng.GetProperty("rngs").EnumerateObject().All(pair =>
            pair.Value.TryGetProperty("counter", out _) && pair.Value.TryGetProperty("s0", out _) &&
            pair.Value.TryGetProperty("s1", out _) && pair.Value.TryGetProperty("s2", out _) && pair.Value.TryGetProperty("s3", out _));
    }

    // Vanilla can drop unknown rooms and relics or substitute deprecated inventory items.
    private static void CheckModels(SerializableRun save)
    {
        static bool Missing(ModelId? id) => id == null || ModelDb.GetByIdOrNull<AbstractModel>(id) == null;
        var player = save.Players[0];
        if (save.PreFinishedRoom is { } victory)
        {
            foreach (var (owner, rewards) in victory.ExtraRewards)
                if (owner != player.NetId || rewards.Any(reward => reward.RewardType switch
                {
                    RewardType.Relic => reward.PredeterminedModelId != ModelId.none &&
                        ModelDb.GetByIdOrNull<RelicModel>(reward.PredeterminedModelId) == null,
                    RewardType.Card => reward.CardPoolIds.Any(id => ModelDb.GetByIdOrNull<CardPoolModel>(id) == null),
                    RewardType.SpecialCard => reward.SpecialCard is not { } card || Missing(card.Id) ||
                        card.Enchantment != null && Missing(card.Enchantment.Id) ||
                        reward.CustomDescriptionEncounterSourceId != ModelId.none && Missing(reward.CustomDescriptionEncounterSourceId),
                    RewardType.Gold or RewardType.Potion or RewardType.RemoveCard or RewardType.UpgradeCard => false,
                    _ => true
                })) throw new InvalidDataException("The archived victory requires unavailable rewards.");
        }
        if (player.Deck.Any(c => Missing(c.Id) || c.Enchantment != null && Missing(c.Enchantment.Id)) ||
            player.Relics.Any(r => Missing(r.Id)) || player.Potions.Any(p => Missing(p.Id)) ||
            player.RelicGrabBag.RelicIdLists.Values.Concat(save.SerializableSharedRelicGrabBag.RelicIdLists.Values)
                .Any(pool => pool.Any(Missing)))
            throw new InvalidDataException("The archived entry requires unavailable items.");
        foreach (var act in save.Acts)
        {
            var rooms = act.SerializableRooms;
            if (rooms.EventIds.Any(Missing) ||
                rooms.NormalEncounterIds.Any(id => ModelDb.GetByIdOrNull<EncounterModel>(id)?.RoomType != RoomType.Monster) ||
                rooms.EliteEncounterIds.Any(id => ModelDb.GetByIdOrNull<EncounterModel>(id)?.RoomType != RoomType.Elite) ||
                Missing(rooms.BossId) || rooms.SecondBossId != null && Missing(rooms.SecondBossId) || Missing(rooms.AncientId))
                throw new InvalidDataException("The archived entry requires unavailable rooms.");
        }
    }
}
