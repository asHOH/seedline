using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal readonly record struct ProfileSlots(int Active, int Count)
{
    internal const int NativeCount = ProfileSaveManager.maxProfileCount;
    internal static int StartupCount { get; set; } = NativeCount;
    internal static Func<int> EnabledCount { get; set; } = () => NativeCount;

    // Shared save paths change where histories live, not which slots are enabled.
    internal static ProfileSlots ForHistory => new(SaveManager.Instance.CurrentProfileId, EnabledCount());

    private int PendingThrough { get; init; }
    internal bool AwaitsRestart(int number) => number != Active && number > Count && number <= PendingThrough;

    // Better Save Slots only downloads extra profiles at startup, and only for separate saves.
    internal static ProfileSlots ForReplay(ProfileReadStore? store)
    {
        var active = SaveManager.Instance.CurrentProfileId;
        if (!UserDataPathProvider.IsRunningModded) return new(active, NativeCount);
        var count = EnabledCount();
        try
        {
            if (count <= StartupCount || store?.CloudSyncEnabled == false) return new(active, count);
        }
        catch (Exception error) { Log.Warn($"Seedline: could not check cloud sync: {error.Message}"); }
        return new(active, StartupCount) { PendingThrough = count };
    }

    internal IEnumerable<int> Numbers
    {
        get
        {
            for (var number = 1; number <= Count; number++) yield return number;
            // Reducing the slot count need not switch away from an already active profile.
            if (Active > Count) yield return Active;
        }
    }
}
