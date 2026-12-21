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
    private static HashSet<string> optionalFeatures = [];
    private static bool loggedMods;

    internal static bool IsOptionalActive(string feature) => optionalFeatures.Contains(feature);

    internal static string? TraceVersion => typeof(ModEntry).Assembly.GetName().Version?.ToString();

    internal static object TraceContext(RunState? run)
    {
        var combat = CombatManager.Instance.DebugOnlyGetState();
        var state = run == null ? null : RunCheckpoints.Find(run);
        return new
        {
            build = GameBuild,
            version = TraceVersion,
            run = state?.RunId,
            attempt = state?.Attempt?.ForRecord(),
            seed = run?.Rng.StringSeed,
            act = run?.CurrentActIndex + 1,
            floor = run?.TotalFloor,
            round = combat?.RunState == run ? combat?.RoundNumber : null
        };
    }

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
        Dictionary<string, Harmony>? optional = null;
        try
        {
            PotionRewards.PatchFactory(harmony);
            var patchTypes = typeof(ModEntry).Assembly.GetTypes()
                .Where(t => t.IsDefined(typeof(HarmonyPatch), false) || t.IsDefined(typeof(ModelPatchAttribute), false))
                .ToArray();
            // Install choice and relic grant entry points before rewritten callers can inline their original async stubs.
            foreach (var patch in patchTypes
                .Where(t => !t.IsDefined(typeof(OptionalPatchAttribute), false))
                .OrderByDescending(t => CombatRouting.IsChoicePatch(t) || DeckRouting.IsChoicePatch(t) ||
                    ComparisonAcquisitions.IsRelicGrantPatch(t)))
                GameModels.Patch(harmony, patch);
            PrecompiledCallers.Refresh(harmony,
                AccessTools.Method(typeof(Player), nameof(Player.PopulateCombatState)),
                AccessTools.Method(typeof(TreasureRoom), nameof(TreasureRoom.Exit)),
                RewardPatches.AsyncMethod(AccessTools.GetDeclaredMethods(typeof(CombatManager))
                    .Single(m => m.Name == "EndCombatInternal" && m.GetParameters().Length == 1)));
            optional = GameModels.PatchOptional(Id,
                patchTypes.Where(t => t.IsDefined(typeof(OptionalPatchAttribute), false)),
                GameModels.IsStrict, message => Log.Warn(message));
            DecisionTrace.Initialize(() => Path.Combine(Godot.OS.GetUserDataDir(), "logs", "seedline"),
                () => TraceContext(RunManager.Instance.DebugOnlyGetState()),
                error => Log.Warn($"Seedline: randomness diagnostics stopped for this session. {error}"));
            optionalFeatures = [.. optional.Keys];
            Log.Info($"Seedline: version={typeof(ModEntry).Assembly.GetName().Version}; Reward supplies and checkpoints initialized for {GameBuild}; checkpoint schema={RunCheckpoints.SchemaVersion}.");
        }
        catch
        {
            if (optional != null)
                foreach (var featureHarmony in optional.Values)
                    featureHarmony.UnpatchAll(featureHarmony.Id);
            harmony.UnpatchAll(Id);
            throw;
        }
    }
}
