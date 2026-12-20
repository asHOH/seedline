using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace Seedline.Compatibility;

internal static class ModBridge
{
    // The loader notifies after each mod's initializers run. Wait for both in either order.
    internal static void WhenLoaded(string id, Action<Mod> install)
    {
        if (ModManager.Mods.Any(m => m.manifest?.id == id && m.state is ModLoadState.None or ModLoadState.Loaded))
            ModManager.OnModDetected += OnLoaded;

        void OnLoaded(Mod mod)
        {
            if (mod.manifest?.id != ModEntry.Id && mod.manifest?.id != id) return;
            if (!ModManager.GetLoadedMods().Any(m => m.manifest?.id == ModEntry.Id) ||
                ModManager.GetLoadedMods().FirstOrDefault(m => m.manifest?.id == id) is not { } partner) return;

            ModManager.OnModDetected -= OnLoaded;
            if (ModEntry.GameBuild != "") install(partner);
        }
    }

    internal static void Register(string id, string version, string warning, Action<Mod, Harmony> install) =>
        WhenLoaded(id, partner =>
        {
            if (partner.manifest!.version != version)
            {
                Log.Warn($"Seedline: unsupported {id} {partner.manifest.version}. {warning}");
                return;
            }

            var harmony = new Harmony(ModEntry.Id + "." + id);
            try
            {
                install(partner, harmony);
                Log.Info($"Seedline: enabled {id} {version} bridge.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Log.Warn($"Seedline: {id} bridge unavailable. {warning} {error}");
            }
        });
}
