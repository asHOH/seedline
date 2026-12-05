using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class ComparisonLifecycle
{
    internal static void EnterEnvironment(ComparisonState state, int reload)
    {
        var mods = ModManager.GetLoadedMods().Where(m => m.manifest != null).Select(m => m.manifest!).ToArray();
        var version = mods.FirstOrDefault(m => m.id == ModEntry.Id)?.version ??
            typeof(ModEntry).Assembly.GetName().Version!.ToString(3);
        state.EnterEnvironment(reload, ModEntry.GameBuild, version,
            mods.Where(m => m.id != ModEntry.Id).Select(m => (m.id!, (string?)m.version)));
    }

    [HarmonyPatch(typeof(RunState), nameof(RunState.AppendToMapPointHistory))]
    private static class MapPoint
    {
        private static void Postfix(RunState __instance)
        {
            if (RunCheckpoints.Find(__instance) is not { } state) return;
            var coord = __instance.CurrentMapCoord;
            state.Comparison.RecordMapPoint(__instance.CurrentActIndex,
                __instance.MapPointHistory[__instance.CurrentActIndex].Count - 1, coord?.col, coord?.row);
        }
    }
}
