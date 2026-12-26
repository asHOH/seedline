using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal sealed record TraceAttempt(Guid Id, int Reload, int? Floor, string? Checkpoint)
{
    // Projected once per record under the recorder lock, including delayed checkpoint writes.
    internal long Count { get; private set; }
    internal TraceAttempt ForRecord()
    {
        Count++;
        return this;
    }
}

internal sealed record CheckpointState(Guid RunId, string Seed, RandomState Random, JsonObject? Ritsu = null)
{
    internal RewardState Rewards { get; init; } = new();
    internal SelectionState Selection { get; init; } = new();
    internal EventState Events { get; init; } = new();
    internal CardHistory Cards { get; init; } = new();
    internal ComparisonState Comparison { get; init; } = new();
    internal CrystalSphereObservations CrystalSphere { get; init; } = CrystalSphereObservations.Empty;
    internal bool ExplicitSeed { get; init; }
    internal TraceAttempt? Attempt { get; set; }
    internal CheckpointState Copy(bool copyRitsu = true) => this with
    {
        Random = Random.Copy(),
        Rewards = Rewards.Copy(),
        Selection = Selection.Copy(),
        Events = Events.Copy(),
        Cards = Cards.Copy(),
        Comparison = Comparison.Copy(),
        Ritsu = copyRitsu ? Ritsu?.DeepClone().AsObject() : null
    };
}

internal static class RunCheckpoints
{
    internal const int SchemaVersion = 1;
    private static readonly ConditionalWeakTable<RunState, CheckpointState> runs = new();
    private static readonly ConditionalWeakTable<SerializableRun, CheckpointState> snapshots = new();
    private static readonly ConditionalWeakTable<RunState, CheckpointStore.Entry> entries = new();

    // A ToSave for a replay is not a checkpoint. Publish only after the store commits
    // the entry (or its reload-count rewrite) for the still-active attempt.
    internal static void Written(TraceAttempt? attempt, CheckpointStore.Entry? entry, ComparisonState snapshot)
    {
        if (attempt == null || RunManager.Instance.DebugOnlyGetState() is not { } run ||
            Find(run) is not { } live || !ReferenceEquals(live.Attempt, attempt)) return;
        if (snapshot.NewCheckpointId != null) live.Comparison.CommitCheckpoint(snapshot);
        if (entry == null) entries.Remove(run);
        else entries.AddOrUpdate(run, entry);
    }

    // A failed victory or Ancient save can leave a valid-looking entry on the same floor.
    internal static void BeginSave(RunState run) => entries.Remove(run);

    internal static CheckpointStore.Entry? CurrentEntry(RunState run) =>
        CurrentCheckpoint(run) is { IsEntry: true } entry ? entry : null;

    internal static CheckpointStore.Entry? CurrentCheckpoint(RunState run) =>
        ReferenceEquals(RunManager.Instance.DebugOnlyGetState(), run) && entries.TryGetValue(run, out var entry) &&
        entry.Matches(run) ? entry : null;

    // Setup can write before the room is appended, too early for CurrentCheckpoint's floor check.
    internal static bool HasWrittenCheckpoint(RunState run) => entries.TryGetValue(run, out _);

    internal static void Fork(SerializableRun save, HistoryId? source, Guid? revision, int floor, long startTime)
    {
        // Resolve returns a fresh, private snapshot. Keep its full modifier and RitsuLib bindings.
        var parent = Require(save);
        var records = parent.Comparison.Records;
        var link = new JsonObject
        {
            ["run_id"] = parent.RunId.ToString(),
            ["floor"] = floor,
            ["reloads"] = save.NumReloads,
            ["seconds"] = save.RunTime,
            ["wongo"] = save.Players[0].ExtraFields.WongoPoints,
            ["kills"] = save.ExtraFields.TestSubjectKills
        };
        if (source != null)
        {
            link["history"] = JsonSerializer.SerializeToNode(source);
            link["history_revision"] = revision.ToString();
        }
        var point = save.PreFinishedRoom == null ? ReplayPoint.Entry : ReplayPoint.Victory;
        if (point == ReplayPoint.Victory) link["victory"] = true;
        records["replay_source"] = link;
        records.Remove("trace_path");
        foreach (var kind in Enum.GetValues<ReplayPoint>()) records.Remove(ComparisonState.CheckpointField(kind));
        parent.Comparison.CaptureCheckpoint(floor, point);
        save.StartTime = startTime;
        save.IsCustomGame = true;
        snapshots.AddOrUpdate(save, parent with
        {
            RunId = Guid.NewGuid(),
            ExplicitSeed = true,
            CrystalSphere = CrystalSphereObservations.Empty
        });
    }

