using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Test;

namespace Seedline.Checks;

public static partial class Checks
{
    private static string ReplayProgressPath => Path.Combine(Path.GetDirectoryName(SwitchCheckpoint)!, "progress.save");

    private static async Task RecordFloorReplay(string root)
    {
        var combat = await ArchiveCombat(reloadOpening: true);
        await ContinueArchivedCombat(combat, Path.Combine(root, "control.json"));
        await NGame.Instance!.ReturnToMainMenu();
        // Leave a real Continue and exit the process mid-disposable after travel.
        var original = FloorReplay.Resolve(combat.Source, 2).Save;
        original.StartTime--;
        File.WriteAllBytes(SwitchCheckpoint, RunCheckpoints.Encode(original));
        File.Copy(SwitchCheckpoint, Path.Combine(root, "before-disposable.save"));
        File.Copy(ReplayProgressPath, Path.Combine(root, "before-progress.save"));
        var trial = await HistoryReplay.StartFloor(new(combat.Source, 1), null);
        Assert(RunCheckpoints.Require(trial).Attempt!.Reload == 0 && RunManager.Instance.ToSave(null).NumReloads == 0,
            "a disposable replay of the first room starts with zero reloads");
        await RunManager.Instance.EnterMapCoord(combat.Destination);
        Assert(trial.TotalFloor == 2 && trial.CurrentRoom is CombatRoom && DisposableReplay.Active,
            "a disposable opening can travel without replacing Continue");
    }

