using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

// Use the same JSON contract for the game's in-memory copies and the compact checkpoint on disk.
[HarmonyPatch]
internal static class CheckpointJson
{
    // Properties can arrive in any order. Bind only after the complete run has been read.
    private sealed class Fields
    {
        internal JsonElement State;
        internal JsonElement Ritsu;
        internal bool HasMarker;
    }

    private static readonly ConditionalWeakTable<SerializableRun, Fields> pending = new();

    private static MethodBase TargetMethod() =>
        AccessTools.Method(JsonSerializationUtility.DefaultResolver.GetType(), "Create_SerializableRun");

    private static void Postfix(JsonTypeInfo<SerializableRun> __result)
    {
        // Only run saves need the portable representation. Standalone cards and .run histories
        // use the original strings for comparison and removed-card tracking.
        var options = new JsonSerializerOptions(__result.Options)
        {
            TypeInfoResolver = __result.Options.TypeInfoResolver!.WithAddedModifier(ProjectOccurrences)
        };
        foreach (var property in __result.Properties)
            property.CustomConverter = property.Name switch
            {
                "players" => new RunField<List<SerializablePlayer>>(options),
                "modifiers" => new RunField<List<SerializableModifier>>(options),
                "map_point_history" => new RunField<List<List<MapPointHistoryEntry>>>(options),
                "pre_finished_room" => new RunField<SerializableRoom>(options),
                _ => property.CustomConverter
            };

        var marker = __result.CreateJsonPropertyInfo(typeof(bool), SeededRunOptOut.SavedName);
        marker.Get = save => SeededRunOptOut.IsMarked(save);
        marker.Set = (save, value) =>
        {
            pending.GetOrCreateValue((SerializableRun)save).HasMarker = true;
            SeededRunOptOut.SetMarker(save, value is true);
        };
        marker.ShouldSerialize = (_, value) => value is true;
        __result.Properties.Add(marker);

        var state = __result.CreateJsonPropertyInfo(typeof(object), "seedline");
        state.CustomConverter = new StateConverter();
        state.Get = save => RunCheckpoints.Find((SerializableRun)save);
        state.ShouldSerialize = (_, value) => value != null;
        state.Set = (save, value) => pending.GetOrCreateValue((SerializableRun)save).State = (JsonElement)value!;
        __result.Properties.Add(state);

        var ritsu = __result.CreateJsonPropertyInfo(typeof(object), "_ritsulib");
        ritsu.CustomConverter = state.CustomConverter;
        ritsu.Get = save => RunCheckpoints.Find((SerializableRun)save)?.Ritsu;
        ritsu.ShouldSerialize = (_, value) => value != null;
        ritsu.Set = (save, value) => pending.GetOrCreateValue((SerializableRun)save).Ritsu = (JsonElement)value!;
        __result.Properties.Add(ritsu);

        var previous = __result.OnDeserialized;
        __result.OnDeserialized = instance =>
        {
            previous?.Invoke(instance);
            var save = (SerializableRun)instance;
            if (!pending.TryGetValue(save, out var fields)) return;
            pending.Remove(save);
            if (fields.State.ValueKind == JsonValueKind.Undefined) return;
            if (fields.HasMarker)
                throw new JsonException("Seedline checkpoint also contains an inactive-run marker.");
            try { RunCheckpoints.Bind(save, fields.State, fields.Ritsu); }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException or FormatException or OverflowException)
            {
                throw new JsonException(error.Message, error);
            }
        };
    }

    private sealed class RunField<T>(JsonSerializerOptions runOptions) : JsonConverter<T>
    {
        public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<T>(ref reader, runOptions);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, runOptions);
    }

    // Vanilla ignores extra JSON fields but tries to map every saved string name to a packet ID
    // when writing replays. This also applies to nested relic cards and past room history.
    private static void ProjectOccurrences(JsonTypeInfo info)
    {
        if (info.Type != typeof(SavedProperties)) return;
        var strings = info.Properties.Single(p => p.Name == "strings");
        strings.Get = instance =>
        {
            var values = ((SavedProperties)instance).strings;
            if (values == null || !values.Exists(p => p.name == CardOccurrences.SavedName)) return values;
            return values.Count == 1 ? null : values.FindAll(p => p.name != CardOccurrences.SavedName);
        };

        var occurrences = new ConditionalWeakTable<object, string>();
        var field = info.CreateJsonPropertyInfo(typeof(string), "seedline_occurrence");
        field.Get = instance => ((SavedProperties)instance).strings?.SingleOrDefault(p => p.name == CardOccurrences.SavedName).value;
        field.ShouldSerialize = (_, value) => value != null;
        field.Set = (instance, value) =>
        {
            if (value is not string json || !occurrences.TryAdd(instance, json))
                throw new JsonException("Invalid or duplicate Seedline card occurrence.");
        };
        info.Properties.Add(field);

        // Merge after reading both fields, regardless of order. Legacy saves already use strings.
        var previous = info.OnDeserialized;
        info.OnDeserialized = instance =>
        {
            previous?.Invoke(instance);
            if (!occurrences.TryGetValue(instance, out var json)) return;
            occurrences.Remove(instance);
            var values = ((SavedProperties)instance).strings ??= [];
            if (values.Exists(p => p.name == CardOccurrences.SavedName))
                throw new JsonException("Duplicate Seedline card occurrence.");
            values.Add(new(CardOccurrences.SavedName, json));
        };
    }

    // The game's generated resolver knows object, but has no metadata for Seedline's types.
    internal sealed class StateConverter : JsonConverter<object>
    {
        // Explicit null is invalid for both fields and must stay distinct from an absent property.
        public override bool HandleNull => true;

        public override object Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonElement.ParseValue(ref reader);

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is JsonObject ritsu)
            {
                ritsu.WriteTo(writer);
                return;
            }
            var state = (CheckpointState)value;
            writer.WriteStartObject();
            writer.WriteNumber("schema_version", RunCheckpoints.SchemaVersion);
            writer.WriteString("game_build", ModEntry.GameBuild);
            writer.WriteString("run_id", state.RunId);
            writer.WriteString("seed", state.Seed);
            if (state.ExplicitSeed) writer.WriteBoolean("explicit_seed", true);
            state.Random.Write(writer);
            state.Rewards.Write(writer);
            state.Selection.Write(writer);
            state.Events.Write(writer);
            state.Cards.Write(writer);
            state.Comparison.Write(writer);
            if (state.CrystalSphere != CrystalSphereObservations.Empty)
            {
                writer.WritePropertyName(RetryObservations.Field);
                RetryObservations.Encode(state.CrystalSphere).WriteTo(writer);
            }
            writer.WriteEndObject();
        }
    }
}