    internal static void Start(RunState run)
    {
        if (RunScope.Bypasses(run))
            return;
        ModEntry.LogLoadedMods();
        CheckLiveScope(run);
        RunContent.Grant(run);
        runs.Add(run, new CheckpointState(Guid.NewGuid(), run.Rng.StringSeed, new RandomState(run.Rng.StringSeed), RitsuBridge.Capture(run))
        {
            Comparison = new(complete: true),
            Attempt = new(Guid.NewGuid(), 0, null, null),
            ExplicitSeed = HistoryReplay.HasExplicitSeed(run.Players[0])
        });
        ComparisonLifecycle.EnterEnvironment(Require(run).Comparison, 0);
        Log.Info($"Seedline: run state initialized; {Describe(run)}.");
        DecisionTrace.Record("run-start", () => new { run = Find(run)!.RunId, seed = run.Rng.StringSeed }, () => ModEntry.TraceContext(run));
    }

    internal static void Capture(RunState run, SerializableRun save)
    {
        if (run.Players.Count == 1) SeededRunOptOut.Carry(run.Players[0], save);
        if (runs.TryGetValue(run, out var state))
        {
            try
            {
                var milliseconds = state.Comparison.Clock?.Milliseconds;
                CheckLiveScope(run);
                var snapshot = state.Copy(copyRitsu: false) with { Ritsu = RitsuBridge.Capture(run) };
                if (state.Attempt is { } attempt)
                    DecisionTrace.Capture(snapshot.Comparison, attempt);
                snapshot.Comparison.CheckpointMilliseconds = milliseconds;
                snapshots.Add(save, snapshot);
                DecisionTrace.Record("checkpoint-capture", () => new { run = state.RunId, seed = state.Seed, floor = run.TotalFloor, reloads = save.NumReloads, boundary = TraceBoundary(save) },
                    () => ModEntry.TraceContext(run));
            }
            catch (Exception error)
            {
                Log.Error($"Seedline: checkpoint capture failed; {Describe(run)}\n{error}");
                throw;
            }
        }
    }

    internal static void Restore(RunState run, SerializableRun save)
    {
        if (run.Players.Count == 1) SeededRunOptOut.Carry(save, run.Players[0]);
        // Only the initial load of a fork has an unpublished checkpoint. Continue reads the IDs from disk.
        var fork = Find(save)?.Comparison.NewCheckpointId != null;
        if (RunScope.Bypasses(run))
        {
            // Saved-run bridges admit live modifiers just before Restore. A new fork
            // must fail here, before vanilla rewrites the entry as an inactive run.
            if (fork)
                throw new InvalidDataException("The floor replay could not activate Seedline.");
            return;
        }
        ModEntry.LogLoadedMods();
        try
        {
            CheckLiveScope(run);
            var state = RequireValidated(save);
            if (run.Rng.StringSeed != state.Seed)
                throw new InvalidDataException($"Seedline checkpoint seed mismatch: saved={state.Seed}, live={run.Rng.StringSeed}.");
            RitsuBridge.ValidateRestored(run, state.Ritsu);
            // Menu abandonment does not call Restore and must not add the installed build.
            var reload = fork ? save.NumReloads : checked(save.NumReloads + 1);
            var origin = save.VisitedMapCoords.Count > 0 ? Location(save) : null;
            state.Attempt = new(Guid.NewGuid(), reload, origin?.Floor, origin?.Kind);
            ComparisonLifecycle.EnterEnvironment(state.Comparison, reload);
            if (!fork && origin is { } location)
                state.Comparison.RecordReload(location.Floor, location.Kind);
            // Keep observations on the loaded snapshot for its rewrite. Live boards read the committed entry.
            runs.Add(run, state.Copy() with { CrystalSphere = CrystalSphereObservations.Empty });
        }
        catch (Exception error)
        {
            Log.Error($"Seedline: checkpoint restore failed; {Describe(save)}\n{error}");
            throw;
        }
        Log.Info($"Seedline: run state restored; {Describe(run)}; reloads={Require(run).Attempt!.Reload}.");
        DecisionTrace.Record("checkpoint-restore", () => new { run = Require(run).RunId, seed = run.Rng.StringSeed, floor = run.TotalFloor, reloads = Require(run).Attempt!.Reload, boundary = TraceBoundary(save) },
            () => ModEntry.TraceContext(run));
        // SetUpSavedSingleplayer increments before saving or initializing the run.
        // Keep that first write for the fork's Continue without counting the launch as a reload.
        if (fork) save.NumReloads--;
    }

