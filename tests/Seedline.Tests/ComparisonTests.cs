using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Seedline.Tests;

public sealed class ComparisonTests
{
    private static ComparisonState Started(bool complete = true)
    {
        var state = new ComparisonState(complete);
        state.EnterEnvironment(0, "v1.0.0/first", "0.1.10", [("Z", null), ("A", "1")]);
        return state;
    }

    private static JsonObject Offer() => JsonNode.Parse("""
        {"kind":"grant","at":null,"source":"test","address":"test","state":"closed",
         "items":[{"type":"gold","value":10}],"actions":[{"order":0,"items":[0],"result":"success"}]}
        """)!.AsObject();

    private static ComparisonState Read(JsonObject json)
    {
        using var document = JsonDocument.Parse(json.ToJsonString());
        return ComparisonState.Read(document.RootElement);
    }

    [Fact]
    public void RoundTripPreservesNestedRecordsAndRequiredEmptyArrays()
    {
        var state = Started();
        state.Offers.Add(Offer());
        state.RecordMapPoint(0, 0, 2, 3);
        var json = state.ToJson();
        Assert.True(JsonNode.DeepEquals(json, Read(json).ToJson()));
        var empty = new ComparisonState().ToJson();
        foreach (var name in new[] { "offers", "environments", "map_coords" })
            Assert.Empty(empty[name]!.AsArray());
        Assert.False(empty.ContainsKey("run_id"));
        Assert.False(empty.ContainsKey("reloads"));
        Assert.False(empty.ContainsKey("reload_locations"));
        Assert.False(empty.ContainsKey("event_menus"));
        Assert.False(empty.ContainsKey("combat_hp_loss"));
    }

    [Fact]
    public void CheckpointsAndHistoryOwnIndependentDeepCopies()
    {
        var live = Started();
        live.Offers.Add(Offer());
        var checkpoint = live.Copy();
        var frozen = checkpoint.ToJson();
        live.Offers[0]!["items"]![0]!["value"] = 99;
        live.Offers.Add(Offer());
        live.RecordMapPoint(1, 0, 5, 2);
        var restored = checkpoint.Copy();
        Assert.True(JsonNode.DeepEquals(frozen, restored.ToJson()));
        var id = Guid.NewGuid();
        var history = restored.ToHistory(id, 3);
        Assert.Equal(id.ToString(), history["run_id"]!.GetValue<string>());
        Assert.Equal(3, history["reloads"]!.GetValue<int>());
        history["offers"]![0]!["items"]![0]!["value"] = 123;
        Assert.True(JsonNode.DeepEquals(frozen, checkpoint.ToJson()));
        Assert.True(JsonNode.DeepEquals(frozen, restored.ToJson()));
    }

    [Fact]
    public void OnlyCommittedEntriesFollowTheSelectedCheckpoint()
    {
        var live = Started();
        var first = live.Copy();
        first.CaptureCheckpoint(2);
        Assert.Empty(ComparisonState.FloorEntries(live.Records));
        live.CommitCheckpoint(first);
        var backup = Read(live.ToJson());
        Assert.Null(backup.NewCheckpointId);

        var next = live.Copy();
        next.CaptureCheckpoint(4);
        live.CommitCheckpoint(next);
        var branch = backup.Copy();
        branch.CaptureCheckpoint(4);
        Assert.NotEqual(next.NewCheckpointId, branch.NewCheckpointId);
        var shared = (2, first.NewCheckpointId!.Value);
        Assert.Equal([shared], ComparisonState.FloorEntries(backup.Records));
        Assert.Equal([shared, (4, next.NewCheckpointId!.Value)], ComparisonState.FloorEntries(live.Records));
        Assert.Equal([shared, (4, branch.NewCheckpointId!.Value)], ComparisonState.FloorEntries(branch.Records));
    }

