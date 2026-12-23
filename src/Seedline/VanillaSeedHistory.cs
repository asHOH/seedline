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

    internal static Task<bool> Matches(string seed, Func<bool>? superseded = null)
    {
        var account = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
        string DirectoryFor(int profile, bool modded) =>
            Path.Combine(account, RunHistorySaveManager.GetHistoryPath(profile, modded));
        var slots = ProfileSlots.ForHistory;
        var modded = UserDataPathProvider.IsRunningModded;
        // Only the current folder can have an active profile beyond the enabled range.
        var directories = slots.Numbers.Select(n => DirectoryFor(n, modded))
            .Concat(Enumerable.Range(1, slots.Count).Select(n => DirectoryFor(n, !modded))).ToArray();
        return Task.Run(() => Matches(directories, SeedHelper.CanonicalizeSeed(seed), superseded));
    }

    // Only consider files still present. Reuse unchanged entries across attempts and profile switches.
    private static bool Matches(string[] directories, string seed, Func<bool>? superseded)
    {
        if (superseded?.Invoke() == true) return false;
        lock (cache)
        {
            foreach (var path in directories)
            {
                if (superseded?.Invoke() == true) return false;
                try
                {
                    var directory = new DirectoryInfo(path);
                    if (!directory.Exists) continue;
                    foreach (var file in directory.EnumerateFiles("*.run"))
                    {
                        if (superseded?.Invoke() == true) return false;
                        if (ReadSeed(file) == seed) return true;
                    }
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
            Header? header;
            try { header = JsonSerializer.Deserialize<Header>(stream); }
            catch (JsonException) { header = null; }
            var seed = header is { Seedline: false, Seed: { } value } && !string.IsNullOrWhiteSpace(value)
                ? SeedHelper.CanonicalizeSeed(value) : null;
            cache[file.FullName] = new(file.LastWriteTimeUtc, file.Length, seed);
            return seed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
