using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;

namespace Seedline;

internal static class ComparisonRewards
{
    private sealed record Source(string Name);
    private static readonly ConditionalWeakTable<Reward, Source> sources = new();
    private static readonly ConditionalWeakTable<Reward, ComparisonRecorder.Offer> offers = new();
    private static readonly ConditionalWeakTable<CardReward, string[]> alternatives = new();
    private static readonly AccessTools.FieldRef<SpecialCardReward, CardModel> specialCard =
        AccessTools.FieldRefAccess<SpecialCardReward, CardModel>("_card");

    private static void Observe(Reward reward, ComparisonRecorder.Offer? parent = null)
    {
        if (parent == null && offers.TryGetValue(reward, out _)) return;
        AbstractModel[] models = reward switch
        {
            CardReward card => card.Cards.Cast<AbstractModel>().ToArray(),
            SpecialCardReward card => [specialCard(card)],
            RelicReward { Relic: { } relic } => [relic],
            PotionReward { Potion: { } potion } => [potion],
            _ => []
        };
        if (models.Length == 0 && reward is not GoldReward) return;
        if (models.Length == 1 && ComparisonRecorder.Find(reward.Player, models[0]) is { } existing &&
            existing.Offer.Data["kind"]!.GetValue<string>() == "fake_merchant")
        {
            offers.AddOrUpdate(reward, existing.Offer);
            return;
        }
        var source = sources.TryGetValue(reward, out var origin) ? origin.Name : DefaultSource(reward);
        var address = reward is GoldReward goldReward ? CombatGold.Entry(goldReward) :
            models is [var model] && model is not CardModel ? RewardEntries.Find(model)?.Address : null;
        var offer = ComparisonRecorder.Begin(reward.Player, "reward", source, models, address, parent);
        if (offer == null) return;
        if (reward is CardReward)
            for (var i = 0; i < models.Length; i++)
                if (models[i] is CardModel card && CardOffers.Find(card)?.Candy == true)
                    offer.Items[i]!["lasting_candy"] = true;
        if (reward is GoldReward gold)
            offer.Items.Add(new JsonObject { ["type"] = "gold", ["value"] = gold.Amount });
        if (reward is CardReward cardReward && alternatives.TryGetValue(cardReward, out var ids))
        {
            // Driftwood changes CanReroll after Populate generated the alternatives.
            var available = ids.Where(id => id != "REROLL").ToList();
            if (cardReward.CanReroll) available.Insert(cardReward.CanSkip ? 1 : 0, "REROLL");
            offer.Data["alternatives"] = new JsonArray(available.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
        }
        offers.AddOrUpdate(reward, offer);
    }

    private static string DefaultSource(Reward reward) => reward.GetType().Name + ".OnSelect";

    // Constructors still capture origins for external producers. An inlined constructor leaves no entry.
    private static void Remember(Reward reward, string source) => sources.GetValue(reward, _ => new(source));

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRewards))]
    private static class InitialSources
    {
        private static void Prefix(List<Reward> rewards, AbstractRoom? room)
        {
            // Custom sets enter generation on the producer's stack. Room sets may also contain deferred extras.
            var custom = room == null ? ComparisonRecorder.Source("") : "";
            foreach (var reward in rewards)
                Remember(reward, custom.Length == 0 ? DefaultSource(reward) : custom);
        }
    }

    // These power callbacks can inline both the reward constructor and AddExtraReward.
    [HarmonyPatch]
    private static class PowerExtras
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(RoyaltiesPower), nameof(RoyaltiesPower.AfterCombatEnd)),
            AccessTools.Method(typeof(HeistPower), nameof(HeistPower.BeforeDeath)),
            AccessTools.Method(typeof(SwipePower), nameof(SwipePower.BeforeDeath))
        ];

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(CombatRoom) && m.Name == nameof(CombatRoom.AddExtraReward),
                AccessTools.Method(typeof(PowerExtras), nameof(Add)).MakeGenericMethod(__originalMethod.DeclaringType!));

        private static void Add<T>(CombatRoom room, Player player, Reward reward) where T : PowerModel
        {
            sources.AddOrUpdate(reward, new(ModelDb.GetId<T>().ToString()));
            room.AddExtraReward(player, reward);
        }
    }

    [HarmonyPatch(typeof(EventModel), "EnterCombatWithoutExitingEvent", [typeof(EncounterModel), typeof(IReadOnlyList<Reward>), typeof(bool)])]
    private static class EventCombatExtras
    {
        private static void Prefix(EventModel __instance, IReadOnlyList<Reward> extraRewards)
        {
            foreach (var reward in extraRewards) Remember(reward, __instance.Id.ToString());
        }
    }

    // Tag newly supplied rewards before the next listener can replace or reorder the list.
    [HarmonyPatch]
    private static class HookSources
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(Hook), nameof(Hook.ModifyRewards)),
            AccessTools.Method(typeof(Hook), nameof(Hook.ModifyRestSiteHealRewards))
        ];


        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            string[] hooks = __originalMethod.Name == nameof(Hook.ModifyRewards)
                ? [nameof(AbstractModel.TryModifyRewards), nameof(AbstractModel.TryModifyRewardsLate)]
                : [nameof(AbstractModel.TryModifyRestSiteHealRewards)];
            foreach (var hook in hooks)
                instructions = RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(AbstractModel) && m.Name == hook,
                    AccessTools.Method(typeof(HookSources), hook));
            return instructions;
        }

        private static bool Record(AbstractModel model, List<Reward> rewards, bool changed)
        {
            if (changed)
                foreach (var reward in rewards) Remember(reward, model.Id.ToString());
            return changed;
        }

        private static bool TryModifyRewards(AbstractModel model, Player player, List<Reward> rewards, AbstractRoom? room) =>
            Record(model, rewards, model.TryModifyRewards(player, rewards, room));
        private static bool TryModifyRewardsLate(AbstractModel model, Player player, List<Reward> rewards, AbstractRoom? room) =>
            Record(model, rewards, model.TryModifyRewardsLate(player, rewards, room));
        private static bool TryModifyRestSiteHealRewards(AbstractModel model, Player player, List<Reward> rewards, bool isMimicked) =>
            Record(model, rewards, model.TryModifyRestSiteHealRewards(player, rewards, isMimicked));
    }

    [HarmonyPatch]
    private static class Origin
    {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { typeof(CardReward), typeof(SpecialCardReward), typeof(RelicReward), typeof(PotionReward), typeof(GoldReward) }
            .SelectMany(t => t.GetConstructors());
        private static void Postfix(Reward __instance) => sources.AddOrUpdate(__instance, new(ComparisonRecorder.Source(DefaultSource(__instance))));
    }

    [HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeginRewardsSet))]
    private static class Offered
    {
        private static void Prefix(RewardsSet set)
        {
            foreach (var reward in set.Rewards) Observe(reward);
        }
        private static void Postfix(RewardsSet set, ref Task __result) => __result = Finish(__result, set);
        private static async Task Finish(Task task, RewardsSet set)
        {
            await task;
            foreach (var reward in set.Rewards)
                if (offers.TryGetValue(reward, out var offer) && offer.Data["kind"]!.GetValue<string>() != "fake_merchant" && offer.Open)
                    offer.Close();
        }
    }

    [HarmonyPatch(typeof(CardReward), nameof(CardReward.Reroll))]
    private static class Reroll
    {
        private static void Prefix(CardReward __instance, out ComparisonRecorder.Offer? __state)
        {
            offers.TryGetValue(__instance, out __state);
            __state?.Close("rerolled");
        }
        private static void Postfix(CardReward __instance, ComparisonRecorder.Offer? __state)
        {
            if (__state != null) Observe(__instance, __state);
        }
    }

    [HarmonyPatch(typeof(CardReward), "OnRelicObtained")]
    private static class Refresh
    {
        private static void Postfix(CardReward __instance)
        {
            foreach (var card in __instance.Cards) ComparisonRecorder.Refresh(__instance.Player, card);
        }
    }

    [HarmonyPatch]
    private static class Skipped
    {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { typeof(Reward), typeof(CardReward), typeof(SpecialCardReward), typeof(RelicReward), typeof(PotionReward) }
            .Select(t => AccessTools.DeclaredMethod(t, nameof(Reward.OnSkipped))).Where(m => m != null);
        private static void Postfix(Reward __instance)
        {
            if (offers.TryGetValue(__instance, out var offer) && offer.Data["kind"]!.GetValue<string>() != "fake_merchant") offer.Close();
        }
    }

    [HarmonyPatch(typeof(GoldReward), "OnSelect")]
    private static class Gold
    {
        private static void Prefix(GoldReward __instance, out ComparisonAcquisitions.Attempt? __state)
        {
            __state = offers.TryGetValue(__instance, out var offer) ? new(new(offer, 0), ComparisonRecorder.Order(offer.Run)) : null;
        }
        private static void Postfix(ref Task<bool> __result, ComparisonAcquisitions.Attempt? __state) => __result = Finish(__result, __state);
        private static async Task<bool> Finish(Task<bool> task, ComparisonAcquisitions.Attempt? attempt)
        {
            var success = await task;
            ComparisonAcquisitions.Complete(attempt, success);
            if (success) attempt?.Item.Offer.Close();
            return success;
        }
    }

    [HarmonyPatch(typeof(CardRewardAlternative), nameof(CardRewardAlternative.Generate))]
    private static class Alternatives
    {
        private static void Postfix(CardReward cardReward, IReadOnlyList<CardRewardAlternative> __result)
        {
            alternatives.AddOrUpdate(cardReward, __result.Select(a => a.OptionId).ToArray());
            if (offers.TryGetValue(cardReward, out var observed) && observed.Open)
                observed.Data["alternatives"] = new JsonArray(__result.Select(a => (JsonNode?)JsonValue.Create(a.OptionId)).ToArray());
            foreach (var alternative in __result)
            {
                var original = alternative.OnSelect;
                AccessTools.Property(typeof(CardRewardAlternative), nameof(CardRewardAlternative.OnSelect)).SetValue(alternative,
                    (Func<Task>)(async () =>
                    {
                        if (!offers.TryGetValue(cardReward, out var offer))
                        {
                            await original();
                            return;
                        }
                        var order = ComparisonRecorder.Order(offer.Run);
                        await original();
                        offer.Data["actions"]!.AsArray().Add(new JsonObject
                        {
                            ["order"] = order,
                            ["items"] = new JsonArray(),
                            ["result"] = "success",
                            ["alternative"] = alternative.OptionId
                        });
                    }));
            }
        }
    }
}