    [Fact]
    public void VictoryArchivesAreIndependentOfEntriesAndFollowTheCommittedBranch()
    {
        var live = Started();
        live.CaptureCheckpoint(2);
        var entry = live.NewCheckpointId!.Value;
        var victory = live.Copy();
        victory.CaptureCheckpoint(2, ReplayPoint.Victory);
        Assert.Empty(ComparisonState.FloorEntries(live.Records, ReplayPoint.Victory));
        live.CommitCheckpoint(victory);
        var saved = Read(live.ToJson());
        Assert.Null(saved.NewCheckpointId);
        Assert.Equal((2, entry), Assert.Single(ComparisonState.FloorEntries(saved.Records)));
        Assert.Equal((2, victory.NewCheckpointId!.Value), Assert.Single(ComparisonState.FloorEntries(saved.Records, ReplayPoint.Victory)));
        var branch = saved.Copy();
        branch.CaptureCheckpoint(2, ReplayPoint.Victory);
        Assert.NotEqual(victory.NewCheckpointId, Assert.Single(ComparisonState.FloorEntries(branch.Records, ReplayPoint.Victory)).Id);
        var broken = saved.ToJson();
        broken["floor_victories"]![0]![1] = "broken";
        var restored = Read(broken);
        Assert.Empty(ComparisonState.FloorEntries(restored.Records, ReplayPoint.Victory));
        Assert.Equal((2, entry), Assert.Single(ComparisonState.FloorEntries(restored.Records)));
    }

    [Fact]
    public void ForksKeepEarlierEntriesAndVictoriesInTheirOwnArchives()
    {
        var state = Started();
        state.CaptureCheckpoint(2);
        var entry = state.NewCheckpointId!.Value;
        state.CaptureCheckpoint(2, ReplayPoint.Victory);
        var victory = state.NewCheckpointId!.Value;
        state.CaptureCheckpoint(3);
        state.CaptureCheckpoint(3, ReplayPoint.Victory);
        var first = Guid.NewGuid();
        state.ForkCheckpoints(first, 10, 3, ReplayPoint.Victory);
        var forkVictory = state.NewCheckpointId!.Value;
        state.CaptureCheckpoint(5);
        Assert.Equal([forkVictory, state.NewCheckpointId!.Value], ComparisonState.PackOrder(state.Records));
        var second = Guid.NewGuid();
        state.ForkCheckpoints(second, 20, 5, ReplayPoint.Entry);

        var records = Read(state.ToJson()).Records;
        var prefix = records["replay_prefix"]!.AsArray();
        Assert.Equal(2, prefix.Count);
        Assert.Equal(first.ToString(), (string?)prefix[0]!["run_id"]);
        Assert.Equal((2, entry), Assert.Single(ComparisonState.FloorEntries(prefix[0]!.AsObject())));
        Assert.Equal((2, victory), Assert.Single(ComparisonState.FloorEntries(prefix[0]!.AsObject(), ReplayPoint.Victory)));
        Assert.Equal(second.ToString(), (string?)prefix[1]!["run_id"]);
        Assert.Empty(ComparisonState.FloorEntries(prefix[1]!.AsObject()));
        Assert.Equal((3, forkVictory), Assert.Single(ComparisonState.FloorEntries(prefix[1]!.AsObject(), ReplayPoint.Victory)));
        Assert.Equal(5, Assert.Single(ComparisonState.FloorEntries(records)).Floor);
        Assert.Empty(ComparisonState.FloorEntries(records, ReplayPoint.Victory));
    }

    [Fact]
    public void FloorSelectionUsesVisitNumbersAcrossGapsAndDistinguishesEndings()
    {
        var state = Started();
        state.CaptureCheckpoint(1);
        var first = state.NewCheckpointId!.Value;
        state.CaptureCheckpoint(3);
        var run = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var history = state.ToHistory(run, 0);
        Assert.Null(FloorReference.Find(history, 1));
        history["history_revision"] = revision.ToString();
        Assert.Equal(new FloorReference(run, revision, first), FloorReference.Find(history, 1));
        Assert.Null(FloorReference.Find(history, 2));
        var third = new FloorReference(run, revision, state.NewCheckpointId!.Value);
        Assert.Equal(third, FloorReference.Find(history, 3));
        history["history_revision"] = Guid.NewGuid().ToString();
        Assert.NotEqual(third, FloorReference.Find(history, 3));
        history["history_revision"] = 42;
        Assert.Null(FloorReference.Find(history, 3));
    }

    [Fact]
    public void ReplayCreditPreservesLegacyAndPostCombatCheckpoints()
    {
        var json = Started().ToJson();
        var source = new JsonObject { ["floor"] = 2, ["reloads"] = 0 };
        json["replay_source"] = source;
        Assert.True(JsonNode.DeepEquals(json, Read(json).Records));
        source["victory"] = true;
        source["seconds"] = (long)int.MaxValue + 1;
        source["wongo"] = 32;
        source["kills"] = 3;
        Assert.True(JsonNode.DeepEquals(json, Read(json).Records));
    }

