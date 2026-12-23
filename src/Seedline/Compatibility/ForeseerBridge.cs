using System.Runtime.Loader;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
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

    private static void InstallClairvoyance(Type api)
    {
        if (api.GetMethod("WasCrystalSphereClairvoyanceEnabled") is not { } query) return;
        var exposed = query.CreateDelegate<Func<CrystalSphereMinigame, bool>>();
        var subscribe = AccessTools.Method("STS2RitsuLib.Settings.ModSettingsBindingWriteEvents:SubscribeValueWrittenWhileNodeAlive")
            .CreateDelegate<Action<Node, Action<object>>>();

        // Ready follows both _Ready postfixes. RF has applied its initial setting and subscribed first.
        CrystalSphereSymmetry.WatchClairvoyance = (screen, game, observe) => screen.Ready += () =>
        {
            if (exposed(game)) observe();
            else subscribe(screen, _ =>
            {
                if (exposed(game)) observe();
            });
        };
    }

    private static void Install(Mod mod)
    {
        try
        {
            // The release and API prototypes all report 0.20.1.
            var api = mod.assemblies.Select(a => a.GetType("RandomForeseer.Api.PredictionApi")).FirstOrDefault(t => t != null);
            if (api == null) return;
            try { InstallClairvoyance(api); }
            catch (Exception error) { Log.Warn($"Seedline: Random Foreseer clairvoyance unavailable. {error}"); }
            if (api.GetMethod("RegisterCombatProvider") == null || api.GetMethod("RegisterRunProvider") == null ||
                api.Assembly.GetType("RandomForeseer.Api.RunDecisionProvider") is not { } run ||
                run.GetMethod("PickUniformPotion") == null || run.GetMethod("PickPotionReward") == null ||
                api.Assembly.GetType("RandomForeseer.Api.CombatDecisionProvider") is not { } combat ||
                combat.GetMethod("PickOrb") == null || combat.GetMethod("OnRandomOrbChanneled") == null)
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
