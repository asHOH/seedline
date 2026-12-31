using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal enum HistorySource { Personal, Imported }

// Zero is relative to the active profile, including preferences saved before cross-profile comparison.
internal readonly record struct HistoryFile(HistorySource Source, string Name, int Profile = 0)
{
    internal static HistoryFile Personal(string name) => new(HistorySource.Personal, name);

    // Equal filenames keep the library order, active profile first and imports last.
    internal static readonly IComparer<HistoryFile> NewestFirst = Comparer<HistoryFile>.Create((a, b) =>
    {
        var byName = string.CompareOrdinal(b.Name, a.Name);
        return byName != 0 ? byName : (a.Source, a.Profile).CompareTo((b.Source, b.Profile));
    });

    // Only personal files use zero to mean the profile that owns the reference.
    internal HistoryFile Rebase(int fromProfile, int toProfile)
    {
        if (Source != HistorySource.Personal) return this;
        var owner = Profile == 0 ? fromProfile : Profile;
        return this with { Profile = owner == toProfile ? 0 : owner };
    }
}

// Keep StartTime and Alias readable from older live-map preferences. A renamed
// personal file is still personal, even if its name looks like an import.
internal sealed record HistoryId(long StartTime, string? Alias,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HistorySource Source = HistorySource.Personal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Profile = 0)
{
    internal static HistoryId From(long stamp, HistoryFile? file = null) =>
        new(stamp, file?.Name == $"{stamp}.run" ? null : file?.Name, file?.Source ?? HistorySource.Personal, file?.Profile ?? 0);

    internal HistoryFile File => new(Source, Alias ?? $"{StartTime}.run", Profile);
}

// Readers share a filename order, but only the owning reader may resolve a file.
internal sealed class HistoryLibrary(HistoryLibrary.Reader personal, HistoryLibrary.Reader? imported = null,
    IReadOnlyDictionary<int, HistoryLibrary.Reader>? otherProfiles = null)
{
    internal sealed record Reader(Func<IEnumerable<string>> Names, Func<string, RunHistory?> Read);

    private static (SaveManager Saves, ProfileSlots Slots, HistoryLibrary Library)? current;

    internal static HistoryLibrary Current
    {
        get
        {
            var saves = SaveManager.Instance;
            var slots = ProfileSlots.ForHistory;
            if (current is { } cached && cached.Saves == saves && cached.Slots == slots)
                return cached.Library;
            var library = Open(saves, slots);
            current = (saves, slots, library);
            return library;
        }
    }

    private static HistoryLibrary Open(SaveManager saves, ProfileSlots slots)
    {
        var active = new Reader(saves.GetAllRunHistoryNames,
            name => saves.LoadRunHistory(name) is { Success: true } result ? result.SaveData : null);
        var imports = new Reader(RunBundle.Names, RunBundle.Read);
        if (ProfileReadStore.For(saves) is not { } readOnly) return new(active, imports);
        var others = new Dictionary<int, Reader>();
        foreach (var profile in slots.Numbers)
        {
            if (profile == slots.Active) continue;
            var directory = RunHistorySaveManager.GetHistoryPath(profile);
            var manager = new RunHistorySaveManager(profile, readOnly, readOnly.Migrations);
            others.Add(profile, new Reader(
                () => readOnly.DirectoryExists(directory) ? manager.LoadAllRunHistoryNames() : [],
                name => manager.LoadHistory(name) is { Success: true } result ? result.SaveData : null));
        }
        return new(active, imports, others);
    }

    private Reader? For(HistorySource source, int profile) => source switch
    {
        HistorySource.Personal => profile == 0 ? personal : otherProfiles?.GetValueOrDefault(profile),
        HistorySource.Imported when profile == 0 => imported,
        _ => null
    };

    private IEnumerable<HistoryFile> From(HistorySource source)
    {
        var files = (For(source, 0)?.Names() ?? []).Select(name => new HistoryFile(source, name));
        if (source == HistorySource.Personal && otherProfiles != null)
            files = files.Concat(otherProfiles.SelectMany(pair =>
                pair.Value.Names().Select(name => new HistoryFile(source, name, pair.Key))));
        return files;
    }

    // Live discovery limits personal histories across profiles together. Imports never displace them.
    internal IEnumerable<HistoryFile> Files(HistorySource? source = null, int personalLimit = int.MaxValue)
    {
        var files = source is { } kind ? From(kind) : From(HistorySource.Personal).Concat(From(HistorySource.Imported));
        foreach (var file in files.Order(HistoryFile.NewestFirst))
            if (file.Source == HistorySource.Imported || personalLimit-- > 0) yield return file;
    }

    internal readonly record struct SeedHint(bool Marked, string? Seed);
    private const int HintSchema = 12;

    // Resolve each profile directory once per visit. Unknown stores and migrations need the native loader.
    internal static Func<HistoryFile, SeedHint?>? PersonalHints()
    {
        var saves = SaveManager.Instance;
        if (saves.GetLatestSchemaVersion<RunHistory>() != HintSchema) return null;
        var store = AccessTools.Field(typeof(SaveManager), "_saveStore")?.GetValue(saves);
        if (store?.GetType() == typeof(CloudSaveStore)) store = ((CloudSaveStore)store).LocalStore;
        if (store is not GodotFileIo local || local.GetType() != typeof(GodotFileIo)) return null;
        var slots = ProfileSlots.ForHistory;
        var directories = slots.Numbers.ToDictionary(
            id => id == slots.Active ? 0 : id,
            id => ProjectSettings.GlobalizePath(local.GetFullPath(RunHistorySaveManager.GetHistoryPath(id))));
        return file => file.Source == HistorySource.Personal && directories.TryGetValue(file.Profile, out var directory)
            ? ReadHint(Path.Combine(directory, file.Name)) : null;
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

    internal SavedRun? LoadInspectable(HistoryFile file, long? expectedStart = null) =>
        LoadInspectable(file, out _, expectedStart);

    internal SavedRun? LoadInspectable(HistoryFile file, out bool unavailable, long? expectedStart = null) =>
        Load(file, expectedStart, out unavailable) is { } history && SavedRun.CanInspect(history) ? new(history, file) : null;

    internal RunHistory? Load(HistoryFile file, long? expectedStart = null) => Load(file, expectedStart, out _);

    // A preference can outlive the source or the file. Never resolve an alias
    // supplied by a preference outside the selected reader's own listing.
    private RunHistory? Load(HistoryFile file, long? expectedStart, out bool unavailable)
    {
        unavailable = true;
        if (For(file.Source, file.Profile) is not { } reader) return null;
        if (expectedStart != null && !reader.Names().Contains(file.Name, StringComparer.Ordinal)) return null;
        var run = reader.Read(file.Name);
        unavailable = run == null;
        return expectedStart == null || run?.StartTime == expectedStart ? run : null;
    }
}
