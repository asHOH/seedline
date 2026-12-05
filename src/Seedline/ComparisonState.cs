using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

// Owns only observations. No gameplay state, model instances or RNG live here.
internal sealed class ComparisonState
{
    internal const int SchemaVersion = 1;
    private readonly JsonObject data;
    internal JsonArray Offers => data["offers"]!.AsArray();
    internal bool Complete => data["complete"]!.GetValue<bool>();

    internal ComparisonState(bool complete = false) : this(new JsonObject
    {
        ["schema_version"] = SchemaVersion,
        ["complete"] = complete,
        ["environments"] = new JsonArray(),
        ["map_coords"] = new JsonArray(),
        ["offers"] = new JsonArray()
    })
    { }

    private ComparisonState(JsonObject data) => this.data = data;

    internal ComparisonState Copy() => new((JsonObject)data.DeepClone());
    internal JsonObject ToJson() => (JsonObject)data.DeepClone();

    internal JsonObject ToHistory(Guid runId, int reloads)
    {
        var result = ToJson();
        result["run_id"] = runId.ToString();
        result["reloads"] = reloads;
        return result;
    }

    internal void EnterEnvironment(int reload, string build, string version, IEnumerable<(string Id, string? Version)> mods)
    {
        var loaded = new JsonArray(mods.OrderBy(m => m.Id, StringComparer.Ordinal).Select(m => (JsonNode)new JsonObject
        {
            ["id"] = m.Id,
            ["version"] = m.Version
        }).ToArray());
        var environments = data["environments"]!.AsArray();
        if (environments.LastOrDefault() is { } previous &&
            previous["game_build"]!.GetValue<string>() == build &&
            previous["seedline_version"]!.GetValue<string>() == version &&
            JsonNode.DeepEquals(previous["mods"], loaded))
            return;
        environments.Add(new JsonObject
        {
            ["reload"] = reload,
            ["from"] = Offers.Count,
            ["game_build"] = build,
            ["seedline_version"] = version,
            ["mods"] = loaded
        });
    }

    internal void RecordMapPoint(int act, int historyIndex, int? column, int? row)
    {
        var acts = data["map_coords"]!.AsArray();
        while (acts.Count <= act) acts.Add(new JsonArray());
        var points = acts[act]!.AsArray();
        while (points.Count <= historyIndex) points.Add(null);
        points[historyIndex] = column.HasValue && row.HasValue ? new JsonArray(column.Value, row.Value) : null;
    }

    internal string? SinglePlayedBuild
    {
        get
        {
            var builds = data["environments"]!.AsArray().Select(e => e!["game_build"]!.GetValue<string>()).Distinct().ToArray();
            return Complete && builds.Length == 1 ? builds[0] : null;
        }
    }

    internal void Write(Utf8JsonWriter writer)
    {
        writer.WritePropertyName("comparison");
        data.WriteTo(writer);
    }

    internal static ComparisonState Read(JsonElement element)
    {
        try
        {
            var root = JsonNode.Parse(element.GetRawText())!.AsObject();
            if (root["schema_version"]?.GetValue<int>() != SchemaVersion || root["complete"] is null ||
                root["environments"] is not JsonArray environments || root["map_coords"] is not JsonArray coords ||
                root["offers"] is not JsonArray offers)
                throw new InvalidDataException("Invalid comparison fields or schema.");
            var complete = root["complete"]!.GetValue<bool>();
            if (complete && environments.Count == 0)
                throw new InvalidDataException("Complete comparison requires played provenance.");
            var lastReload = -1;
            var lastFrom = -1;
            foreach (var environment in environments)
            {
                var reload = environment!["reload"]!.GetValue<int>();
                var from = environment["from"]!.GetValue<int>();
                if (reload < 0 || from < 0 || reload < lastReload || from < lastFrom || from > offers.Count ||
                    string.IsNullOrWhiteSpace(environment["game_build"]!.GetValue<string>()) ||
                    string.IsNullOrWhiteSpace(environment["seedline_version"]!.GetValue<string>()))
                    throw new InvalidDataException("Invalid comparison environment.");
                foreach (var mod in environment["mods"]!.AsArray())
                {
                    if (string.IsNullOrWhiteSpace(mod!["id"]!.GetValue<string>()))
                        throw new InvalidDataException("Invalid comparison mod ID.");
                    _ = mod["version"]?.GetValue<string>();
                }
                lastReload = reload;
                lastFrom = from;
            }
            foreach (var act in coords)
                foreach (var coord in act!.AsArray())
                    if (coord != null)
                    {
                        if (coord.AsArray().Count != 2) throw new InvalidDataException("Invalid comparison coordinate.");
                        _ = coord[0]!.GetValue<int>();
                        _ = coord[1]!.GetValue<int>();
                    }
            if (offers.Any(o => o is not JsonObject))
                throw new InvalidDataException("Invalid comparison offer.");
            return new(root);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException or FormatException)
        {
            throw new InvalidDataException("Invalid comparison records.", error);
        }
    }

}