    private static async Task WaitForFloor(Func<bool> ready, string step)
    {
        for (var i = 0; i < 400; i++)
        {
            if (ready()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException(step);
    }

    private static async Task<string> PlayFloor(RunState run)
    {
        var player = run.Players[0];
        var manager = RunManager.Instance;
        List<string[]> hands = [];
        for (var turn = 1; turn <= 3; turn++)
        {
            await WaitForFloor(() => player.PlayerCombatState is { Phase: PlayerTurnPhase.Play } pcs &&
                pcs.TurnNumber == turn && !manager.ActionExecutor.IsRunning, $"floor replay turn {turn}");
            var combat = player.PlayerCombatState!;
            hands.Add(combat.Hand.Cards.Select(c => $"{c.Id}:{CombatCards.Info(c).Key}").ToArray());
            if (turn == 2) Assert(combat.DrawPile.Cards.Count < 5 && combat.DiscardPile.Cards.Count > 0,
                "third hand requires a reshuffle");
            if (turn < 3) manager.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(player, turn));
        }
        return JsonSerializer.Serialize(new
        {
            room = ((CombatRoom)run.CurrentRoom!).ModelId!.ToString(),
            hands,
            hp = player.Creature.CurrentHp,
            random = RandomJson(RunCheckpoints.Require(run).Random)
        });
    }

    private static void CheckFloorCredit(SavedRun source)
    {
        var (entry, revision) = FloorReplay.Resolve(source, 2);
        entry.RunTime = 90;
        entry.Players[0].ExtraFields.WongoPoints = 32;
        entry.ExtraFields.TestSubjectKills = 3;
        entry.MapPointHistory[0][0].PlayerStats[0].GoldGained = 99;
        var previous = entry.Acts[0].SerializableRooms.NormalEncounterIds[0];
        entry.MapPointHistory[0][0].Rooms = [new() { RoomType = RoomType.Monster, ModelId = previous }];
        RunCheckpoints.Fork(entry, source.HistoryId, revision, 2, entry.StartTime + 1);
        var save = RunCheckpoints.Decode(System.Text.Encoding.UTF8.GetString(RunCheckpoints.Encode(entry)), entry.SchemaVersion);
        var store = new MockGodotFileIo("replay-credit");
        var profile = new ProgressSaveManager(1, store, new MigrationManager(store));
        var progress = profile.Progress;
        var before = progress.FloorsClimbed;
        profile.UpdateWithRunData(save, false);
        Assert(progress.FloorsClimbed == before && progress.TotalPlaytime == 0 && progress.WongoPoints == 0 &&
            progress.TestSubjectKills == 0 && !progress.DiscoveredActs.Contains(save.Acts[0].Id!) &&
            !progress.EncounterStats.ContainsKey(previous) && ScoreUtility.CalculateScore(save, false) == 0,
            "an unplayed fork contributes no inherited progress or combat loss");

        save.MapPointHistory.Add([new() { Rooms = [new() { RoomType = RoomType.RestSite }], PlayerStats = [new() { GoldGained = 1 }] }]);
        save.Ascension = 0;
        save.WinTime = 105;
        save.RunTime = 108;
        save.ExtraFields.TestSubjectKills++;
        var result = profile.UpdateWithRunData(save, true);
        Assert(progress.FloorsClimbed == before + 1 && progress.TotalPlaytime == 15 && progress.WongoPoints == 0 &&
            progress.TestSubjectKills == 1 && progress.ArchitectDamage == 20 && ScoreUtility.CalculateScore(save, true) == 20 &&
            ScoreUtility.CalculateScore(save, false) == 20 && !progress.DiscoveredActs.Contains(save.Acts[0].Id!) &&
            progress.DiscoveredActs.Contains(save.Acts[1].Id!) && ReferenceEquals(result.run, save) && save.FloorReached == 2,
            "only new visits score at their original act weight without losing the inherited route");

        var next = FloorReplay.Resolve(source, 2).Save;
        RunCheckpoints.Fork(next, source.HistoryId, revision, 2, entry.StartTime + 2);
        next.Players[0].ExtraFields.WongoPoints = 8;
        profile.UpdateWithRunData(next, false);
        Assert(progress.WongoPoints == 8, "the first fork earns new purchase points");
        RunCheckpoints.Fork(next, source.HistoryId, revision, 2, entry.StartTime + 3);
        profile.UpdateWithRunData(next, false);
        Assert(progress.WongoPoints == 8, "a second fork does not credit the first fork's new purchase twice");
    }

    private static int? submittedDamage;
    private static bool CaptureDamage(int score)
    {
        submittedDamage = score;
        return false;
    }

    private static void CheckImportCompatibility(string root, SavedRun source, FloorReference reference, byte[] bundle)
    {
        var path = Path.Combine(root, "compatibility.seedline");
        var storage = ModStorage.For(ModEntry.Id);
        var start = source.History.StartTime;
        var (json, packed) = RunBundle.Split(bundle);
        var originalSave = FloorArchive.Decode(reference.Run, packed)![reference.Id];
        RunHistory Reopen(byte[] bytes, int expected)
        {
            File.WriteAllBytes(path, bytes);
            var (file, count, outcome) = RunBundle.Import(path);
            var key = $"imports/{file.Name}";
            try
            {
                var history = HistoryLibrary.Current.Load(file, start);
                Assert(history != null && outcome == ImportOutcome.New && count == expected &&
                    file == new HistoryFile(HistorySource.Imported, RunBundle.Name(start, bytes)) &&
                    RunBundle.Import(path) == (file, count, ImportOutcome.Existing) && bytes.SequenceEqual(storage.ReadBytes(key)!),
                    "reopening and reimporting retain the original bytes, identity and usable checkpoint count");
                // An empty payload has CRC32 zero, but four zero bytes are not an intact bundle.
                Assert(storage.WriteBytes(key, new byte[4]) && RunBundle.Import(path) == (file, count, ImportOutcome.Restored) &&
                    bytes.SequenceEqual(storage.ReadBytes(key)!), "restoring a truncated import preserves its checkpoint limits");
                if (expected > 0)
                    Assert(RunBundle.Checkpoint(file.Name, reference.Id).Bytes.AsSpan().SequenceEqual(originalSave.Span),
                        "reopening a shared run leaves the imported checkpoint byte-exact");
                else
                {
                    try
                    {
                        RunBundle.Checkpoint(file.Name, reference.Id);
                        throw new Exception("A limited import exposed a checkpoint.");
                    }
                    catch (InvalidDataException) { }
                }
                return history!;
            }
            finally
            {
                if (outcome == ImportOutcome.New) storage.Delete(key);
                File.Delete(path);
            }
        }

        void Reject<T>(byte[] bytes) where T : Exception
        {
            File.WriteAllBytes(path, bytes);
            try
            {
                var (file, _, outcome) = RunBundle.Import(path);
                if (outcome == ImportOutcome.New) storage.Delete($"imports/{file.Name}");
                throw new Exception($"Expected {typeof(T).Name} on import.");
            }
            catch (T) { Assert(!storage.Exists($"imports/{RunBundle.Name(start, bytes)}"), "a rejected import is not stored"); }
            finally { File.Delete(path); }
        }

        var current = JsonNode.Parse(json.Span)!.AsObject();
        var reopened = Reopen(bundle, 3);
        Assert(JsonNode.DeepEquals(JsonNode.Parse(RunHistoryLabels.SerializeHistory(reopened)), current),
            "reopening a shared run preserves its history and comparison records");

        var latest = SaveManager.Instance.GetLatestSchemaVersion<RunHistory>();
        var unsupported = current.DeepClone();
        unsupported["players"] = "unreadable on this version";
        unsupported["schema_version"] = latest - 1;
        Reject<NotSupportedException>(RunBundle.Create(unsupported.ToJsonString(), null).File);
        unsupported["schema_version"] = latest + 1;
        Reject<NotSupportedException>(RunBundle.Create(unsupported.ToJsonString(), null).File);
        unsupported["schema_version"] = 0;
        Reject<InvalidDataException>(RunBundle.Create(unsupported.ToJsonString(), null).File);

        var future = current.DeepClone();
        future[RunHistoryLabels.ComparisonName]!["schema_version"] = ComparisonState.SchemaVersion + 1;
        var packedFuture = RunBundle.Create(future.ToJsonString(), FloorArchive.Open(reference.Run));
        Assert(packedFuture.Included == 3, "the newer comparison sample includes all three checkpoints");
        var browse = Reopen(packedFuture.File, 0);
        Assert(browse.Seed == source.History.Seed && RunHistoryLabels.IsSeedline(browse) &&
            !SavedRun.CanInspect(browse) && !HistoryReplay.CanReplay(browse),
            "a newer comparison with a valid checkpoint pack leaves only native browsing available");

        // Retain the supported pack but remove its references from the newer comparison.
        var noReferences = RunBundle.Create(future.ToJsonString(), null).File;
        byte[] unlinked = [.. noReferences[..^4], .. packed.Span, .. new byte[4]];
        SharedRunFixture.Checksum(unlinked);
        Reject<InvalidDataException>(unlinked);

        var newer = SharedRunFixture.NewerPack(bundle);
        var pack = bundle.AsSpan(bundle.Length - packed.Length - 4, packed.Length);
        pack[^1] ^= 1;
        SharedRunFixture.Checksum(bundle);
        Reject<InvalidDataException>(bundle);
        foreach (var id in new[] { reference.Run, reference.Id })
        {
            var offset = pack.IndexOf(Encoding.UTF8.GetBytes(id.ToString()));
            var original = pack[offset];
            pack[offset] = (byte)(original == '0' ? '1' : '0');
            SharedRunFixture.Checksum(pack);
            SharedRunFixture.Checksum(bundle);
            Reject<InvalidDataException>(bundle);
            pack[offset] = original;
        }

        var withoutPack = Reopen(newer, 0);
        var records = current[RunHistoryLabels.ComparisonName]!.AsObject();
        records.Remove("floor_entries");
        records.Remove("floor_victories");
        Assert(SavedRun.CanInspect(withoutPack) && HistoryReplay.CanReplay(withoutPack) &&
            JsonNode.DeepEquals(JsonNode.Parse(RunHistoryLabels.SerializeHistory(withoutPack)), current),
            "a future pack keeps native history and comparison available without entry or victory references");

        // No checkpoint references remain, so a missing pack cannot cause the rejection.
        var nested = PackedComparison.Pack(records);
        Assert(nested?.StartsWith("br1:", StringComparison.Ordinal) == true,
            "the import sample contains a compressed personal comparison");
        current[RunHistoryLabels.ComparisonName] = nested;
        Reject<InvalidDataException>(RunBundle.Create(current.ToJsonString(), null).File);
    }

    private static void CheckReplayModifiers(SavedRun source, FloorReference reference, byte[] original)
    {
        var history = JsonNode.Parse(RunHistoryLabels.SerializeHistory(source.History))!;
        var checkpoint = JsonNode.Parse(original)!;
        foreach (var (target, valid) in new[] { ("CHARACTER.IRONCLAD", true), ("CHARACTER.MISSING", false), (null, false) })
        {
            var modifier = new JsonObject { ["id"] = "MODIFIER.CHARACTER_CARDS" };
            if (target != null)
                modifier["props"] = new JsonObject { ["model_ids"] = new JsonArray(new JsonObject { ["name"] = "CharacterModel", ["value"] = target }) };
            // Match the history and checkpoint so the settings equality check cannot mask a missing dependency.
            history["modifiers"] = new JsonArray(modifier);
            checkpoint["modifiers"] = history["modifiers"]!.DeepClone();
            var run = new SavedRun(JsonSerializationUtility.FromJson<RunHistory>(history.ToJsonString()).SaveData!);
            Assert(HistoryReplay.Compatible(run.History) && HistoryReplay.CanReplay(run.History) == valid,
                $"Play again checks the Character Cards target ({target ?? "absent"})");
            var loaded = false;
            try
            {
                FloorReplay.Decode(run, 2, reference, JsonSerializer.SerializeToUtf8Bytes(checkpoint));
                loaded = true;
            }
            catch (InvalidDataException) { }
            Assert(loaded == valid, $"room replay checks the archived Character Cards target ({target ?? "absent"})");
        }
    }

    private static async Task CheckFloorReplay(string root)
    {
        var manager = RunManager.Instance;
        var saves = SaveManager.Instance;
        var game = NGame.Instance!;
        Assert(File.ReadAllBytes(SwitchCheckpoint).SequenceEqual(File.ReadAllBytes(Path.Combine(root, "before-disposable.save"))) &&
            File.ReadAllBytes(ReplayProgressPath).SequenceEqual(File.ReadAllBytes(Path.Combine(root, "before-progress.save"))) &&
            saves.LoadRunSave().Success, "the original Continue and progress survive a restart during disposable play");
        saves.DeleteCurrentRun();
        game.MainMenu!.RefreshButtons();
        var origin = new ReplayProfiles().Origin;
        var name = saves.GetAllRunHistoryNames().Single();
        var source = new SavedRun(saves.LoadRunHistory(name).SaveData!);
        var reference = FloorReference.Find(source.Records, 2)!.Value;
        var historyPath = Path.Combine(Path.GetDirectoryName(SwitchCheckpoint)!, "history", name);
        var originalHistory = File.ReadAllBytes(historyPath);
        var storage = ModStorage.For(ModEntry.Id);
        var pack = $"floor/{reference.Run:N}/pack";
        var originalPack = storage.ReadBytes(pack)!;
        CheckFloorCredit(source);
        var visit = ReplayVisit.FromHistory(source, 2);
        Task<RunState> Launch() => HistoryReplay.StartFloor(visit.Replay, new(origin, origin));
        ReplayProfiles.Choice OtherSlot() => new(origin, new ReplayProfiles().Slots.Single(s => s.Number == 3));
        SerializableRun? Cached() => (AccessTools.Field(typeof(NMainMenu), "_readRunSaveResult")
            .GetValue(game.MainMenu!) as ReadSaveResult<SerializableRun>)?.SaveData;
        Task Continue() => (Task)AccessTools.Method(typeof(NMainMenu), "OnContinueButtonPressedAsync").Invoke(game.MainMenu, null)!;

        Assert(manager.ActionQueueSet == null && origin.CanStart, "floor replay starts cold with no run services or Continue");
        Assert(visit.Hp(ReplayPoint.Entry) != null, "the selected entry has a readable preview");
        File.Move(historyPath, historyPath + ".hidden");
        try { await Launch(); throw new Exception("Expected a missing history after preview."); }
        catch (InvalidDataException) { }
        finally { File.Move(historyPath + ".hidden", historyPath); }
        Assert(!manager.IsInProgress && !saves.HasRunSave && saves.CurrentProfileId == origin.Number && !HistoryReplay.Launching,
            "launch rechecks the previewed entry before starting a replay");
        var backup = SwitchCheckpoint + ".backup";
        var original = FloorArchive.Open(reference.Run).Read(reference.Id)!;
        CheckReplayModifiers(source, reference, original);
        File.WriteAllBytes(backup, original);
        await ExpectFailure(Launch);
        Assert(!File.Exists(SwitchCheckpoint) && File.Exists(backup), "backup-only slot blocks launch");
        saves.DeleteCurrentRun();

        var originalProgress = saves.Progress;
        var destination = OtherSlot();
        Assert(destination.Destination is { CanStart: true, Id: null }, "an empty profile can receive a floor replay");
        void InterruptSwitch(int profile)
        {
            if (profile == 3) throw new InvalidOperationException("switch failure");
        }
        saves.ProfileIdChanged += InterruptSwitch;
        try { await HistoryReplay.StartFloor(new(source, 2), destination); throw new Exception("Expected interrupted activation."); }
        catch (InvalidOperationException ex) when (ex.Message == "switch failure") { }
        finally { saves.ProfileIdChanged -= InterruptSwitch; }
        Assert(saves.CurrentProfileId == origin.Number && saves.Progress == originalProgress,
            "interrupted profile activation restores the origin before run setup");

        var disk = (RunSaveManager)AccessTools.Field(typeof(SaveManager), "_runSaveManager").GetValue(saves)!;
        var field = AccessTools.Field(typeof(RunSaveManager), "_saveStore");
        var store = field.GetValue(disk);
        field.SetValue(disk, new MockGodotFileIo("failed") { ShouldFailWrites = true });
        try { await HistoryReplay.StartFloor(new(source, 2), OtherSlot()); throw new Exception("Expected a failed first write."); }
        catch (InvalidOperationException ex) when (ex.Message == "Simulated write failure") { }
        finally { field.SetValue(disk, store); }
        Assert(saves.CurrentProfileId == origin.Number && saves.Progress == originalProgress &&
            !manager.IsInProgress && !saves.HasRunSave && Cached() == null && !HistoryReplay.Launching,
            "cold write failure returns to the menu without a phantom Continue");

        disk.Saved += FailSavedCallback;
        try { await Launch(); throw new Exception("Expected a failed Saved callback."); }
        catch (InvalidOperationException ex) when (ex.Message == "callback failure") { }
        finally { disk.Saved -= FailSavedCallback; }
        await CheckRecovery("Saved callback");
        await CheckLiveDestination();
        var before = saves.Progress.FloorsClimbed;
        game.MainMenu!.AbandonRun();
        Assert(saves.Progress.FloorsClimbed == before, "menu abandonment credits no inherited floors");

        static void FailRoom() => throw new InvalidOperationException("room failure");
        manager.RoomEntered += FailRoom;
        try { await Launch(); throw new Exception("Expected a failed room load."); }
        catch (InvalidOperationException ex) when (ex.Message == "room failure") { }
        finally { manager.RoomEntered -= FailRoom; }
        var alternate = HistoryId.From(Cached()!.StartTime);
        new LiveMapPreference(RunCheckpoints.Require(Cached()!).RunId, source.HistoryId, source.HistoryId, false, false).Write();
        await CheckRecovery("room load", compare: false);
        var damage = saves.Progress.ArchitectDamage;
        var patch = new Harmony("seedline.checks.replay");
        var submit = AccessTools.Method(typeof(StatsManager), nameof(StatsManager.IncrementArchitectDamage));
        var intercept = AccessTools.Method(typeof(Checks), nameof(CaptureDamage));
        patch.Patch(submit, prefix: new HarmonyMethod(intercept));
        try { manager.OnEnded(isVictory: true); }
        finally { patch.Unpatch(submit, intercept); }
        Assert(submittedDamage == 17 && saves.Progress.ArchitectDamage == damage + 17,
            "victory credits and submits only the new A7 floor");
        await game.ReturnToMainMenu();

        async Task CheckRewindConflict(Func<Task> start)
        {
            // A loaded Rewind without a working bridge cannot suspend its checkpoint writes.
            var mods = (ICollection<Mod>)ModManager.Mods;
            var rewind = new Mod { path = "Rewind", state = ModLoadState.Loaded, manifest = new() { id = "Rewind" } };
            var current = manager.DebugOnlyGetState();
            mods.Add(rewind);
            try
            {
                var attempt = start();
                var fading = game.Transition.InTransition;
                await ExpectFailure(() => attempt);
                Assert(!fading && manager.DebugOnlyGetState() == current && !DisposableReplay.Active && !HistoryReplay.Launching,
                    $"Rewind conflict blocks disposable replay from {(current == null ? "history" : "the live map")} before fading");
            }
            finally { mods.Remove(rewind); }
        }

        async Task CheckLiveDestination()
        {
            var active = manager.DebugOnlyGetState()!;
            var path = SwitchCheckpoint;
            var bytes = File.ReadAllBytes(path);
            var map = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance!;
            map.IsTraveling = true;
            await ExpectFailure(() => HistoryReplay.StartFloor(new(active, 2), null));
            map.IsTraveling = false;
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert(!FloorReplay.CanLeave(active), "unreadable Continue cannot authorize leaving play");
            File.WriteAllBytes(path, original);
            await ExpectFailure(() => HistoryReplay.StartFloor(new(active, 2), null));
            File.WriteAllBytes(path, bytes);
            await ExpectFailure(() => HistoryReplay.StartFloor(new(active, 2), new(origin, origin)));
            var records = RunCheckpoints.Require(active).Comparison.Records;
            var opening = FloorReference.Find(source.Records, 1)!.Value;
            var earlier = FloorReplay.LiveCheckpoints(active)[(1, ReplayPoint.Entry)];
            Assert(earlier == new FloorReplay.LiveCheckpoint(opening.Run, source.History.StartTime, opening.Id) &&
                !FloorReplay.LiveCheckpoints(active).ContainsKey((2, ReplayPoint.Victory)),
                "the fork offers the original opening but not the source's later victory");
            records.Remove("replay_prefix", out var prefix);
            Assert(FloorReplay.LiveCheckpoints(active)[(1, ReplayPoint.Entry)] == earlier,
                "an older fork recovers earlier rooms from its exact source history");
            var link = records["replay_source"]!;
            var revision = (string)link["history_revision"]!;
            link["history_revision"] = Guid.NewGuid().ToString();
            try { await HistoryReplay.StartFloor(new(active, 1), null); throw new Exception("Expected missing inherited entry."); }
            catch (InvalidDataException) { }
            Assert(manager.DebugOnlyGetState() == active && !HistoryReplay.Launching && FloorReplay.CanLeave(active),
                "stale Continue, same profile and a replaced source fail before leaving the run");
            link["history_revision"] = revision;
            records["replay_prefix"] = prefix;

            await FloorArchive.Pending;
            await CheckRewindConflict(() => HistoryReplay.StartFloor(new(active, 2), null));
            var interrupted = HistoryReplay.StartFloor(new(active, 2), null);
            Assert(game.Transition.InTransition, "live replay starts its wipe before leaving play");
            map.IsTraveling = true;
            try { await ExpectFailure(() => interrupted); }
            finally { map.IsTraveling = false; }
            Assert(manager.DebugOnlyGetState() == active && !game.Transition.InTransition &&
                game.Transition.MouseFilter == Godot.Control.MouseFilterEnum.Ignore && FloorReplay.CanLeave(active),
                "travel during the wipe reveals the original run and releases input");

            saves.ProfileIdChanged += InterruptSwitch;
            try { await HistoryReplay.StartFloor(new(active, 2), OtherSlot()); throw new Exception("Expected interrupted activation."); }
            catch (InvalidOperationException ex) when (ex.Message == "switch failure") { }
            finally { saves.ProfileIdChanged -= InterruptSwitch; }
            Assert(game.MainMenu != null && !manager.IsInProgress && saves.CurrentProfileId == origin.Number &&
                bytes.SequenceEqual(File.ReadAllBytes(path)), "failed live replay activation restores the menu and Continue");
            await Continue();
            active = manager.DebugOnlyGetState()!;
            bytes = File.ReadAllBytes(path);
            var replay = await HistoryReplay.StartFloor(new(active, 2), OtherSlot());
            link = RunCheckpoints.Require(replay).Comparison.Records["replay_source"]!;
            Assert(saves.CurrentProfileId == 3 && saves.HasRunSave && replay.TotalFloor == 2 &&
                LiveMapComparison.ActivePartner == null && link["history"] == null && link["history_revision"] == null &&
                (string?)link["run_id"] == RunCheckpoints.Require(active).RunId.ToString() &&
                bytes.SequenceEqual(File.ReadAllBytes(path)), "a saved live replay has its own Continue and no invented history");
            Assert(FloorReplay.LiveCheckpoints(replay)[(1, ReplayPoint.Entry)] == earlier &&
                RunCheckpoints.Require(FloorReplay.Resolve(replay, 1)).RunId == opening.Run,
                "a second fork from the live run still resolves the original opening");
            await game.ReturnToMainMenu();
            saves.DeleteCurrentRun();
            saves.SwitchProfileId(origin.Number);
            saves.InitProgressData();
            saves.InitPrefsData();
            await game.ReturnToMainMenu();
        }

        async Task CheckRecovery(string step, bool compare = true)
        {
            Assert(!manager.IsInProgress && !HistoryReplay.Launching && manager.SavedMapsToLoad == null &&
                manager.MapDrawingsToLoad == null && saves.HasRunSave && Cached() is { IsCustomGame: true },
                $"failed {step} leaves the committed fork in the menu cache");
            var recoveredId = RunCheckpoints.Require(Cached()!).RunId;
            await Continue();
            Assert(LiveMapComparison.ActivePartner?.HistoryId == (compare ? source.HistoryId : null),
                $"Continue honors the comparison setting after the failed {step}");
            Assert(RunCheckpoints.Require(manager.DebugOnlyGetState()!).RunId == recoveredId,
                $"the menu can resume the fork after the failed {step}");
        }

        async Task CheckCrossProfile(JsonNode localLink)
        {
            async Task ReturnToOrigin()
            {
                saves.SwitchProfileId(origin.Number);
                saves.InitProgressData();
                saves.InitPrefsData();
                await game.ReturnToMainMenu();
            }

            var originPath = SwitchCheckpoint;
            var originBytes = File.ReadAllBytes(originPath);
            var originalFloors = saves.Progress.FloorsClimbed;
            var originalTime = saves.Progress.TotalPlaytime;
            var choice = OtherSlot();
            await ExpectFailure(() => HistoryReplay.StartFloor(new(source, 2), choice with
            {
                Destination = choice.Destination with { Id = "replaced" }
            }));
            disk.Saved += FailSavedCallback;
            try { await HistoryReplay.StartFloor(new(source, 2), choice); throw new Exception("Expected a failed Saved callback."); }
            catch (InvalidOperationException ex) when (ex.Message == "callback failure") { }
            finally { disk.Saved -= FailSavedCallback; }
            Assert(saves.CurrentProfileId == 3 && Cached() is { IsCustomGame: true } && !manager.IsInProgress,
                "a committed write keeps the destination active after a throwing callback");
            var otherBackup = SwitchCheckpoint + ".backup";
            game.MainMenu!.AbandonRun();
            Assert(saves.Progress.FloorsClimbed == 0, "immediate menu abandonment credits no inherited visits");
            await ReturnToOrigin();

            choice = OtherSlot();
            File.WriteAllBytes(otherBackup, originBytes);
            try
            {
                await ExpectFailure(() => HistoryReplay.StartFloor(new(source, 2), choice));
                Assert(saves.CurrentProfileId == origin.Number && originBytes.SequenceEqual(File.ReadAllBytes(otherBackup)),
                    "a newly occupied backup-only destination blocks the confirmed choice");
            }
            finally { File.Delete(otherBackup); }
            var other = await HistoryReplay.StartFloor(new(source, 2), choice);
            var crossLink = RunCheckpoints.Require(other).Comparison.Records["replay_source"]!;
            var locator = crossLink["history"]!.Deserialize<HistoryId>()!;
            var viewed = FloorReplay.Parent(crossLink, 3)!;
            Assert(FloorReplay.Resolve(viewed, 2).Revision == reference.Revision,
                "a foreign comparison visit resolves in its owning profile");
            Assert(LiveMapComparison.ActivePartner?.HistoryId == locator &&
                FloorReplay.Parent(localLink, origin.Number)?.HistoryId == locator,
                "a relative parent belongs to the fork owner when viewed from another profile");
            Assert(saves.CurrentProfileId == 3 && locator == source.HistoryId with { Profile = origin.Number } &&
                await PlayFloor(other) == File.ReadAllText(Path.Combine(root, "control.json")),
                "a busy origin can replay the same encounter into another profile with the parent pinned");
            await game.ReturnToMainMenu();
            await ReturnToOrigin();
            Assert(FloorReplay.Parent(crossLink, 3)?.HistoryId == source.HistoryId,
                "the viewer's profile resolves to the local history");
            Assert(originBytes.SequenceEqual(File.ReadAllBytes(originPath)) && saves.Progress.FloorsClimbed == originalFloors &&
                saves.Progress.UniqueId == origin.Id && saves.Progress.TotalPlaytime == originalTime,
                "cross-profile replay preserves the origin's Continue and progress");
        }

        var run = await Launch();
        var live = RunCheckpoints.Require(run);
        var save = saves.LoadRunSave().SaveData!;
        var state = RunCheckpoints.Require(save);
        var records = state.Comparison.Records;
        var archived = JsonNode.Parse(original)!;
        var inherited = archived["seedline"]!["comparison"]!;
        string[] retained = ["map_coords", "inventories", "offers", "potion_belts", "floor_times", "floor_times_ms", "elapsed_ms", "reload_locations"];
        Assert(inherited["trace_path"] != null && retained.All(key =>
            inherited[key] != null && JsonNode.DeepEquals(inherited[key], records[key])),
            "the fork retains the original route, inventory, offers, clocks and reload locations");
        var parent = records["replay_source"]!;
        Assert(LiveMapComparison.ActivePartner?.HistoryId == source.HistoryId,
            "a floor replay defaults to the immediate parent");
        var entry = ComparisonState.FloorEntries(records).Single();
        Assert(run.IsCustomGame && live.ExplicitSeed && live.RunId == state.RunId && state.RunId != reference.Run &&
            save.StartTime != source.History.StartTime && (int)archived["num_reloads"]! == 1 &&
            (int)parent["reloads"]! == 1 && save.NumReloads == 1 && live.Attempt!.Reload == 1 &&
            (int)parent["floor"]! == 2 && parent["history"]!.Deserialize<HistoryId>() == source.HistoryId &&
            (string?)parent["run_id"] == reference.Run.ToString() && (string?)parent["history_revision"] == reference.Revision.ToString() &&
            entry.Floor == 2 && entry.Id != reference.Id && run.TotalFloor == 2 && records["trace_path"] == null &&
            state.CrystalSphere == CrystalSphereObservations.Empty && !File.Exists(backup),
            "one real rewrite forks identity, entry, trace and immediate source while retaining the route");
        await FloorArchive.Pending;
        var archive = FloorArchive.Open(state.RunId);
        var startingBytes = File.ReadAllBytes(SwitchCheckpoint);
        Assert(startingBytes.SequenceEqual(archive.Read(entry.Id)!), "the fork archives its own starting write");
        await ExpectFailure(Launch);
        Assert(await PlayFloor(run) == File.ReadAllText(Path.Combine(root, "control.json")),
            "the fork matches normal Continue through the reshuffle in the same encounter");

        var player = run.Players[0];
        var combat = player.PlayerCombatState!;
        var card = combat.Hand.Cards.First(c => c.Id.Entry is "STRIKE_IRONCLAD" or "DEFEND_IRONCLAD");
        var target = card.Id.Entry == "STRIKE_IRONCLAD" ? player.Creature.CombatState!.Enemies[0] : null;
        var energy = combat.Energy;
        manager.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(card, target));
        await WaitForFloor(() => combat.Energy < energy && !manager.ActionExecutor.IsRunning, "divergent play");
        await game.ReturnToMainMenu();
        await CheckCrossProfile(parent);
        await CheckDisposable();

        async Task CheckDisposable()
        {
            await WaitForFloor(() => !game.Transition.InTransition, "menu before disposable replay");
            Assert(new ReplayProfiles().Slots.All(s => !s.CanStart), "disposable replay needs no free slot");
            var progress = saves.Progress;
            var character = source.History.Players[0].Character;
            progress.GetOrCreateCharacterStats(character);
            var snapshot = JsonSerializationUtility.ToJson(progress.ToSerializable());
            var paths = new[] { SwitchCheckpoint, backup, ReplayProgressPath,
                Godot.ProjectSettings.GlobalizePath(saves.GetProfileScopedPath("replays/latest.mcr")) };
            static byte[]? Read(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
            var before = paths.Select(Read).ToArray();
            var histories = saves.GetAllRunHistoryNames().Order().ToArray();
            Task<RunState> Start() => HistoryReplay.StartFloor(new(source, 2), null);
            void Unchanged(string exit)
            {
                Assert(!DisposableReplay.Active && saves.Progress == progress &&
                    JsonSerializationUtility.ToJson(progress.ToSerializable()) == snapshot &&
                    paths.Select(Read).Zip(before).All(p => p.First == null ? p.Second == null :
                        p.Second != null && p.First.SequenceEqual(p.Second)) &&
                    histories.SequenceEqual(saves.GetAllRunHistoryNames().Order()) && Cached()?.StartTime == save.StartTime,
                    $"disposable {exit} preserves Continue, history, progress and combat replay");
            }

            await CheckRewindConflict(Start);
            await CheckRewindConflict(() => HistoryReplay.Start(source, null));
            Unchanged("Rewind conflict");

            await HistoryReplay.Start(source, null);
            var fresh = manager.DebugOnlyGetState()!;
            Assert(DisposableReplay.Active && !manager.ShouldSave && !manager.CombatReplayWriter.IsEnabled &&
                fresh.IsCustomGame && fresh.TotalFloor == 1 && fresh.CurrentRoom?.ModelId == ModelDb.GetId<Neow>() &&
                fresh.Rng.StringSeed == source.History.Seed && RunCheckpoints.Require(fresh).Comparison.Records["replay_source"] == null &&
                LiveMapComparison.ActivePartner?.HistoryId == source.HistoryId && saves.Progress != progress,
                "disposable Play again starts fresh at Neow with all slots occupied and compares with the source");
            saves.Progress.GetOrCreateCharacterStats(character).MaxAscension++;
            await saves.SaveRun(null);
            await game.ReturnToMainMenu();
            Unchanged("Play again");

            manager.RoomEntered += FailRoom;
            try { await Start(); throw new Exception("Expected a failed disposable room load."); }
            catch (InvalidOperationException ex) when (ex.Message == "room failure") { }
            finally { manager.RoomEntered -= FailRoom; }
            Unchanged("launch failure");

            foreach (var victory in new bool?[] { null, false, true })
            {
                var trial = await Start();
                var trialId = RunCheckpoints.Require(trial).RunId;
                Assert(DisposableReplay.Active && !manager.ShouldSave && !manager.CombatReplayWriter.IsEnabled &&
                    LiveMapComparison.ActivePartner?.HistoryId == source.HistoryId && saves.Progress != progress,
                    "disposable replay has an isolated profile and still compares with its source");
                saves.Progress.GetOrCreateCharacterStats(character).MaxAscension++;
                await saves.SaveRun(null);
                if (victory == null)
                {
                    Assert(await PlayFloor(trial) == File.ReadAllText(Path.Combine(root, "control.json")),
                        "disposable combat agrees with normal Continue");
                    await game.ReturnToMainMenu();
                }
                else
                {
                    NRun.Instance!.ShowGameOverScreen(manager.OnEnded(victory.Value));
                    await WaitForFloor(() => game.MainMenu != null && !game.Transition.InTransition, "end disposable replay");
                }
                await FloorArchive.Pending;
                Assert(storage.List($"floor/{trialId:N}").Count == 0, "no disposable archive");
                Unchanged(victory?.ToString() ?? "exit");
            }
        }

        new LiveMapPreference(state.RunId, alternate, source.HistoryId, true).Write();
        await Continue();
        Assert(LiveMapComparison.ActivePartner?.HistoryId == alternate, "Continue respects a manually selected partner");
        var resumed = manager.DebugOnlyGetState()!;
        var continuedState = RunCheckpoints.Require(resumed);
        Assert(continuedState.RunId == state.RunId && resumed.TotalFloor == 2 &&
            saves.LoadRunSave().SaveData!.NumReloads == save.NumReloads + 1 &&
            JsonNode.DeepEquals(continuedState.Comparison.Records["reload_locations"], JsonNode.Parse("""[[1,"entry",1],[2,"entry",1]]""")),
            "Continue adds one reload at the fork's entry and keeps the earlier reload");
        var intact = File.ReadAllBytes(SwitchCheckpoint);
        Assert(RunCheckpoints.Require(FloorReplay.Resolve(resumed, 1)).RunId == reference.Run,
            "Continue resolves earlier rooms independently of the manually selected partner");
        var scratch = await HistoryReplay.StartFloor(new(resumed, 2), null);
        Assert(DisposableReplay.Active && !manager.ShouldSave && scratch.TotalFloor == 2 &&
            LiveMapComparison.ActivePartner == null && intact.SequenceEqual(File.ReadAllBytes(SwitchCheckpoint)),
            "a live disposable replay leaves the active save intact even with all profiles occupied");
        await game.ReturnToMainMenu();
        await Continue();
        Assert(RunCheckpoints.Require(manager.DebugOnlyGetState()!).RunId == state.RunId, "Continue returns to the original run");
        var climbed = saves.Progress.FloorsClimbed;
        manager.Abandon();
        await WaitForFloor(() => manager.HasRunEnded && !saves.HasRunSave, "finish floor replay");
        await FloorArchive.Pending;
        var result = saves.LoadRunHistory($"{save.StartTime}.run").SaveData!;
        var ended = RunHistoryLabels.ComparisonRecords(result)!;
        Assert(saves.Progress.FloorsClimbed == climbed + 1 && result.IsCustomGame && result.WasAbandoned && result.MapPointHistory.Sum(a => a.Count) == 2 &&
            (string?)ended["run_id"] == state.RunId.ToString() && JsonNode.DeepEquals(ended["replay_source"], parent) &&
            ended["replay_prefix"] == null && ComparisonState.FloorEntries(ended).Single() == entry && startingBytes.SequenceEqual(archive.Read(entry.Id)!) &&
            originalHistory.SequenceEqual(File.ReadAllBytes(historyPath)) && originalPack.SequenceEqual(storage.ReadBytes(pack)!),
            "independent history keeps the fork entry and parent while source history and pack remain byte-exact");

        var fork = new SavedRun(result);
        var legacy = JsonNode.Parse(startingBytes)!;
        legacy["seedline"]!["comparison"]!.AsObject().Remove("replay_prefix");
        var recovered = FloorReplay.Decode(fork, 2, FloorReference.Find(ended, 2)!.Value, JsonSerializer.SerializeToUtf8Bytes(legacy));
        RunCheckpoints.Fork(recovered, null, null, 2, save.StartTime + 1);
        var prefix = RunCheckpoints.Require(recovered).Comparison.Records["replay_prefix"]!.AsArray();
        Assert(ComparisonState.FloorEntries(prefix.Single()!.AsObject()).Single().Id == FloorReference.Find(source.Records, 1)!.Value.Id,
            "a new live fork preserves the opening recovered from an older archived replay");
        var oldRecords = legacy["seedline"]!["comparison"]!.AsObject();
        Assert(FloorReplay.LegacyPrefix(oldRecords, 3) == null &&
            JsonNode.DeepEquals(FloorReplay.LegacyPrefix(oldRecords, 3, prefix), prefix),
            "another profile can reuse known earlier rooms without resolving a relative history in the wrong profile");
        var (next, revision) = FloorReplay.Resolve(fork, 2);
        RunCheckpoints.Fork(next, fork.HistoryId, revision, 2, save.StartTime + 1);
        var link = RunCheckpoints.Require(next).Comparison.Records["replay_source"]!;
        Assert(FloorReplay.Parent(link, 0)?.HistoryId == fork.HistoryId, "a second fork pairs with its immediate parent");
        link["history_revision"] = Guid.NewGuid().ToString();
        Assert(FloorReplay.Parent(link, 0) == null, "a different ending of the same run cannot replace the parent");

        await game.ReturnToMainMenu();
        await WaitForFloor(() => !game.Transition.InTransition, "menu before victory replay");
        var victoryRun = await HistoryReplay.StartFloor(new(source, 2), new(origin, origin), ReplayPoint.Victory);
        await WaitForFloor(() => NOverlayStack.Instance?.Peek() is NRewardsScreen, "victory rewards");
        var victorySave = saves.LoadRunSave().SaveData!;
        Assert(victorySave.NumReloads == 1 &&
            JsonNode.DeepEquals(RunCheckpoints.Require(victorySave).Comparison.Records["reload_locations"], inherited["reload_locations"]),
            "starting after combat inherits reloads without adding a victory reload");
        Assert(victoryRun.TotalFloor == 2 && victoryRun.CurrentRoom is CombatRoom { IsPreFinished: true } &&
            victorySave.PreFinishedRoom != null && !CombatManager.Instance.IsInProgress &&
            ScoreUtility.CalculateScore(victorySave, false) == 0, "victory opens rewards without replaying or crediting combat");
        var beforeVictory = saves.Progress.FloorsClimbed;
        await game.ReturnToMainMenu();
        game.MainMenu!.AbandonRun();
        await FloorArchive.Pending;
        var victoryHistory = new SavedRun(saves.LoadRunHistory($"{victorySave.StartTime}.run").SaveData!);
        Assert(saves.Progress.FloorsClimbed == beforeVictory && FloorReference.Find(victoryHistory.Records, 2) == null &&
            FloorReplay.Resolve(victoryHistory, 2, ReplayPoint.Victory).Save.PreFinishedRoom != null &&
            OnlyPack(RunCheckpoints.Require(victorySave).RunId), "a victory-only fork keeps its own replayable victory and no inherited entry");

        await CheckImportedReplay();
        async Task CheckImportedReplay()
        {
            var path = Path.Combine(root, "shared.seedline");
            var personal = saves.GetAllRunHistoryNames().Order().ToArray();
            var stats = JsonSerializationUtility.ToJson(saves.Progress.ToSerializable());
            var exported = await RunBundle.Export(source, path);
            CheckImportCompatibility(root, source, reference, File.ReadAllBytes(path));
            var (file, checkpoints, outcome) = RunBundle.Import(path);
            var imported = HistoryLibrary.Current.LoadInspectable(file, source.History.StartTime)!;
            Assert(exported == (path, 3, 3) && outcome == ImportOutcome.New && checkpoints == 3 &&
                file.Source == HistorySource.Imported && imported.HistoryId.File == file &&
                FloorReplay.Resolve(imported, 2, ReplayPoint.Victory).Save.PreFinishedRoom != null &&
                RunComparisonData.Problems(imported.Setup, source.Setup).Length == 0 &&
                personal.SequenceEqual(saves.GetAllRunHistoryNames().Order()) && originalHistory.SequenceEqual(File.ReadAllBytes(historyPath)) &&
                stats == JsonSerializationUtility.ToJson(saves.Progress.ToSerializable()) && !saves.HasRunSave,
                "sharing both entries and the victory makes a comparable copy without adding personal history, progress or Continue");

            var checkpoint = JsonNode.Parse(original)!;
            var player = checkpoint["players"]![0]!;
            bool CanDecode()
            {
                try { FloorReplay.Decode(imported, 2, reference, JsonSerializer.SerializeToUtf8Bytes(checkpoint)); }
                catch (InvalidDataException) { return false; }
                return true;
            }
            foreach (var (slots, upgrades, valid) in new[] {
                (0, 0, true), (255, 255, true), (-1, 0, false), (256, 0, false), (0, -1, false), (0, 256, false) })
            {
                player["max_potion_slot_count"] = slots;
                player["deck"]![0]!["current_upgrade_level"] = upgrades;
                Assert(CanDecode() == valid, $"imported checkpoint checks inventory independently of history ({slots} slots, {upgrades} upgrades)");
            }
            player["deck"]![0]!["current_upgrade_level"] = 0;
            var tooth = JsonNode.Parse("""
                {"id":"RELIC.ARCHAIC_TOOTH","props":{"cards":[{"name":"StarterCard","value":{"id":"CARD.BASH"}}]}}
                """)!;
            player["relics"]!.AsArray().Add(tooth);
            Assert(CanDecode(), "an imported checkpoint can include a relic with a stored card");
            tooth["props"]!["cards"]![0]!["value"]!["current_upgrade_level"] = 256;
            Assert(!CanDecode(), "the upgrade limit includes cards restored by relics");

            var historyOnly = Path.Combine(root, "history-only.seedline");
            File.WriteAllBytes(historyOnly, RunBundle.Create(RunHistoryLabels.SerializeHistory(source.History), null).File);
            var (copyFile, count, copyOutcome) = RunBundle.Import(historyOnly);
            var copy = HistoryLibrary.Current.LoadInspectable(copyFile)!;
            Assert(copyOutcome == ImportOutcome.New && count == 0 && copyFile != file && copy.IsSharedCopyOf(imported) && source.IsSharedCopyOf(copy),
                "different checkpoint coverage does not make another playthrough");
            Assert(RunBundle.Import(path) == (file, 3, ImportOutcome.Existing), "reimporting the full file opens the existing three-checkpoint copy");
            copy.Records!["history_revision"] = Guid.NewGuid().ToString();
            Assert(!copy.IsSharedCopyOf(imported), "another ending of the same run is a distinct playthrough");
            copy.Records.Remove("history_revision");
            var legacy = HistoryLibrary.Current.LoadInspectable(copyFile)!;
            legacy.Records!.Remove("history_revision");
            Assert(copy.IsSharedCopyOf(legacy), "identical legacy records are copies");
            legacy.Records["reloads"] = (int?)copy.Records["reloads"] + 1 ?? 1;
            Assert(!copy.IsSharedCopyOf(legacy), "legacy histories can differ despite matching run IDs and start times");
            storage.Delete($"imports/{copyFile.Name}");
            File.Delete(historyOnly);

            var branchPath = Path.Combine(root, "branch.seedline");
            await RunBundle.Export(victoryHistory, branchPath);
            var branchFile = RunBundle.Import(branchPath).File;
            var branch = HistoryLibrary.Current.LoadInspectable(branchFile)!;
            var result = FloorReplay.Resolve(branch, 2, ReplayPoint.Victory);
            RunCheckpoints.Fork(result.Save, branch.HistoryId, result.Revision, 2, result.Save.StartTime + 1);
            Assert(RunCheckpoints.Require(result.Save).Comparison.Records["replay_prefix"] == null,
                "an imported victory-only fork cannot borrow the exporter's earlier room from this account");
            storage.Delete($"imports/{branchFile.Name}");
            File.Delete(branchPath);

            await HistoryReplay.Start(imported, null);
            Assert(DisposableReplay.Active && LiveMapComparison.ActivePartner?.HistoryId == imported.HistoryId,
                "Play again follows the imported route rather than the identical personal run");
            await game.ReturnToMainMenu();
            var trial = await HistoryReplay.StartFloor(new(imported, 2), new(origin, origin));
            var parent = RunCheckpoints.Require(trial).Comparison.Records["replay_source"]!;
            Assert(FloorReplay.Parent(parent, 3)?.HistoryId == imported.HistoryId &&
                LiveMapComparison.ActivePartner?.HistoryId == imported.HistoryId,
                "room replay pins the imported parent independently of profile");
            await game.ReturnToMainMenu();
            await Continue();
            var active = manager.DebugOnlyGetState()!;
            await FloorArchive.Pending;
            var nested = FloorReplay.Resolve(active, 2);
            RunCheckpoints.Fork(nested, null, null, 2, nested.StartTime + 1);
            var prefix = RunCheckpoints.Require(nested).Comparison.Records["replay_prefix"]!.AsArray().Single()!;
            Assert(LiveMapComparison.ActivePartner?.HistoryId == imported.HistoryId &&
                RunCheckpoints.Require(FloorReplay.Resolve(active, 1)).RunId == reference.Run &&
                (string?)prefix["import"] == file.Name && (string?)prefix["history_revision"] == reference.Revision.ToString(),
                "Continue and a nested live replay retain the imported opening and revision");

            var stored = $"imports/{file.Name}";
            Assert(File.ReadAllBytes(path).SequenceEqual(storage.ReadBytes(stored)!) && storage.Delete(stored),
                "playing the import leaves the bundle byte-exact");
            try { await HistoryReplay.StartFloor(new(active, 1), null); throw new Exception("Expected a missing imported checkpoint."); }
            catch (InvalidDataException) { }
            Assert(manager.DebugOnlyGetState() == active && FloorReplay.Parent(parent, 0) == null &&
                FloorReplay.Resolve(source, 1).Revision == reference.Revision && originalPack.SequenceEqual(storage.ReadBytes(pack)!),
                "a missing import cannot borrow the identical personal checkpoint or interrupt the live run");
            Assert(storage.WriteBytes(stored, []) && RunBundle.Import(path) == (file, 3, ImportOutcome.Restored) &&
                FloorReplay.Parent(parent, 0)?.HistoryId == imported.HistoryId &&
                RunCheckpoints.Require(FloorReplay.Resolve(active, 1)).RunId == reference.Run,
                "restoring an empty copy reconnects the saved replay to its imported parent and earlier room");
            storage.Delete(stored);
            File.Delete(path);
            await game.ReturnToMainMenu();
            game.MainMenu!.AbandonRun();
        }

        // Archive the state after a hit in an event fight, before card rewards are generated.
        var eventRun = await HistoryReplay.StartFloor(new(source, 1), new(origin, origin));
        var point = eventRun.Map.GetPointsInRow(1).First();
        point.PointType = MapPointType.Unknown;
        eventRun.AddVisitedMapCoord(point.coord);
        var fight = new CombatRoom(ModelDb.Encounter<DenseVegetationEventEncounter>().ToMutable(), eventRun)
        {
            ParentEventId = ModelDb.Event<DenseVegetation>().Id,
            ShouldResumeParentEventAfterCombat = false
        };
        fight.MarkPreFinished();
        eventRun.AppendToMapPointHistory(point.PointType, RoomType.Event, fight.ParentEventId);
        eventRun.CurrentMapPointHistoryEntry!.Rooms.Add(new() { RoomType = fight.RoomType, ModelId = fight.ModelId });
        var owner = eventRun.Players[0];
        owner.AddRelicInternal(ModelDb.Relic<Planisphere>().ToMutable());
        owner.AddRelicInternal(ModelDb.Relic<MawBank>().ToMutable());
        var lamp = (LavaLamp)ModelDb.Relic<LavaLamp>().ToMutable();
        lamp.TookDamageThisCombat = true;
        owner.AddRelicInternal(lamp);
        owner.Creature.SetCurrentHpInternal(30);
        var gold = owner.Gold;
        await saves.SaveRun(fight, saveProgress: false);
        var eventStart = saves.LoadRunSave().SaveData!.StartTime;
        await game.ReturnToMainMenu();
        game.MainMenu!.AbandonRun();
        var eventHistory = new SavedRun(saves.LoadRunHistory($"{eventStart}.run").SaveData!);
        var replay = await HistoryReplay.StartFloor(new(eventHistory, 2), new(origin, origin), ReplayPoint.Victory);
        await WaitForFloor(() => NOverlayStack.Instance?.Peek() is NRewardsScreen, "event combat rewards");
        var restored = replay.Players[0];
        Assert(replay.BaseRoom is EventRoom && replay.CurrentRoom is CombatRoom { IsPreFinished: true } &&
            restored.Creature.CurrentHp == 30 && restored.Gold == gold && restored.GetRelic<LavaLamp>()!.TookDamageThisCombat,
            "after-combat replay restores the event without healing, paying gold or resetting Lava Lamp");
        await game.ReturnToMainMenu();
        await Continue();
        var continued = manager.DebugOnlyGetState()!.Players[0];
        Assert(continued.Creature.CurrentHp == 35 && continued.Gold == gold + 12 && !continued.GetRelic<LavaLamp>()!.TookDamageThisCombat,
            "Continue of the same replay retains vanilla event entry effects");
    }
}