    [Fact]
    public void BrokenArchiveReferencesDoNotInvalidateComparisonOrBlockNewEntries()
    {
        var saved = Started().ToJson();
        saved["floor_entries"] = new JsonArray(new JsonArray(1, "broken"));
        var restored = Read(saved);
        Assert.True(restored.Complete);
        Assert.Empty(ComparisonState.FloorEntries(restored.Records));
        restored.CaptureCheckpoint(2);
        Assert.Equal(2, Assert.Single(ComparisonState.FloorEntries(restored.Records)).Floor);
    }

    [Fact]
    public void EnvironmentsDeduplicateAdjacentValuesAndLocateChanges()
    {
        var state = Started();
        state.EnterEnvironment(1, "v1.0.0/first", "0.1.10", [("A", "1"), ("Z", null)]);
        Assert.Single(state.ToJson()["environments"]!.AsArray());
        state.Offers.Add(Offer());
        state.EnterEnvironment(2, "v1.0.0/first", "0.1.11", [("A", "1"), ("Z", null)]);
        var second = state.ToJson()["environments"]![1]!;
        Assert.Equal(2, second["reload"]!.GetValue<int>());
        Assert.Equal(1, second["from"]!.GetValue<int>());
        Assert.Equal("v1.0.0/first", state.SinglePlayedBuild);
        state.EnterEnvironment(3, "v1.0.0/hotfix", "0.1.11", []);
        state.EnterEnvironment(4, "v1.0.0/first", "0.1.10", [("Z", null), ("A", "1")]);
        Assert.Equal(4, state.ToJson()["environments"]!.AsArray().Count);
        Assert.Null(state.SinglePlayedBuild);
        Assert.True(JsonNode.DeepEquals(state.ToJson(), Read(state.ToJson()).ToJson()));
    }

    [Fact]
    public void MissingAndPartialProvenanceNeverEstablishWholeRunAgreement()
    {
        Assert.Null(new ComparisonState().SinglePlayedBuild);
        var partial = Started(false);
        Assert.Null(partial.SinglePlayedBuild);
        partial.EnterEnvironment(4, "v1.0.0/first", "0.1.10", []);
        Assert.Null(Read(partial.ToJson()).SinglePlayedBuild);
        Assert.False(partial.Complete);
    }

