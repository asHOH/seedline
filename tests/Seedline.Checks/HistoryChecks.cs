using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Test;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline.Checks;

public static partial class Checks
{
    private static RunHistory? recordedHistory;

    private static bool CaptureHistory(RunHistory history)
    {
        recordedHistory = history;
        return false;
    }

    private static void CheckOptOutHistories(SerializableRun finished, SerializableRun menuSave)
    {
        var store = new MockGodotFileIo("opt-out-history");
        var histories = new RunHistorySaveManager(1, store, new MigrationManager(store));
        histories.CreateRunHistoryDirectory();
        var probe = new Harmony("Seedline.Checks.OptOutHistory");
        probe.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureHistory)));
        try
        {
            foreach (var (save, abandoned) in new[] { (finished, false), (menuSave, true) })
            {
                RunHistoryUtilities.CreateRunHistoryEntry(save, !abandoned, abandoned, 0, default);
                var history = recordedHistory!;
                histories.SaveHistory(history);
                var path = RunHistorySaveManager.GetHistoryPath(1) + $"/{history.StartTime}.run";
                var json = JsonNode.Parse(store.ReadFile(path)!)!.AsObject();
                Assert(history.Win == !abandoned && history.WasAbandoned == abandoned &&
                    !json.ContainsKey(RunHistoryLabels.SavedName) && !json.ContainsKey(RunHistoryLabels.ComparisonName) &&
                    !json.ContainsKey(SeededRunOptOut.SavedName), $"opted-out history keeps vanilla fields (abandoned={abandoned})");
            }
        }
        finally { probe.UnpatchAll(probe.Id); }
    }

    private static void CheckHistorySources(RunHistory personal, RunHistory imported)
    {
        const string name = "same.run";
        int personalReads = 0, importReads = 0;
        var local = new HistoryLibrary.Reader(() => [name], _ => { personalReads++; return personal; });
        var names = new List<string> { name };
        var library = new HistoryLibrary(local, new(() => names, _ => { importReads++; return imported; }));
        var file = library.Files(HistorySource.Imported).Single();
        var key = HistoryId.From(imported.StartTime, file);
        Assert(library.Files().SequenceEqual([HistoryFile.Personal(name), file]),
            "equal filenames retain both sources in the comparison catalog");
        var copy = new SavedRun(imported, file);
        var source = NoticeText.Comparison("Imported");
        var date = RunFormat.FormatDate(imported);
        var labels = ReplaySource.Labels(new(personal), copy);
        Assert(!labels[0].Imported && labels[1].Imported && labels[1].Caption == date &&
            RunFormat.AccessibleName(date, copy).EndsWith(source, StringComparison.Ordinal),
            "identical histories distinguish the import by its replay badge and accessible picker name");
        Assert(personal.StartTime == imported.StartTime && file != library.Files(HistorySource.Personal).Single() &&
            ReferenceEquals(library.Load(file, key.StartTime), imported) && personalReads == 0,
            "a colliding import resolves only through its own reader");
        Assert(library.Load(file, key.StartTime + 1) == null && new HistoryLibrary(local).Load(file) == null,
            "replaced and unavailable imports cannot resolve to a personal history");
        names.Clear();
        Assert(library.Load(file, key.StartTime) == null && importReads == 2 && personalReads == 0 &&
            library.Load(HistoryFile.Personal("../same.run"), key.StartTime) == null && personalReads == 0,
            "deleted imports and unlisted preference aliases do not trigger reads");
        Assert(ReferenceEquals(library.Load(HistoryFile.Personal(name), key.StartTime), personal) && personalReads == 1,
            "the colliding personal history is still available");

        var mixed = new HistoryLibrary(new(() => ["20.run", "40.run"], _ => personal),
            new(() => ["10-friend.seedline", "50-friend.seedline"], _ => imported),
            new Dictionary<int, HistoryLibrary.Reader> { [2] = new(() => ["30.run"], _ => personal) });
        Assert(mixed.Files(personalLimit: 2).Select(f => f.Name).SequenceEqual(
            ["50-friend.seedline", "40.run", "30.run", "10-friend.seedline"]),
            "the live window keeps older imports and limits only personal histories across all profiles");
    }

    private static void CheckHistorySelection(string json)
    {
        SavedRun Rest(int healed, string[] modifiers, JsonArray? offers = null)
        {
            var root = JsonNode.Parse(json)!.AsObject();
            root["modifiers"] = new JsonArray(modifiers.Select(id => new JsonObject { ["id"] = id }).ToArray());
            root["map_point_history"] = JsonNode.Parse($$"""
                [[{"map_point_type":"rest_site","rooms":[{"room_type":"rest_site"}],
                   "player_stats":[{"rest_site_choices":["HEAL"],"max_hp":83,"hp_healed":{{healed}}}]},
                  {"map_point_type":"boss","rooms":[{"room_type":"boss"}],"player_stats":[{}]}]]
                """);
            var state = new ComparisonState(complete: true);
            state.EnterEnvironment(0, ModEntry.GameBuild, ModEntry.Version, []);
            var records = state.ToHistory(Guid.NewGuid(), 0);
            if (offers != null) records["offers"] = offers;
            new CheckpointInventories(records).Record(1, "entry", [], [new JsonObject { ["id"] = "RELIC.REGAL_PILLOW" }], new());
            root[RunHistoryLabels.ComparisonName] = records;
            return new(JsonSerializationUtility.FromJson<RunHistory>(root.ToJsonString()).SaveData!);
        }

        DecisionComparison.Line Compare(SavedRun a, SavedRun b)
        {
            Assert(RunComparisonData.Problems(a.Setup, b.Setup).Length == 0, "rest histories have compatible settings");
            var selection = new HistorySelection(a, b, new(key => key));
            return selection.Decisions!.Value.Lines.Single(row => row.Section == DecisionComparison.Section.Campfires);
        }

        var plain = Compare(Rest(24, []), Rest(25, []));
        Assert(plain.LeftDetail.Menus![0].Any(o => o.Key == "rest/SMITH") && plain.Difference == DecisionComparison.Difference.Result,
            "ordinary rest sites include Smith and count healing beyond 30% with Regal Pillow");
        var modified = Compare(Rest(24, ["MODIFIER.MIDAS", "MODIFIER.NIGHT_TERRORS"]),
            Rest(25, ["MODIFIER.NIGHT_TERRORS", "MODIFIER.MIDAS"]));
        Assert(modified.LeftDetail.Menus![0] is [{ Key: "rest/HEAL" }] && modified.RightDetail.Menus![0] is [{ Key: "rest/HEAL" }] &&
            modified.Difference == DecisionComparison.Difference.Match,
            "saved Midas removes Smith and Night Terrors excludes the Pillow bonus regardless of modifier order");

        const string key = """["card triple","IRONCLAD","non-Rare",4]""";
        JsonObject Offer(int point, int upgrade) => new()
        {
            ["at"] = new JsonArray(0, point, 0),
            ["kind"] = "reward",
            ["source"] = "CardReward.OnSelect",
            ["address"] = key,
            ["state"] = "closed",
            ["actions"] = new JsonArray(),
            ["items"] = new JsonArray(new JsonObject
            {
                ["type"] = "card",
                ["value"] = new JsonObject { ["id"] = "CARD.BASH", ["current_upgrade_level"] = upgrade }
            })
        };
        var first = Rest(24, [], new JsonArray(Offer(0, 0)));
        var second = Rest(24, [], new JsonArray(Offer(1, 1)));
        var records = RunHistoryLabels.ComparisonRecords(first.History)!;
        var before = records.ToJsonString();
        const string alias = "same.run";
        var library = new HistoryLibrary(new(() => [alias], _ => second.History), new(() => [alias], _ => first.History));
        var file = library.Files(HistorySource.Imported).Single();
        var reopened = library.LoadInspectable(file, first.History.StartTime)!;
        Assert(reopened.HistoryId.File == file && ReferenceEquals(reopened.History, first.History),
            "inspection preserves the imported source even when the personal history has the same name and start");
        Assert(library.LoadInspectable(file, first.History.StartTime + 1) == null,
            "inspection rejects a replaced history with the same name but a different start");
        var pillow = records["inventories"]!["states"]![0];
        foreach (var run in new[] { first, reopened })
            Assert(ReferenceEquals(run.Records, records) && !run.Json.ContainsKey(RunHistoryLabels.ComparisonName) &&
                ReferenceEquals(run.Entry(1)!.Relics.Single(), pillow),
                "each display projects only native fields and reads the original checkpoint states");
        var solo = new HistorySelection(first, null, new(key => key));
        Assert(solo.Decisions == null && solo.RewardFloors == null && !solo.HoverMatches(0, 0, 0).Contains(key),
            "solo history does not link an offer to itself");
        foreach (var (a, b, point) in new[] { (first, second, 0), (second, first, 1) })
        {
            var selection = new HistorySelection(a, b, new(key => key));
            var offer = a.Room.Records!["offers"]![0]!.AsObject();
            Assert(selection.Decisions is { IsValueCreated: false } &&
                selection.HoverMatches(0, 0, point).Contains(key) && selection.HoverMatches(1, 0, 1 - point).Contains(key) &&
                selection.RewardFloors!.Pair.Rewards.CardOffer(offer) is { Kind: RewardCorrespondence.MatchKind.CardVariant } match &&
                ReferenceEquals(match.Other.Record, b.Room.Records!["offers"]![0]),
                "hover and room tips link the same original offers in either order before opening decisions");
        }
        var duplicate = Rest(24, [], new JsonArray(Offer(0, 0), Offer(1, 0)));
        var ambiguous = new HistorySelection(first, duplicate, new(key => key));
        Assert(!ambiguous.HoverMatches(0, 0, 0).Contains(key) && !ambiguous.HoverMatches(1, 0, 1).Contains(key),
            "an ambiguous address suppresses hover links in both runs");
        Assert(records.Parent == null && records.ToJsonString() == before,
            "reopening and swapping histories neither reparents nor edits the original records");
    }

    private static void CheckHistory(SerializableRun snapshot)
    {
        var probe = new Harmony("Seedline.Checks.History");
        probe.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureHistory)));
        RunHistory history;
        RunHistory ordinary;
        try
        {
            RunHistoryUtilities.CreateRunHistoryEntry(snapshot, false, true, 0, default);
            history = recordedHistory!;
            var unmarked = JsonSerializationUtility.FromJson<SerializableRun>(WithoutCheckpoint(snapshot)).SaveData!;
            RunHistoryUtilities.CreateRunHistoryEntry(unmarked, false, true, 0, default);
            ordinary = recordedHistory!;
            Assert(RunHistoryLabels.IsSeedline(history) && !RunHistoryLabels.IsSeedline(ordinary),
                "history activation follows the captured run, not the installed mod or existing card metadata");
        }
        finally { probe.UnpatchAll(probe.Id); }

        var store = new MockGodotFileIo("history");
        var manager = new RunHistorySaveManager(1, store, new MigrationManager(store));
        manager.CreateRunHistoryDirectory();
        manager.SaveHistory(history);
        var path = RunHistorySaveManager.GetHistoryPath(1) + $"/{history.StartTime}.run";
        var json = store.ReadFile(path)!;
        CheckHistorySelection(json);
        var root = JsonNode.Parse(json)!.AsObject();
        Assert(root[RunHistoryLabels.SavedName]!.GetValue<bool>() && history.Seed == snapshot.SerializableRng.Seed,
            "new history stores an optional marker without changing the seed");
        Assert(!json.Contains('\n') && JsonSerializationUtility.Options.WriteIndented,
            "only Seedline history output is compact; global serializer options remain unchanged");
        var loaded = manager.LoadHistory($"{history.StartTime}.run").SaveData!;
        var comparison = RunHistoryLabels.ComparisonRecords(loaded)!;
        var packed = root[RunHistoryLabels.ComparisonName]!.GetValue<string>();
        Assert(packed.StartsWith("br1:", StringComparison.Ordinal) && json.Length < RunHistoryLabels.SerializeHistory(history).Length,
            "only personal storage compresses the comparison records");
        Assert(JsonNode.DeepEquals(comparison, RunCheckpoints.Require(snapshot).Comparison.ToHistory(
                RunCheckpoints.Require(snapshot).RunId, snapshot.NumReloads)),
            "history and menu abandonment use captured comparison provenance without adding an environment");
        ordinary.SchemaVersion = history.SchemaVersion;
        root.Remove(RunHistoryLabels.SavedName);
        root.Remove(RunHistoryLabels.ComparisonName);
        Assert(JsonNode.DeepEquals(root, JsonNode.Parse(JsonSerializationUtility.ToJson(ordinary))),
            "comparison and marker are the only history-format changes; unmarked histories omit both");
        CheckHistorySources(history, loaded);
        Assert(RunHistoryLabels.IsSeedline(loaded) && loaded.Seed == history.Seed,
            "the existing history manager restores the marker and original seed");
        Assert(JsonNode.DeepEquals(JsonNode.Parse(JsonSerializationUtility.ToJson(loaded))![RunHistoryLabels.ComparisonName], comparison) &&
            JsonNode.DeepEquals(JsonNode.Parse(RunHistoryLabels.SerializeHistory(history))![RunHistoryLabels.ComparisonName], comparison),
            "ordinary serialization and export retain plain records after a personal save");
        using var document = JsonDocument.Parse(json);
        var original = document.RootElement.GetProperty(RunHistoryLabels.ComparisonName).GetRawText();
        RunHistory WithComparison(string record) => JsonSerializationUtility.FromJson<RunHistory>(json.Replace(original, record, StringComparison.Ordinal)).SaveData!;
        Assert(JsonNode.DeepEquals(RunHistoryLabels.ComparisonRecords(WithComparison(comparison.ToJsonString())), comparison),
            "plain comparison records from earlier releases remain readable");
        JsonNode SaveComparison(RunHistory run)
        {
            manager.SaveHistory(run);
            return JsonNode.Parse(store.ReadFile(path)!)![RunHistoryLabels.ComparisonName]!;
        }
        var sensitive = comparison.DeepClone().AsObject();
        sensitive["extra"] = "76561aaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        Assert(SaveComparison(WithComparison(sensitive.ToJsonString())) is JsonValue, "an unrelated ID prefix does not disable packing");
        sensitive["extra"] = "76561198000000000.run";
        Assert(JsonNode.DeepEquals(SaveComparison(WithComparison(sensitive.ToJsonString())), sensitive),
            "raw feedback redaction can still find Steam IDs in the original records");
        foreach (var invalid in new[] { "[]", """{"schema_version":1,"schema_version":1}""",
            JsonSerializer.Serialize(packed[..^4]), JsonSerializer.Serialize(packed + "AAAA"),
            "\"br1:8388609:AA\"", "\"br1:12:!\"", "\"br1:1:\\uD800\"" })
        {
            var fallback = WithComparison(invalid);
            Assert(RunHistoryLabels.IsSeedline(fallback) && fallback.Seed == history.Seed && RunHistoryLabels.ComparisonRecords(fallback) == null,
                "an unreadable optional comparison does not prevent loading the marked history");
        }
        var futureRecords = comparison.DeepClone().AsObject();
        futureRecords["schema_version"] = 2;
        futureRecords["extra"] = true;
        futureRecords["inventories"] = JsonNode.Parse("""{"states":[],"rows":[[1,"entry",[0,0],[0,0]]]}""");
        Assert(PackedComparison.Pack(futureRecords) != null, "the future-schema sample would otherwise compress");
        var future = WithComparison(futureRecords.ToJsonString());
        foreach (var fallback in new[] { ordinary, future })
        {
            var run = new SavedRun(fallback);
            Assert(run.Records == null && run.Entry(1) == null && !run.Json.ContainsKey(RunHistoryLabels.ComparisonName) &&
                run.Inventory.Final(null).Left.DeckCount == fallback.Players[0].Deck.Count(),
                "missing and unsupported records leave the native final inventory available");
        }
        Assert((bool?)JsonNode.Parse(JsonSerializationUtility.ToJson(future))![RunHistoryLabels.ComparisonName]!["extra"] == true &&
            JsonNode.DeepEquals(SaveComparison(future), futureRecords),
            "unknown comparison schemas round-trip without being displayed");
        manager.SaveHistory(ordinary);
        Assert(store.ReadFile(path) == JsonSerializationUtility.ToJson(ordinary),
            "non-Seedline history export remains byte-for-byte vanilla");
        manager.SaveHistory(history);
        Assert(!RunHistoryLabels.IsSeedline(JsonSerializationUtility.FromJson<RunHistory>(root.ToJsonString()).SaveData!),
            "old histories remain unmarked even when their cards contain Seedline metadata");

        // Use a fresh, genuinely unpatched game serializer to verify removal of the mod.
        var factory = AccessTools.Method(JsonSerializationUtility.DefaultResolver.GetType(), "Create_RunHistory");
        var postfix = Harmony.GetPatchInfo(factory)!.Postfixes.Single(p => p.owner == ModEntry.Id).PatchMethod;
        var harmony = new Harmony(ModEntry.Id);
        harmony.Unpatch(factory, postfix);
        try
        {
            var vanilla = (JsonTypeInfo<RunHistory>)JsonSerializationUtility.DefaultResolver.GetTypeInfo(
                typeof(RunHistory), new JsonSerializerOptions(JsonSerializationUtility.Options))!;
            var withoutMod = JsonSerializer.Deserialize(json, vanilla)!;
            Assert(withoutMod.Seed == history.Seed && withoutMod.Players.Count == history.Players.Count &&
                !RunHistoryLabels.IsSeedline(withoutMod), "vanilla reads marked histories without Seedline");
        }
        finally { harmony.Patch(factory, postfix: new HarmonyMethod(postfix)); }

        var remote = new MockCloudGodotFileIo("history-cloud") { getCurrentTime = () => DateTimeOffset.UtcNow };
        var cloud = new CloudSaveStore(new MockGodotFileIo("history-local") { getCurrentTime = () => DateTimeOffset.UtcNow }, remote);
        new RunHistorySaveManager(1, cloud, new MigrationManager(cloud)).SaveHistory(history);
        Assert(remote.ReadFile(path) == json, "the existing cloud path carries the history marker in the same file");

        for (var index = 1; index < 2000; index++)
            store.WriteFile(RunHistorySaveManager.GetHistoryPath(1) + $"/{index}.run", json);
        store.Calls.Clear();
        Assert(manager.LoadAllRunHistoryNames().Count == 2000 &&
            !store.Calls.Any(call => call.Method is "ReadFile" or "ReadFileAsync"),
            "listing 2000 histories reads no history contents");
        store.Calls.Clear();
        loaded = manager.LoadHistory("1999.run").SaveData!;
        Assert(RunHistoryLabels.IsSeedline(loaded) && store.Calls.Count(call => call.Method == "ReadFile") == 1,
            "opening one of 2000 histories reads exactly one file with no retrospective scan");

        CheckHistoryLabel(loaded, ordinary);
    }

    private static void CheckHistoryLabel(RunHistory marked, RunHistory ordinary)
    {
        var screen = ResourceLoader.Load<PackedScene>(NRunHistory.AssetPaths[0]).Instantiate<NRunHistory>();
        NGame.Instance!.AddChild(screen);
        var label = screen.GetNode<MegaRichTextLabel>("%SeedLabel");
        var display = AccessTools.Method(typeof(NRunHistory), "LoadTimeDetails");
        var locale = LocManager.Instance;
        var originalLanguage = locale.Language;
        try
        {
            foreach (var language in LocManager.Languages.Append("eng").Distinct())
            {
                locale.SetLanguage(language);
                var vanilla = new LocString("run_history", "INFO.SEED");
                vanilla.Add("Seed", marked.Seed);
                display.Invoke(screen, [marked]);
                Assert(label.Text == NoticeText.Get("HistorySeedPrefix") + vanilla.GetFormattedText(),
                    $"{language}: only the history prefix is green, preserving the localized seed label");
                if (language is "zhs" or "zht")
                    Assert(label.GetParsedText().StartsWith(language == "zhs" ? "不歪种子" : "不歪種子"),
                        $"{language}: the history prefix joins the seed label without a space");
                display.Invoke(screen, [marked]);
                Assert(label.Text == NoticeText.Get("HistorySeedPrefix") + vanilla.GetFormattedText(),
                    $"{language}: refreshing a marked history does not duplicate its prefix");
                display.Invoke(screen, [ordinary]);
                Assert(label.Text == vanilla.GetFormattedText(), $"{language}: switching to an unmarked history restores the ordinary label");
            }

            var histories = Enumerable.Range(0, 2000).Select(_ =>
                JsonSerializationUtility.FromJson<RunHistory>(JsonSerializationUtility.ToJson(marked)).SaveData!).ToArray();
            for (var index = 0; index < 10000; index++)
                RunHistoryLabels.IsSeedline(histories[index % histories.Length]);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            var count = 0;
            for (var index = 0; index < 200000; index++)
                if (RunHistoryLabels.IsSeedline(histories[index % histories.Length])) count++;
            var elapsed = Stopwatch.GetElapsedTime(start);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Log.Info($"Seedline history lookup: {elapsed.TotalMilliseconds:F3} ms / 200000 checks across 2000 entries; {allocated} bytes allocated.");
            Assert(count == 200000 && allocated == 0, "history marker lookups across 2000 entries allocate no memory");

            locale.SetLanguage("eng");
            var show = display.CreateDelegate<Action<RunHistory>>(screen);
            double MeasureLabel(RunHistory entry)
            {
                for (var index = 0; index < 20; index++) show(entry);
                var begin = Stopwatch.GetTimestamp();
                for (var index = 0; index < 200; index++) show(entry);
                return Stopwatch.GetElapsedTime(begin).TotalMilliseconds / 200;
            }
            var ordinaryMs = MeasureLabel(ordinary);
            var markedMs = MeasureLabel(marked);
            Log.Info($"Seedline history label: ordinary={ordinaryMs:F4} ms, marked={markedMs:F4} ms per display (200 samples each).");
        }
        finally
        {
            screen.Free();
            locale.SetLanguage(originalLanguage);
        }
    }
}
