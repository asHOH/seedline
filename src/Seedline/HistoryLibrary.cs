using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal enum HistorySource { Personal, Imported }

internal readonly record struct HistoryFile(HistorySource Source, string Name)
{
    internal static HistoryFile Personal(string name) => new(HistorySource.Personal, name);
}

// Keep StartTime and Alias readable from older live-map preferences. A renamed
// personal file is still personal, even if its name looks like an import.
internal sealed record HistoryId(long StartTime, string? Alias,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HistorySource Source = HistorySource.Personal)
{
    internal static HistoryId From(long stamp, HistoryFile? file = null) =>
        new(stamp, file?.Name == $"{stamp}.run" ? null : file?.Name, file?.Source ?? HistorySource.Personal);

    internal HistoryFile File => new(Source, Alias ?? $"{StartTime}.run");
}

// Only the personal reader touches the game's history manager. Neither the
// catalog nor replay needs a write operation or a path to another library.
internal sealed class HistoryLibrary(HistoryLibrary.Reader personal, HistoryLibrary.Reader? imported = null)
{
    internal sealed record Reader(Func<IEnumerable<string>> Names, Func<string, RunHistory?> Read);

    internal static readonly HistoryLibrary Current = new(new Reader(
        () => SaveManager.Instance.GetAllRunHistoryNames(),
        name => SaveManager.Instance.LoadRunHistory(name) is { Success: true } result ? result.SaveData : null));

    private Reader? For(HistorySource source) => source switch
    {
        HistorySource.Personal => personal,
        HistorySource.Imported => imported,
        _ => null
    };

    internal IEnumerable<HistoryFile> Files(HistorySource source) =>
        (For(source)?.Names() ?? []).OrderDescending(StringComparer.Ordinal).Select(name => new HistoryFile(source, name));

    internal readonly record struct SeedHint(bool Marked, string? Seed);
    private const int HintSchema = 12;

    // Resolve the personal directory once per visit. Unknown stores and migrations need the native loader.
    internal static Func<HistoryFile, SeedHint?>? PersonalHints()
    {
        var saves = SaveManager.Instance;
        if (saves.GetLatestSchemaVersion<RunHistory>() != HintSchema) return null;
        var store = AccessTools.Field(typeof(SaveManager), "_saveStore")?.GetValue(saves);
        if (store?.GetType() == typeof(CloudSaveStore)) store = ((CloudSaveStore)store).LocalStore;
        if (store is not GodotFileIo local || local.GetType() != typeof(GodotFileIo)) return null;
        var directory = ProjectSettings.GlobalizePath(local.GetFullPath(RunHistorySaveManager.GetHistoryPath(saves.CurrentProfileId)));
        return file => file.Source == HistorySource.Personal ? ReadHint(Path.Combine(directory, file.Name)) : null;
    }

    private static SeedHint? ReadHint(string path)
    {
        try
        {
            // A truncated primary can recover to a different seed from its backup. Parse the entire document.
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (!root.TryGetProperty("schema_version", out var version) || !version.TryGetInt32(out var schema) ||
                schema != HintSchema) return null;
            if (!root.TryGetProperty(RunHistoryLabels.SavedName, out var marker) || marker.ValueKind == JsonValueKind.False)
                return new(false, null);
            return marker.ValueKind == JsonValueKind.True && root.TryGetProperty("seed", out var seed) &&
                seed.GetString() is { Length: > 0 } value ? new(true, value) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // A preference can outlive the source or the file. Never resolve an alias
    // supplied by a preference outside the selected reader's own listing.
    internal RunHistory? Load(HistoryFile file, long? expectedStart = null)
    {
        if (For(file.Source) is not { } reader) return null;
        if (expectedStart != null && !reader.Names().Contains(file.Name, StringComparer.Ordinal)) return null;
        var run = reader.Read(file.Name);
        return expectedStart == null || run?.StartTime == expectedStart ? run : null;
    }
}
