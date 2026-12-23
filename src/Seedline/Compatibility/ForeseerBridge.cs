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

    private static (Func<AbstractModel, IReadOnlyList<Creature>, Creature?> PickTarget, Func<int, ModelId> OrbAt)? CreateCombat(CombatState combat) =>
        RunScope.Bypasses(combat.RunState) || CharacterCompatibility.IsModdedRun
            ? null : (new EnemyTargetPreview(combat).Pick, CombatOrbs.Preview(combat));

    private static (Func<IReadOnlyList<PotionModel>, (PotionModel Potion, int Price)?> Restock,
        Func<IReadOnlyList<PotionModel>, PotionModel?> PickUniform,
        Func<IReadOnlyList<PotionModel>, PotionModel?> PickReward)? CreatePotions(IRunState run)
    {
        if (run is not RunState live || RunScope.Bypasses(live) || RunCheckpoints.Find(live) is not { } state) return null;
        var preview = new PotionRewards.Preview(state);
        return (preview.Restock, preview.PickUniform, preview.PickReward);
    }

    private static void Install(Mod mod)
    {
        try
        {
            // The release and API prototypes all report 0.20.1.
            if (!mod.assemblies.Any(a => a.GetType("RandomForeseer.Api.PredictionApi") is { } api &&
                api.GetMethod("RegisterCombatProvider") != null && api.GetMethod("RegisterRunProvider") != null &&
                a.GetType("RandomForeseer.Api.RunDecisionProvider") is { } run &&
                run.GetMethod("PickUniformPotion") != null && run.GetMethod("PickPotionReward") != null &&
                a.GetType("RandomForeseer.Api.CombatDecisionProvider") is { } combat &&
                combat.GetMethod("PickOrb") != null && combat.GetMethod("OnRandomOrbChanneled") != null))
                return;

            var assembly = typeof(ForeseerBridge).Assembly;
            using var stream = assembly.GetManifestResourceStream("Seedline.Foreseer.dll")!;
            var adapter = AssemblyLoadContext.GetLoadContext(assembly)!.LoadFromStream(stream);
            void Register(string type, Delegate factory) =>
                adapter.GetType("Seedline.Foreseer." + type, throwOnError: true)!.GetMethod("Register")!.Invoke(null, [factory]);
            Register("CombatProvider", CreateCombat);
            Register("Potions", CreatePotions);
            Log.Info("Seedline: enabled Random Foreseer combat and potion providers.");
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: Random Foreseer provider registration failed. {error}");
        }
    }
}
