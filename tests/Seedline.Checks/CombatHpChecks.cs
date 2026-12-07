using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace Seedline.Checks;

internal sealed class ExternalHpLossPower : PowerModel
{
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;

    internal static async Task Trigger(Creature target) =>
        await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), target, 1, ValueProp.Unpowered | ValueProp.Unblockable, null, null);
}

public static partial class Checks
{
    private static async Task CheckCombatHpLoss()
    {
        var run = StartGoldRun();
        var player = run.Players[0];
        var combat = CombatFixture.CreateActiveCombat(run);
        var room = new CombatRoom(combat);
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, null);
        run.CurrentMapPointHistoryEntry!.Rooms.Add(new() { RoomType = room.RoomType, ModelId = room.ModelId });
        run.PushRoom(room);
        var beforeFight = RunManager.Instance.ToSave(null);
        await Hook.BeforeCombatStart(run, combat);
        var state = RunCheckpoints.Require(run).Comparison;
        JsonNode Record() => state.ToJson()["combat_hp_loss"]![0]!;
        Assert((int)Record()["initial_count"]! == combat.Enemies.Count && combat.Enemies.Count > 0,
            "combat start records the opening enemy count before later summons");
        Assert(Record()["at"]!.ToJsonString() == "[0,0,1]" && Record()["turns"]!.AsArray().Count == 0,
            "HP history distinguishes the event's combat subroom before either side starts");

        var context = new ThrowingPlayerChoiceContext();
        var creature = player.Creature;
        await Hook.BeforeSideTurnStart(combat, CombatSide.Player, [creature]);
        player.PlayerCombatState!.IncrementTurnNumber();
        await Hook.BeforeSideTurnStart(combat, CombatSide.Player, [creature]);
        var blood = run.CreateCard<Bloodletting>(player);
        await CreatureCmd.GainBlock(creature, 5, ValueProp.Unpowered, null);
        await CreatureCmd.Damage(context, creature, 5, ValueProp.Unpowered, blood, null);
        await CreatureCmd.Damage(context, creature, 3, ValueProp.Unblockable | ValueProp.Unpowered, blood, null);
        await CreatureCmd.Heal(creature, 2);
        await CreatureCmd.Damage(context, creature, 3, ValueProp.Unblockable | ValueProp.Unpowered, blood, null);
        var enemy = combat.Enemies[0];
        await PowerCmd.Apply<ThornsPower>(context, enemy, 2, enemy, null);
        await CreatureCmd.Damage(context, enemy, 1, ValueProp.Move, run.CreateCard<Bash>(player), null);
        var poison = (await PowerCmd.Apply<PoisonPower>(context, creature, 2, enemy, null))!;
        await poison.Trigger();
        Assert(Record()["turns"]!.ToJsonString() ==
            """[[[]],[[["CARD.BLOODLETTING",6],["POWER.THORNS_POWER",2],["POWER.POISON_POWER",2]]]]""",
            $"HP history preserves a zero-loss extra-turn boundary and immediate nested effects, without subtracting healing: {Record()}");

        Assert(Record()["hp_changes"]!.ToJsonString() == "[[],[-3,2,-3,-2,-2]]",
            "turn changes retain repeated hits and intervening healing in observation order");

        combat.CurrentSide = CombatSide.Enemy;
        await Hook.BeforeSideTurnStart(combat, CombatSide.Enemy, combat.Enemies);
        var monster = enemy.Monster!;
        monster.SetMoveImmediate((MoveState)monster.MoveStateMachine!.States["ONE_TWO_MOVE"], true);
        var before = creature.CurrentHp;
        await monster.PerformMove();
        var move = Record()["turns"]![1]![1]!.AsArray().Single()!;
        Assert(move[0]!.ToJsonString() == """["MONSTER.AXEBOT","ONE_TWO_MOVE"]""" &&
            move[1]!.GetValue<long>() == before - creature.CurrentHp && before > creature.CurrentHp,
            $"HP history groups both hits of the executing monster move: {move}");

