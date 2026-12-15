using HarmonyLib;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

internal static class RoomSelection
{
    internal static RoomType Resolve(double roll, double monster, double chest, double shop)
    {
        monster = Math.Clamp(monster, 0, 1);
        chest = Math.Clamp(chest, 0, 1 - monster);
        shop = Math.Clamp(shop, 0, 1 - monster - chest);
        var start = Math.Clamp(7d / 15 - monster / 2, chest, 1 - shop - monster);
        return roll < chest ? RoomType.Treasure : roll >= 1 - shop ? RoomType.Shop :
            roll >= start && roll < start + monster ? RoomType.Monster : RoomType.Event;
    }

    [HarmonyPatch(typeof(UnknownMapPointOdds), nameof(UnknownMapPointOdds.Roll))]
    private static class Unknown
    {
        private static bool Prefix(IEnumerable<RoomType> blacklist, IRunState runState, Dictionary<RoomType, float> ____nonEventOdds,
            Dictionary<RoomType, float> ____baseOdds, ref RoomType __result)
        {
            if (RunScope.Bypasses(runState)) return true;
            var allowed = Hook.ModifyUnknownMapPointRoomTypes(runState, ____nonEventOdds.Keys.Append(RoomType.Event).Except(blacklist).ToHashSet());
            var before = new Dictionary<RoomType, float>(____nonEventOdds);
            var address = RandomAddress.For("room type").At(runState.CurrentActIndex);
            long? ordinal = null;
            double? roll = null;
            var selected = RoomType.Event;
            if (!allowed.SetEquals(new[] { RoomType.Event }))
            {
                var state = RunCheckpoints.Require((RunState)runState);
                double Width(RoomType type) => allowed.Contains(type) ? ____nonEventOdds[type] : 0;
                ordinal = state.Random.Position(address);
                roll = state.Random.NextUnit(address);
                selected = Resolve(roll.Value, Width(RoomType.Monster), Width(RoomType.Treasure), Width(RoomType.Shop));
                foreach (var (type, chance) in ____baseOdds)
                    if (selected == type)
                        ____nonEventOdds[type] = chance;
                    else if (allowed.Contains(type))
                        ____nonEventOdds[type] += Hook.ModifyOddsIncreaseForUnrolledRoomType(runState, type, chance);
            }
            __result = selected;
            DecisionTrace.Record("unknown-room", () => new
            {
                address = address.Key,
                ordinal,
                roll,
                forced = !roll.HasValue,
                allowed = allowed.Select(t => t.ToString()),
                before,
                after = ____nonEventOdds,
                selected = selected.ToString()
            });
            return false;
        }
    }

    private static string Condition(EventModel model, ActModel act) => model.Id.Entry switch
    {
        "WHISPERING_HOLLOW" => "gold 44",
        "WATERLOGGED_SCRIPTORIUM" => "gold 55",
        "MORPHIC_GROVE" or "WELCOME_TO_WONGOS" or "CRYSTAL_SPHERE" => "gold 100",
        "ENDLESS_CONVEYOR" => "gold 120",
        "ZEN_WEAVER" => "gold 125",
        "LUMINOUS_CHOIR" => "gold 149",
        "TEA_MASTER" when act.Id.Entry == "OVERGROWTH" => "gold 149",
        "TEA_MASTER" => "gold 150",
        "THE_LEGENDS_WERE_TRUE" => "HP 10",
        "SLIPPERY_BRIDGE" => "floor over 6",
        "UNREST_SITE" or "TRASH_HEAP" or "PUNCH_OFF" or "COLOSSAL_FLOWER" or "AMALGAMATOR" or "STONE_OF_ALL_TIME" or "ROUND_TEA_PARTY" or "GRAVE_OF_THE_FORGOTTEN" or
            "THERMAE_NONUPEIPE" or "FAKE_MERCHANT" or "RANWID_THE_ELDER" or "RELIC_TRADER" or "THE_FUTURE_OF_POTIONS" => model.Id.Entry,
        _ => "always"
    };

    internal static bool Available(EventModel model, int act) => model.Id.Entry switch
    {
        "WAR_HISTORIAN_REPY" => false,
        "BRAIN_LEECH" or "ROOM_FULL_OF_CHEESE" or "TEA_MASTER" => act < 2,
        "CRYSTAL_SPHERE" or "FAKE_MERCHANT" or "POTION_COURIER" or "RANWID_THE_ELDER" or "RELIC_TRADER" or "SYMBIOTE" => act > 0,
        "DOLL_ROOM" or "MUSEUM_OF_TORTURE" or "STONE_OF_ALL_TIME" or "WELCOME_TO_WONGOS" => act == 1,
        "THE_LEGENDS_WERE_TRUE" => act == 0,
        _ => true
    };

