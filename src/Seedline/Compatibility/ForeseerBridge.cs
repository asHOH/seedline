using System.Runtime.Loader;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;

namespace Seedline.Compatibility;

[ModInitializer(nameof(Initialize))]
internal static class ForeseerBridge
{
    public static void Initialize() => ModBridge.WhenLoaded("RandomForeseer", Install);

    private static void Install(Mod mod)
    {
        try
        {
            // The prototype and pre-API release both report 0.20.1.
            if (!mod.assemblies.Any(a => a.GetType("RandomForeseer.Api.PredictionApi")?.GetMethod("RegisterCombatProvider") != null))
                return;

            var assembly = typeof(ForeseerBridge).Assembly;
            using var stream = assembly.GetManifestResourceStream("Seedline.Foreseer.dll")!;
            var adapter = AssemblyLoadContext.GetLoadContext(assembly)!.LoadFromStream(stream);
            var register = adapter.GetType("Seedline.Foreseer.Targets", throwOnError: true)!.GetMethod("Register")!;
            Func<CombatState, Func<AbstractModel, IReadOnlyList<Creature>, Creature?>?> create = combat =>
                RunScope.Bypasses(combat.RunState) || CharacterCompatibility.IsModdedRun
                    ? null : new EnemyTargetPreview(combat).Pick;
            register.Invoke(null, [create]);
            Log.Info("Seedline: enabled Random Foreseer enemy targeting.");
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: Random Foreseer enemy targeting unavailable. {error}");
        }
    }
}