    [Fact]
    public void CoordinatesFollowHistoryIndicesAcrossActsWithoutInventingMissingPoints()
    {
        var state = Started();
        state.RecordMapPoint(0, 0, 3, 0);
        state.RecordMapPoint(2, 1, null, null);
        state.RecordMapPoint(2, 2, 4, 7);
        Assert.Equal("[[[3,0]],[],[null,null,[4,7]]]", state.ToJson()["map_coords"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(state.ToJson(), Read(state.ToJson()).ToJson()));
    }

    [Fact]
    public void FloorTimesKeepCheckpointBoundariesWithoutBackfillingOrStoringDurations()
    {
        var state = Started();
        state.RecordCombatVictory(0, 11, 11250);
        Assert.False(state.ToJson().ContainsKey("floor_times"));
        Assert.False(state.ToJson().ContainsKey("floor_times_ms"));
        state.RecordFloorEntry(1, 20, 20125);
        var checkpoint = Read(state.ToJson());
        state.RecordCombatVictory(1, 31, 31600);
        state.RecordFloorEntry(2, 45, 45600);
        Assert.Equal("[null,20]", checkpoint.ToJson()["floor_times"]!.ToJsonString());
        checkpoint.RecordCombatVictory(1, 33, 33900);
        var history = Read(checkpoint.ToJson()).ToHistory(Guid.NewGuid(), 1);
        Assert.Equal("[null,[20,33]]", history["floor_times"]!.ToJsonString());
        Assert.Equal("[null,[20125,33900]]", history["floor_times_ms"]!.ToJsonString());
        var legacy = state.ToJson();
        legacy.Remove("floor_times_ms");
        var resumed = Read(legacy);
        resumed.RecordCombatVictory(2, 46, 46400);
        Assert.False(resumed.ToJson().ContainsKey("floor_times_ms"));
        resumed.RecordFloorEntry(3, 47, 47700);
        Assert.Equal("[null,null,null,47700]", resumed.ToJson()["floor_times_ms"]!.ToJsonString());
    }

    [Fact]
    public void SequenceStepsPreserveHiddenAdvancementWithoutLoggingRolls()
    {
        var run = Read(Started().ToJson());
        var counter = RandomAddress.For("dish selection");
        run.RecordStep(0, counter, 0, 1, "reject", "UNKNOWN");
        Assert.Null(run.Records["sequence_steps"]);
        run.RecordStep(9, counter, 3, 4, "reject", "CLAM_ROLL");
        run.RecordStep(9, counter, 4, 5, "accept", "CAVIAR");
        var rows = Read(run.ToJson()).ToHistory(Guid.NewGuid(), 1)["sequence_steps"]!.AsArray();
        Assert.Equal(2, rows.Count);
        Assert.Equal(counter.Key, (string?)rows[1]![1]);
        Assert.Equal("reject", (string?)rows[0]![4]);
        Assert.Equal(4, (long)rows[1]![2]!);
    }

    [Fact]
    public void PotionCardsFollowTheirUseEvenWhenTheEffectOrdinalRepeats()
    {
        var state = Started();
        var counter = RandomAddress.For("potion effect", "BOTTLED_SONG");
        state.RecordStep(1, counter, 0, 1, "skip", "advanced");
        var first = state.RecordStep(2, counter, 1, 1, "use", "exempt")!.Value;
        state.RecordPotionCards(first, ["CARD.A"]);
        var checkpoint = state.Copy();
        state.RecordPotionCards(first, ["CARD.B", "CARD.A"]);
        var next = state.RecordStep(2, counter, 1, 2, "use", "advanced")!.Value;
        state.RecordPotionCards(next, ["CARD.D", "CARD.E", "CARD.F"]);
        var restored = Read(state.ToJson()).ToHistory(Guid.NewGuid(), 0);
        var uses = RoomSequenceStep.AtFloor(restored, 2);
        Assert.Equal(["CARD.A", "CARD.B", "CARD.A"], uses[0].Cards!.Select(c => (string)c!["id"]!));
        Assert.Equal(["CARD.D", "CARD.E", "CARD.F"], uses[1].Cards!.Select(c => (string)c!["id"]!));
        Assert.Single(RoomSequenceStep.AtFloor(checkpoint.Records, 2).Single().Cards!);
        Assert.Null(RoomSequenceStep.AtFloor(restored, 1).Single().Cards);
        restored.Remove("potion_cards");
        Assert.All(RoomSequenceStep.AtFloor(restored, 2), step => Assert.Null(step.Cards));
    }

    [Fact]
    public void PotionChoiceSurvivesReloadAndCannotMarkTwoCards()
    {
        var state = Started();
        var step = state.RecordStep(1, RandomAddress.For("potion effect", "ATTACK_POTION"), 0, 1, "use", "advanced")!.Value;
        var cards = state.RecordPotionCards(step, ["CARD.A", "CARD.B", "CARD.C"]);
        var pending = state.Copy();
        cards[2]!["chosen"] = true;
        var saved = Read(state.ToJson()).ToHistory(Guid.NewGuid(), 0);
        Assert.True((bool)RoomSequenceStep.AtFloor(saved, 1).Single().Cards![2]!["chosen"]!);
        Assert.Null(RoomSequenceStep.AtFloor(pending.Records, 1).Single().Cards![2]!["chosen"]);
        cards[0]!["chosen"] = true;
        Assert.Throws<InvalidDataException>(() => Read(state.ToJson()));
    }

    [Theory]
    [InlineData("1", "CARD.STRIKE", "use")]
    [InlineData("0", "POTION.ATTACK_POTION", "use")]
    [InlineData("0", "CARD.STRIKE", "skip")]
    public void RejectInvalidPotionCardLinks(string key, string id, string action)
    {
        var state = Started();
        state.RecordStep(1, RandomAddress.For("potion effect", "ATTACK_POTION"), 0, 1, action, "advanced");
        var json = state.ToJson();
        json["potion_cards"] = new JsonObject { [key] = new JsonArray(new JsonObject { ["id"] = id }) };
        Assert.Throws<InvalidDataException>(() => Read(json));
    }

    [Fact]
    public void TraceCutoffsAreFrozenPerAttempt()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var run = Started();
        var snapshot = run.Copy();
        snapshot.RecordTraceCutoff(first, 42);
        Assert.Null(run.Records["trace_path"]);
        var resumed = Read(snapshot.ToJson());
        resumed.RecordTraceCutoff(second, 3, 2);
        var history = Read(resumed.ToJson()).ToHistory(Guid.NewGuid(), 1);
        Assert.Equal($"[[\"{first}\",42],[\"{second}\",3,2]]", history["trace_path"]!.ToJsonString());
        Assert.Single(snapshot.Records["trace_path"]!.AsArray());
    }

