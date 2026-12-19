using System.Collections;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using RandomForeseer.Api;

namespace Seedline.Checks;

public static partial class Checks
{
    private static Type ForeseerType(string name) =>
        typeof(PredictionApi).Assembly.GetType("RandomForeseer." + name, throwOnError: true)!;

    private static async Task CheckForeseer(bool first)
    {
        CheckRitsuSetup();
        var mods = ModManager.GetLoadedMods().Select(m => m.manifest!.id).ToList();
        Assert(ModEntry.GameBuild != "" && mods.Contains("RandomForeseer") &&
            (mods.IndexOf("RandomForeseer") < mods.IndexOf(ModEntry.Id)) == first &&
            mods.IndexOf("STS2-RitsuLib") < mods.IndexOf("RandomForeseer"),
            $"Foreseer API loaded in order {string.Join(", ", mods)}");
        var settings = AccessTools.Property(ForeseerType("Data.ModData"), "Settings").GetValue(null)!;
        Assert((bool)AccessTools.Property(settings.GetType(), "FairModeEnabled").GetValue(settings)!, "Fair Mode enabled");

        var control = await ForeseerShop("control");
        foreach (var preview in new[] { "once", "twice", "brew" })
            Assert(await ForeseerShop(preview) == control, $"{preview} preserves both restocks, costs and next ordinary potion");

        // As in the gameplay checks, let RitsuLib receive normal combat notifications in test mode.
        var ui = new Harmony("Seedline.Checks.Foreseer");
        ui.Patch(AccessTools.Method(typeof(CombatStateTracker), "NotifyCombatStateChanged"),
            prefix: new HarmonyMethod(typeof(Checks), nameof(BeginGoldUiNotification)),
            finalizer: new HarmonyMethod(typeof(Checks), nameof(EndGoldUiNotification)));
        TestMode.IsOn = true;
        foreach (var seed in new[] { "FORESEER", "FORESEER2" })
        {
            var actual = await ForeseerAttack(seed, 0);
            foreach (var previews in new[] { 1, 2 })
                Assert(await ForeseerAttack(seed, previews) == actual, $"{seed} preserves real damage after {previews} forecasts");
        }
    }

