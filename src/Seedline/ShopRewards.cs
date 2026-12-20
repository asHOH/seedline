using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

[HarmonyPatch(typeof(MerchantInventory), nameof(MerchantInventory.CreateForNormalMerchant))]
internal static class ShopRewards
{
    private sealed class Shop(CheckpointState state, long ordinal)
    {
        internal CheckpointState State { get; } = state;
        internal long Ordinal { get; } = ordinal;
        internal int Slot { get; set; }
    }
    private static Shop? current;
    private static readonly RandomAddress shops = RandomAddress.For("shop");
    internal static string? InitialAddress => current == null ? null : shops.At(current.Ordinal).Key;
    private static Rng? fakePrices;
    internal static bool IsInitial => current != null;

    private static void Prefix(Player player, out Shop? __state)
    {
        __state = current;
        if (RunScope.Bypasses(player.RunState))
        {
            current = null;
            return;
        }
        var state = RunCheckpoints.Require((RunState)player.RunState);
        current = new(state, state.Random.Advance(shops));
    }
    private static void Finalizer(Shop? __state) => current = __state;

    private static IEnumerable<CardModel> MerchantPool(Player player, IEnumerable<CardModel> options, bool character)
    {
        if (!character)
            return Hook.ModifyMerchantCardPool(player.RunState, player, options);
        foreach (var model in player.RunState.IterateHookListeners(null))
            options = model.Id.Entry == "CHARACTER_CARDS"
                ? options.Union(ModelDb.GetById<CharacterModel>(GameModels.Property<ModelId>(model, "CharacterModel")).CardPool
                    .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint))
                : model.ModifyMerchantCardPool(player, options);
        return options;
    }

    [HarmonyPatch(typeof(MerchantInventory), nameof(MerchantInventory.Setup))]
    private static class Sale
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Rng) && m.Name == "NextInt",
                AccessTools.Method(typeof(Sale), nameof(Choose)));
        private static int Choose(Rng rng, int count) => current == null ? rng.NextInt(count) : AddressRandom.IntInclusive(current.State.Seed,
            RandomAddress.For("sale slot").At(current.Ordinal), 0, count - 1);
    }

    [HarmonyPatch]
    private static class Cards
    {
        private static IEnumerable<MethodBase> TargetMethods() => typeof(CardFactory).GetMethods().Where(m => m.Name == "CreateForMerchant");
        private static bool Prefix(Player player, IEnumerable<CardModel> options, IEnumerable<CardModel> blacklist, object[] __args, ref CardCreationResult __result)
        {
            if (RunScope.Bypasses(player.RunState)) return true;
            var state = RunCheckpoints.Require((RunState)player.RunState);
            var type = __args.OfType<CardType>().Cast<CardType?>().FirstOrDefault();
            var requested = __args.OfType<CardRarity>().Cast<CardRarity?>().FirstOrDefault();
            var eligible = MerchantPool(player, options, type != null)
                .Where(c => c.Rarity != CardRarity.Basic && c.IsAllowedInRun(player.RunState)).Except(blacklist).ToArray();
            int? slot = current == null ? null : current.Slot++;
            var initial = slot.HasValue ? RandomAddress.For("shop card").At(current!.Ordinal).At(slot.Value) : null;
            var counter = initial == null && requested == null ? RandomAddress.For("Courier card rarity", type.ToString()!) : null;
            var before = counter == null ? (long?)null : state.Random.Position(counter);
            var roll = initial != null ? AddressRandom.Unit(AddressRandom.UInt64(state.Seed, RandomAddress.For("shop card rarity").With(initial.Key)))
                : counter != null ? state.Random.NextUnit(counter) : 0;
            var rareChance = player.RunState.AscensionLevel >= 7 ? 0.045 : 0.108;
            var original = requested ?? (roll < rareChance ? CardRarity.Rare : roll < rareChance + 0.37 ? CardRarity.Uncommon : CardRarity.Common);
            var modified = Hook.ModifyMerchantCardRarity(player.RunState, player, original);
            var candidates = eligible;
            var rarity = modified;
            if (type != null)
            {
                for (var attempts = 0; attempts < 3 && !eligible.Any(c => c.Type == type && c.Rarity == rarity); attempts++)
                    rarity = CardGeneration.NextRarity(rarity);
            }
            eligible = eligible.Where(c => c.Rarity == rarity && (type == null || c.Type == type)).OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToArray();
            if (eligible.Length == 0)
                throw new InvalidOperationException("No eligible shop card.");
            CardModel card;
            if (initial != null)
            {
                var identity = eligible[AddressRandom.IntInclusive(state.Seed, RandomAddress.For("shop card identity").With(initial.Key), 0, eligible.Length - 1)];
                card = CardGeneration.Create(player, identity, initial.Key);
            }
            else
            {
                var basePool = type == null ? ModelDb.GetById<CardPoolModel>(new("CARD_POOL", "COLORLESS_CARD_POOL")) : player.Character.CardPool;
                var full = MerchantPool(player,
                    basePool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint), type != null)
                    .Where(c => c.Rarity == rarity && (type == null || c.Type == type)).ToArray();
                card = CardGeneration.Draw(player, RandomAddress.For("Courier card identity", type?.ToString() ?? "colorless", rarity.ToString()),
                    full, eligible);
            }
            CardGeneration.Upgrade(player, card, -999999999m);
            DecisionTrace.Record("shop-card", () => new
            {
                source = initial == null ? "Courier" : "shop",
                type = type?.ToString() ?? "colorless",
                address = counter?.Key ?? initial?.Key,
                before,
                after = counter == null ? (long?)null : state.Random.Position(counter),
                requested = requested?.ToString(),
                roll = requested.HasValue ? (double?)null : roll,
                rareChance,
                original = original.ToString(),
                modified = modified.ToString(),
                rarity = rarity.ToString(),
                available = candidates.Where(c => type == null || c.Type == type).Select(c => c.Rarity.ToString()).Distinct(),
                eligible = eligible.Select(c => c.Id.Entry),
                identity = card.Id.Entry,
                entry = CardOccurrences.Info(card).Address
            });
            __result = new(card);
            return false;
        }
    }

    internal static double PriceRoll(string seed, SupplyEntry entry) =>
        AddressRandom.Unit(AddressRandom.UInt64(seed, RandomAddress.For("base price").With(entry.Address)));

    internal static int PotionPrice(PotionRarity rarity, double unit)
    {
        var cost = rarity switch { PotionRarity.Rare => 100, PotionRarity.Uncommon => 75, _ => 50 };
        return Mathf.RoundToInt(cost * (float)(0.95 + 0.10 * unit));
    }

    [HarmonyPatch]
    private static class Prices
    {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { typeof(MerchantCardEntry), typeof(MerchantRelicEntry), typeof(MerchantPotionEntry) }
            .Select(t => AccessTools.Method(t, "CalcCost"));
        private static bool Prefix(MerchantEntry __instance, Player ____player, ref int ____cost)
        {
            if (RunScope.Bypasses(____player.RunState)) return true;
            AbstractModel? model = __instance switch
            {
                MerchantCardEntry c => c.CreationResult?.Card,
                MerchantRelicEntry r => r.Model,
                MerchantPotionEntry p => p.Model,
                _ => null
            };
            if (model == null)
                return true;
            var entry = RewardEntries.Find(model);
            if (entry == null && fakePrices == null)
                return true;
            var state = RunCheckpoints.Require((RunState)____player.RunState);
            var unit = entry != null ? PriceRoll(state.Seed, entry) : fakePrices!.NextFloat();
            if (model is RelicModel relic)
                ____cost = (int)Math.Round(relic.MerchantCost * (float)(0.85 + 0.30 * unit));
            else if (model is PotionModel potion)
                ____cost = PotionPrice(potion.Rarity, unit);
            else if (model is CardModel card)
            {
                var cost = card.Rarity == CardRarity.Rare ? 150 : card.Rarity == CardRarity.Uncommon ? 75 : 50;
                if (card.Pool.Id.Entry == "COLORLESS_CARD_POOL")
                    cost = Mathf.RoundToInt(cost * 1.15f);
                ____cost = Mathf.RoundToInt(cost * (float)(0.95 + 0.10 * unit));
                if (((MerchantCardEntry)__instance).IsOnSale)
                    ____cost /= 2;
            }
            return false;
        }
    }

    [ModelPatch("Events.FakeMerchant", "BeforeEventStarted")]
    private static class FakePrices
    {
        private static void Prefix(EventModel __instance, out Rng? __state)
        {
            __state = fakePrices;
            fakePrices = __instance.Rng;
        }
        private static void Finalizer(Rng? __state) => fakePrices = __state;
    }
}