    [Fact]
    public void PotionDropEvidenceFollowsTheCheckpointAndDoesNotInferOlderChecks()
    {
        var live = Read(Started().ToJson());
        Assert.False(live.ToJson().ContainsKey("potion_drops"));
        live.RecordPotionDrop(new JsonArray(0, 13, 1), 7, false);
        var saved = live.Copy();
        live.RecordPotionDrop(new JsonArray(0, 14, 0), 8, false);
        var resumed = Read(saved.ToJson());
        resumed.RecordPotionDrop(new JsonArray(0, 14, 0), 8, true);
        resumed.RecordPotionDrop(new JsonArray(0, 16, 0), null, true);
        var history = Read(resumed.ToJson()).ToHistory(Guid.NewGuid(), 1);
        Assert.Equal("[[[0,13,1],7,false],[[0,14,0],8,true],[[0,16,0],null,true]]",
            history["potion_drops"]!.ToJsonString());
    }

    [Fact]
    public void PotionBeltsPreserveSlotsAndCarryForwardOnlyAtRecordedCheckpoints()
    {
        var live = Started();
        Assert.False(live.ToJson().ContainsKey("potion_belts"));
        live.RecordPotionBelt(3, "entry", [null, null]);
        live.RecordPotionBelt(3, "ancient", [null, null, null]);
        live.RecordPotionBelt(4, "entry", ["POTION.A", null, "POTION.A"]);
        var checkpoint = Read(live.ToJson());
        live.RecordPotionBelt(4, "victory", ["POTION.A", null, null]);
        checkpoint.RecordPotionBelt(4, "victory", [null, null, "POTION.A"]);
        var restored = Read(checkpoint.ToJson());
        restored.RecordPotionBelt(5, "entry", [null, null, "POTION.A"]);
        restored.RecordPotionBelt(5, "victory", [null, null, "POTION.A"]);
        restored.RecordPotionBelt(6, "entry", ["POTION.A", null, "POTION.A"]);
        var history = restored.ToHistory(Guid.NewGuid(), 1);
        Assert.Equal("""[[3,"entry",[null,null]],[3,"ancient",[null,null,null]],[4,"entry",["POTION.A",null,"POTION.A"]],[4,"victory",[null,null,"POTION.A"]],[5,"entry"],[5,"victory"],[6,"entry",["POTION.A",null,"POTION.A"]]]""",
            history["potion_belts"]!.ToJsonString());
    }

    [Fact]
    public void WingedBootsUsesFollowTheRestoredCheckpointIntoHistory()
    {
        var live = Started();
        var before = live.ToJson();
        live.RecordWingedBootsUse(13);
        var after = live.ToJson();
        live.RecordWingedBootsUse(27);

        Assert.False(Read(before).ToJson().ContainsKey("winged_boots_floors"));
        var resumed = Read(after);
        resumed.RecordWingedBootsUse(13);
        resumed.RecordWingedBootsUse(29);
        Assert.Equal("[13,29]", resumed.ToHistory(Guid.NewGuid(), 1)["winged_boots_floors"]!.ToJsonString());
    }

    [Fact]
    public void MenuChoicesAndReloadLocationsFollowTheRestoredCheckpoint()
    {
        var live = Started();
        var menu = live.RecordMenu(new JsonArray(0, 11, 0), new JsonArray("leave", new JsonArray("trade", "POTION.A"), "leave"));
        live.RecordReload(12, "entry");
        live.RecordReload(12, "victory");
        var checkpoint = live.Copy();
        menu["chosen"] = 2;
        live.RecordReload(12, "entry");
        live.RecordReload(13, "entry");

        var history = Read(live.ToJson()).ToHistory(Guid.NewGuid(), 5);
        var expectedMenu = JsonNode.Parse("""[{"at":[0,11,0],"options":["leave",["trade","POTION.A"],"leave"],"chosen":2}]""");
        Assert.True(JsonNode.DeepEquals(expectedMenu, history["event_menus"]));
        Assert.Equal("""[[12,"entry",2],[12,"victory",1],[13,"entry",1]]""", history["reload_locations"]!.ToJsonString());
        Assert.Equal(5, history["reloads"]!.GetValue<int>()); // Includes one unlocated resume.
        Assert.Null(checkpoint.ToJson()["event_menus"]![0]!["chosen"]);
        Assert.Equal("""[[12,"entry",1],[12,"victory",1]]""", checkpoint.ToJson()["reload_locations"]!.ToJsonString());
    }