    internal static object TraceBoundary(SerializableRun save)
    {
        var location = save.VisitedMapCoords.Count > 0 ? Location(save) : null;
        var path = Find(save)?.Comparison.Records["trace_path"] as JsonArray;
        return new { floor = location?.Floor, checkpoint = location?.Kind, cutoff = path?.LastOrDefault() };
    }

    internal static CheckpointState Require(RunState run) => runs.TryGetValue(run, out var state)
        ? state : throw new InvalidOperationException("Seedline state is missing from this run.");

    internal static CheckpointState Require(SerializableRun save) => Find(save)
        ?? throw new InvalidDataException("Seedline state is missing. Start a new run with the mod enabled.");

    internal static CheckpointState? Find(RunState run) => runs.TryGetValue(run, out var state) ? state : null;
    internal static CheckpointState? Find(SerializableRun save) => snapshots.TryGetValue(save, out var state) ? state : null;

    internal static (int Floor, string Kind)? Location(SerializableRun save)
    {
        var floor = save.FloorReached;
        // Entry is saved before the destination is appended to route history.
        if (save.PreFinishedRoom == null) return (floor + 1, "entry");
        if (floor == 0 || !save.PreFinishedRoom.IsPreFinished) return null;
        if (save.PreFinishedRoom.RoomType.IsCombatRoom()) return (floor, "victory");
        if (save.PreFinishedRoom.RoomType == RoomType.Event && save.MapPointHistory.LastOrDefault()?.LastOrDefault()?.MapPointType == MapPointType.Ancient)
            return (floor, "ancient");
        return null;
    }

    private static string Describe(RunState run) =>
        $"run={Find(run)?.RunId}; seed={run.Rng.StringSeed}; act={run.CurrentActIndex + 1}; floor={run.TotalFloor}; character={string.Join(",", run.Players.Select(p => p.Character.Id))}; ascension={run.AscensionLevel}; mode={run.GameMode}";

    internal static string Describe(SerializableRun save) =>
        $"run={(snapshots.TryGetValue(save, out var state) ? state.RunId.ToString() : "unknown")}; seed={save.SerializableRng?.Seed}; act_index={save.CurrentActIndex}; floor={save.MapPointHistory?.Sum(act => act?.Count ?? 0)}; reloads={save.NumReloads}";

    private static CheckpointState RequireValidated(SerializableRun save)
    {
        var state = Require(save);
        Validate(save, state);
        return state;
    }

    internal static byte[] Encode(SerializableRun save)
    {
        RequireValidated(save);
        var info = JsonSerializationUtility.GetTypeInfo<SerializableRun>();
        // Do not replace a good file if another initializer cached the vanilla contract before our patch.
        if (!info.Properties.Any(p => p.Name == "seedline" && p.CustomConverter is CheckpointJson.StateConverter))
            throw new InvalidDataException("Seedline checkpoint serializer is unavailable.");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            JsonSerializer.Serialize(writer, save, info);
        return stream.ToArray();
    }

    internal static SerializableRun Decode(string json, int gameSchema)
    {
        using var document = JsonDocument.Parse(json);
        return Decode(document.RootElement, gameSchema, allowUnmarked: false);
    }

