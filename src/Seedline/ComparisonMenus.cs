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
        if (options.Count == 0 || __instance is AncientEventModel or WelcomeToWongos or RelicTrader || ComparisonRecorder.Run(__instance.Owner!) is not { } run ||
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
                if (__instance is DollRoom && visible is RelicModel) values.Add(visible.Id.ToString());
                else if (visible is RelicModel or PotionModel || (__instance is SlipperyBridge && visible is CardModel))
                    values.Add(new JsonArray(key, visible.Id.ToString()));
                else values.Add(key);
            }
        }
        var menu = RunCheckpoints.Require(run).Comparison.RecordMenu(at, values);
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i].IsLocked)
                (menu["locked"] ??= new JsonArray()).AsArray().Add(i);
            else choices.AddOrUpdate(options[i], new(menu, i));
        }
    }

    internal static void Chosen(EventOption option)
    {
        if (!option.IsLocked && !option.WasChosen && choices.TryGetValue(option, out var choice))
        {
            choice.Menu["chosen"] = choice.Index;
            choice.Menu["history_key"] = option.HistoryName.LocEntryKey;
        }
    }
}
