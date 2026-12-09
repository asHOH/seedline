using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal sealed record LiveHistoryId(long StartTime, string? Alias)
{
    internal static LiveHistoryId From(long stamp, string? file) =>
        new(stamp, file == $"{stamp}.run" ? null : file);

    internal string FileName => Alias ?? $"{StartTime}.run";
}

internal sealed record LiveMapPreference(Guid RunId, LiveHistoryId? Partner, LiveHistoryId? ReplaySource, bool ShowAhead, bool Enabled = true)
{
    internal const string FileName = "seedline-live-map.json";

    private static (ISaveStore Store, string Path) LocalFile()
    {
        var saves = SaveManager.Instance;
        var store = AccessTools.FieldRefAccess<SaveManager, ISaveStore>(saves, "_saveStore");
        return (store is CloudSaveStore cloud ? cloud.LocalStore : store,
            System.IO.Path.Combine(UserDataPathProvider.GetProfileDir(saves.CurrentProfileId), FileName));
    }

    internal static LiveMapPreference? Read(Guid runId)
    {
        try
        {
            var (store, path) = LocalFile();
            if (!store.FileExists(path)) return null;
            var value = JsonSerializer.Deserialize<LiveMapPreference>(store.ReadFile(path)!);
            return value?.RunId == runId ? value : null;
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: could not read the live map preference: {error.Message}");
            return null;
        }
    }

    internal void Write()
    {
        try
        {
            var (store, path) = LocalFile();
            store.WriteFile(path, JsonSerializer.Serialize(this));
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: could not write the live map preference: {error.Message}");
        }
    }
}