    [Theory]
    [InlineData("combat_hp_loss", "null")]
    [InlineData("combat_hp_loss", """[{"at":[0,0],"turns":[]}]""")]
    [InlineData("combat_hp_loss", """[{"at":[0,0,0],"turns":[[]]}]""")]
    [InlineData("combat_hp_loss", """[{"at":[0,0,0],"turns":[],"potion_uses":null}]""")]
    [InlineData("combat_hp_loss", """[{"at":[0,0,0],"turns":[],"potion_uses":[1]}]""")]
    [InlineData("combat_hp_loss", """[{"at":[0,0,0],"turns":[[[[null,0]]]]}]""")]
    [InlineData("combat_hp_loss", """[{"at":[0,0,0],"turns":[[[[["MONSTER.A"],1]]]]}]""")]
    [InlineData("potion_drops", "null")]
    [InlineData("trace_path", "[]")]
    [InlineData("trace_path", "[[\"00000000-0000-0000-0000-000000000001\",4,5]]")]
    [InlineData("sequence_steps", "[]")]
    [InlineData("sequence_steps", """[[1,"invalid",0,1,"reject","CLAM_ROLL"]]""")]
    [InlineData("sequence_steps", """[[1,"[\"dish selection\"]",2,1,"accept","CAVIAR"]]""")]
    [InlineData("trace_path", "[[\"bad\",3]]")]
    [InlineData("trace_path", "[[\"00000000-0000-0000-0000-000000000001\",-1]]")]
    [InlineData("trace_path", "[[\"00000000-0000-0000-0000-000000000001\",1],[\"00000000-0000-0000-0000-000000000001\",2]]")]
    [InlineData("potion_drops", "[]")]
    [InlineData("potion_drops", "[[[0,1],1,true]]")]
    [InlineData("potion_drops", "[[[0,1,0],-1,true]]")]
    [InlineData("potion_drops", "[[[0,1,0],null,false]]")]
    [InlineData("potion_drops", "[[[0,1,0],0,1]]")]
    [InlineData("potion_belts", "null")]
    [InlineData("potion_belts", "[]")]
    [InlineData("potion_belts", """[[0,"entry",[]]]""")]
    [InlineData("potion_belts", """[[2,"victory"]]""")]
    [InlineData("potion_belts", """[[1,"entry",[""]]]""")]
    [InlineData("potion_belts", """[[1,"entry",[false]]]""")]
    [InlineData("potion_belts", """[[1,"shop",[]]]""")]
    [InlineData("potion_belts", """[[2,"victory",[]],[1,"entry"]]""")]
    [InlineData("reload_locations", "null")]
    [InlineData("reload_locations", "[]")]
    [InlineData("reload_locations", "[[0,\"entry\",1]]")]
    [InlineData("event_menus", "null")]
    [InlineData("event_menus", "[]")]
    [InlineData("event_menus", "{}")]
    [InlineData("event_menus", """[{"at":[0,0,-1],"options":["a"]}]""")]
    [InlineData("event_menus", "[{\"at\":[0,0,0],\"options\":[\"one\"],\"chosen\":-1}]")]
    [InlineData("event_menus", "[{\"at\":[0,0,0],\"options\":[\"one\"],\"chosen\":null}]")]
    [InlineData("reload_locations", "[[2,\"victory\",0]]")]
    [InlineData("reload_locations", "[[2,\"entry\",1],[2,\"entry\",1]]")]
    [InlineData("reload_locations", "[[2,\"unknown\",1]]")]
    [InlineData("event_menus", "[{\"at\":[0,0,0],\"options\":[\"one\"],\"chosen\":1}]")]
    [InlineData("event_menus", "[{\"at\":[0,0,0],\"options\":[[\"one\"]]}]")]
    [InlineData("floor_times", "null")]
    [InlineData("floor_times", "[]")]
    [InlineData("floor_times", "[null]")]
    [InlineData("floor_times_ms", "[[0,0.1]]")]
    [InlineData("elapsed_ms", "null")]
    [InlineData("floor_times", "[[1]]")]
    [InlineData("floor_times", "[[1,\"2\"]]")]
    [InlineData("winged_boots_floors", "null")]
    [InlineData("winged_boots_floors", "[]")]
    [InlineData("winged_boots_floors", "[0]")]
    [InlineData("winged_boots_floors", "[13,13]")]
    [InlineData("winged_boots_floors", "[13,12]")]
    [InlineData("winged_boots_floors", "[\"13\"]")]
    [InlineData("replay_source", "{}")]
    [InlineData("replay_source", """{"floor":0}""")]
    [InlineData("replay_source", """{"floor":2,"victory":false}""")]
    [InlineData("replay_source", """{"floor":2,"victory":"true"}""")]
    [InlineData("replay_source", """{"floor":2,"seconds":"90"}""")]
    [InlineData("replay_source", """{"floor":2,"wongo":2147483648}""")]
    [InlineData("replay_source", """{"floor":2,"kills":null}""")]
    [InlineData("schema_version", "2")]
    [InlineData("complete", "null")]
    [InlineData("offers", "{}")]
    [InlineData("offers", "[null]")]
    [InlineData("environments", "[]")]
    [InlineData("map_coords", "[[[1]]]")]
    [InlineData("map_coords", "[null]")]
    public void InvalidInputIsRejectedAtReadBoundary(string field, string value)
    {
        var json = Started().ToJson();
        json[field] = JsonNode.Parse(value);
        Assert.Throws<InvalidDataException>(() => Read(json));
    }

