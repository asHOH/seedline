using HarmonyLib;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal static class ComparisonLifecycle
{
    private sealed class RoomRecord(JsonArray at, bool restoring)
    {
        internal JsonArray At { get; } = at;
        internal bool Restoring = restoring;
    }
    private static readonly ConditionalWeakTable<AbstractRoom, RoomRecord> rooms = new();

    internal static JsonArray? Location(RunState run, AbstractRoom? room = null)
    {
        room ??= run.CurrentRoom;
        if (room != null && rooms.TryGetValue(room, out var saved)) return (JsonArray)saved.At.DeepClone();
        if (run.MapPointHistory.Count <= run.CurrentActIndex || run.MapPointHistory[run.CurrentActIndex].Count == 0) return null;
        var at = new JsonArray(run.CurrentActIndex, run.MapPointHistory[run.CurrentActIndex].Count - 1,
            run.CurrentMapPointHistoryEntry!.Rooms.Count - 1);
        if (room != null) rooms.AddOrUpdate(room, new((JsonArray)at.DeepClone(), false));
        return at;
    }

    internal static bool IsReconstructing(RunState run) => run.CurrentRoom is { } room &&
        rooms.TryGetValue(room, out var record) && record.Restoring;

    [HarmonyPatch(typeof(RunManager), "EnterRoomInternal")]
    private static class Room
    {
        private static void Prefix(RunManager __instance, AbstractRoom room, bool isRestoringRoomStackBase)
        {
            var run = __instance.DebugOnlyGetState();
            if (run == null || RunCheckpoints.Find(run) == null || Location(run, room) is not { } at) return;
            if (isRestoringRoomStackBase)
            {
                var index = run.CurrentMapPointHistoryEntry!.Rooms.FindLastIndex(r => r.RoomType == room.RoomType && r.ModelId == room.ModelId);
                if (index >= 0) at[2] = index;
            }
            rooms.AddOrUpdate(room, new(at, isRestoringRoomStackBase));
        }
        private static void Postfix(AbstractRoom room, ref Task __result) => __result = Finish(__result, room);
        private static async Task Finish(Task task, AbstractRoom room)
        {
            await task;
            if (rooms.TryGetValue(room, out var record)) record.Restoring = false;
        }
    }

    internal static void EnterEnvironment(ComparisonState state, int reload)
    {
        var mods = ModManager.GetLoadedMods().Where(m => m.manifest != null).Select(m => m.manifest!).ToArray();
        state.EnterEnvironment(reload, ModEntry.GameBuild, ModEntry.Version,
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

    [ModelPatch("Relics.WingedBoots", "AfterRoomEntered")]
    private static class WingedBootsUse
    {
        private static void Prefix(RelicModel __instance, out int __state) => __state = GameModels.Property<int>(__instance, "TimesUsed");

        private static void Postfix(RelicModel __instance, int __state)
        {
            if (GameModels.Property<int>(__instance, "TimesUsed") > __state && __instance.Owner.RunState is RunState run && !IsReconstructing(run))
                RunCheckpoints.Find(run)?.Comparison.RecordWingedBootsUse(run.TotalFloor);
        }
    }

    [HarmonyPatch(typeof(RunManager), "InitializeShared")]
    private static class StartClock
    {
        private static void Postfix(RunManager __instance, long runTime)
        {
            if (CurrentComparison(__instance) is not { } state) return;
            state.Clock = new ComparisonClock(state.CheckpointMilliseconds ?? runTime * 1000, TimeProvider.System, __instance.WinTime > 0);
            state.CheckpointMilliseconds = null;
        }
    }

    private static ComparisonState? CurrentComparison(RunManager manager) =>
        manager.DebugOnlyGetState() is { } run ? RunCheckpoints.Find(run)?.Comparison : null;

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.WinTime), MethodType.Setter)]
    private static class FinalVictory
    {
        private static void Postfix(RunManager __instance)
        {
            if (__instance.WinTime > 0) CurrentComparison(__instance)?.Clock?.FreezeAtVictory();
        }
    }

    [HarmonyPatch]
    private static class FloorCheckpoint
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(RunSaveManager),
            nameof(RunSaveManager.SaveRun), [typeof(AbstractRoom)]);

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(RunManager) && m.Name == nameof(RunManager.ToSave),
                AccessTools.Method(typeof(FloorCheckpoint), nameof(Capture)));

        private static SerializableRun Capture(RunManager manager, AbstractRoom? room)
        {
            var run = manager.DebugOnlyGetState()!;
            RunCheckpoints.BeginSave(run);
            var save = manager.ToSave(room);
            if (RunCheckpoints.Find(save) is not { } snapshot || (room == null && !manager.IsChangingRooms) ||
                RunCheckpoints.Location(save) is not { } location) return save;
            var live = RunCheckpoints.Require(run).Comparison;
            if (room == null) snapshot.Comparison.CaptureCheckpoint(location.Floor);
            // The last boss still needs its normal Continue and timing, but there is no play left to replay.
            else if (location.Kind == "victory" && save.WinTime == 0)
                snapshot.Comparison.CaptureCheckpoint(location.Floor, ReplayPoint.Victory);
            var player = save.Players[0];
            var milliseconds = snapshot.Comparison.CheckpointMilliseconds;
            var slots = new string?[player.MaxPotionSlotCount];
            foreach (var potion in player.Potions) slots[potion.SlotIndex] = potion.Id!.ToString();
            live.RecordInventory(location.Floor, location.Kind, player.Deck.Select(InventoryItem),
                player.Relics.Select(InventoryItem), snapshot.Comparison);
            foreach (var state in new[] { live, snapshot.Comparison })
            {
                state.RecordPotionBelt(location.Floor, location.Kind, slots);
                if (room == null) state.RecordFloorEntry(location.Floor - 1, save.RunTime, milliseconds);
                else if (room is CombatRoom { ParentEventId: null }) state.RecordCombatVictory(location.Floor - 1, save.RunTime, milliseconds);
            }
            return save;
        }

        private static JsonObject InventoryItem<T>(T item) where T : class =>
            InventoryProjection.Clean(JsonSerializer.SerializeToNode(item, JsonSerializationUtility.GetTypeInfo<T>())!.AsObject());
    }
}