    internal static void EnterActs(RunState run)
    {
        var state = RunCheckpoints.Require(run);
        if (state.Events.Act == run.CurrentActIndex)
            return;
        var all = ModelDb.AllEvents.Where(e => e.Id.Entry != "WAR_HISTORIAN_REPY" &&
            !(e.Id.Entry == "SHRINE_OF_THE_WARLORD" && run.Acts[2].Ancient.Id.Entry == "TANX") &&
            !(e.Id.Entry == "THERMAE_NONUPEIPE" && run.Acts[2].Ancient.Id.Entry == "NONUPEIPE"));
        var visited = run.VisitedEventIds.Select(id => id.Entry).ToHashSet(StringComparer.Ordinal);
        for (var act = state.Events.Act + 1; act <= run.CurrentActIndex; act++)
        {
            var orders = all.GroupBy(e => Condition(e, run.Acts[act])).ToDictionary(g => g.Key, g =>
            {
                var ids = g.Select(e => e.Id.Entry).Order(StringComparer.Ordinal).ToArray();
                RelicRewards.Shuffle(ids, state.Seed, RandomAddress.For("ID order", g.Key));
                return ids;
            });
            var available = run.Acts[act].AllEvents.Concat(ModelDb.AllSharedEvents).Where(e => Available(e, act)).Select(e => e.Id.Entry).ToHashSet(StringComparer.Ordinal);
            state.Events.Enter(state.Seed, act, orders, available, visited);
        }
    }

    internal static EventModel SelectEvent(RunState run, IReadOnlyList<EventModel> fallback)
    {
        if (run.CurrentActIndex == 2 && run.Players[0].Deck.Cards.Any(c => c.Id.Entry == "LANTERN_KEY"))
        {
            DecisionTrace.Record("event-choice", () => new { source = "Lantern Key", selected = "WAR_HISTORIAN_REPY" });
            return ModelDb.GetById<EventModel>(new("EVENT", "WAR_HISTORIAN_REPY"));
        }
        EnterActs(run);
        var state = RunCheckpoints.Require(run);
        var models = ModelDb.AllEvents.ToDictionary(e => e.Id.Entry, StringComparer.Ordinal);
        var player = run.Players[0];
        bool IsEligible(string id) => models.TryGetValue(id, out var model) && model.IsAllowed(run);
        bool Passes(string condition) => condition switch
        {
            "always" => true,
            "gold 44" => player.Gold >= 44,
            "gold 55" => player.Gold >= 55,
            "gold 100" => player.Gold >= 100,
            "gold 120" => player.Gold >= 120,
            "gold 125" => player.Gold >= 125,
            "gold 149" => player.Gold >= 149,
            "gold 150" => player.Gold >= 150,
            "HP 10" => player.Creature.CurrentHp >= 10,
            "floor over 6" => run.TotalFloor > 6,
            _ => IsEligible(condition)
        };
        var selected = state.Events.Select(state.Seed, run.VisitedEventIds.Select(id => id.Entry).ToHashSet(StringComparer.Ordinal),
            Passes, IsEligible, state.Comparison);
        if (selected != null)
            return models[selected];
        var remaining = fallback.Where(e => models.ContainsKey(e.Id.Entry)).ToArray();
        if (remaining.Length == 0)
            throw new InvalidOperationException("No events from the act's fallback list remain in the event pool.");
        var choice = remaining[(int)((state.Events.Ordinal - 1) % remaining.Length)];
        DecisionTrace.Record("event-choice", () => new { source = "fallback", ordinal = state.Events.Ordinal - 1, selected = choice.Id.Entry });
        return choice;
    }

    [HarmonyPatch(typeof(ActModel), nameof(ActModel.PullNextEvent))]
    private static class Events
    {
        private static bool Prefix(RunState runState, RoomSet ____rooms, ref EventModel __result)
        {
            if (RunScope.Bypasses(runState)) return true;
            __result = SelectEvent(runState, ____rooms.events);
            runState.AddVisitedEvent(__result);
            return false;
        }
    }
}
