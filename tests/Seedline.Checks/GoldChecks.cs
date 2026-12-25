using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static readonly RandomAddress normalGold = RandomAddress.For("gold reward", "normal");
    private static readonly RandomAddress eliteGold = RandomAddress.For("gold reward", "elite");

    private static async Task CheckGameplayRewards()
    {
        var wasTestMode = TestMode.IsOn;
        var localId = LocalContext.NetId;
        var uiNotifications = new Harmony("Seedline.Checks.GoldUiNotifications");
        // RitsuLib's live UI subscribers require the normal notification path during backend tests.
        uiNotifications.Patch(AccessTools.Method(typeof(CombatStateTracker), "NotifyCombatStateChanged"),
            prefix: new HarmonyMethod(typeof(Checks), nameof(BeginGoldUiNotification)),
            finalizer: new HarmonyMethod(typeof(Checks), nameof(EndGoldUiNotification)));
        LocalContext.NetId = 1;
        try
        {
            await CheckRunContent();
            TestMode.IsOn = true;
            await CheckModeBypass();
            await CheckSupportedModifiers();
            await CheckCharacterCompatibility();
            foreach (var ascension in new[] { 0, 7 })
                await CheckGoldGeneration(ascension);
            await CheckGoldRouteOrder();
            await CheckMixedRewardRoutes();
            await CheckGoldReload(ModelDb.Encounter<AxebotsNormal>(), null);
            await CheckGoldReload(ModelDb.Encounter<BygoneEffigyElite>(), null);
            await CheckGoldReload(ModelDb.Encounter<DenseVegetationEventEncounter>(), ModelDb.Event<DenseVegetation>());
            await CheckPostWinClock();
            await CheckDummyReload(false);
            await CheckDummyReload(true);
            await CheckRewardSupplies();
            await CheckPotionRewardPolicies();
            await CheckShopPolicies();
            await CheckCardRewards();
            await CheckNeowRelicRandom();
            await CheckPermanentSelection();
            await CheckNonCombatPolicies();
            await CheckComparisonCapture();
            await CheckComparisonRegressions();
            await CheckCrystalSphere();
            await CheckPermanentGenerationPolicies();
            await CheckCombatStateFoundation();
            await CheckCombatOrdering();
            await CheckCombatEnvironment();
            await CheckCombatGeneration();
            await CheckCombatInsertion();
            await CheckCombatOrbs();
            await CheckEnemyAi();
            await CheckCombatCosts();
            await CheckEnemyTargets();
            await CheckCombatShuffle();
            await CheckCombatSelection();
            await CheckPotionEffects();
            await CheckOilCosts();
            await CheckCombatRouting();
            await CheckCombatReplay();
            await CheckCombatSerialization();
            await CheckCombatHpLoss();
        }
        finally
        {
            RewardsSet.testSelector = null;
            TestMode.IsOn = wasTestMode;
            RunManager.Instance.CleanUp();
            uiNotifications.UnpatchAll(uiNotifications.Id);
            LocalContext.NetId = localId;
        }
    }

    private static void BeginGoldUiNotification(out bool __state)
    {
        __state = TestMode.IsOn;
        TestMode.IsOn = false;
    }

    private static void EndGoldUiNotification(bool __state) => TestMode.IsOn = __state;

    private static RunState StartGoldRun(int ascension = 7, GameMode mode = GameMode.Standard, string seed = "GOLDCHECK", UnlockState? unlocks = null)
    {
        var run = RunState.CreateForNewRun([Player.CreateForNewRun<Ironclad>(unlocks ?? UnlockState.all, 1)],
            ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(), [], mode, false, ascension, seed);
        RunManager.Instance.SetUpNewSingleplayer(run, true);
        LocalContext.NetId = RunManager.Instance.NetService.NetId;
        return run;
    }

    private static GoldReward PrepareGold(RunState run, EncounterModel encounter) =>
        new RewardsSet(run.Players[0]).WithRewardsFromRoom(new CombatRoom(encounter.ToMutable(), run))
            .Rewards.OfType<GoldReward>().Single();

    private static async Task CheckGoldGeneration(int ascension)
    {
        var run = StartGoldRun(ascension);
        var player = run.Players[0];
        var random = RunCheckpoints.Require(run).Random;
        foreach (var (encounter, address, min, max) in new (EncounterModel, RandomAddress, int, int)[]
        {
            (ModelDb.Encounter<AxebotsNormal>(), normalGold, ascension == 0 ? 10 : 7, ascension == 0 ? 20 : 15),
            (ModelDb.Encounter<BygoneEffigyElite>(), eliteGold, ascension == 0 ? 35 : 26, ascension == 0 ? 45 : 33)
        })
        {
            var reward = PrepareGold(run, encounter);
            Assert(random.Position(address) == 0 && !reward.IsPopulated, $"A{ascension}: constructing {address.Key} leaves the opportunity unconsumed");
            var vanilla = player.PlayerRng.Rewards.ToSerializable();
            reward.Populate();
            Assert(reward.Amount == AddressRandom.IntInclusive("GOLDCHECK", address.At(0), min, max) &&
                random.Position(address) == 1 && player.PlayerRng.Rewards.ToSerializable().Equals(vanilla),
                $"A{ascension}: {address.Key} uses the adjusted inclusive range and leaves vanilla RNG unchanged");
            reward.Populate();
            reward.OnSkipped();
            Assert(random.Position(address) == 1, $"A{ascension}: repeat population and skipping consume no additional gold opportunity");
        }

        var previousAct = run.Act;
        run.SetActDebug(ModelDb.Act<MegaCrit.Sts2.Core.Models.Acts.Underdocks>().ToMutable());
        var merc = new CombatRoom(ModelDb.Encounter<GremlinMercNormal>().ToMutable(), run);
        var fat = merc.CombatState.CreateCreature(ModelDb.Monster<FatGremlin>().ToMutable(), CombatSide.Enemy, "fat");
        run.SetActDebug(previousAct);
        merc.CombatState.AddCreature(fat);
        merc.CombatState.CreatureEscaped(fat);
        merc.OnCombatEnded();
        var half = new RewardsSet(player).WithRewardsFromRoom(merc).Rewards.OfType<GoldReward>().Single();
        half.Populate();
        Assert(merc.GoldProportion == 0.5f && half.Amount == AddressRandom.IntInclusive("GOLDCHECK", normalGold.At(1),
                ascension == 0 ? 5 : 4, ascension == 0 ? 10 : 8) && random.Position(normalGold) == 2,
            $"A{ascension}: Gremlin Merc half gold preserves vanilla endpoint rounding and advances normal gold");
        ((GremlinMercNormal)merc.Encounter).MarkGoldStolen();
        merc.OnCombatEnded();
        Assert(merc.GoldProportion == 0 && !new RewardsSet(player).WithRewardsFromRoom(merc).Rewards.OfType<GoldReward>().Any() &&
            random.Position(normalGold) == 2, $"A{ascension}: escaped stolen gold suppresses the ordinary reward and counter");

        var fixedRewards = new[]
        {
            PrepareGold(run, ModelDb.Encounter<FakeMerchantEventEncounter>()),
            PrepareGold(run, ModelDb.Encounter<CeremonialBeastBoss>()),
            new GoldReward(19, player, wasGoldStolenBack: true),
            new GoldReward(17, player)
        };
        foreach (var reward in fixedRewards)
            reward.Populate();
        Assert(fixedRewards.Select(r => r.Amount).SequenceEqual(new[] { 300, ascension == 0 ? 100 : 75, 19, 17 }) &&
            random.Position(normalGold) == 2 && random.Position(eliteGold) == 1,
            $"A{ascension}: Fake Merchant, boss, recovered gold and fixed grants preserve amounts and mod counters");
        var unrelated = new GoldReward(10, 20, player);
        var unrelatedRng = new MegaCrit.Sts2.Core.Random.Rng(player.PlayerRng.Rewards.ToSerializable());
        unrelated.Populate();
        Assert(unrelated.Amount == unrelatedRng.NextInt(10, 21) && random.Position(normalGold) == 2,
            $"A{ascension}: custom ranged gold keeps vanilla generation");

        player.AddRelicInternal(ModelDb.Relic<BowlerHat>().ToMutable());
        run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, ModelDb.Encounter<AxebotsNormal>().Id);
        var set = await RewardsCmd.GenerateForRoomEnd(player, new CombatRoom(ModelDb.Encounter<AxebotsNormal>().ToMutable(), run));
        var gold = set.Rewards.OfType<GoldReward>().Single();
        var before = player.Gold;
        RewardsSet.testSelector = async offered =>
        {
            await RunManager.Instance.RewardsSetSynchronizer.SelectLocalReward(offered.Rewards.OfType<GoldReward>().Single());
            RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
        };
        await set.Offer();
        await set.GenerateWithoutOffering();
        Assert(player.Gold == before + (int)(gold.Amount * 1.25m) && gold.SuccessfullySelected && random.Position(normalGold) == 3,
            $"A{ascension}: real reward selection applies Bowler Hat and truncation once without re-consuming generation");
        run.CurrentActIndex = run.Acts.Count - 1;
        var checks = random.Position(RandomAddress.For("potion drop"));
        var finalBoss = await RewardsCmd.GenerateForRoomEnd(player, new CombatRoom(ModelDb.Encounter<CeremonialBeastBoss>().ToMutable(), run));
        var skipped = LastDecisionRecord("potion-drop-bypassed")["data"]!;
        Assert((string?)skipped["encounter"] == ModelDb.Encounter<CeremonialBeastBoss>().Id.Entry &&
            (string?)skipped["reason"] == "last-act-boss" && random.Position(RandomAddress.For("potion drop")) == checks,
            "last-act boss bypasses standard rewards without consuming a potion check");
        Assert(finalBoss.Rewards.Count == 0 && random.Position(normalGold) == 3 && random.Position(eliteGold) == 1,
            $"A{ascension}: final boss omits ordinary rewards and leaves gold counters unchanged");
        run.PushRoom(new EventRoom(ModelDb.Event<BattlewornDummy>()));
        var dummy = new CombatRoom(ModelDb.Encounter<BattlewornDummyEventV1Encounter>().ToMutable(), run);
        run.PushRoom(dummy);
        var stop = new Harmony("Seedline.Checks.SkipMapTransition");
        try
        {
            stop.Patch(AccessTools.Method(typeof(NCombatUi), nameof(NCombatUi.ProceedWithoutRewards)),
                prefix: new HarmonyMethod(typeof(Checks), nameof(SkipMapTransition)) { priority = Priority.Last });
            using var ui = new NCombatUi();
            await ui.ProceedWithoutRewards();
            var bypass = LastDecisionRecord("potion-drop-bypassed")["data"]!;
            Assert(!dummy.Encounter.ShouldGiveRewards && (string?)bypass["encounter"] == dummy.ModelId.Entry &&
                (string?)bypass["reason"] == "proceed-without-rewards" && random.Position(RandomAddress.For("potion drop")) == checks,
                "Battleworn Dummy proceeds without a standard reward check");
        }
        finally { stop.UnpatchAll(stop.Id); }
        RunManager.Instance.CleanUp();
    }

    private static bool SkipMapTransition(ref Task __result)
    {
        __result = Task.CompletedTask;
        return false;
    }

    private static async Task CheckGoldRouteOrder()
    {
        var routes = new[] { new[] { false, true, false, true }, new[] { true, true, false, false } };
        var amounts = new List<(bool Elite, int Gold)>[2];
        for (var route = 0; route < routes.Length; route++)
        {
            var run = StartGoldRun(mode: route == 0 ? GameMode.Standard : GameMode.Dread);
            var player = run.Players[0];
            player.AddRelicInternal(ModelDb.Relic<BowlerHat>().ToMutable());
            amounts[route] = [];
            foreach (var elite in routes[route])
            {
                run.ActFloor += route + 1;
                player.PlayerRng.Rewards.NextInt();
                var reward = PrepareGold(run, elite ? ModelDb.Encounter<BygoneEffigyElite>() : ModelDb.Encounter<AxebotsNormal>());
                reward.Populate();
                var before = player.Gold;
                await reward.SelectUnsynchronized();
                amounts[route].Add((elite, player.Gold - before));
                run.CurrentActIndex = 1;
            }
            RunManager.Instance.CleanUp();
        }
        Assert(amounts[0].Where(x => !x.Elite).SequenceEqual(amounts[1].Where(x => !x.Elite)) &&
            amounts[0].Where(x => x.Elite).SequenceEqual(amounts[1].Where(x => x.Elite)) &&
            amounts[0].Sum(x => x.Gold) == amounts[1].Sum(x => x.Gold),
            "reordered routes, floors, acts and Dread preserve per-category payouts and Bowler Hat totals");
    }

    private enum RouteStep { Normal, Elite, Shop, Hollow, Wongos }

    private sealed class RouteRewards
    {
        internal readonly List<int> Normal = [];
        internal readonly List<int> Elite = [];
        internal readonly List<(SupplyEntry Draw, int Price)> Shop = [];
        internal readonly List<SupplyEntry> Potions = [];
    }

    private static async Task CheckMixedRewardRoutes()
    {
        static SupplyEntry Draw(PotionModel potion) =>
            RewardEntries.Find(potion) ?? throw new InvalidOperationException($"Missing draw for {potion.Id}");

        static async Task<RouteRewards> Route(params RouteStep[] steps)
        {
            var run = StartGoldRun();
            var player = run.Players[0];
            player.Gold = 500;
            var result = new RouteRewards();
            void RecordPotions(RewardsSet set) =>
                result.Potions.AddRange(set.Rewards.OfType<PotionReward>().Select(r => Draw(r.Potion!)));

            var previous = RewardsSet.testSelector;
            try
            {
                RewardsSet.testSelector = offered =>
                {
                    RecordPotions(offered);
                    RunManager.Instance.RewardsSetSynchronizer.SkipLocalRewardsSet();
                    return Task.CompletedTask;
                };
                foreach (var step in steps)
                {
                    run.ActFloor++;
                    if (step == RouteStep.Shop)
                    {
                        run.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
                        var stock = MerchantInventory.CreateForNormalMerchant(player);
                        foreach (var entry in stock.PotionEntries)
                            result.Shop.Add((Draw(entry.Model!), entry.Cost));
                    }
                    else if (step is RouteStep.Hollow or RouteStep.Wongos)
                    {
                        EventModel source = step == RouteStep.Hollow
                            ? ModelDb.Event<WhisperingHollow>().ToMutable() : ModelDb.Event<WelcomeToWongos>().ToMutable();
                        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, source.Id);
                        await source.BeginEvent(player, null, false);
                        var before = result.Potions.Count;
                        var option = step == RouteStep.Hollow ? ".GOLD" : ".LEAVE";
                        await source.CurrentOptions.Single(o => o.TextKey.EndsWith(option, StringComparison.Ordinal)).Chosen();
                        if (step == RouteStep.Hollow)
                            Assert(result.Potions.Count == before + 2, "Whispering Hollow offers two potion draws");
                    }
                    else
                    {
                        var isElite = step == RouteStep.Elite;
                        EncounterModel encounter = isElite ? ModelDb.Encounter<BygoneEffigyElite>() : ModelDb.Encounter<AxebotsNormal>();
                        run.AppendToMapPointHistory(isElite ? MapPointType.Elite : MapPointType.Monster, encounter.RoomType, encounter.Id);
                        var set = await RewardsCmd.GenerateForRoomEnd(player, new CombatRoom(encounter.ToMutable(), run));
                        (isElite ? result.Elite : result.Normal).Add(set.Rewards.OfType<GoldReward>().Single().Amount);
                        RecordPotions(set);
                    }
                }
                return result;
            }
            finally
            {
                RewardsSet.testSelector = previous;
                RunManager.Instance.CleanUp();
            }
        }

        var a = await Route(RouteStep.Hollow, RouteStep.Normal, RouteStep.Shop, RouteStep.Elite, RouteStep.Normal, RouteStep.Shop);
        var b = await Route(RouteStep.Shop, RouteStep.Wongos, RouteStep.Normal, RouteStep.Normal, RouteStep.Shop,
            RouteStep.Normal, RouteStep.Shop, RouteStep.Elite, RouteStep.Hollow);
        Assert(a.Normal.SequenceEqual(b.Normal.Take(2)) && a.Elite.SequenceEqual(b.Elite),
            "extra fights and interleaved shops and events preserve corresponding normal and elite gold");
        Assert(a.Shop.Count == 6 && a.Shop.Select(p => p.Draw.Address).Distinct().Count() == 6 && a.Shop.SequenceEqual(b.Shop.Take(6)),
            "the first two shops preserve potion identities, draw addresses and prices across routes");
        var shared = Math.Min(a.Potions.Count, b.Potions.Count);
        Assert(shared > 2 && a.Potions.Take(shared).SequenceEqual(b.Potions.Take(shared)),
            "combat and Whispering Hollow share a potion sequence independent of shop visits and reward source order");
    }

    private sealed class ManualClock : TimeProvider
    {
        internal long NowMs { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => NowMs;
    }

    private static async Task CheckGoldReload(EncounterModel encounter, EventModel? parent)
    {
        var run = StartGoldRun();
        var manager = RunManager.Instance;
        var address = encounter.RoomType == RoomType.Elite ? eliteGold : normalGold;
        var mapType = parent != null ? MapPointType.Unknown : encounter.RoomType == RoomType.Elite ? MapPointType.Elite : MapPointType.Monster;
        var room = new CombatRoom(encounter.ToMutable(), run)
        {
            ParentEventId = parent?.Id,
            ShouldResumeParentEventAfterCombat = false
        };
        room.MarkPreFinished();
        run.AddVisitedMapCoord(new MapCoord(0, 0));
        run.AppendToMapPointHistory(mapType, room.RoomType, room.ModelId);
        var live = RunCheckpoints.Require(run).Comparison;
        var time = new ManualClock();
        live.Clock = new ComparisonClock(12125, time);
        manager.IsPaused = false;
        live.RecordFloorEntry(0, 0, live.Clock.Milliseconds);
        time.NowMs += 250;
        manager.IsPaused = true;
        time.NowMs += 5000;
        Assert(live.Clock.Milliseconds == 17375, "the comparison clock keeps counting while the pause menu is open");
        manager.IsPaused = false;
        time.NowMs += 500;
        await SaveManager.Instance.SaveRun(room, saveProgress: false);
        var checkpoint = SaveManager.Instance.LoadRunSave().SaveData!;
        var firstTiming = parent == null ? $"[0,{checkpoint.RunTime}]" : "0";
        var firstMs = parent == null ? "[[12125,17875]]" : "[12125]";
        var savedComparison = RunCheckpoints.Require(checkpoint).Comparison;
        Assert(savedComparison.CheckpointMilliseconds == 17875 && savedComparison.ToJson()["floor_times_ms"]!.ToJsonString() == firstMs &&
            live.ToJson()["floor_times_ms"]!.ToJsonString() == firstMs, "victory saves elapsed time including the five-second pause");
        var belts = RunCheckpoints.Require(checkpoint).Comparison.ToJson()["potion_belts"]!.AsArray();
        Assert(belts.Count == 1 && belts[0]![0]!.GetValue<int>() == 1 && belts[0]![1]!.GetValue<string>() == "victory" &&
            belts[0]![2]!.AsArray().Count == run.Players[0].MaxPotionCount,
            $"{encounter.Id}: ordinary and event combats both save the belt at victory");
        Assert(RunCheckpoints.Require(checkpoint).Comparison.ToJson()["floor_times"]!.ToJsonString() == $"[{firstTiming}]",
            $"{encounter.Id}: only ordinary combat stores the victory checkpoint time");
        var generated = await RewardsCmd.GenerateForRoomEnd(run.Players[0], room);
        var expected = generated.Rewards.OfType<GoldReward>().Single().Amount;
        var before = run.Players[0].Gold;
        await generated.Rewards.OfType<GoldReward>().Single().SelectUnsynchronized();
        Assert(run.Players[0].Gold == before + expected && RunCheckpoints.Require(checkpoint).Random.Position(address) == 0,
            $"{encounter.Id}: victory checkpoint freezes pre-generation gold and player balance");
        if (parent == null)
        {
            time.NowMs += 15500;
            var end = manager.ToSave(null);
            end.RunTime = checkpoint.RunTime + 15;
            var probe = new Harmony("Seedline.Checks.FloorTimeHistory");
            probe.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory)),
                prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureHistory)));
            try
            {
                RunHistoryUtilities.CreateRunHistoryEntry(end, false, true, 0, default);
                Assert(RunHistoryLabels.Inventories(recordedHistory!) is [{ Kind: "victory", Floor: 1 }],
                    "completed history exposes the recorded inventory without a phantom final checkpoint");
                var history = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializationUtility.ToJson(recordedHistory!))!;
                var times = history[RunHistoryLabels.ComparisonName]!["floor_times"]!.AsArray();
                Assert(history[RunHistoryLabels.ComparisonName]!["floor_times_ms"]!.ToJsonString() == firstMs &&
                    history[RunHistoryLabels.ComparisonName]!["elapsed_ms"]!.GetValue<long>() == 33375,
                    "the last floor retains the run-end sample, including 15500 ms after victory");
                Assert(System.Text.Json.Nodes.JsonNode.DeepEquals(history[RunHistoryLabels.ComparisonName]!["potion_belts"], belts),
                    "history creation preserves the victory belt without recording a new checkpoint");
                Assert(times.Count == 1 && history["run_time"]!.GetValue<float>() - times[0]![1]!.GetValue<long>() == 15,
                    "last floor uses history duration for After victory without recording a phantom next entry");
            }
            finally { probe.UnpatchAll(probe.Id); }
        }
        manager.CleanUp();

        var attempts = new HashSet<string>();
        for (var reload = 0; reload < 2; reload++)
        {
            var save = SaveManager.Instance.LoadRunSave().SaveData!;
            var expectedReload = save.NumReloads + 1;
            run = RunState.FromSerializable(save);
            await manager.SetUpSavedSingleplayer(run, save);
            var resumed = RunCheckpoints.Require(run).Comparison;
            var attempt = LastDecisionRecord("checkpoint-restore")["context"]!["attempt"]!;
            Assert((string?)attempt["Checkpoint"] == "victory" && (string?)attempt["Floor"] == "1" &&
                (string?)attempt["Reload"] == expectedReload.ToString() && attempts.Add((string)attempt["Id"]!),
                "each victory resume gets a distinct trace attempt with the post-increment reload count");
            Assert(resumed.CheckpointMilliseconds == null && resumed.Clock!.Milliseconds >= 17875 &&
                resumed.ToJson()["floor_times_ms"]!.ToJsonString() == firstMs &&
                RunCheckpoints.Require(SaveManager.Instance.LoadRunSave().SaveData!).Comparison.CheckpointMilliseconds == 17875,
                "ordinary and event combat reloads restore the precise clock without advancing the checkpoint");
            LocalContext.NetId = manager.NetService.NetId;
            var restoredRoom = CombatRoom.FromSerializable(save.PreFinishedRoom!, run);
            Assert(RunCheckpoints.Require(run).Comparison.ToJson()["reload_locations"]![0]![1]!.GetValue<string>() == "victory",
                $"{encounter.Id}: resuming a prefinished combat counts as a victory reload, including event combat");
            var offered = new TaskCompletionSource();
            RewardsSet.testSelector = async set =>
            {
                try
                {
                    var gold = set.Rewards.OfType<GoldReward>().Single();
                    Assert(gold.Amount == expected && RunCheckpoints.Require(run).Random.Position(address) == 1 &&
                        run.Players[0].Gold == before, $"{encounter.Id}: reload {reload} regenerates the same gold once before collection");
                    if (reload == 1)
                        await manager.RewardsSetSynchronizer.SelectLocalReward(gold);
                    manager.RewardsSetSynchronizer.SkipLocalRewardsSet();
                    offered.SetResult();
                }
                catch (Exception error) { offered.SetException(error); throw; }
            };
            await manager.EnterMapPointInternal(1, mapType, restoredRoom, false);
            await offered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert((string?)LastDecisionRecord("potion-drop")["context"]!["attempt"]!["Id"] == (string?)attempt["Id"],
                "regenerated drops identify the resumed attempt");
            Assert(run.CurrentRoom == restoredRoom && run.CurrentRoomCount == (parent == null ? 1 : 2) &&
                (parent == null || manager.EventSynchronizer.GetLocalEvent().Id == parent.Id),
                $"{encounter.Id}: load rebuilds the correct room stack and parent event");
            Assert(run.Players[0].Gold == before + (reload == 1 ? expected : 0),
                $"{encounter.Id}: collection or skipping preserves the regenerated offer's balance effect");
            await manager.ProceedFromTerminalRewardsScreenAsync();
            Assert(run.CurrentRoom == restoredRoom, $"{encounter.Id}: terminal rewards preserve the no-resume event flag");
            if (reload == 1)
            {
                // Exercise a registered run without an initialized comparison clock.
                if (parent != null) resumed.Clock = null;
                await manager.EnterMapPointInternal(2, MapPointType.RestSite, null, true);
                var next = SaveManager.Instance.LoadRunSave().SaveData!;
                var boundary = LastDecisionRecord("checkpoint-written")["data"]!["boundary"]!;
                Assert((string?)boundary["checkpoint"] == "entry" && (string?)boundary["floor"] == "2" &&
                    (string?)boundary["cutoff"]![0] == (string?)attempt["Id"] &&
                    long.Parse(boundary["cutoff"]![2]!.ToString()) > 0,
                    "an entry write identifies the upcoming floor and saved attempt, not the previous victory");
                var nextBelts = RunCheckpoints.Require(next).Comparison.ToJson()["potion_belts"]!.AsArray();
                Assert(nextBelts.Count == 2 && nextBelts[1]!.ToJsonString() == """[2,"entry"]""",
                    $"{encounter.Id}: the next entry carries the unchanged belt after reload, before the route entry exists");
                Assert(RunCheckpoints.Require(next).Comparison.ToJson()["floor_times"]!.ToJsonString() ==
                    $"[{firstTiming},{next.RunTime}]" && next.MapPointHistory.Sum(act => act.Count) == 1,
                    $"{encounter.Id}: reload preserves timing and the next entry checkpoint times the upcoming floor");
                var nextComparison = RunCheckpoints.Require(next).Comparison;
                if (parent == null)
                    Assert(nextComparison.ToJson()["floor_times_ms"]![1]!.GetValue<long>() == nextComparison.CheckpointMilliseconds &&
                        nextComparison.CheckpointMilliseconds >= 17875, "new floor entry continues the restored millisecond clock");
                else
                    Assert(nextComparison.CheckpointMilliseconds == null && nextComparison.ToJson()["floor_times_ms"]!.ToJsonString() == firstMs,
                        "a clockless capture saves whole seconds and the belt without reusing the reload timestamp");
                Assert(RunCheckpoints.Require(next).Random.Position(address) == 1 && next.Players[0].Gold == before + expected,
                    $"{encounter.Id}: next-room checkpoint commits gold consumption and collected balance");
                manager.CleanUp();
                run = RunState.FromSerializable(next);
                await manager.SetUpSavedSingleplayer(run, next);
                LocalContext.NetId = manager.NetService.NetId;
                var following = PrepareGold(run, encounter);
                following.Populate();
                Assert(following.Amount == AddressRandom.IntInclusive("GOLDCHECK", address.At(1), encounter.MinGoldReward, encounter.MaxGoldReward) &&
                    RunCheckpoints.Require(run).Random.Position(address) == 2,
                    $"{encounter.Id}: continuation consumes the following gold opportunity");
            }
            manager.CleanUp();
        }
    }

    private static async Task CheckPostWinClock()
    {
        var run = StartGoldRun();
        var manager = RunManager.Instance;
        var time = new ManualClock();
        var live = RunCheckpoints.Require(run).Comparison;
        live.Clock = new ComparisonClock(1800123, time);
        manager.IsPaused = false;
        run.CurrentActIndex = run.Acts.Count - 1;
        var room = new CombatRoom(CombatFixture.CreateActiveCombat(run, ModelDb.Encounter<CeremonialBeastBoss>()));
        run.PushRoom(room);
        run.AddVisitedMapCoord(run.Map.BossMapPoint.coord);
        run.AppendToMapPointHistory(MapPointType.Boss, room.RoomType, room.ModelId);
        live.RecordFloorEntry(0, 1800, live.Clock.Milliseconds);
        time.NowMs += 120753;
        AccessTools.Field(typeof(RunManager), "_prevSessionRunTime").SetValue(manager, 1920L);
        await (Task)AccessTools.Method(typeof(CombatManager), "EndCombatInternal", Type.EmptyTypes).Invoke(CombatManager.Instance, null)!;
        time.NowMs += 2000;
        await SaveManager.Instance.SaveRun(room, saveProgress: false);
        var won = SaveManager.Instance.LoadRunSave().SaveData!;
        Assert(won.WinTime >= 1920 && RunCheckpoints.Require(won).Comparison.CheckpointMilliseconds == 1920876,
            "the final victory checkpoint stops at the precise win time");
        Assert(ComparisonState.FloorEntries(RunCheckpoints.Require(won).Comparison.Records, ReplayPoint.Victory).Length == 0,
            "the final victory keeps Continue without adding a replay start");
        manager.CleanUp();
        run = RunState.FromSerializable(won);
        await manager.SetUpSavedSingleplayer(run, won);
        await Task.Delay(20);
        var end = RunCheckpoints.Require(manager.ToSave(null));
        var history = end.Comparison.ToHistory(end.RunId, won.NumReloads);
        var times = history["floor_times_ms"]![0]!;
        var entry = times[0]!.GetValue<long>();
        var victory = times[1]!.GetValue<long>();
        var duration = history["elapsed_ms"]!.GetValue<long>();
        Assert(!manager.IsPaused && victory - entry == 120753 && duration == victory && duration - entry == 120753,
            "unpaused post-win reload stays frozen: 120753 ms through victory, zero after, 120753 ms total");
        manager.CleanUp();
    }

    private static async Task CheckDummyReload(bool ranOutOfTime)
    {
        var run = StartGoldRun();
        var manager = RunManager.Instance;
        var encounter = (BattlewornDummyEventV2Encounter)ModelDb.Encounter<BattlewornDummyEventV2Encounter>().ToMutable();
        encounter.RanOutOfTime = ranOutOfTime;
        var room = new CombatRoom(encounter, run) { ParentEventId = ModelDb.Event<BattlewornDummy>().Id };
        room.MarkPreFinished();
        // A checkpoint from before Boots floor recording: the relic spent a charge to reach the event.
        var boots = (WingedBoots)ModelDb.Relic<WingedBoots>().ToMutable();
        boots.TimesUsed = 1;
        run.Players[0].AddRelicInternal(boots);
        run.AddVisitedMapCoord(new MapCoord(0, 0));
        run.AppendToMapPointHistory(MapPointType.RestSite, RoomType.RestSite, null);
        run.AddVisitedMapCoord(new MapCoord(0, 1));
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, room.ParentEventId);
        run.CurrentMapPointHistoryEntry!.Rooms.Add(new() { RoomType = room.RoomType, ModelId = room.ModelId });
        await SaveManager.Instance.SaveRun(room, saveProgress: false);
        var save = SaveManager.Instance.LoadRunSave().SaveData!;
        manager.CleanUp();
        run = RunState.FromSerializable(save);
        await manager.SetUpSavedSingleplayer(run, save);
        LocalContext.NetId = manager.NetService.NetId;
        var restoredRoom = CombatRoom.FromSerializable(save.PreFinishedRoom!, run);
        RewardsSet.testSelector = _ => throw new Exception("Battleworn Dummy offered ordinary combat rewards.");
        var map = new MockCraftedActMap(1, 2, new MapPoint(0, 0), new MapPoint(0, 2));
        map.Put(0, 1, MapPointType.Unknown);
        run.Map = map;
        await manager.EnterMapPointInternal(2, MapPointType.Unknown, restoredRoom, false);
        Assert(run.Players[0].GetRelic<WingedBoots>()!.TimesUsed == 2 &&
            !RunCheckpoints.Require(run).Comparison.ToJson().ContainsKey("winged_boots_floors"),
            "reconstructing the parent event preserves the vanilla Boots charge without recording new travel");
        Assert(run.CurrentRoomCount == 2 && ((BattlewornDummyEventV2Encounter)restoredRoom.Encounter).RanOutOfTime == ranOutOfTime &&
            RunCheckpoints.Require(run).Random.Position(normalGold) == 0,
            $"Battleworn Dummy ({ranOutOfTime}): reconstruction restores encounter state and suppresses ordinary gold");
        var upgrades = run.Players[0].Deck.Cards.Sum(c => c.CurrentUpgradeLevel);
        await manager.ProceedFromTerminalRewardsScreenAsync();
        Assert(run.CurrentRoom is EventRoom && run.CurrentRoomCount == 1 && manager.EventSynchronizer.GetLocalEvent().IsFinished &&
            run.Players[0].Deck.Cards.Sum(c => c.CurrentUpgradeLevel) == upgrades + (ranOutOfTime ? 0 : 2) &&
            RunCheckpoints.Require(run).Random.Position(normalGold) == 0,
            $"Battleworn Dummy ({ranOutOfTime}): resumed parent resolves the saved outcome without consuming gold");
        await manager.EnterMapPointInternal(3, MapPointType.RestSite, null, true);
        var next = SaveManager.Instance.LoadRunSave().SaveData!;
        var inventories = CheckpointInventories.ReadHistory(RunCheckpoints.Require(next).Comparison.ToJson());
        Assert(inventories is [{ Floor: 2, Kind: "victory" }, { Floor: 3, Kind: "entry" }] &&
            inventories[0].Deck.Sum(c => (int?)c["current_upgrade_level"] ?? 0) == upgrades &&
            inventories[1].Deck.Sum(c => (int?)c["current_upgrade_level"] ?? 0) == upgrades + (ranOutOfTime ? 0 : 2) &&
            next.FloorReached == 2,
            "resumed Dummy victory precedes its upgrades; the next entry records them before the route advances");
        manager.CleanUp();
    }
}
