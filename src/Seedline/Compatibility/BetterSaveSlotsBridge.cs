using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace Seedline.Compatibility;

[ModInitializer(nameof(Initialize))]
internal static class BetterSaveSlotsBridge
{
    private const string Id = "BetterSaveSlots";

    public static void Initialize() => ModBridge.WhenLoaded(Id, mod =>
    {
        try
        {
            var assembly = mod.assemblies.Single(a => a.GetName().Name == Id);
            var settings = assembly.GetType("BetterSaveSlots.Configuration.BetterSaveSlotsSettings", true)!;
            var getter = settings.GetProperty("EffectiveSlotCount")?.GetMethod
                ?? throw new MissingMemberException(settings.FullName, "EffectiveSlotCount");
            ProfileSlots.EnabledCount = getter.CreateDelegate<Func<int>>();
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: could not read {Id} slot count. Using native slots and the active profile. {error.Message}");
        }
    });
}
