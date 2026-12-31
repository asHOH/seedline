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

internal sealed class FloorReplay
{
    internal readonly SavedRun? History;
    internal readonly RunState? Live;
    internal readonly int Floor;

    internal FloorReplay(SavedRun history, int floor) => (History, Floor) = (history, floor);
    internal FloorReplay(RunState live, int floor) => (Live, Floor) = (live, floor);

    // Preview and launch select the same visit, but launch must read its current contents.
    internal (SerializableRun Save, Guid? Revision) Resolve(ReplayPoint point)
    {
        try { return Live != null ? (Resolve(Live, Floor, point), null) : Resolve(History!, Floor, point); }
        catch (Exception error) when (error is not InvalidDataException)
        {
            throw new InvalidDataException($"Could not read floor {Floor} ({point}).", error);
        }
    }

    // Profile zero was relative to the fork's owner when it was saved. HistoryLibrary
    // interprets it relative to whoever is looking at the fork now.
    internal static SavedRun? Parent(JsonNode link, int owner) => Parent(link, owner, out _);

    internal static SavedRun? Parent(JsonNode link, int owner, out bool unavailable)
    {
        unavailable = false;
        try
        {
            if (link["history"]?.Deserialize<HistoryId>() is not { } id) return null;
            var file = id.File.Rebase(owner, SaveManager.Instance.CurrentProfileId);
            var parent = HistoryLibrary.Current.LoadInspectable(file, out unavailable, id.StartTime);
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
        if (FloorReference.Find(selected.Records, floor, point) is not { } reference)
            throw new InvalidDataException("No checkpoint for this visit.");
        return (Resolve(selected.HistoryId, floor, reference), reference.Revision);
    }

    private static SerializableRun Resolve(HistoryId id, int floor, FloorReference reference)
    {
        var file = id.File;
        SavedRun Current(RunHistory history)
        {
            if (history.StartTime != id.StartTime || !SavedRun.CanInspect(history) || !HistoryReplay.Compatible(history) ||
                FloorReference.Find(RunHistoryLabels.ComparisonRecords(history), floor, reference.Point) != reference)
                throw new InvalidDataException("The selected floor history is unavailable or changed.");
            return new(history, file);
        }

        if (file is { Source: HistorySource.Imported, Profile: 0 })
        {
            var imported = RunBundle.Checkpoint(file.Name, reference.Id);
            return Decode(Current(imported.History), floor, reference, imported.Bytes);
        }

        var saves = SaveManager.Instance;
        var profile = file.Profile == 0 ? saves.CurrentProfileId : file.Profile;
        if (file.Source != HistorySource.Personal || !ProfileSlots.ForHistory.Numbers.Contains(profile) ||
            ProfileReadStore.For(saves) is not { } store)
            throw new InvalidDataException("No local entry for this visit.");

        // The active history reader can write a repair copy. Even a failed launch must be read-only.
        var histories = new RunHistorySaveManager(profile, store, store.Migrations);
        // LoadHistory can fall back to a backup even after the primary disappears.
        // Only aliases need an exact match against the profile's own listing.
        var present = id.Alias == null
            ? store.FileExists(Path.Combine(RunHistorySaveManager.GetHistoryPath(profile), file.Name))
            : histories.LoadAllRunHistoryNames().Contains(file.Name, StringComparer.Ordinal);
        if (!present || histories.LoadHistory(file.Name) is not { Success: true, SaveData: { } history })
            throw new InvalidDataException("The selected floor history is unavailable or changed.");

        var selected = Current(history);
        var bytes = FloorArchive.Open(reference.Run).Read(reference.Id)
            ?? throw new InvalidDataException("The archived floor entry is unavailable.");
        return Decode(selected, floor, reference, bytes);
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

    internal readonly record struct LiveCheckpoint(Guid Run, long StartTime, Guid Id, string? Import = null, Guid Revision = default);

    private static int ForkFloor(JsonObject records) => (int?)records["replay_source"]?["floor"] ?? 0;

    // Older replays lack archive IDs for previous rooms.
    internal static JsonArray? LegacyPrefix(JsonObject records, int owner, JsonArray? known = null)
    {
        var floor = ForkFloor(records);
        if (floor <= 1) return null;
        var link = records["replay_source"]!;
        // An inherited checkpoint's relative history path may belong to another profile.
        if (known?.OfType<JsonObject>().FirstOrDefault(s => !s.ContainsKey("import") &&
            JsonNode.DeepEquals(s["run_id"], link["run_id"])) is { } prior)
            return new JsonArray(prior.DeepClone());
        if (Parent(link, owner) is not { Records: { } parent } original) return null;
        var point = link["victory"] == null ? ReplayPoint.Entry : ReplayPoint.Victory;
        if (FloorReference.Find(parent, floor, point) is not { } reference) return null;
        return Prefix(original, reference, floor);
    }

    private static JsonArray? Prefix(SavedRun source, FloorReference reference, int floor)
    {
        var prior = ComparisonState.EarlierRooms(source.Records!, reference.Run, source.History.StartTime, floor);
        if (prior == null) return null;
        if (source.HistoryId.Source == HistorySource.Imported)
        {
            prior["import"] = source.HistoryId.File.Name;
            prior["history_revision"] = reference.Revision.ToString();
        }
        return new JsonArray(prior);
    }

    internal static Dictionary<(int Floor, ReplayPoint Point), LiveCheckpoint> LiveCheckpoints(RunState run)
    {
        var state = RunCheckpoints.Require(run);
        var records = state.Comparison.Records;
        var entries = new Dictionary<(int, ReplayPoint), LiveCheckpoint>();
        void Add(JsonObject source, Guid id, long startTime, int before = int.MaxValue)
        {
            string? import = null;
            Guid revision = default;
            if (source != records && source.TryGetPropertyValue("import", out var locator) &&
                (locator is not JsonValue name || !name.TryGetValue(out import) || string.IsNullOrEmpty(import) ||
                 source["history_revision"] is not JsonValue value || !value.TryGetValue<string>(out var text) ||
                 !Guid.TryParse(text, out revision) || revision == Guid.Empty)) return;
            foreach (var kind in Enum.GetValues<ReplayPoint>())
                foreach (var entry in ComparisonState.FloorEntries(source, kind))
                    if (entry.Floor < before) entries[(entry.Floor, kind)] = new(id, startTime, entry.Id, import, revision);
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
        if (!LiveCheckpoints(run).TryGetValue((floor, point), out var entry))
            throw new InvalidDataException("No local entry for this visit.");
        if (entry.Import != null)
            return Resolve(new HistoryId(entry.StartTime, entry.Import, HistorySource.Imported), floor,
                new(entry.Run, entry.Revision, entry.Id, point));
        var bytes = FloorArchive.Open(entry.Run).Read(entry.Id)
            ?? throw new InvalidDataException("No local entry for this visit.");
        return Decode(bytes, floor, entry.Run, entry.Id, point, entry.StartTime,
            run.MapPointHistory, RunCheckpoints.Require(run).Comparison.Records);
    }

    internal static SerializableRun Decode(SavedRun source, int floor, FloorReference reference, byte[] bytes)
    {
        if (source.HistoryId.Source == HistorySource.Imported) RunBundle.ValidateInventoryCounts(bytes);
        var history = source.History;
        var save = Decode(bytes, floor, reference.Run, reference.Id, reference.Point, history.StartTime,
            history.MapPointHistory, source.Records, source.HistoryId);
        var settings = JsonSerializer.SerializeToNode(RunModifiers.Settings(save.Modifiers),
            JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray();
        if (RunCheckpoints.Require(save).Seed != history.Seed || save.Players[0].CharacterId != history.Players[0].Character ||
            save.GameMode != history.GameMode || save.Ascension != history.Ascension ||
            !save.Acts.Select(a => a.Id).SequenceEqual(history.Acts) ||
            !RunComparisonData.SameModifiers(settings, source.Setup.Modifiers))
            throw new InvalidDataException("The archived run settings do not match the selected history.");
        if (source.HistoryId.Source == HistorySource.Imported)
        {
            // Do not carry the sender's profile links or archive IDs into a local fork. Only
            // the entries this bundle provides may become earlier rooms, even on a live re-fork.
            if (save.Players[0].NetId != 1 || save.MapPointHistory.SelectMany(act => act)
                .Any(point => point.PlayerStats is not [{ PlayerId: 1 }]))
                throw new InvalidDataException("Invalid single-player checkpoint owner.");
            var records = RunCheckpoints.Require(save).Comparison.Records;
            records.Remove("replay_source");
            records.Remove("replay_prefix");
            records.Remove("history_revision");
            foreach (var kind in Enum.GetValues<ReplayPoint>()) records.Remove(ComparisonState.CheckpointField(kind));
            if (Prefix(source, reference, floor) is { } earlier) records["replay_prefix"] = earlier;
        }
        return save;
    }

    private static SerializableRun Decode(byte[] bytes, int floor, Guid runId, Guid entryId, ReplayPoint checkpoint, long startTime,
        IReadOnlyList<IReadOnlyList<MapPointHistoryEntry>> route, JsonObject? coordinates, HistoryId? source = null)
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
        if (source?.Source != HistorySource.Imported && records["replay_prefix"] == null &&
            LegacyPrefix(records, source?.Profile ?? 0, coordinates?["replay_prefix"] as JsonArray) is { } prefix)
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
        foreach (var modifier in save.Modifiers) RunModifiers.Restore(modifier);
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
        for (var i = 0; i < save.Acts.Count; i++)
        {
            var act = save.Acts[i];
            var rooms = act.SerializableRooms;
            if (rooms.EventIds.Any(Missing) ||
                rooms.NormalEncounterIds.Any(id => ModelDb.GetByIdOrNull<EncounterModel>(id)?.RoomType != RoomType.Monster) ||
                rooms.EliteEncounterIds.Any(id => ModelDb.GetByIdOrNull<EncounterModel>(id)?.RoomType != RoomType.Elite) ||
                Missing(rooms.BossId) || rooms.SecondBossId != null && Missing(rooms.SecondBossId) ||
                !ReplayActs.HasValidAncient(i, act))
                throw new InvalidDataException("The archived entry requires unavailable rooms.");
        }
    }
}