    internal static SerializableRun Decode(JsonElement root, int gameSchema, bool allowUnmarked)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Checkpoint root must be an object.");
        SerializableRun save;
        try
        {
            save = root.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRun>())
                ?? throw new InvalidDataException("Seedline checkpoint has no run.");
        }
        catch (JsonException error) when (error.InnerException is InvalidDataException invalid)
        {
            throw new InvalidDataException(invalid.Message, error);
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Seedline checkpoint contains invalid run data. Save preserved.", error);
        }
        if (save.SchemaVersion != gameSchema)
            throw new InvalidDataException($"Vanilla checkpoint schema mismatch: expected={gameSchema}, actual={save.SchemaVersion}.");
        if (Find(save) == null)
        {
            // Only disk loads can adopt an ordinary save. Never downgrade a broken checkpoint or marker.
            if (!allowUnmarked || root.TryGetProperty("seedline", out _) || root.TryGetProperty(SeededRunOptOut.SavedName, out _))
                throw new InvalidDataException("Missing checkpoint field seedline.");
            Validate(save, null);
            // These fields otherwise deserialize to plausible defaults even when progress is missing.
            RequiredField(root, "current_act_index");
            RequiredField(root, "modifiers");
            var player = RequiredField(root, "players")[0];
            RequiredField(player, "current_hp");
            RequiredField(player, "max_hp");
            RequiredField(player, "max_energy");
            RequiredField(player, "net_id");
            SeededRunOptOut.SetMarker(save, true);
        }
        return save;
    }

    internal static void Bind(SerializableRun save, JsonElement state, JsonElement ritsu)
    {
        var gameSchema = SaveManager.Instance.GetLatestSchemaVersion<SerializableRun>();
        if (save.SchemaVersion != gameSchema)
            throw new InvalidDataException($"Vanilla checkpoint schema mismatch: expected={gameSchema}, actual={save.SchemaVersion}.");
        if (state.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Checkpoint field seedline must be an object.");
        var version = RequiredField(state, "schema_version");
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != SchemaVersion)
            throw new InvalidDataException($"Seedline checkpoint schema mismatch: expected={SchemaVersion}, actual={version.GetRawText()}.");
        var build = RequiredField(state, "game_build");
        var savedBuild = build.ValueKind == JsonValueKind.String ? build.GetString()!.Split('/', 2) : [];
        var gameVersion = SemanticVersion.FromString(ModEntry.GameBuild.Split('/', 2)[0]);
        SemanticVersion? savedVersion = null;
        try
        {
            if (savedBuild.Length == 2)
                SemanticVersion.TryFromString(savedBuild[0], out savedVersion);
        }
        catch (OverflowException error)
        {
            throw new InvalidDataException($"Seedline checkpoint game version is out of range: actual={build.GetRawText()}.", error);
        }
        if (savedVersion == null || string.IsNullOrWhiteSpace(savedBuild[1]) ||
            savedVersion.Major != gameVersion.Major || savedVersion.Minor != gameVersion.Minor ||
            !(savedVersion.Prerelease ?? []).SequenceEqual(gameVersion.Prerelease ?? []))
            throw new InvalidDataException($"Seedline checkpoint game version mismatch: expected={gameVersion}, actual={build.GetRawText()}.");
        var id = RequiredField(state, "run_id");
        if (id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var runId) || runId == Guid.Empty)
            throw new InvalidDataException($"Seedline checkpoint run_id must be a nonempty GUID; actual={id.GetRawText()}.");
        var seed = RequiredField(state, "seed");
        if (seed.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Seedline checkpoint seed must be a string.");
        var positions = RequiredField(state, "random_positions");
        var rewards = RequiredField(state, "rewards");
        var selection = RequiredField(state, "selection");
        var events = RequiredField(state, "events");
        var cards = RequiredField(state, "card_history");
        var random = RandomState.Read(seed.GetString()!, positions);
        var restored = new CheckpointState(runId, seed.GetString()!, random, RitsuBridge.Read(ritsu))
        {
            Rewards = RewardState.Read(rewards),
            Selection = SelectionState.Read(selection),
            Events = EventState.Read(events),
            Cards = CardHistory.Read(cards),
            CrystalSphere = RetryObservations.Read(save, state),
            ExplicitSeed = state.TryGetProperty("explicit_seed", out var explicitSeed) && explicitSeed.GetBoolean(),
            Comparison = state.TryGetProperty("comparison", out var comparison) ? ComparisonState.Read(comparison) : new()
        };
        Validate(save, restored);
        RitsuBridge.Attach(save, restored.Ritsu);
        snapshots.Add(save, restored);
    }

    private static JsonElement RequiredField(JsonElement parent, string name) => parent.TryGetProperty(name, out var value)
        ? value : throw new InvalidDataException($"Missing checkpoint field {name}.");

    private static void Validate(SerializableRun save, CheckpointState? state)
    {
        if (state != null)
        {
            RitsuBridge.CheckConfiguration(state.Ritsu != null);
            if (save.SerializableRng?.Seed != state.Seed)
                throw new InvalidDataException($"Checkpoint seed mismatch: seedline={state.Seed}, vanilla={save.SerializableRng?.Seed ?? "missing"}.");
        }
        if (save.Players == null || save.Players.Any(player => player == null))
            throw new InvalidDataException("Checkpoint players is missing or contains null entries.");
        if (save.Modifiers == null || save.Modifiers.Any(modifier => modifier?.Id == null))
            throw new InvalidDataException("Checkpoint modifiers is missing or contains entries without an ID.");
        if (save.Acts == null || save.Acts.Any(act => act?.Id == null ||
            act.SerializableRooms is not { EventIds: not null, NormalEncounterIds: not null, EliteEncounterIds: not null }))
            throw new InvalidDataException("Checkpoint acts or room lists are incomplete.");
        if (save.SerializableOdds == null)
            throw new InvalidDataException("Checkpoint odds is missing.");
        if (save.SerializableSharedRelicGrabBag?.RelicIdLists == null || save.SerializableSharedRelicGrabBag.RelicIdLists.ContainsValue(null!))
            throw new InvalidDataException("Incomplete shared relic grab bag.");
        if (save.ExtraFields == null)
            throw new InvalidDataException("Checkpoint extra_fields is missing.");
        if (save.CurrentActIndex < 0 || save.CurrentActIndex >= save.Acts.Count)
            throw new InvalidDataException($"Checkpoint current_act_index out of range: actual={save.CurrentActIndex}, act_count={save.Acts.Count}.");
        CheckScope(save.GameMode, save.Players.Count);
        // RunState.FromSerializable consumes these before SetUpSavedSingleplayer can reject a bad save.
        if (save.NumReloads is < 0 or int.MaxValue)
            throw new InvalidDataException("Checkpoint reload count cannot be incremented.");
        if (save.VisitedMapCoords == null || save.EventsSeen == null || save.MapPointHistory == null ||
            save.MapPointHistory.Any(act => act == null || act.Any(point => point == null)))
            throw new InvalidDataException("Incomplete checkpoint route.");
        if (string.IsNullOrEmpty(save.SerializableRng?.Seed) || save.SerializableRng.Rngs == null || save.SerializableRng.Rngs.ContainsValue(null!))
            throw new InvalidDataException("Incomplete checkpoint RNG state.");
        var player = save.Players[0];
        if (player.CharacterId == null || player.Rng?.Rngs == null || player.Rng.Rngs.ContainsValue(null!) ||
            player.Odds == null || player.ExtraFields == null ||
            player.RelicGrabBag?.RelicIdLists == null || player.RelicGrabBag.RelicIdLists.ContainsValue(null!))
            throw new InvalidDataException("Incomplete checkpoint player state.");
        // A missing unlock state means fully unlocked. Only a present state requires both lists.
        if (player.UnlockState is { EncountersSeen: null } or { UnlockedEpochs: null })
            throw new InvalidDataException("Incomplete checkpoint unlock state.");
        if (player.DiscoveredCards == null || player.DiscoveredEnemies == null || player.DiscoveredEpochs == null ||
            player.DiscoveredPotions == null || player.DiscoveredRelics == null)
            throw new InvalidDataException("Incomplete checkpoint player discoveries.");
        if (player.Deck == null || player.Relics == null || player.Relics.Any(r => r?.Id == null) ||
            player.Potions == null || player.Potions.Any(p => p?.Id == null))
            throw new InvalidDataException("Incomplete checkpoint inventory.");
        CardOccurrences.Validate(save, expectOccurrences: state != null);
    }

    private static void CheckLiveScope(RunState run)
    {
        CheckScope(run.GameMode, run.Players.Count);
        // Mods may carry save-only data in serialized modifiers and consume it during reconstruction.
        if (run.Modifiers.Any(m => !RunModifiers.SupportsLive(m)))
            throw new InvalidDataException("Unsupported modifiers were added to an active Seedline run.");
    }

    private static void CheckScope(GameMode mode, int players)
    {
        if (players != 1 || mode is not (GameMode.Standard or GameMode.Dread))
            throw new InvalidDataException("Seedline supports standard and Dread single-player runs.");
    }
}
