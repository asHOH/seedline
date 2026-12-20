using System.Runtime.Loader;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline.Compatibility;

[ModInitializer(nameof(Initialize))]
internal static class ForeseerBridge
{
    public static void Initialize() => ModBridge.WhenLoaded("RandomForeseer", Install);

    private static Func<AbstractModel, IReadOnlyList<Creature>, Creature?>? CreateTargets(CombatState combat) =>
        RunScope.Bypasses(combat.RunState) || CharacterCompatibility.IsModdedRun
            ? null : new EnemyTargetPreview(combat).Pick;

    private static Func<IReadOnlyList<PotionModel>, (PotionModel Potion, int Price)?>? CreatePotions(IRunState run) =>
        run is RunState live && !RunScope.Bypasses(live) && RunCheckpoints.Find(live) is { } state
            ? new PotionRewards.CourierPreview(state).Restock : null;

    private static void Install(Mod mod)
    {
        try
        {
            // The prototype and pre-API release both report 0.20.1.
            if (!mod.assemblies.Any(a => a.GetType("RandomForeseer.Api.PredictionApi") is { } api &&
                api.GetMethod("RegisterCombatProvider") != null && api.GetMethod("RegisterRunProvider") != null))
                return;

            var assembly = typeof(ForeseerBridge).Assembly;
            using var stream = assembly.GetManifestResourceStream("Seedline.Foreseer.dll")!;
            var adapter = AssemblyLoadContext.GetLoadContext(assembly)!.LoadFromStream(stream);
            void Register(string type, Delegate factory) =>
                adapter.GetType("Seedline.Foreseer." + type, throwOnError: true)!.GetMethod("Register")!.Invoke(null, [factory]);
            Register("Targets", CreateTargets);
            Register("Potions", CreatePotions);
            Log.Info("Seedline: enabled Random Foreseer enemy targeting and Courier potion restocks.");
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: Random Foreseer provider registration failed. {error}");
        }
    }
}
