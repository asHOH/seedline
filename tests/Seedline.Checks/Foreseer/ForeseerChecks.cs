using System.Collections;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using RandomForeseer.Api;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static Type ForeseerType(string name) =>
        typeof(PredictionApi).Assembly.GetType("RandomForeseer." + name, throwOnError: true)!;

    private static IReadOnlyList<IHoverTip> ForeseerTips(string predictor, params object[] inputs) =>
        (IReadOnlyList<IHoverTip>)AccessTools.Method(ForeseerType(predictor), "GetHoverTips").Invoke(null, inputs)!;

    private static IReadOnlyList<IHoverTip> ForeseerTips(MerchantPotionEntry entry)
    {
        // RF also previews using the stocked potion, even when no restock is available.
        IReadOnlyList<IHoverTip> tips = [];
        WithForeseerOption("PotionPredictionEnabled", false, () =>
            tips = ForeseerTips("OutOfCombat.MerchantEntryPrediction", entry, true));
        return tips;
    }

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
        Assert(Enabled == (System.Environment.GetEnvironmentVariable("SEEDLINE_FORESEER_BASELINE") != "1"),
            Enabled ? "Seedline providers registered" : "Foreseer baseline without providers");
        if (System.Environment.GetEnvironmentVariable("SEEDLINE_FORESEER_UI") == "1")
        {
            await CheckForeseerWindow();
            return;
        }

        var control = await ForeseerShop(ShopPreview.Control);
        foreach (var preview in new[] { ShopPreview.Once, ShopPreview.Twice, ShopPreview.Brew })
            Assert(await ForeseerShop(preview) == control, $"{preview} preserves both restocks, costs and next ordinary potion");
        if (Enabled)
        {
            Assert(await ForeseerShop(ShopPreview.Responses) == control, "routing probes leave later gameplay unchanged");
            Assert(await ForeseerShop(ShopPreview.Retry) == control, "backend retry preserves both restocks and next potion");
            Assert(await ForeseerShop(ShopPreview.Reload) == control, "restocks and next potion match after checkpoint reload");
            await CheckForeseerRareRestocks();
            CheckForeseerShopOptOut();
        }

        // As in the gameplay checks, let RitsuLib receive normal combat notifications in test mode.
        var ui = new Harmony("Seedline.Checks.Foreseer");
        ui.Patch(AccessTools.Method(typeof(CombatStateTracker), "NotifyCombatStateChanged"),
            prefix: new HarmonyMethod(typeof(Checks), nameof(BeginForeseerNotification)),
            finalizer: new HarmonyMethod(typeof(Checks), nameof(EndGoldUiNotification)));
        TestMode.IsOn = true;
        if (Enabled)
        {
            await CheckForeseerEvents();
            await CheckForeseerPotionRewards();
            CheckForeseerPunchOff();
            await CheckForeseerCrystalSphere();
        }
        foreach (var seed in new[] { "FORESEER", "FORESEER2" })
        {
            var actual = await ForeseerAttack(seed, 0);
            foreach (var previews in new[] { 1, 2 })
                Assert(await ForeseerAttack(seed, previews) == actual, $"{seed} preserves real damage after {previews} forecasts");
        }
        if (Enabled)
        {
            await ForeseerAttack("FORESEER", 1, lethal: true);
            await ForeseerAttack("FORESEER", 1, continuation: true);
            await ForeseerAttack("FORESEER2", 2, continuation: true, juggernaut: true);
            await CheckForeseerTargetSources();
            await CheckForeseerOrbs();
            await CheckForeseerPotionGrants();
            await CheckForeseerPotionBatches();
            CheckForeseerModdedCharacter();
        }
    }

    private static bool BeginForeseerNotification(out bool __state)
    {
        // A headless fixture has no NRun to defer UI updates until every creature has detached.
        BeginGoldUiNotification(out __state);
        return !RunManager.Instance.IsCleaningUp;
    }

    private static void RequestForeseerRetry(ref bool __result) => __result = false;

    private static int foreseerDefaultDraws;
    private static void CountForeseerDraw() => foreseerDefaultDraws++;

    private static void CheckForeseerResponses(Func<IReadOnlyList<IHoverTip>> tips)
    {
        CheckForeseerSwitches("MerchantRestockPredictionEnabled", tips);
        var probe = new Harmony("Seedline.Checks.ForeseerDraw");
        probe.Patch(AccessTools.Method(ForeseerType("Common.Mirrors.PotionFactoryMirrors"), "DrawByRarity"),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CountForeseerDraw)));
        try
        {
            foreseerDefaultDraws = 0;
            Mode = Answer.Forced;
            Assert(tips() is [HoverTip { Description: var text }, HoverTip] && text.Contains("[blue]200[/blue]", StringComparison.Ordinal) &&
                foreseerDefaultDraws == 0, "RF uses the forced base price of 250 with the Courier discount once and no default draw");
            Mode = Answer.Omit;
            var attempts = Attempts;
            Assert(tips().Count == 0 && Attempts == attempts + 1 && foreseerDefaultDraws == 0, "Unsupported omits the offer without retry or default draw");
            Mode = Answer.Pass;
            attempts = Attempts;
            Assert(tips() is [HoverTip, HoverTip] && Attempts > attempts && foreseerDefaultDraws == 1, "NotHandled allows one RF draw");
        }
        finally
        {
            Mode = Answer.Seedline;
            probe.UnpatchAll(probe.Id);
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

    private static string ForeseerOffer(MerchantPotionEntry entry)
    {
        var attempts = Attempts;
        var offersBefore = Offers.Count;
        var tips = ForeseerTips(entry);
        Assert(tips is [HoverTip, HoverTip], "Courier produced a restock description and potion tip");
        if (Enabled)
            Assert(Attempts > attempts && Offers.Count > offersBefore && Offers[^1].Attempt == Attempts,
                "new provider handled the offer");
        return ((HoverTip)tips[0]).Description;
    }

    private static string CheckForeseerRetry(MerchantPotionEntry entry)
    {
        var offersBefore = Offers.Count;
        var description = ForeseerOffer(entry);
        Assert(Offers[^1].Copied && Offers.Count == offersBefore + 1, "RF completed a copied-inventory prediction");
        var retry = new Harmony("Seedline.Checks.ForeseerRetry");
        retry.Patch(AccessTools.Method(ForeseerType("OutOfCombat.Runtime.RuntimeMerchantEntryPrediction"), "TryPredict"),
            postfix: new HarmonyMethod(typeof(Checks), nameof(RequestForeseerRetry)));
        try
        {
            var count = Offers.Count;
            Assert(ForeseerOffer(entry) == description && Offers.Count == count + 2 && Offers[^2].Copied && !Offers[^1].Copied &&
                Offers[^2].Attempt != Offers[^1].Attempt && Offers[^2].Id == Offers[^1].Id && Offers[^2].Price == Offers[^1].Price,
                "retry after a draw starts a fresh provider and reproduces the same potion and price");
            return description;
        }
        finally { retry.UnpatchAll(retry.Id); }
    }

    private enum ShopPreview { Control, Once, Twice, Brew, Responses, Retry, Reload }

    private static string? PreviewForeseerShop(ShopPreview preview, MerchantPotionEntry entry, bool first)
    {
        switch (preview)
        {
            case ShopPreview.Control:
                return null;
            case ShopPreview.Brew:
                if (!first) return null;
                var brew = AccessTools.Method(ForeseerType("Common.PotionPrediction"), "GetHoverTips", [typeof(Player), typeof(PotionModel)]);
                var tips = (IReadOnlyList<IHoverTip>)brew.Invoke(null, [entry.Player, ModelDb.Potion<EntropicBrew>()])!;
                Assert(tips.Count > 0, "Entropic Brew produced a preview");
                return null;
            case ShopPreview.Responses:
                if (first) CheckForeseerResponses(() => ForeseerTips(entry));
                return ForeseerOffer(entry);
            case ShopPreview.Retry:
                return first ? CheckForeseerRetry(entry) : ForeseerOffer(entry);
            case ShopPreview.Twice:
                var description = ForeseerOffer(entry);
                Assert(ForeseerOffer(entry) == description, "reopening the same offer gives the same forecast");
                return description;
            case ShopPreview.Once:
            case ShopPreview.Reload:
                return ForeseerOffer(entry);
            default:
                throw new ArgumentOutOfRangeException(nameof(preview));
        }
    }

    private static MerchantInventory OpenForeseerShop(RunState run)
    {
        run.PushRoom(new MerchantRoom());
        run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
        var sync = RunManager.Instance.MerchantSynchronizer;
        sync.OnMerchantEntered();
        return sync.GetInventoryFor(run.Players[0]);
    }

    private static async Task<string> ForeseerShop(ShopPreview preview)
    {
        var run = StartGoldRun(seed: "FORESEER");
        var player = run.Players[0];
        player.Gold = 1000;
        player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
        var shop = OpenForeseerShop(run);
        var restocks = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            if (preview == ShopPreview.Reload && i == 1)
            {
                run = await ReloadForeseerRun(run);
                player = run.Players[0];
                shop = OpenForeseerShop(run);
            }
            var entry = shop.PotionEntries[0];
            var state = ForeseerState(run);
            var stock = shop.PotionEntries.Select(p => (p.Model, p.Cost)).ToArray();
            var held = player.Potions.ToArray();
            var gold = player.Gold;
            var shops = player.PlayerRng.Shops.ToSerializable();
            var rewards = player.PlayerRng.Rewards.ToSerializable();
            var generation = player.PlayerRng.NonCombatGeneration.ToSerializable();
            var description = PreviewForeseerShop(preview, entry, i == 0);
            if (description != null) Godot.GD.Print($"Courier preview: {description}");
            Assert(state.SequenceEqual(ForeseerState(run)) && stock.SequenceEqual(shop.PotionEntries.Select(p => (p.Model, p.Cost))) &&
                held.SequenceEqual(player.Potions) && gold == player.Gold && shops.Equals(player.PlayerRng.Shops.ToSerializable()) &&
                rewards.Equals(player.PlayerRng.Rewards.ToSerializable()) && generation.Equals(player.PlayerRng.NonCombatGeneration.ToSerializable()),
                $"{preview} leaves shop, inventory, random state and trace unchanged");
            var cost = entry.Cost;
            Assert(await entry.OnTryPurchaseUnsynchronized(shop, ignoreCost: false) && player.Gold == gold - cost, "paid for potion");
            if (Enabled && description != null)
            {
                var offer = Offers[^1];
                Assert((offer.Id, offer.Price) == (i == 0 ? ("REGEN_POTION", 76) : ("VULNERABLE_POTION", 48)),
                    "FORESEER retains the original Uncommon and Common offers before discounts");
                Assert(offer.Id == entry.Model!.Id.Entry && offer.Price == (int)AccessTools.Field(entry.GetType(), "_cost").GetValue(entry)! &&
                    description.Contains($"[gold]{entry.Model.Title.GetFormattedText()}[/gold]", StringComparison.Ordinal) &&
                    description.Contains($"[blue]{entry.Cost}[/blue]", StringComparison.Ordinal),
                    $"Courier forecast matches actual {offer.Id}, base {offer.Price}, discounted {entry.Cost}");
            }
            restocks.Add($"{entry.Model!.Id.Entry} at {entry.Cost}");
        }
        var next = PotionFactory.CreateRandomPotionOutOfCombat(player, player.PlayerRng.Rewards);
        var result = $"{string.Join(", ", restocks)}, next ordinary {next.Id.Entry}";
        Godot.GD.Print($"{preview}: {result}");
        RunManager.Instance.CleanUp();
        return result;
    }

    private static async Task<string> ForeseerAttack(string seed, int previews, bool lethal = false, bool continuation = false,
        bool juggernaut = false)
    {
        var run = StartGoldRun(seed: seed);
        var player = run.Players[0];
        var shield = ModelDb.Relic<ParryingShield>().ToMutable();
        if (continuation) player.AddRelicInternal(shield);
        await CardPileCmd.Add(run.CreateCard(ModelDb.Card<SwordBoomerang>(), player), PileType.Deck);
        var combat = CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<SlimesWeak>());
        RunManager.Instance.ActionExecutor.Pause();
        await CombatFixture.StartTurn();
        var pcs = player.PlayerCombatState!;
        CardModel card = juggernaut ? pcs.AllCards.OfType<DefendIronclad>().First() : pcs.AllCards.OfType<SwordBoomerang>().Single();
        var rolls = juggernaut ? 1 : 3;
        if (juggernaut)
            await PowerCmd.Apply<JuggernautPower>(new ThrowingPlayerChoiceContext(), player.Creature, 1, player.Creature, null);
        card.RemoveFromCurrentPile();
        pcs.Hand.AddInternal(card);
        pcs.Energy = 3;
        var enemies = combat.Enemies.ToArray();
        if (continuation) player.Creature.GainBlockInternal(10);
        if (lethal)
        {
            var oracle = new EnemyTargetOracle(CombatStateScope.Require(combat));
            var first = oracle.Pick(enemies, "Direct damage")!;
            first.SetCurrentHpInternal(3);
            oracle.Pick(enemies.Except([first]), "Direct damage")!.SetCurrentHpInternal(3);
        }
        var before = enemies.Select(e => e.CurrentHp).ToArray();
        var scope = CombatStateScope.Require(combat);
        var damage = scope.For("targeting", "Direct damage");
        var pos = scope.Random.Position(damage);
        string? predicted = null;
        string? turnEnd = null;
        Hit[] choices = [];
        if (previews > 0)
        {
            var hand = pcs.Hand.Cards.ToArray();
            var state = ForeseerState(run, combat);
            var vanilla = run.Rng.CombatTargets.ToSerializable();
            var predict = AccessTools.Method(ForeseerType("InCombat.CombatCardPrediction"), "Predict");
            string Preview()
            {
                static object Read(object model, string property) => AccessTools.Property(model.GetType(), property).GetValue(model)
                    ?? throw new InvalidOperationException($"Missing Foreseer projection {property}");
                var forecast = predict.Invoke(null, [card, null, continuation]) ?? throw new InvalidOperationException("No combat projection");
                string Damage(string phase)
                {
                    var hits = (IDictionary)Read(Read(Read(forecast, phase), "DamagePrediction"), "ByTarget");
                    Assert(hits.Count > 0, $"{phase} projected damage");
                    return string.Join(",", enemies.Select(e => hits[e] is { } hit ? (decimal)Read(hit, "TotalUnblockedDamage") : 0m));
                }
                if (continuation) turnEnd = Damage("TurnEnd");
                return Damage("Action");
            }
            if (Enabled && continuation && card is SwordBoomerang boomerang)
            {
                MeasureTargets(() => predict.Invoke(null, [card, null, true]));
                CheckForeseerCardSettings(boomerang);
                Mode = Answer.Forced;
                Assert(Preview() == "9,0,0", "RF used the forced first candidate for all three hits");
                Mode = Answer.Seedline;
            }
            for (var i = 0; i < previews; i++)
            {
                var attempts = Attempts;
                var start = Hits.Count;
                var current = Preview();
                if (Enabled)
                {
                    choices = Hits.Skip(start).ToArray();
                    Godot.GD.Print($"Targets {JsonSerializer.Serialize(choices)}");
                    Assert(Attempts == attempts + 1 && choices.Length == rolls + (continuation ? 1 : 0) &&
                        choices.All(h => h.Attempt == Attempts), "one fresh provider serves the entire prediction");
                    var source = juggernaut ? "JUGGERNAUT_POWER" : card.Id.Entry;
                    Assert(choices.Take(rolls).All(h => h.Source == source) && (!continuation || choices[^1].Source == shield.Id.Entry),
                        "each decision identifies its immediate source");
                    if (lethal)
                        Assert(choices.Select(h => h.Candidates).SequenceEqual([3, 2, 1]),
                            "dead targets disappear and the provider handles the forced survivor");
                }
                if (predicted != null) Assert(predicted == current, "reopening the card gives the same forecast");
                predicted = current;
                Godot.GD.Print($"{seed} {card.Id.Entry} preview {current}");
                Assert(before.SequenceEqual(enemies.Select(e => e.CurrentHp)) && pcs.Energy == 3 &&
                    hand.SequenceEqual(pcs.Hand.Cards) && state.SequenceEqual(ForeseerState(run, combat)) &&
                    vanilla.Equals(run.Rng.CombatTargets.ToSerializable()), "preview preserves hand, HP, energy, random state and trace");
            }
        }
        var act = new PlayCardAction(card, null);
        var history = CombatManager.Instance.History.Entries.Count();
        await ((Task)AccessTools.Method(typeof(PlayCardAction), "ExecuteAction").Invoke(act, null)!).WaitAsync(TimeSpan.FromSeconds(15));
        var actual = string.Join(",", enemies.Select((e, i) => before[i] - e.CurrentHp));
        Assert(scope.Random.Position(damage) == pos + (lethal ? 2 : rolls), $"{seed} real play spends only non-forced decisions, HP loss {actual}");
        if (Enabled && previews > 0)
        {
            Assert(predicted == actual, $"{seed} forecast matches HP loss by enemy");
            if (continuation)
            {
                var afterCard = enemies.Select(e => e.CurrentHp).ToArray();
                await shield.AfterSideTurnEnd(new ThrowingPlayerChoiceContext(), CombatSide.Player, [player.Creature]);
                Assert(turnEnd == string.Join(",", enemies.Select((e, i) => afterCard[i] - e.CurrentHp)),
                    $"turn-end projection matches shield HP loss by enemy {turnEnd}");
            }
            var hits = CombatManager.Instance.History.Entries.Skip(history).OfType<DamageReceivedEntry>();
            Assert(choices.Select(h => h.Target).SequenceEqual(hits.Select(h => h.Receiver.CombatId)),
                continuation ? "Parrying Shield continues the same target sequence" : "target order matches actual hits");
        }
        RunManager.Instance.CleanUp();
        return actual;
    }
}
