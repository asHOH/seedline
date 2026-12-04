using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline;

internal static class RunHistoryLabels
{
    internal const string SavedName = "seedline";
    private static readonly ConditionalWeakTable<RunHistory, object> marked = new();
    private static readonly object marker = new();

    internal static bool IsSeedline(RunHistory history) => marked.TryGetValue(history, out _);

    private static RunHistory Mark(RunHistory history, SerializableRun run)
    {
        if (RunCheckpoints.Find(run) != null)
            marked.AddOrUpdate(history, marker);
        return history;
    }

    [HarmonyPatch(typeof(RunHistoryUtilities), nameof(RunHistoryUtilities.CreateRunHistoryEntry))]
    private static class Record
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var save = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(save))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(RunHistoryLabels), nameof(Mark)));
                }
                yield return instruction;
            }
        }
    }

    [HarmonyPatch]
    private static class Serialization
    {
        private static MethodBase TargetMethod() => AccessTools.Method(JsonSerializationUtility.DefaultResolver.GetType(), "Create_RunHistory");

        private static void Postfix(JsonTypeInfo<RunHistory> __result)
        {
            // Keep the game's serializer, schema and storage path. Vanilla ignores this optional field.
            var property = __result.CreateJsonPropertyInfo(typeof(bool), SavedName);
            property.Get = history => IsSeedline((RunHistory)history);
            property.Set = (history, value) =>
            {
                if (value is true)
                    marked.AddOrUpdate((RunHistory)history, marker);
                else
                    marked.Remove((RunHistory)history);
            };
            property.ShouldSerialize = (_, value) => value is true;
            __result.Properties.Add(property);
        }
    }

    [HarmonyPatch(typeof(NRunHistory), "LoadTimeDetails")]
    private static class Display
    {
        private static void Postfix(RunHistory history, MegaRichTextLabel ____seedLabel)
        {
            if (IsSeedline(history))
                ____seedLabel.Text = NoticeText.Get("HistorySeedPrefix") + ____seedLabel.Text;
        }
    }
}
