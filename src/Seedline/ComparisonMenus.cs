using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;

namespace Seedline;

[HarmonyPatch(typeof(EventModel), "SetEventState")]
internal static class ComparisonMenus
{
    private sealed record Choice(JsonObject Menu, int Index);
    private static readonly ConditionalWeakTable<EventOption, Choice> choices = new();
    private static readonly AccessTools.FieldRef<TheFutureOfPotions, Dictionary<PotionModel, CardType>> potionTypes =
        AccessTools.FieldRefAccess<TheFutureOfPotions, Dictionary<PotionModel, CardType>>("_cardTypes");

    private static void Postfix(EventModel __instance)
    {
        var options = __instance.CurrentOptions;
        if (options.Count == 0 || !IsRandomizedPage(__instance) || ComparisonRecorder.Run(__instance.Owner!) is not { } run ||
            ComparisonLifecycle.IsReconstructing(run) || ComparisonLifecycle.Location(run) is not { } at) return;
        var values = new JsonArray();
        if (__instance is TheFutureOfPotions future)
        {
            var types = potionTypes(future); // Already assigned while generating these options.
            foreach (var potion in future.Owner!.Potions.Take(options.Count))
                values.Add(new JsonArray(potion.Id.ToString(), types[potion].ToString()));
        }
        else
        {
            foreach (var option in options)
            {
                var key = option.TextKey;
                var visible = __instance switch
                {
                    DollRoom or RanwidTheElder or StoneOfAllTime or MuseumOfTorture or SlipperyBridge or ThermaeNonupeipe =>
                        option.HoverTips.FirstOrDefault()?.CanonicalModel,
                    _ => null
                };
                if (__instance is DollRoom && visible != null) values.Add(visible.Id.ToString());
                else if (visible is RelicModel or PotionModel || (__instance is SlipperyBridge && visible is CardModel))
                    values.Add(new JsonArray(key, visible.Id.ToString()));
                else values.Add(key);
            }
        }
        var menu = RunCheckpoints.Require(run).Comparison.RecordMenu(at, values);
        for (var i = 0; i < options.Count; i++)
            choices.AddOrUpdate(options[i], new(menu, i));
    }

    private static bool IsRandomizedPage(EventModel source) => source switch
    {
        TheFutureOfPotions or RanwidTheElder or EndlessConveyor or ColorfulPhilosophers or StoneOfAllTime or SlipperyBridge or ThermaeNonupeipe => true,
        MuseumOfTorture => source.Description?.LocEntryKey == "MUSEUM_OF_TORTURE.pages.DISPLAY.description",
        TinkerTime => source.Description?.LocEntryKey is "TINKER_TIME.pages.CHOOSE_CARD_TYPE.description" or "TINKER_TIME.pages.CHOOSE_RIDER.description",
        Trial => source.Description?.LocEntryKey == "TRIAL.trialFormat",
        DollRoom => source.Description?.LocEntryKey is "DOLL_ROOM.pages.TAKE_SOME_TIME.description" or "DOLL_ROOM.pages.EXAMINE.description",
        _ => false
    };

    internal static void Chosen(EventOption option)
    {
        if (!option.IsLocked && !option.WasChosen && choices.TryGetValue(option, out var choice))
            choice.Menu["chosen"] = choice.Index;
    }
}
