using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class ComparisonCombatHp
{
    private sealed class Fight(ICombatState combat, JsonObject record)
    {
        internal ICombatState Combat { get; } = combat;
        internal JsonArray? Losses;

        internal void BeginSide(CombatSide side)
        {
            Losses = new JsonArray();
            var turns = record["turns"]!.AsArray();
            if (side == CombatSide.Player)
            {
                turns.Add(new JsonArray(Losses));
                record["hp_changes"]!.AsArray().Add(new JsonArray());
            }
            else turns[^1]!.AsArray().Add(Losses);
        }

        internal void HpChanged(int before, int after)
        {
            if (before == after || Losses == null || !CombatManager.Instance.IsInProgress || RunManager.Instance.IsAbandoned) return;
            record["hp_changes"]!.AsArray()[^1]!.AsArray().Add(after - before);
            if (after < before)
                ComparisonState.AddHpLoss(Losses, source.Value?.DeepClone(), before - after);
        }
    }

    private static Fight? fight;
    private static readonly AsyncLocal<JsonNode?> source = new();
    private static readonly AsyncLocal<MoveState?> move = new();
    private static readonly Type loseMaxHpContinuation = RewardPatches.AsyncMethod(typeof(CreatureCmd), nameof(CreatureCmd.LoseMaxHp)).DeclaringType!;

    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCombatStart))]
    private static class Begin
    {
        private static void Prefix(IRunState runState, ICombatState? combatState)
        {
            if (combatState == null || runState is not RunState run || RunCheckpoints.Find(run) is not { } state ||
                run.CurrentRoom is not CombatRoom { IsPreFinished: false } room || ComparisonLifecycle.Location(run, room) is not { } at) return;
            fight = new(combatState, state.Comparison.BeginCombatHpLoss(at, combatState.Enemies.Count));
            combatState.Players[0].Creature.CurrentHpChanged += fight.HpChanged;
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnStart))]
    private static class Side
    {
        private static void Prefix(ICombatState combatState, CombatSide side)
        {
            if (fight?.Combat == combatState) fight.BeginSide(side);
        }
    }

    [HarmonyPatch(typeof(CombatManager), nameof(CombatManager.Reset))]
    private static class Cleanup
    {
        private static void Prefix()
        {
            if (fight == null) return;
            fight.Combat.Players[0].Creature.CurrentHpChanged -= fight.HpChanged;
            fight = null;
        }
    }

    [HarmonyPatch(typeof(MoveState), nameof(MoveState.PerformMove))]
    private static class ExecutingMove
    {
        private static void Prefix(MoveState __instance, out MoveState? __state)
        {
            __state = move.Value;
            move.Value = __instance;
        }
        private static void Finalizer(MoveState? __state) => move.Value = __state;
    }

    // AttackCommand uses the prepared-target Damage overload. Bind its explicit source once
    // for the entire attack, rather than inspecting a call stack for each hit.
    [HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
    private static class Attack
    {
        private static void Prefix(AttackCommand __instance, out JsonNode? __state)
        {
            __state = source.Value;
            if (fight?.Losses == null) return;
            var monster = __instance.Attacker?.Monster;
            source.Value = __instance.ModelSource is { } model ? model.Id.ToString() :
                monster != null && move.Value is { } current &&
                (monster.NextMove == current || monster.MoveStateMachine?.States.GetValueOrDefault(current.Id) == current)
                    ? new JsonArray(monster.Id.ToString(), current.Id) : null;
        }
        private static void Finalizer(JsonNode? __state) => source.Value = __state;
    }

    // Resolve the immediate emitter before the command awaits. Do not search past another
    // game subsystem for an outer card or monster: a reaction can have a different cause.
    private static JsonNode? Cause(CardModel? card = null, PlayerChoiceContext? context = null)
    {
        foreach (var frame in new StackTrace().GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            // Both the damage and the later clamp are issued by LoseMaxHp itself.
            if (type == loseMaxHpContinuation) return source.Value;
            while (type?.DeclaringType != null && !typeof(AbstractModel).IsAssignableFrom(type)) type = type.DeclaringType;
            if (type == null || type == typeof(CreatureCmd)) continue;
            if (!type.IsAbstract && typeof(AbstractModel).IsAssignableFrom(type)) return ModelDb.GetId(type).ToString();
            if (type.Assembly == typeof(CreatureCmd).Assembly) break;
        }
        return (context?.LastInvolvedModel ?? card)?.Id.ToString();
    }

    [HarmonyPatch]
    private static class Damage
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.GetDeclaredMethods(typeof(CreatureCmd)).Single(m => m.Name == nameof(CreatureCmd.Damage) &&
                m.GetParameters().Length == 8 && m.GetParameters()[1].ParameterType == typeof(IEnumerable<Creature>)),
            AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.LoseMaxHp))
        ];
        private static void Prefix(PlayerChoiceContext choiceContext, CardModel? cardSource, out JsonNode? __state)
        {
            __state = source.Value;
            if (fight?.Losses != null) source.Value = Cause(cardSource, choiceContext);
        }
        private static void Finalizer(JsonNode? __state) => source.Value = __state;
    }

    [HarmonyPatch]
    private static class DirectHpChange
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Kill), [typeof(IReadOnlyCollection<Creature>), typeof(CardModel), typeof(bool)]),
            AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.SetCurrentHp)),
            AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.SetMaxHp))
        ];
        private static void Prefix(out JsonNode? __state)
        {
            __state = source.Value;
            if (fight?.Losses != null) source.Value = Cause();
        }
        private static void Finalizer(JsonNode? __state) => source.Value = __state;
    }
}
