using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Seedline;

internal static class RewardPatches
{
    internal static MethodInfo AsyncMethod(Type type, string name, Type[]? parameters = null) =>
        AsyncMethod(AccessTools.Method(type, name, parameters));

    internal static MethodInfo AsyncMethod(MethodInfo method) =>
        AccessTools.Method(method.GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType, "MoveNext");

    internal static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions,
        Func<MethodInfo, bool> match, MethodInfo replacement, int expected = 1, Func<CodeInstruction[]>? loadArguments = null)
    {
        var count = 0;
        foreach (var instruction in instructions)
        {
            if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                instruction.operand is MethodInfo method && match(method))
            {
                // Each call site needs its own instructions and branch targets.
                if (loadArguments != null)
                {
                    var loads = loadArguments();
                    loads[0].MoveLabelsFrom(instruction);
                    foreach (var load in loads) yield return load;
                }
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                count++;
            }
            yield return instruction;
        }
        if (count != expected)
            throw new InvalidOperationException($"Expected {expected} interception(s) for {replacement.DeclaringType?.Name}.{replacement.Name}, found {count}.");
    }
}
