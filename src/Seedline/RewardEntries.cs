using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace Seedline;

internal readonly record struct RewardDraw<T>(T Model, SupplyEntry? Entry) where T : AbstractModel
{
    // Only the consumer invoking the public factory can connect its result to this draw.
    [ThreadStatic] private static Dictionary<T, SupplyEntry?>? observing;

    internal T Publish()
    {
        if (observing != null && !observing.TryAdd(Model, Entry)) observing[Model] = null;
        return Model;
    }

    internal static TResult Capture<TResult>(Func<TResult> factory, out Dictionary<T, SupplyEntry?> draws)
    {
        var previous = observing;
        observing = draws = [];
        try { return factory(); }
        finally { observing = previous; }
    }

    internal static RewardDraw<T> FromFactory(Func<T> factory)
    {
        var model = Capture(factory, out var entries);
        return new(model, entries.GetValueOrDefault(model));
    }
}

[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class RewardEntries
{
    private static readonly ConditionalWeakTable<AbstractModel, SupplyEntry> entries = new();

    internal static RelicModel Materialize(this RewardDraw<RelicModel> draw) => Attach(draw.Model.ToMutable(), draw.Entry);
    internal static PotionModel Materialize(this RewardDraw<PotionModel> draw) => Attach(draw.Model.ToMutable(), draw.Entry);

    private static T Attach<T>(T copy, SupplyEntry? entry) where T : AbstractModel
    {
        if (entry != null) entries.Add(copy, entry);
        return copy;
    }

    internal static SupplyEntry? Find(AbstractModel model) => model is CardModel card
        ? CardOccurrences.Find(card) is { } occurrence ? new(card.Id.Entry, occurrence.Address) : null
        : entries.TryGetValue(model, out var entry) ? entry : null;

    private static void Postfix(AbstractModel __instance, AbstractModel __result)
    {
        if (RunScope.IsBypassed) return;
        if (__instance is CardModel original && __result is CardModel copy)
            CardOccurrences.Recreate(original, copy);
        else if (entries.TryGetValue(__instance, out var entry))
            Attach(__result, entry);
    }
}