    [Fact]
    public void EnvironmentCannotStartBeyondRecordedOffers()
    {
        var json = Started().ToJson();
        json["environments"]![0]!["from"] = 1;
        Assert.Throws<InvalidDataException>(() => Read(json));
    }

    [Theory]
    [InlineData("kind", "\"unknown\"")]
    [InlineData("state", "\"unknown\"")]
    [InlineData("at", "[0,-1,0]")]
    [InlineData("items", "[{\"type\":\"unknown\",\"value\":null}]")]
    [InlineData("items", """[{"type":"potion","value":null}]""")]
    [InlineData("items", """[{"type":"potion","value":{"id":"bad-id"}}]""")]
    [InlineData("bundles", "[[1]]")]
    [InlineData("actions", "[{\"order\":0,\"items\":[1],\"result\":\"success\"}]")]
    [InlineData("actions", "[{\"order\":-1,\"items\":[0],\"result\":\"success\"}]")]
    [InlineData("parent", "{\"offer\":0}")]
    public void InvalidOfferReferencesAreRejected(string field, string value)
    {
        var state = Started();
        var offer = Offer();
        offer[field] = JsonNode.Parse(value);
        state.Offers.Add(offer);
        Assert.Throws<InvalidDataException>(() => Read(state.ToJson()));
    }

    [Fact]
    public void FloorTimesRespectLiveEndBoundaryAndPartialRecords()
    {
        var records = JsonNode.Parse("""
            {"schema_version":1,"complete":false,"elapsed_ms":45000,
             "floor_times_ms":[1000,[5200,15700]]}
            """)!.AsObject();
        Assert.Equal("0:04.2", RunComparisonData.FloorTimes(records, 1, 2, finalBoss: false, isFinished: false, finalRunTimeSeconds: null).Details()["floor"]);
        var liveCurrent = RunComparisonData.FloorTimes(records, 2, 2, finalBoss: false, isFinished: false, finalRunTimeSeconds: null);
        Assert.Equal("0:10.5", liveCurrent.Details()["entry"]);
        Assert.False(liveCurrent.Details().ContainsKey("victory"));
        Assert.Null(liveCurrent.TotalSeconds);

        var finishedLast = RunComparisonData.FloorTimes(records, 2, 2, finalBoss: false, isFinished: true, finalRunTimeSeconds: 45);
        Assert.Equal("0:10.5", finishedLast.Details()["entry"]);
        Assert.Equal("0:29.3", finishedLast.Details()["victory"]);
        Assert.Equal(39.8, finishedLast.TotalSeconds);

        var finalBossSpans = RunComparisonData.FloorTimes(records, 2, 2, finalBoss: true, isFinished: true, finalRunTimeSeconds: 45);
        Assert.Equal("0:10.5", finalBossSpans.Details()["entry"]);
        Assert.False(finalBossSpans.Details().ContainsKey("victory"));
        Assert.Equal(10.5, finalBossSpans.TotalSeconds);

        // Truncated floor_times on an earlier floor must not close against final run time.
        var truncatedEarlier = RunComparisonData.FloorTimes(records, 2, 3, finalBoss: false, isFinished: true, finalRunTimeSeconds: 45);
        Assert.Equal("0:10.5", truncatedEarlier.Details()["entry"]);
        Assert.False(truncatedEarlier.Details().ContainsKey("victory"));
        Assert.Null(truncatedEarlier.TotalSeconds);

        records.Remove("elapsed_ms");
        var partialFinished = RunComparisonData.FloorTimes(records, 2, 2, finalBoss: false, isFinished: true, finalRunTimeSeconds: 45);
        Assert.Equal("0:10.5", partialFinished.Details()["entry"]);
        Assert.False(partialFinished.Details().ContainsKey("victory"));
        Assert.Null(partialFinished.TotalSeconds);
        Assert.Equal(10.5, RunComparisonData.FloorTimes(records, 2, 2, true, true, null).TotalSeconds);

        var deciseconds = JsonNode.Parse("""
            {"schema_version":1,"complete":true,"run_time_ds":250,"floor_times_ds":[100]}
            """)!.AsObject();
        var legacy = RunComparisonData.FloorTimes(deciseconds, 1, 1, finalBoss: false, isFinished: true, finalRunTimeSeconds: 25);
        Assert.Equal("0:15.0", legacy.Details()["floor"]);
        Assert.Equal(15, legacy.TotalSeconds);

        var secondsOnly = JsonNode.Parse("""
            {"schema_version":1,"complete":false,"floor_times":[null,12]}
            """)!.AsObject();
        Assert.Empty(RunComparisonData.FloorTimes(secondsOnly, 1, 2, finalBoss: false, isFinished: true, finalRunTimeSeconds: 30).Details());
        Assert.Empty(RunComparisonData.FloorTimes(secondsOnly, 2, 2, finalBoss: false, isFinished: false, finalRunTimeSeconds: 0).Details());
        var old = RunComparisonData.FloorTimes(secondsOnly, 2, 2, finalBoss: false, isFinished: true, finalRunTimeSeconds: 30);
        Assert.Equal("0:18", old.Details()["floor"]);
        Assert.Equal(18, old.TotalSeconds);

        secondsOnly["schema_version"] = 2;
        Assert.Empty(RunComparisonData.FloorTimes(secondsOnly, 2, 2, finalBoss: false, isFinished: true, finalRunTimeSeconds: 30).Details());
    }