    private static byte[] ForeseerState(RunState run, CombatState? combat = null)
    {
        var state = RunCheckpoints.Require(run);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            state.Random.Write(writer);
            state.Rewards.Write(writer);
            writer.WriteNumber("trace", (long)AccessTools.Field(typeof(DecisionTrace), "sequence").GetValue(null)!);
            if (combat != null)
            {
                writer.WriteStartObject("combat");
                CombatStateScope.Require(combat).Random.Write(writer);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static async Task<string> ForeseerShop(string preview)
    {
        var run = StartGoldRun(seed: "FORESEER");
        var player = run.Players[0];
        run.PushRoom(new MerchantRoom());
        run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
        player.Gold = 1000;
        player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
        var sync = RunManager.Instance.MerchantSynchronizer;
        sync.OnMerchantEntered();
        var shop = sync.GetInventoryFor(player);
        var entry = shop.PotionEntries[0];
        var restocks = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var state = ForeseerState(run);
            var stock = shop.PotionEntries.Select(p => (p.Model, p.Cost)).ToArray();
            var held = player.Potions.ToArray();
            var gold = player.Gold;
            var shops = player.PlayerRng.Shops.ToSerializable();
            var rewards = player.PlayerRng.Rewards.ToSerializable();
            var generation = player.PlayerRng.NonCombatGeneration.ToSerializable();
            if (preview == "brew" && i == 0)
            {
                var brew = AccessTools.Method(ForeseerType("Common.PotionPrediction"), "GetHoverTips", [typeof(Player), typeof(PotionModel)]);
                var tips = (IReadOnlyList<IHoverTip>)brew.Invoke(null, [player, ModelDb.Potion<EntropicBrew>()])!;
                Assert(tips.Count > 0, "Entropic Brew produced a preview");
            }
            if (preview is "once" or "twice")
            {
                var merchant = AccessTools.Method(ForeseerType("OutOfCombat.MerchantRestockPrediction"), "GetHoverTips");
                string Preview()
                {
                    var tips = (IReadOnlyList<IHoverTip>)merchant.Invoke(null, [entry])!;
                    Assert(tips is [HoverTip, HoverTip], "Courier produced a restock description and potion tip");
                    return ((HoverTip)tips[0]).Description;
                }
                var description = Preview();
                Godot.GD.Print($"Courier preview {i + 1}: {description}");
                if (preview == "twice")
                    Assert(Preview() == description, "reopening the same offer gives the same forecast");
            }
            Assert(state.SequenceEqual(ForeseerState(run)) && stock.SequenceEqual(shop.PotionEntries.Select(p => (p.Model, p.Cost))) &&
                held.SequenceEqual(player.Potions) && gold == player.Gold && shops.Equals(player.PlayerRng.Shops.ToSerializable()) &&
                rewards.Equals(player.PlayerRng.Rewards.ToSerializable()) && generation.Equals(player.PlayerRng.NonCombatGeneration.ToSerializable()),
                $"{preview} leaves shop, inventory, random state and trace unchanged");
            var cost = entry.Cost;
            Assert(await entry.OnTryPurchaseUnsynchronized(shop, ignoreCost: false) && player.Gold == gold - cost, "paid for potion");
            restocks.Add($"{entry.Model!.Id.Entry} at {entry.Cost}");
        }
        var next = PotionFactory.CreateRandomPotionOutOfCombat(player, player.PlayerRng.Rewards);
        var result = $"{string.Join(", ", restocks)}, next ordinary {next.Id.Entry}";
        Godot.GD.Print($"{preview}: {result}");
        RunManager.Instance.CleanUp();
        return result;
    }

    private static async Task<string> ForeseerAttack(string seed, int previews)
    {
        var run = StartGoldRun(seed: seed);
        var player = run.Players[0];
        await CardPileCmd.Add(run.CreateCard(ModelDb.Card<SwordBoomerang>(), player), PileType.Deck);
        var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<SlimesWeak>());
        RunManager.Instance.ActionExecutor.Pause();
        await CombatFixture.StartTurn();
        var pcs = player.PlayerCombatState!;
        var card = pcs.AllCards.OfType<SwordBoomerang>().Single();
        card.RemoveFromCurrentPile();
        pcs.Hand.AddInternal(card);
        pcs.Energy = 3;
        var enemies = combat.Enemies.ToArray();
        var before = enemies.Select(e => e.CurrentHp).ToArray();
        var scope = CombatStateScope.Require(combat);
        var damage = scope.For("targeting", "Direct damage");
        var pos = scope.Random.Position(damage);
        if (previews > 0)
        {
            var hand = pcs.Hand.Cards.ToArray();
            var state = ForeseerState(run, combat);
            var vanilla = run.Rng.CombatTargets.ToSerializable();
            var predict = AccessTools.Method(ForeseerType("InCombat.CombatCardPrediction"), "Predict");
            string Preview()
            {
                static object Read(object model, string property) => AccessTools.Property(model.GetType(), property).GetValue(model)!;
                var forecast = predict.Invoke(null, [card, null, false]) ?? throw new InvalidOperationException("No combat projection");
                var hits = (IDictionary)Read(Read(Read(forecast, "Action"), "DamagePrediction"), "ByTarget");
                Assert(hits.Count > 0, "Sword Boomerang projected damage");
                return string.Join(",", enemies.Select(e => hits[e] is { } hit ? (decimal)Read(hit, "TotalUnblockedDamage") : 0m));
            }
            string? predicted = null;
            for (var i = 0; i < previews; i++)
            {
                var current = Preview();
                if (predicted != null) Assert(predicted == current, "reopening the card gives the same forecast");
                predicted = current;
                Godot.GD.Print($"{seed} Sword Boomerang preview {current}");
                Assert(before.SequenceEqual(enemies.Select(e => e.CurrentHp)) && pcs.Energy == 3 &&
                    hand.SequenceEqual(pcs.Hand.Cards) && state.SequenceEqual(ForeseerState(run, combat)) &&
                    vanilla.Equals(run.Rng.CombatTargets.ToSerializable()), "preview preserves hand, HP, energy, random state and trace");
            }
        }
        var act = new PlayCardAction(card, null);
        await ((Task)AccessTools.Method(typeof(PlayCardAction), "ExecuteAction").Invoke(act, null)!).WaitAsync(TimeSpan.FromSeconds(15));
        var actual = string.Join(",", enemies.Select((e, i) => before[i] - e.CurrentHp));
        Assert(scope.Random.Position(damage) == pos + 3, $"{seed} real play spends three target decisions, HP loss {actual}");
        RunManager.Instance.CleanUp();
        return actual;
    }
}
