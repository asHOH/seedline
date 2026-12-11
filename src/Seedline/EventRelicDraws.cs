using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;

namespace Seedline;

// The templates remain canonical for display. The event or its replacement list owns the draws.
internal static class EventRelicDraws
{
    private static readonly ConditionalWeakTable<object, RewardDraw<RelicModel>[]> slots = new();

    internal static RelicModel[] Stock(RewardDraw<RelicModel>[] draws)
    {
        var models = draws.Select(draw => draw.Model).ToArray();
        slots.Add(models, draws);
        return models;
    }

    internal static SupplyEntry? Entry(object owner, int index, RelicModel model) =>
        slots.TryGetValue(owner, out var draws) && draws[index].Model == model ? draws[index].Entry : null;

    internal static void GenerateFeatured(EventModel owner, Player player, RelicRarity rarity, Func<RelicModel, bool> filter)
    {
        var draw = RewardDraw<RelicModel>.FromFactory(() => RelicFactory.PullNextRelicFromFront(player, rarity, filter));
        slots.AddOrUpdate(owner, [draw]);
        GameModels.SetProperty(owner, "FeaturedItem", draw.Model);
    }

    internal static RelicModel TakeFeatured(EventModel owner) => Copy(owner, 0, GameModels.Property<RelicModel>(owner, "FeaturedItem"));
    internal static RelicModel TakeTrade(IReadOnlyList<RelicModel> stock, int index) => Copy(stock, index, stock[index]);
    private static RelicModel Copy(object owner, int index, RelicModel model) =>
        new RewardDraw<RelicModel>(model, Entry(owner, index, model)).Materialize();
}
