using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;

namespace Seedline;

// The templates remain canonical for display. The event or its replacement list owns the draws.
internal static class EventRelicDraws
{
    private static readonly ConditionalWeakTable<object, RewardDraw<RelicModel>[]> slots = new();
    private static readonly Func<WelcomeToWongos, RelicModel> featured =
        AccessTools.PropertyGetter(typeof(WelcomeToWongos), "FeaturedItem").CreateDelegate<Func<WelcomeToWongos, RelicModel>>();
    private static readonly Action<WelcomeToWongos, RelicModel> setFeatured =
        AccessTools.PropertySetter(typeof(WelcomeToWongos), "FeaturedItem").CreateDelegate<Action<WelcomeToWongos, RelicModel>>();

    internal static RelicModel[] Stock(RewardDraw<RelicModel>[] draws)
    {
        var models = draws.Select(draw => draw.Model).ToArray();
        slots.Add(models, draws);
        return models;
    }

    internal static SupplyEntry? Entry(object owner, int index, RelicModel model) =>
        slots.TryGetValue(owner, out var draws) && draws[index].Model == model ? draws[index].Entry : null;

    internal static void GenerateFeatured(WelcomeToWongos owner, Player player, RelicRarity rarity, Func<RelicModel, bool> filter)
    {
        var draw = RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicFromFront(player, rarity, filter));
        slots.AddOrUpdate(owner, [draw]);
        setFeatured(owner, draw.Model);
    }

    internal static RelicModel TakeFeatured(WelcomeToWongos owner) => Copy(owner, 0, featured(owner));
    internal static RelicModel TakeTrade(IReadOnlyList<RelicModel> stock, int index) => Copy(stock, index, stock[index]);
    private static RelicModel Copy(object owner, int index, RelicModel model) =>
        new RewardDraw<RelicModel>(model, Entry(owner, index, model)).Materialize();
}
