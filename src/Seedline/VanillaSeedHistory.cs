using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal static class VanillaSeedHistory
{
    // Histories record Seedline participation, not the complete list of mods.
    private sealed record Header([property: JsonPropertyName("seed")] string? Seed,
        [property: JsonPropertyName(RunHistoryLabels.SavedName)] bool Seedline);
    private sealed record Entry(DateTime Modified, long Size, string? VanillaSeed);
    private static readonly Dictionary<string, Entry> cache = new();

    internal static Task<bool> Matches(string seed)
    {
        var account = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
        var directories = (from profile in Enumerable.Range(1, 3)
                           from modded in new[] { false, true }
                           select Path.Combine(account, RunHistorySaveManager.GetHistoryPath(profile, modded))).ToArray();
        return Task.Run(() => Matches(directories, SeedHelper.CanonicalizeSeed(seed)));
    }

    // Only consider files still present. Reuse unchanged entries across attempts and profile switches.
    private static bool Matches(string[] directories, string seed)
    {
        lock (cache)
        {
            foreach (var path in directories)
            {
                try
                {
                    var directory = new DirectoryInfo(path);
                    if (directory.Exists && directory.EnumerateFiles("*.run").Any(file => ReadSeed(file) == seed))
                        return true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return false;
        }
    }

    private static string? ReadSeed(FileInfo file)
    {
        try
        {
            if (cache.TryGetValue(file.FullName, out var entry) && entry.Modified == file.LastWriteTimeUtc && entry.Size == file.Length)
                return entry.VanillaSeed;
            using var stream = file.OpenRead();
            var header = JsonSerializer.Deserialize<Header>(stream);
            var seed = header is { Seedline: false, Seed: { } value } && !string.IsNullOrWhiteSpace(value)
                ? SeedHelper.CanonicalizeSeed(value) : null;
            cache[file.FullName] = new(file.LastWriteTimeUtc, file.Length, seed);
            return seed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
