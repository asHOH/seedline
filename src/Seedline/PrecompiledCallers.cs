using System.Reflection;
using HarmonyLib;

namespace Seedline;

internal static class PrecompiledCallers
{
    // Re-emit the caller from IL after its callees are patched. An old native body can contain vanilla inline copies.
    internal static void Refresh(Harmony harmony, params MethodBase[] callers)
    {
        var keepCalls = new HarmonyMethod(typeof(PrecompiledCallers), nameof(KeepCalls));
        foreach (var caller in callers)
            harmony.Patch(caller, transpiler: keepCalls);
    }

    private static IEnumerable<CodeInstruction> KeepCalls(IEnumerable<CodeInstruction> instructions) => instructions;
}
