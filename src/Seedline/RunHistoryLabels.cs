using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline;

internal static class RunHistoryLabels
{
    internal const string SavedName = "seedline";
    internal const string ComparisonName = "seedline_comparison";
    private static readonly ConditionalWeakTable<RunHistory, object> marked = new();
    private static readonly ConditionalWeakTable<RunHistory, JsonObject> comparisons = new();
    private static readonly object marker = new();

    internal static bool IsSeedline(RunHistory history) => marked.TryGetValue(history, out _);

    internal static JsonObject? ComparisonRecords(RunHistory history) => comparisons.TryGetValue(history, out var data) ? data : null;

    internal static CheckpointInventory[] Inventories(RunHistory history) =>
        comparisons.TryGetValue(history, out var data) ? CheckpointInventories.ReadHistory(data) : [];

    private static RunHistory Mark(RunHistory history, SerializableRun run)
    {
        if (RunCheckpoints.Find(run) is { } state)
        {
            marked.AddOrUpdate(history, marker);
            var records = state.Comparison.ToHistory(state.RunId, run.NumReloads);
            // A menu abandonment can end before the saved destination became a visit.
            foreach (var point in Enum.GetValues<ReplayPoint>())
            {
                var field = ComparisonState.CheckpointField(point);
                if (records[field] is not JsonArray rows) continue;
                var visits = run.FloorReached;
                while (rows.Count > 0 && rows[^1]![0]!.GetValue<int>() > visits) rows.RemoveAt(rows.Count - 1);
                if (rows.Count == 0) records.Remove(field);
                else records["history_revision"] ??= Guid.NewGuid().ToString();
            }
            comparisons.AddOrUpdate(history, records);
        }
        return history;
    }

    internal static string SerializeHistory(RunHistory history)
    {
        if (!IsSeedline(history)) return JsonSerializationUtility.ToJson(history);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            JsonSerializer.Serialize(writer, history, JsonSerializationUtility.GetTypeInfo<RunHistory>());
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static readonly Lazy<JsonTypeInfo<RunHistory>> personalHistory = new(() =>
    {
        // Match the compact writer without changing the shared contract used for exports.
        var options = new JsonSerializerOptions(JsonSerializationUtility.Options) { WriteIndented = false, Encoder = null };
        var info = (JsonTypeInfo<RunHistory>)options.TypeInfoResolver!.GetTypeInfo(typeof(RunHistory), options)!;
        info.Properties.Single(p => p.Name == ComparisonName).CustomConverter = new PersonalComparison();
        return info;
    });

    private sealed class PersonalComparison : JsonConverter<JsonNode>
    {
        public override JsonNode Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, JsonNode value, JsonSerializerOptions options)
        {
            if (value is not JsonObject records || !RunComparisonData.KnownSchema(records))
            {
                value.WriteTo(writer, options);
                return;
            }
            var json = JsonSerializer.SerializeToUtf8Bytes(records);
            if (PackedComparison.Pack(json) is { } packed) writer.WriteStringValue(packed);
            else writer.WriteRawValue(json);
        }
    }

    internal static string SerializePersonalHistory(RunHistory history) =>
        IsSeedline(history) ? JsonSerializer.Serialize(history, personalHistory.Value) : JsonSerializationUtility.ToJson(history);

