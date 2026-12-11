using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string Id = "Seedline";
    internal static string Version => ModManager.GetLoadedMods().FirstOrDefault(m => m.manifest?.id == Id)?.manifest?.version
        ?? typeof(ModEntry).Assembly.GetName().Version!.ToString(3);
    internal static string GameBuild { get; private set; } = "";
    private static bool loggedMods;

    internal static void LogLoadedMods()
    {
        if (loggedMods || ModManager.State != ModManagerState.Initialized)
            return;
        Log.Info($"Seedline: loaded mods: {string.Join(", ", ModManager.GetLoadedMods().Select(m => $"{m.manifest?.id}@{m.manifest?.version}"))}.");
        loggedMods = true;
    }

    public static void Initialize()
    {
        // The loader marks disabled mods before any initializer runs, including mods later in load order.
        if (ModManager.Mods.FirstOrDefault(m => m.manifest?.id is "HextechRunes" or "CardAscension" &&
            m.state is not (ModLoadState.Disabled or ModLoadState.DisabledDuplicate)) is { } incompatible)
        {
            Log.Info($"Seedline: inactive because {incompatible.manifest!.id} is enabled.");
            return;
        }
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("This Seedline build requires Windows or macOS.");
        if (OperatingSystem.IsMacOS())
            Log.Info($"Seedline: starting experimental macOS build ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}).");
        var release = ReleaseInfoManager.Instance.ReleaseInfo;
        GameBuild = GameCompatibility.Check(release?.Version, release?.Commit, message => Log.Warn(message));

        var harmony = new Harmony(Id);
        try
        {
            PotionRewards.PatchFactory(harmony);
            // Install choice entry points before rewritten callers can inline their original async stubs.
            foreach (var patch in typeof(ModEntry).Assembly.GetTypes()
                .Where(t => t.IsDefined(typeof(HarmonyPatch), false) || t.IsDefined(typeof(ModelPatchAttribute), false))
                .OrderByDescending(t => CombatRouting.IsChoicePatch(t) || DeckRouting.IsChoicePatch(t)))
                GameModels.Patch(harmony, patch);
            PrecompiledCallers.Refresh(harmony,
                AccessTools.Method(typeof(Player), nameof(Player.PopulateCombatState)),
                AccessTools.Method(typeof(TreasureRoom), nameof(TreasureRoom.Exit)),
                RewardPatches.AsyncMethod(AccessTools.GetDeclaredMethods(typeof(CombatManager))
                    .Single(m => m.Name == "EndCombatInternal" && m.GetParameters().Length == 1)));
            DecisionTrace.Initialize(() => Path.Combine(Godot.OS.GetUserDataDir(), "logs", "seedline"), () =>
            {
                var run = RunManager.Instance.DebugOnlyGetState();
                var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState();
                return new
                {
                    build = GameBuild,
                    version = typeof(ModEntry).Assembly.GetName().Version?.ToString(),
                    run = run == null ? null : RunCheckpoints.Find(run)?.RunId.ToString(),
                    seed = run?.Rng.StringSeed,
                    act = run?.CurrentActIndex + 1,
                    floor = run?.TotalFloor,
                    round = combat?.RunState == run ? combat?.RoundNumber : null
                };
            }, error => Log.Warn($"Seedline: randomness diagnostics stopped for this session. {error}"));
            Log.Info($"Seedline: version={typeof(ModEntry).Assembly.GetName().Version}; Reward supplies and checkpoints initialized for {GameBuild}; checkpoint schema={RunCheckpoints.SchemaVersion}.");
        }
        catch
        {
            harmony.UnpatchAll(Id);
            throw;
        }
    }
}