    [Fact]
    public void FloorTotalsUseUnroundedEndpointsOnOneClock()
    {
        var records = JsonNode.Parse("""
            {"schema_version":1,"floor_times_ms":[[100,299],498,498,null,1000,900],"floor_times":[0,1,2,3,4,5]}
            """)!.AsObject();
        double? Seconds(int floor) => RunComparisonData.FloorTimes(records, floor, 6, false, true, 12).TotalSeconds;
        Assert.Equal(.398, Seconds(1));
        Assert.Equal(0, Seconds(2));
        Assert.Null(Seconds(3));
        Assert.Null(Seconds(4));
        Assert.Null(Seconds(5));
        Assert.Null(Seconds(6));
    }

    [Fact]
    public void TimeChartSharesOnePercentileAcrossRunsAndIgnoresMissingFloors()
    {
        double?[] left = [1320, 110, .. Enumerable.Repeat<double?>(0, 17)];
        double?[] right = [225, null, null];
        static double? Reference(double?[] a, double?[] b) =>
            TimeChartData.FromSeconds(a, b)?.ReferenceSeconds;

        Assert.Null(Reference([null], []));
        Assert.Equal(120, Reference(left, [null])); // Below 20 known visits, ignore the outlier.
        Assert.Equal(225, Reference(left, right));
        Assert.Equal(225, Reference(right, left));
        Assert.Equal(110, Reference([.. left, .. right, .. Enumerable.Repeat<double?>(10, 20)], []));
        Assert.Equal(90, Reference(Enumerable.Repeat<double?>(5, 49).ToArray(), []));
    }

    [Theory]
    [InlineData(0d, "0", "00")]
    [InlineData(.499, "0", "01", true)]
    [InlineData(.5, "0", "01")]
    [InlineData(1.702, "0", "02")]
    [InlineData(5d, "0", "05")]
    [InlineData(59.499, "0", "59")]
    [InlineData(59.5, "1", "00")]
    [InlineData(60d, "1", "00")]
    [InlineData(599.499, "9", "59")]
    [InlineData(599.5, "10", "00")]
    [InlineData(5998.499, "99", "58")]
    [InlineData(5999.499, "99", "59")]
    [InlineData(5999.5, "99", "59")]
    [InlineData(6001d, "99", "59")]
    [InlineData(6060d, "99", "59")]
    public void FloorDurationRoundsToWholeSecondsAndDistinguishesZero(double seconds, string minutes, string remainder,
        bool lessThan = false) =>
        Assert.Equal((minutes, remainder, lessThan), RunFormat.FloorDuration(seconds));
}
