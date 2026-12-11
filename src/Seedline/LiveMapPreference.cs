using System.Text.Json;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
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

    private static string StorageName => $"{UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId)}/{FileName}";

    internal static LiveMapPreference? Read(Guid runId)
    {
        try
        {
            var store = ModStorage.For(ModEntry.Id);
            var name = StorageName;
            var legacy = !store.Exists(name);
            string? json;
            if (legacy)
            {
                // Older versions kept the preference beside the profile's saves folder.
                var profile = new GodotFileIo(UserDataPathProvider.GetProfileScopedBasePath(SaveManager.Instance.CurrentProfileId));
                json = profile.FileExists(FileName) ? profile.ReadFile(FileName) : null;
            }
            else json = store.ReadText(name);
            if (json == null || JsonSerializer.Deserialize<LiveMapPreference>(json) is not { } value || value.RunId != runId) return null;
            if (legacy) value.Write();
            return value;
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
            ModStorage.For(ModEntry.Id).WriteText(StorageName, JsonSerializer.Serialize(this));
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: could not write the live map preference: {error.Message}");
        }
    }
}
