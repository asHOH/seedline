using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline.Checks;

public static partial class Checks
{
    private static int singlePotionCalls;

    private static void CheckRandomPotionOffers()
    {
        RunManager.Instance.CleanUp();
        var run = StartNeowRelicRun(ModelDb.Character<Fool>(), 10, "T8WGZWVX3RH1");
        var player = run.Players[0];
        var random = RunCheckpoints.Require(run).Random;
        var generic = RandomAddress.For("potion rarity", "generic", "standard");
        var vanilla = player.PlayerRng.Rewards.ToSerializable();
        const string bypass = "potion-reward-populate-bypassed";
        const string replaced = "potion-reward-mismatch";
        var bypasses = DecisionRecords(bypass).Length;
        var replacements = DecisionRecords(replaced).Length;
        var patch = new Harmony("Seedline.Checks.PotionRewardOverride");
        var factory = AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionOutOfCombat));
        try
        {
            singlePotionCalls = 0;
            patch.Patch(factory, prefix: new HarmonyMethod(typeof(Checks), nameof(CountSinglePotionCall)));
            foreach (var id in new[] { "FLEX_POTION", "GIGANTIFICATION_POTION" })
            {
                var reward = new PotionReward(player);
                reward.Populate();
                var potion = reward.Potion!;
                Assert(potion.Id.Entry == id && RewardEntries.Find(potion)?.Identity == id,
                    "Whispering Hollow's two offers use the reported seed's generic potion sequence");
                reward.Populate();
                Assert(ReferenceEquals(potion, reward.Potion), "repopulating preserves the original potion copy");
            }
            var fixedPotion = ModelDb.Potion<FirePotion>().ToMutable();
            var fixedReward = new PotionReward(fixedPotion, player);
            fixedReward.Populate();
            Assert(singlePotionCalls == 2 && ReferenceEquals(fixedReward.Potion, fixedPotion) && random.Position(generic) == 2 &&
                vanilla.Equals(player.PlayerRng.Rewards.ToSerializable()) && DecisionRecords(bypass).Length == bypasses &&
                DecisionRecords(replaced).Length == replacements, "only new random offers invoke public factory hooks, without potion anomalies");

            var overrideFactory = AccessTools.Method(typeof(Checks), nameof(SkipPotionDraw));
            patch.Patch(factory, prefix: new HarmonyMethod(overrideFactory));
            new PotionReward(player).Populate();
            var record = LastDecisionRecord(bypass)["data"]!;
            Assert(DecisionRecords(bypass).Length == bypasses + 1 && (string?)record["identity"] == "FLEX_POTION" &&
                record["address"] == null && record["observedAddress"] == null &&
                random.Position(generic) == 2, "a bypassed reward does not inherit a previous draw of the same potion");
            patch.Unpatch(factory, overrideFactory);

            var replace = AccessTools.Method(typeof(Checks), nameof(ReplaceFactoryPotion));
            patch.Patch(factory, postfix: new HarmonyMethod(replace));
            new PotionReward(player).Populate();
            var mismatch = LastDecisionRecord(replaced)["data"]!;
            Assert(DecisionRecords(replaced).Length == replacements + 1 && (string?)mismatch["identity"] == "FLEX_POTION" &&
                mismatch["observedAddress"] == null && (string?)mismatch["address"] != null && (string?)mismatch["expected"] != "FLEX_POTION" &&
                random.Position(generic) == 3, "a replaced potion reports the original draw and final offer");
            patch.Unpatch(factory, replace);

            patch.Patch(factory, prefix: new HarmonyMethod(typeof(Checks), nameof(OfferSecondPotion)));
            var extra = new PotionReward(player);
            extra.Populate();
            mismatch = LastDecisionRecord(replaced)["data"]!;
            Assert(DecisionRecords(replaced).Length == replacements + 2 && (string?)mismatch["drawCount"] == "2" &&
                (string?)mismatch["identity"] == extra.Potion!.Id.Entry && (string?)mismatch["expected"] != extra.Potion.Id.Entry &&
                RewardEntries.Find(extra.Potion)?.Address is { } secondAddress && secondAddress == (string?)LastDecisionRecord("potion-generation")["data"]!["Address"] &&
                secondAddress != (string?)mismatch["address"] && secondAddress == (string?)mismatch["observedAddress"] &&
                random.Position(generic) == 5, "a hook offering its second draw preserves its own address and reports both draws consumed");

            patch.Patch(AccessTools.Method(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionsOutOfCombat)),
                postfix: new HarmonyMethod(typeof(Checks), nameof(DuplicateFirstStockPotion)));
            var stock = (List<MerchantPotionEntry>)AccessTools.Method(typeof(MerchantInventory), "GetDefaultPotionEntries").Invoke(null, [player])!;
            Assert(stock[0].Model!.Id == stock[1].Model!.Id && stock[0].Model != stock[1].Model &&
                RewardEntries.Find(stock[0].Model!) == null && RewardEntries.Find(stock[1].Model!) == null && RewardEntries.Find(stock[2].Model!) != null,
                "duplicating one factory result into two shop slots cannot assign one draw to both bottles");
        }
        finally { patch.UnpatchAll(patch.Id); }
    }

    private static void DuplicateFirstStockPotion(ref IEnumerable<PotionModel> __result)
    {
        var stock = __result.ToArray();
        stock[1] = stock[0];
        __result = stock;
    }

    private static void CountSinglePotionCall() => singlePotionCalls++;

    private static bool SkipPotionDraw(ref PotionModel __result)
    {
        __result = ModelDb.Potion<FlexPotion>();
        return false;
    }

    private static void ReplaceFactoryPotion(ref PotionModel __result) => __result = ModelDb.Potion<FlexPotion>();

    private static bool OfferSecondPotion(Player player, Rng rng, IEnumerable<PotionModel>? blacklist, ref PotionModel __result)
    {
        __result = PotionFactory.CreateRandomPotionsOutOfCombat(player, 2, rng, blacklist).Last();
        return false;
    }

    private static async Task CheckPotionRewardPolicies()
    {
        var effects = RandomAddress.For("potion rarity", "effects", "standard");
        string? expected = null;
        foreach (var blocked in new[] { false, true })
            foreach (var brew in new[] { false, true })
            {
                RunManager.Instance.CleanUp();
                var run = StartGoldRun();
                var player = run.Players[0];
                var state = RunCheckpoints.Require(run);
                if (blocked) player.AddRelicInternal(ModelDb.Relic<Sozu>().ToMutable());
                var before = JsonSerializer.Serialize(state.Rewards.Supplies);
                var vanilla = player.PlayerRng.NonCombatGeneration.ToSerializable();
                if (brew)
                {
                    var potion = ModelDb.Potion<EntropicBrew>().ToMutable();
                    player.AddPotionInternal(potion);
                    potion.RemoveBeforeUse();
                    await (Task)AccessTools.Method(typeof(EntropicBrew), "OnUse").Invoke(potion,
                        [new ThrowingPlayerChoiceContext(), player.Creature])!;
                }
                else
                {
                    var relic = ModelDb.Relic<DelicateFrond>().ToMutable();
                    player.AddRelicInternal(relic);
                    await relic.BeforeCombatStart();
                }
                Assert(vanilla.Equals(player.PlayerRng.NonCombatGeneration.ToSerializable()) &&
                    state.Random.Position(effects) == (blocked ? 0 : player.MaxPotionCount) &&
                    state.Random.Position(RandomAddress.For("potion rarity", "generic", "standard")) == 0,
                    $"{(brew ? "Brew" : "Frond")}/{blocked}: filling consumes only successful effects-source grants");
                Assert(state.Comparison.Offers.All(o => o!["kind"]!.GetValue<string>() == "grant" &&
                    o["source"]!.GetValue<string>() == (brew ? ModelDb.GetId<EntropicBrew>() : ModelDb.GetId<DelicateFrond>()).ToString() &&
                    o["items"]![0]!["entry"]!.GetValue<string>().Contains("\"effects\"", StringComparison.Ordinal)) &&
                    state.Comparison.Offers.Count == (blocked ? 1 : player.MaxPotionCount),
                    "comparison records filling potions with their originating model and effects entry addresses");
                if (blocked)
                    Assert(!player.Potions.Any() && JsonSerializer.Serialize(state.Rewards.Supplies) == before,
                        "Sozu-blocked filling preserves potion identity supplies");
                else
                {
                    Assert(!player.HasOpenPotionSlots && player.Potions.All(p => RewardEntries.Find(p) != null),
                        "potion filling acquires addressed entries in every open slot");
                    var actual = string.Join("|", player.Potions.Select(RewardEntries.Find)) + JsonSerializer.Serialize(state.Rewards.Supplies);
                    if (expected == null) expected = actual;
                    else Assert(actual == expected, "Brew and Frond share potion identities, addresses and resulting supply state");
                }
            }

        RunManager.Instance.CleanUp();
        var combatRun = StartGoldRun();
        var owner = combatRun.Players[0];
        var combat = new CombatState(ModelDb.Encounter<AxebotsNormal>().ToMutable(), combatRun);
        combat.AddPlayer(owner);
        CombatManager.Instance.SetUpCombat(combat);
        var alchemize = combat.CreateCard<Alchemize>(owner);
        while (owner.HasOpenPotionSlots) owner.AddPotionInternal(ModelDb.Potion<BlockPotion>().ToMutable());
        var live = RunCheckpoints.Require(combatRun);
        var supplies = JsonSerializer.Serialize(live.Rewards);
        var combatRng = combatRun.Rng.CombatPotionGeneration.ToSerializable();
        Task Play() => (Task)AccessTools.Method(typeof(Alchemize), "OnPlay").Invoke(alchemize,
            [new ThrowingPlayerChoiceContext(), null])!;
        await Play();
        Assert(live.Random.Position(effects) == 0 && JsonSerializer.Serialize(live.Rewards) == supplies,
            "Alchemize with full slots preserves effects rarity and identity progression");
        Assert(live.Comparison.Offers.Last()!["actions"]![0]!["result"]!.GetValue<string>() == "failed",
            "comparison records failed Alchemize acquisition without committing its preview");
        var preview = LastDecisionRecord("potion-generation");
        var grantResult = LastDecisionRecord("potion-grant-result");
        Assert((bool)preview["data"]!["preview"]! && !(bool)grantResult["data"]!["acquired"]! &&
            !DecisionRecords("potion-grant-commit").Any(r => (string?)r["context"]!["run"] == live.RunId.ToString()),
            "full-slot Alchemize diagnostics identify a preview and failed grant without a live commit");
        owner.Potions.First().Discard();
        var existing = owner.Potions.ToArray();
        await Play();
        var acquired = owner.Potions.Except(existing).Single();
        Assert(live.Comparison.Offers.Last()!["source"]!.GetValue<string>() == ModelDb.GetId<Alchemize>().ToString() &&
            live.Comparison.Offers.Last()!["actions"]![0]!["result"]!.GetValue<string>() == "success",
            "comparison records successful durable Alchemize grants with the actual source");
        Assert(acquired.CanBeGeneratedInCombat && RewardEntries.Find(acquired) != null &&
            live.Random.Position(effects) == 1 && combatRng.Equals(combatRun.Rng.CombatPotionGeneration.ToSerializable()),
            "successful Alchemize grants an eligible addressed potion and preserves vanilla combat RNG");
        Assert((string?)LastDecisionRecord("potion-grant-commit")["data"]!["rarityPosition"] == "1" &&
            (bool)LastDecisionRecord("potion-grant-result")["data"]!["acquired"]!,
            "successful Alchemize diagnostics record the actual committed advancement");
        RunManager.Instance.CleanUp();

        foreach (var room in new[] { RoomType.Monster, RoomType.Elite })
            foreach (var gap in new[] { 0.0625f, 0.1875f })
            {
                var run = StartGoldRun();
                var player = run.Players[0];
                var state = RunCheckpoints.Require(run);
                var address = RandomAddress.For("potion drop");
                EncounterModel encounter = room == RoomType.Elite ? ModelDb.Encounter<BygoneEffigyElite>() : ModelDb.Encounter<DenseVegetationEventEncounter>();
                if (room == RoomType.Elite)
                    run.AppendToMapPointHistory(MapPointType.Elite, room, encounter.Id);
                else
                {
                    run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, null);
                    run.CurrentMapPointHistoryEntry!.Rooms.Add(new() { RoomType = room, ModelId = encounter.Id });
                }
                run.PushRoom(new CombatRoom(encounter.ToMutable(), run));
                var roll = (float)AddressRandom.Unit(AddressRandom.UInt64(state.Seed, address.At(0)));
                var initial = roll - gap;
                player.PlayerOdds.PotionReward.OverrideCurrentValue(initial);
                var vanilla = player.PlayerRng.Rewards.ToSerializable();
                var dropped = player.PlayerOdds.PotionReward.Roll(player, room);
                var shouldDrop = room == RoomType.Elite && gap < 0.125f;
                Assert(dropped == shouldDrop &&
                    Math.Abs(player.PlayerOdds.PotionReward.CurrentValue - (initial + (shouldDrop ? -0.1f : 0.1f))) < 0.000001f &&
                    state.Random.Position(address) == 1 && vanilla.Equals(player.PlayerRng.Rewards.ToSerializable()),
                    $"{room}/{gap}: potion drops retain the 12.5-point elite bonus, 10-point update and independent ordinal");
                var trace = LastDecisionRecord("potion-drop")["data"]!;
                float Number(string key) => float.Parse((string)trace[key]!, System.Globalization.CultureInfo.InvariantCulture);
                Assert((string?)trace["encounter"] == encounter.Id.Entry &&
                    (string?)trace["roomType"] == room.ToString() && (string?)trace["ordinal"] == "0" &&
                    !(bool)trace["forced"]! && (bool)trace["result"]! == shouldDrop && Number("roll") == roll &&
                    Number("baseChance") == initial && Number("bonus") == (room == RoomType.Elite ? 0.125f : 0f) &&
                    Number("nextChance") == player.PlayerOdds.PotionReward.CurrentValue,
                    "potion drop diagnostics distinguish misses and hits with the applied odds");
                var check = state.Comparison.Records["potion_drops"]![0]!;
                Assert(check[0]!.ToJsonString() == (room == RoomType.Elite ? "[0,0,0]" : "[0,0,1]") &&
                    (long)check[1]! == 0 && (bool)check[2]! == shouldDrop,
                    "drop history identifies the combat subroom for both hits and misses");
                player.AddRelicInternal(ModelDb.Relic<WhiteBeastStatue>().ToMutable());
                player.PlayerOdds.PotionReward.Roll(player, room);
                var forced = state.Comparison.Records["potion_drops"]![1]!;
                Assert(forced[1] == null && (bool)forced[2]!, "forced drops have no consumed ordinal in history");
                RunManager.Instance.CleanUp();
            }
    }
}