        await ExternalHpLossPower.Trigger(creature);
        Assert(Record()["turns"]![1]![1]!.AsArray().Last()!.ToJsonString() == """["POWER.EXTERNAL_HP_LOSS_POWER",1]""",
            "a power in another assembly is the immediate cause even with a fresh choice context");
        await CreatureCmd.Heal(creature, creature.MaxHp);
        player.AddRelicInternal(ModelDb.Relic<TungstenRod>().ToMutable());
        await PowerCmd.Apply<PaperCutsPower>(context, enemy, 3, enemy, null);
        var probe = new Harmony("Seedline.Checks.AsyncHpClamp");
        probe.Patch(AccessTools.Method(typeof(TungstenRod), nameof(TungstenRod.AfterModifyingHpLostAfterOsty)),
            postfix: new HarmonyMethod(typeof(Checks), nameof(DelayRodFlash)));
        var oldMax = creature.MaxHp;
        try { await CreatureCmd.Damage(context, creature, 2, ValueProp.Move, enemy); }
        finally { probe.UnpatchAll(probe.Id); }
        var losses = Record()["turns"]![1]![1]!.AsArray();
        Assert(creature.CurrentHp == oldMax - 3 && creature.MaxHp == creature.CurrentHp &&
            losses.Any(loss => loss![0]?.ToString() == "POWER.PAPER_CUTS_POWER" && loss[1]!.GetValue<long>() == 2),
            $"Paper Cuts retains both the damage and the max-HP clamp across a suspended hit: {losses}");
        room.MarkPreFinished();
        var frozen = RunManager.Instance.ToSave(room);
        var restored = RunCheckpoints.Decode(System.Text.Encoding.UTF8.GetString(RunCheckpoints.Encode(frozen)), frozen.SchemaVersion);
        Assert(RunCheckpoints.Require(beforeFight).Comparison.ToJson()["combat_hp_loss"] == null &&
            JsonNode.DeepEquals(Record(), RunCheckpoints.Require(restored).Comparison.ToHistory(Guid.NewGuid(), 1)["combat_hp_loss"]![0]),
            "entry rollback discards combat losses and the later checkpoint carries them into history");
        RunManager.Instance.CleanUp();
        var oldCreature = creature;
        var previousTurns = Record()["turns"]!.ToJsonString();

        foreach (var abandon in new[] { false, true })
        {
            run = StartGoldRun();
            combat = CombatFixture.CreateActiveCombat(run);
            room = new CombatRoom(combat);
            run.AppendToMapPointHistory(MapPointType.Monster, room.RoomType, room.ModelId);
            run.PushRoom(room);
            creature = run.Players[0].Creature;
            await Hook.BeforeCombatStart(run, combat);
            await Hook.BeforeSideTurnStart(combat, CombatSide.Player, [creature]);
            oldCreature.SetCurrentHpInternal(oldCreature.CurrentHp - 1);
            Assert(Record()["turns"]!.ToJsonString() == previousTurns, "ending combat detaches its HP recorder before the next fight");
            var hp = creature.CurrentHp;
            if (abandon)
                await (Task)AccessTools.Method(typeof(RunManager), "AbandonInternal").Invoke(RunManager.Instance, null)!;
            else
                await DoomPower.DoomKill([creature]);
            var history = RunCheckpoints.Require(RunManager.Instance.ToSave(null)).Comparison.ToHistory(Guid.NewGuid(), 0);
            Assert(creature.IsDead && history["combat_hp_loss"]![0]!["turns"]!.ToJsonString() ==
                (abandon ? "[[[]]]" : $"""[[[["POWER.DOOM_POWER",{hp}]]]]"""),
                $"the final partial turn counts a direct Doom kill but not an abandonment kill (abandoned={abandon})");
            RunManager.Instance.CleanUp();
        }
    }

    // Force the max-HP command to resume without Paper Cuts on its synchronous stack.
    private static void DelayRodFlash(ref Task __result) => __result = Task.WhenAll(__result, ExportFrame());
}
