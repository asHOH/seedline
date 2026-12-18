using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal readonly record struct PromptPreferences(int Profile)
{
    internal static PromptPreferences Current => new(SaveManager.Instance.CurrentProfileId);

    private string Directory => UserDataPathProvider.GetProfileDir(Profile);
    internal string FullContent => $"{Directory}/hide-content-notice.json";
    internal string VanillaSeed => $"{Directory}/hide-vanilla-seed-notice.json";
    internal string ReplayProfile => $"{Directory}/replay-profile.json";

    internal bool Reset()
    {
        var storage = ModStorage.For(ModEntry.Id);
        // Try all three even if one file could not be removed. Other settings and saves stay intact.
        return storage.Delete(FullContent) & storage.Delete(VanillaSeed) & storage.Delete(ReplayProfile);
    }
}