    [HarmonyPatch(typeof(RunHistorySaveManager), nameof(RunHistorySaveManager.SaveHistory))]
    private static class Compact
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(JsonSerializationUtility) &&
                m.Name == nameof(JsonSerializationUtility.ToJson),
                AccessTools.Method(typeof(RunHistoryLabels), nameof(SerializePersonalHistory)));

        private static void Postfix(RunHistory history)
        {
            if (!IsSeedline(history) || ComparisonRecords(history) is not { } records ||
                !RunComparisonData.KnownSchema(records) || !Guid.TryParse((string?)records["run_id"], out var runId)) return;
            var ids = ComparisonState.PackOrder(records);
            if (ids.Length > 0) FloorArchive.Enqueue(runId, archive => archive.Pack(ids));
        }
    }

    [HarmonyPatch(typeof(RunHistoryUtilities), nameof(RunHistoryUtilities.CreateRunHistoryEntry))]
    private static class Record
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var save = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(save))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(RunHistoryLabels), nameof(Mark)));
                }
                yield return instruction;
            }
        }
    }

    [HarmonyPatch]
    private static class Serialization
    {
        private static MethodBase TargetMethod() => AccessTools.Method(JsonSerializationUtility.DefaultResolver.GetType(), "Create_RunHistory");

        private static void Postfix(JsonTypeInfo<RunHistory> __result)
        {
            // Keep the game's serializer, schema and storage path. Vanilla ignores this optional field.
            var property = __result.CreateJsonPropertyInfo(typeof(bool), SavedName);
            property.Get = history => IsSeedline((RunHistory)history);
            property.Set = (history, value) =>
            {
                if (value is true)
                    marked.AddOrUpdate((RunHistory)history, marker);
                else
                    marked.Remove((RunHistory)history);
            };
            property.ShouldSerialize = (_, value) => value is true;
            __result.Properties.Add(property);
            var comparison = __result.CreateJsonPropertyInfo(typeof(JsonNode), ComparisonName);
            comparison.Get = history => comparisons.TryGetValue((RunHistory)history, out var records) ? records : null;
            comparison.Set = (history, value) =>
            {
                if (value is JsonValue packed) value = PackedComparison.Unpack(packed, out _);
                if (value is JsonObject records && CanStore(records))
                    comparisons.AddOrUpdate((RunHistory)history, records);
                else
                    comparisons.Remove((RunHistory)history);
            };
            comparison.ShouldSerialize = (_, value) => value != null;
            __result.Properties.Add(comparison);
        }

        private static bool CanStore(JsonObject records)
        {
            try
            {
                // Preserve future schemas for serialization. Only known records reach comparison views.
                if (!RunComparisonData.KnownSchema(records)) return true;
                ComparisonState.ValidateRecords(records);
                return (records["reloads"] == null || records["reloads"]!.GetValue<int>() >= 0) &&
                    (records["run_id"] == null || Guid.TryParse(records["run_id"]!.GetValue<string>(), out _)) &&
                    (records["run_time_ds"] == null || records["run_time_ds"]!.GetValue<long>() >= 0);
            }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException or FormatException or ArgumentException) { return false; }
        }
    }

    private static readonly StringName CopyableSeed = new("SeedlineCopyableSeed");

    internal static void SetCopyableSeed(Control label, string seed)
    {
        if (!label.HasMeta(CopyableSeed))
        {
            label.MouseFilter = Control.MouseFilterEnum.Pass;
            label.MouseEntered += label.QueueRedraw;
            label.MouseExited += label.QueueRedraw;
            label.Draw += () =>
            {
                if (label.GetViewport().GuiGetHoveredControl() != label) return;
                // Run History right-aligns the seed after a localized prefix. Comparison shows just the seed.
                var width = label is RichTextLabel rich
                    ? rich.GetThemeFont("normal_font").GetStringSize(label.GetMeta(CopyableSeed).AsString(),
                        fontSize: rich.GetThemeFontSize("normal_font_size")).X
                    : label.Size.X;
                var end = label.Size - new Vector2(0, 3);
                label.DrawLine(end - new Vector2(width, 0), end, new Color(Colors.White, .6f), 1.5f);
            };
            label.GuiInput += input =>
            {
                if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return;
                DisplayServer.ClipboardSet(label.GetMeta(CopyableSeed).AsString());
                label.AcceptEvent();
            };
        }
        label.SetMeta(CopyableSeed, seed);
    }

    [OptionalPatch("RunHistoryLabel")]
    [HarmonyPatch(typeof(NRunHistoryPlayerIcon), nameof(NRunHistoryPlayerIcon.LoadRun))]
    private static class AscensionNumber
    {
        private static void Prefix(RunHistory history, MegaLabel ____ascensionLabel, TextureRect ____ascensionIconStandard)
        {
            if (history.GameMode == GameMode.Dread) return; // Dread shows a streak instead.
            // The native label can start just 14 px wide in Chinese. Let both digits fit before autosizing.
            ____ascensionLabel.CustomMinimumSize = new(____ascensionIconStandard.Size.X, 0);
        }
    }

    [OptionalPatch("RunHistoryLabel")]
    [HarmonyPatch(typeof(NRunHistory), "LoadTimeDetails")]
    private static class Display
    {
        private static void Postfix(RunHistory history, MegaRichTextLabel ____seedLabel)
        {
            var seed = ____seedLabel;
            if (IsSeedline(history))
                seed.Text = NoticeText.Get("HistorySeedPrefix") + seed.Text;

            var details = seed.GetParentControl();
            var stats = details.GetNode<HBoxContainer>("../LeftAlignedStuff");
            if (!seed.HasMeta(CopyableSeed))
            {
                // The native stats box extends past its last icon and intercepts the start of long seeds.
                stats.MouseFilter = Control.MouseFilterEnum.Ignore;
                stats.MinimumSizeChanged += FitHeader;
                details.GetParentControl().Resized += FitHeader;
            }
            SetCopyableSeed(seed, history.Seed);
            FitHeader();

            void FitHeader()
            {
                // Keep the right edge fixed. Give the whole seed a hit target, including on history changes.
                var width = details.GetParentControl().Size.X - stats.Position.X;
                if (width <= 0) return;
                details.OffsetLeft = -seed.GetContentWidth();
                details.PivotOffset = new(details.Size.X, 0);
                details.Scale = Vector2.One * Math.Min(1, width * .45f / details.Size.X);
                var available = width - details.Size.X * details.Scale.X - 12;
                stats.PivotOffset = new(0, stats.Size.Y / 2);
                stats.Scale = Vector2.One * Math.Min(1, available / stats.GetCombinedMinimumSize().X);
            }
        }
    }
}
