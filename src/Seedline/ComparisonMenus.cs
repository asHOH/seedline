using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;

namespace Seedline;

[HarmonyPatch(typeof(EventModel), "SetEventState")]
internal static class ComparisonMenus
{
    private sealed record Choice(JsonObject Menu, int Index);
    private static readonly ConditionalWeakTable<EventOption, Choice> choices = new();

    private static void Postfix(EventModel __instance)
    {
        var options = __instance.CurrentOptions;
        var id = __instance.Id.Entry;
        if (options.Count == 0 || __instance is AncientEventModel || id is "WELCOME_TO_WONGOS" or "RELIC_TRADER" ||
            ComparisonRecorder.Run(__instance.Owner!) is not { } run ||
            ComparisonLifecycle.IsReconstructing(run) || ComparisonLifecycle.Location(run) is not { } at) return;
        var values = new JsonArray();
        if (id == "THE_FUTURE_OF_POTIONS")
        {
            var types = GameModels.Field<Dictionary<PotionModel, CardType>>(__instance, "_cardTypes"); // Already assigned while generating these options.
            foreach (var potion in __instance.Owner!.Potions.Take(options.Count))
                values.Add(new JsonArray(potion.Id.ToString(), types[potion].ToString()));
        }
        else
        {
            foreach (var option in options)
            {
                var key = option.TextKey;
                var visible = id is "DOLL_ROOM" or "RANWID_THE_ELDER" or "STONE_OF_ALL_TIME" or "MUSEUM_OF_TORTURE" or "SLIPPERY_BRIDGE" or "THERMAE_NONUPEIPE"
                    ? option.HoverTips.FirstOrDefault()?.CanonicalModel : null;
                if (id == "DOLL_ROOM" && visible is RelicModel) values.Add(visible.Id.ToString());
                else if (visible is RelicModel or PotionModel || (id == "SLIPPERY_BRIDGE" && visible is CardModel))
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
