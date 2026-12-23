using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal readonly record struct ProfileSlots(int Active, int Count)
{
    internal const int NativeCount = ProfileSaveManager.maxProfileCount;
    internal static Func<int> ModdedCount { get; set; } = () => NativeCount;

    // Shared save paths change where histories live, not which slots are enabled.
    internal static ProfileSlots ForHistory => new(SaveManager.Instance.CurrentProfileId, ModdedCount());

    internal static ProfileSlots Current => new(SaveManager.Instance.CurrentProfileId,
        UserDataPathProvider.IsRunningModded ? ModdedCount() : NativeCount);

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
