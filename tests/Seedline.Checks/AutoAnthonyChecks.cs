using System.Text.Json.Nodes;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static bool SkipAnthonyScene(ref Task __result)
    {
        __result = Task.CompletedTask;
        return false;
    }

    private static async Task CheckAutoAnthony(bool first)
    {
        var mods = ModManager.GetLoadedMods().Select(m => m.manifest!.id).ToList();
        var balance = AccessTools.TypeByName("AutoAnthony.BalanceAdjustmentModifier");
        var setting = AccessTools.Property(AccessTools.TypeByName("AutoAnthony.ChaosModSettings"), "BiweeklyBalanceAdjustments");
        Assert(mods.Contains("AutoAnthony") && (mods.IndexOf("AutoAnthony") < mods.IndexOf("Seedline")) == first &&
            Harmony.GetPatchInfo(AccessTools.Method(balance, "TryReplaceRewardCard"))?.Owners.Contains("Seedline.AutoAnthony") == true,
            "AutoAnthony bridge loaded in requested order");
        var probe = new Harmony("Seedline.Checks.AutoAnthony");
        probe.Patch(AccessTools.Method(typeof(NGame), "StartRun"), prefix: new HarmonyMethod(typeof(Checks), nameof(SkipAnthonyScene)));
        probe.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureHistory)));
        setting.SetValue(null, true);
        var manager = RunManager.Instance;
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = await NGame.Instance!.StartNewSingleplayerRun(player, true, ActModel.GetDefaultList(), [],
            "ANTHONYTEST", GameMode.Standard, false, 7);
        LocalContext.NetId = manager.NetService.NetId;
        TestMode.IsOn = true;
        var modifier = run.Modifiers.Single(m => m.GetType() == balance);
        var id = RunCheckpoints.Require(run).RunId;
        Assert(!RunScope.Supports(modifier.Id) && !RunScope.Bypasses(run), "only the live balance instance is admitted");
        var extras = CardCreationOptions.ForRoom(player, RoomType.Monster).GetPossibleCards(player)
            .Where(c => c.Rarity == CardRarity.Common).Take(14).ToArray();
        foreach (var item in extras)
            await CardPileCmd.Add(run.CreateCard(item, player), PileType.Deck);

        var prepare = AccessTools.Method(balance, "PrepareRewardBatch");
        var gold = 0;
        for (var i = 0; i < 12; i++)
        {
            var room = new CombatRoom(ModelDb.Encounter<AxebotsNormal>().ToMutable(), run);
            run.PushRoom(room);
            await modifier.AfterCombatEnd(room);
            await modifier.AfterCombatEnd(room);
            await (Task)prepare.Invoke(modifier, [room])!;
            var rewards = new RewardsSet(player);
            await modifier.BeforeCombatRewardOffered(rewards, room);
            gold += rewards.Rewards.OfType<GoldReward>().Count();
            run.PopCurrentRoom();
        }
        Assert(gold == 48, "AutoAnthony's 48 changes retain their gold rewards");
        MerchantInventory.CreateForNormalMerchant(player);
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        var save = SaveManager.Instance.LoadRunSave().SaveData!;
        Assert(save.Modifiers.Count == 2 && RunCheckpoints.Require(save).RunId == id, "both AutoAnthony payloads coexist with the checkpoint");

        string Entry(CardModel card) => (string)AccessTools.Property(card.GetType(), "BalancePoolEntryId").GetValue(card)!;
        CardModel? added = null;
        string[] Offers()
        {
            added = null;
            var offers = new List<string>();
            for (var i = 0; i < 20; i++)
            {
                var reward = new CardReward(CardCreationOptions.ForRoom(player, RoomType.Monster), 3, player);
                reward.Populate();
                foreach (var card in reward.Cards)
                {
                    var entry = Entry(card);
                    if (entry.Length > 0) added ??= card;
                    offers.Add($"{card.Id}/{entry}/{CardOffers.Info(card).EntryOrder}/{CardOccurrences.Info(card).Address}");
                }
            }
            return offers.ToArray();
        }
        var before = Offers();
        manager.CleanUp();
        run = RunState.FromSerializable(save);
        await manager.SetUpSavedSingleplayer(run, save);
        player = run.Players[0];
        Assert(RunCheckpoints.Require(run).RunId == id && before.SequenceEqual(Offers()) && added != null,
            "retired and added card replacements preserve their offers and replay after reload");
        await CardPileCmd.Add(added!, PileType.Deck, skipVisuals: true);
        var chosen = CardOccurrences.Info(added!);
        var snapshot = manager.ToSave(null);
        var copy = RunState.FromSerializable(RunCheckpoints.Decode(JsonSerializationUtility.ToJson(snapshot), snapshot.SchemaVersion));
        Assert(copy.Players[0].Deck.Cards.Any(c => CardOccurrences.Info(c).Key == chosen.Key && Entry(c) == Entry(added!)),
            "claiming a replacement preserves its pool entry and acquisition key");

        var legacy = JsonSerializationUtility.FromJson<SerializableRun>(WithoutCheckpoint(snapshot)).SaveData!;
        RunHistoryUtilities.CreateRunHistoryEntry(snapshot, false, true, 0, default);
        var history = recordedHistory!;
        var savedRun = new SavedRun(history);
        var setup = savedRun.Setup;
        var replay = RunModifiers.Settings(history.Modifiers);
        Assert(HistoryReplay.CanReplay(history) && history.Modifiers.Count == 2 && replay.Count == 1 &&
            replay[0].Id == modifier.Id && replay[0].Props == null && setup.Modifiers.Count == 1 &&
            JsonNode.DeepEquals(savedRun.Json["modifiers"], setup.Modifiers),
            "history keeps both payloads but compares and replays only the balance switch");
        var regular = new SerializableModifier { Id = new("MODIFIER", "FLIGHT") };
        Assert(RunModifiers.Settings([.. history.Modifiers, regular]).Last() == regular &&
            !RunModifiers.SupportsHistory(new() { Id = new("MODIFIER", "UNKNOWN") }), "unrelated modifier settings and restrictions survive");
        var deck = savedRun.Inventory.Final(null).Left.Cards;
        var generatedCard = deck.Select(savedRun.Previews.Card).First(HistoryCards.NeedsBinding);
        Assert((bool)AccessTools.Property(generatedCard.GetType(), "IsHistoricalCard").GetValue(generatedCard)! &&
            AccessTools.Field(AccessTools.TypeByName("AutoAnthony.Patches.RunHistoryCards"), "CurrentPage").GetValue(null) == null,
            "inventory uses the saved card definition and releases the history scope");
        var skipped = CardCreationOptions.ForRoom(player, RoomType.Monster).GetPossibleCards(player)
            .First(c => HistoryCards.NeedsBinding(c) && player.Deck.Cards.All(d => d.Id != c.Id));
        var offer = ComparisonRecorder.Snapshot(skipped);
        using (HistoryCards.Enter(history))
        {
            var displayed = HistoryCards.Read(offer);
            Assert(displayed.Id == skipped.Id && displayed.Title == skipped.Title &&
                (bool)AccessTools.Property(displayed.GetType(), "IsHistoricalCard").GetValue(displayed)! &&
                savedRun.Previews.Card(new(offer)).Title == skipped.Title, "skipped cards retain their own history outside the final deck");
            var records = new JsonObject
            {
                ["schema_version"] = 1,
                ["offers"] = new JsonArray(new JsonObject
                {
                    ["at"] = new JsonArray(0, 0, 0),
                    ["items"] = new JsonArray(new JsonObject { ["original"] = offer.DeepClone() })
                })
            };
            var floor = new HistoryCards.Floor(RoomRun.FromHistory(history, records), 1);
            var target = new JsonObject { ["id"] = skipped.Id.ToString() };
            Assert(HistoryCards.Read(target, history, floor).Title == skipped.Title,
                "an ID-only decision uses the floor's saved card definition");
            Assert(floor.Read(new SerializableCard { Id = skipped.Id }).Title == skipped.Title &&
                floor.Changed(skipped.Id, upgrade: false).Title == skipped.Title, "native room actions recover a transformed-away definition");
        }
        await CheckAnthonyPandora(player, expectRemoved: true);

        manager.CleanUp();
        var inactive = RunState.FromSerializable(legacy);
        await manager.SetUpSavedSingleplayer(inactive, legacy);
        await SaveManager.Instance.SaveRun(null, saveProgress: false);
        Assert(RunScope.Bypasses(inactive) && RunCheckpoints.Find(inactive) == null &&
            RunCheckpoints.Find(SaveManager.Instance.LoadRunSave().SaveData!) == null,
            "pre-bridge balance runs remain inactive through a reload and save");
        manager.CleanUp();
        SaveManager.Instance.DeleteCurrentRun();
        var master = AccessTools.Property(AccessTools.TypeByName("AutoAnthony.ChaosModSettings"), "Enabled");
        master.SetValue(null, false);
        Assert(!HistoryReplay.CanReplay(history), "balance replay respects the master switch");
        master.SetValue(null, true);
        setting.SetValue(null, false);
        await HistoryReplay.Start(savedRun);
        run = manager.DebugOnlyGetState()!;
        player = run.Players[0];
        Assert(run.Modifiers.Count == 1 && run.Modifiers[0].Id == modifier.Id &&
            (int)AccessTools.Property(balance, "CompletedCombats").GetValue(run.Modifiers[0])! == 0 &&
            !(bool)setting.GetValue(null)! && RunCheckpoints.Require(run).RunId != id,
            "Play again starts a new pool with the recorded switch, fresh counters and no profile change");

        await CheckAnthonyPandora(player, expectRemoved: false);
        probe.UnpatchAll(probe.Id);
        TestMode.IsOn = false;
        var combat = await ArchiveCombat(reloadOpening: false, run);
        var archived = JsonNode.Parse(combat.Entry)!["modifiers"]!;
        // Saved counters are not starting settings. Only a room replay needs to restore them.
        var broken = JsonNode.Parse(combat.Entry)!;
        var adjustments = broken["modifiers"]!.AsArray().Single(m => (string?)m!["id"] == modifier.Id.ToString())!;
        adjustments["props"] = JsonNode.Parse("""{"strings":[{"name":"CompletedCombats","value":"invalid"}]}""");
        var ending = JsonNode.Parse(RunHistoryLabels.SerializeHistory(combat.Source.History))!;
        ending["modifiers"] = broken["modifiers"]!.DeepClone();
        var damaged = new SavedRun(JsonSerializationUtility.FromJson<RunHistory>(ending.ToJsonString()).SaveData!);
        Assert(HistoryReplay.CanReplay(damaged.History), "Play again discards malformed saved balance counters");
        var reference = FloorReference.Find(damaged.Records, 2)!.Value;
        // Hold the history fixed. Only the archived modifier changes between the two reads.
        FloorReplay.Decode(damaged, 2, reference, combat.Entry);
        try
        {
            FloorReplay.Decode(damaged, 2, reference, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(broken));
            throw new Exception("Room replay accepted malformed saved balance counters.");
        }
        catch (InvalidDataException) { Assert(true, "room replay validates the full balance modifier"); }
        SaveManager.Instance.DeleteCurrentRun();
        await NGame.Instance!.ReturnToMainMenu();
        var origin = new ReplayProfiles().Origin;
        var fork = await HistoryReplay.StartFloor(new(combat.Source, 2), new(origin, origin));
        // Entering combat updates SurpriseKnowledge alongside the saved pool.
        static string Pool(SerializableRun saved) => saved.Modifiers.SelectMany(m => m.Props?.strings ?? [])
            .Single(p => p.name == "PoolSnapshot").value;
        var pool = Pool(SaveManager.Instance.LoadRunSave().SaveData!);
        Assert(!RunScope.Bypasses(fork) && fork.Modifiers.Single().Id == modifier.Id &&
            pool.Length > 0 && Pool(manager.ToSave(null)) == pool &&
            JsonNode.DeepEquals(archived, JsonNode.Parse(File.ReadAllBytes(SwitchCheckpoint))!["modifiers"]) &&
            !(bool)setting.GetValue(null)!, "floor replay keeps the archived balance and pool without changing the profile");
    }

    private static async Task CheckAnthonyPandora(Player player, bool expectRemoved)
    {
        var original = player.Deck.Cards.ToArray();
        var targets = original.Where(c => c is not DeprecatedCard && c.Type != CardType.Quest && c.IsTransformable).ToArray();
        var box = ModelDb.Relic<PandorasBox>().ToMutable();
        player.AddRelicInternal(box);
        await box.AfterObtained();
        var generated = player.Deck.Cards.Except(original).ToArray();
        Assert(original.OfType<DeprecatedCard>().Any() == expectRemoved && original.Except(targets).All(player.Deck.Cards.Contains) &&
            targets.Length >= 10 && generated.Length == targets.Length && !player.Deck.Cards.Intersect(targets).Any() &&
            generated.All(c => CardOccurrences.Info(c).Address.StartsWith("[\"permanent card identity\",", StringComparison.Ordinal)),
            "Pandora preserves removal placeholders and uses permanent supplies for all other targets");
    }
}
