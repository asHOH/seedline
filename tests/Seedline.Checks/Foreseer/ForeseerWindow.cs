using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerWindow()
    {
        var root = System.Environment.GetEnvironmentVariable("SEEDLINE_CHECK_ROOT")!;
        var game = NGame.Instance!;
        var tree = game.GetTree();
        async Task Wait(double seconds) => await tree.ToSignal(tree.CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        async Task Until(Func<bool> ready, string operation)
        {
            for (var i = 0; i < 100 && !ready(); i++) await Wait(0.1);
            Assert(ready(), operation);
        }
        async Task Capture(string name)
        {
            await Wait(0.5);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = tree.Root.GetTexture().GetImage();
            Assert(image.SavePng(Path.Combine(root, name + ".png")) == Error.Ok, $"captured {name}");
        }
        static IEnumerable<Node> Children(Node parent)
        {
            foreach (var child in parent.GetChildren())
            {
                yield return child;
                foreach (var nested in Children(child)) yield return nested;
            }
        }
        static void CheckDisabledFocus(Control control, string feature)
        {
            var attempts = Attempts;
            foreach (var setting in new[] { "SingleplayerPredictionEnabled", feature })
                WithForeseerOption(setting, false, () =>
                {
                    control.EmitSignal(Control.SignalName.FocusEntered);
                    control.EmitSignal(Control.SignalName.FocusExited);
                    Assert(Attempts == attempts, $"{setting} blocks {control.GetType().Name} focus predictions");
                });
        }
        async Task<(MerchantPotionEntry, NMerchantPotion)> OpenShop()
        {
            var room = NMerchantRoom.Instance!;
            room.OpenInventory();
            await Wait(1);
            var potion = RunManager.Instance.MerchantSynchronizer.GetLocalInventory().PotionEntries[0];
            return (potion, Children(room.Inventory).OfType<NMerchantPotion>().Single(n => n.Entry == potion));
        }
        string[] VisibleTips() => Children(game.HoverTipsContainer!).OfType<RichTextLabel>()
            .Where(label => label.IsVisibleInTree()).Select(label => label.GetParsedText()).ToArray();
        IEnumerable<string> TipTitles() => Children(game.HoverTipsContainer!).OfType<Label>()
            .Where(label => label.Name == "Title" && label.IsVisibleInTree()).Select(label => label.Text);

        SaveManager.Instance.SetFtuesEnabled(false);
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        player.Gold = 1000;
        player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
        var run = await game.StartNewSingleplayerRun(player, false, ActModel.GetDefaultList(), [], "FORESEER", GameMode.Standard, false, 7);
        NMapScreen.Instance!.Close(false);
        run.AddVisitedMapCoord(run.Map.GetAllMapPoints().First(p => p.PointType == MapPointType.Shop).coord);
        var checkpoint = ForeseerSave();
        await RunManager.Instance.LoadIntoLatestMapCoord(null);
        var (entry, slot) = await OpenShop();
        bool TipsVisible() => game.HoverTipsContainer!.GetChildren().OfType<NHoverTipSet>().Any(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
        CheckDisabledFocus(slot, "MerchantRestockPredictionEnabled");
        var before = ForeseerState(run);
        var count = Offers.Count;
        slot.EmitSignal(Control.SignalName.FocusEntered);
        await Capture("courier");
        Assert(TipsVisible() && Offers.Count > count && before.SequenceEqual(ForeseerState(run)),
            "native potion hover consults the provider without changing live state");
        var first = Offers[^1];
        var initial = (entry.Model!.Id, entry.Cost);
        var descriptions = VisibleTips();
        slot.EmitSignal(Control.SignalName.FocusExited);
        await Wait(0.3);
        Assert(!TipsVisible(), "leaving the potion closes the native tips");
        await game.ReturnToMainMenu();
        run = RunState.FromSerializable(checkpoint);
        await RunManager.Instance.SetUpSavedSingleplayer(run, checkpoint);
        player = run.Players[0];
        await game.LoadRun(run, checkpoint.PreFinishedRoom);
        await game.Transition.FadeIn();
        (entry, slot) = await OpenShop();
        Assert(initial == (entry.Model!.Id, entry.Cost), "reloaded the same shop slot and original price");
        before = ForeseerState(run);
        count = Offers.Count;
        slot.EmitSignal(Control.SignalName.FocusEntered);
        await Capture("reloaded");
        Assert(TipsVisible() && descriptions.SequenceEqual(VisibleTips()) && Offers.Count > count &&
            Offers[^1].Id == first.Id && Offers[^1].Price == first.Price &&
            before.SequenceEqual(ForeseerState(run)), "reopening the slot after reload preserves the prediction and live state");
        var gold = player.Gold;
        var cost = entry.Cost;
        await (Task)AccessTools.Method(typeof(NMerchantSlot), "OnSelected").Invoke(slot, null)!;
        await Wait(1);
        await Capture("restocked");
        Assert(player.Gold == gold - cost && entry.Model!.Id.Entry == first.Id && entry.Cost == (int)(first.Price * 0.8m) &&
            descriptions.Any(text => text.Contains(entry.Model.Title.GetFormattedText(), StringComparison.Ordinal) &&
                text.Contains(entry.Cost.ToString(), StringComparison.Ordinal)),
            $"purchased through the shop slot and restocked {first.Id} at {entry.Cost}");
        slot.EmitSignal(Control.SignalName.FocusExited);
        NMerchantRoom.Instance!.Inventory.Close();
        await Wait(1);

        var wellspring = ModelDb.Event<Wellspring>();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, wellspring.Id);
        await RunManager.Instance.EnterRoom(new EventRoom(wellspring));
        await Wait(1);
        var bottle = Children(game).OfType<NEventOptionButton>().Single(b => b.Option.TextKey.EndsWith(".BOTTLE", StringComparison.Ordinal));
        CheckDisabledFocus(bottle, "EventOptionPredictionEnabled");
        before = ForeseerState(run);
        count = EventPotions.Count;
        bottle.EmitSignal(Control.SignalName.FocusEntered);
        await Capture("wellspring");
        Assert(EventPotions.Count > count && before.SequenceEqual(ForeseerState(run)), "Wellspring previews without spending a potion draw");
        Assert(TipTitles().Contains(EventPotions[^1].Title.GetFormattedText()), "Wellspring shows the predicted potion");
        bottle.EmitSignal(Control.SignalName.FocusExited);

        var encounter = ModelDb.Encounter<SlimesWeak>().ToMutable();
        run.AddVisitedMapCoord(run.Map.GetPointsInRow(1).First(p => p.PointType == MapPointType.Monster).coord);
        run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, encounter.Id);
        var fight = new CombatRoom(encounter, run);
        await RunManager.Instance.EnterRoom(fight);
        await Until(() => player.PlayerCombatState?.Phase == PlayerTurnPhase.Play, "first player turn ready");
        var combat = fight.CombatState;
        var card = combat.CreateCard<SwordBoomerang>(player);
        await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, player);
        var holder = NPlayerHand.Instance!.GetCardHolder(card)!;
        // Let the turn banner finish before capturing the damage indicators.
        await Wait(2);
        CheckDisabledFocus(holder, "CardPlayPredictionEnabled");
        var state = ForeseerState(run, combat);
        var start = Hits.Count;
        holder.EmitSignal(Control.SignalName.FocusEntered);
        await Capture("boomerang");
        Assert(Hits.Count >= start + 3 && state.SequenceEqual(ForeseerState(run, combat)),
            "hand hover forecasts the attack without advancing live state");
        var targets = Hits.Skip(start).Take(3).Select(h => h.Target).ToArray();
        var hp = combat.Enemies.ToDictionary(e => e, e => e.CurrentHp);
        var indicator = ForeseerType("InCombat.Nodes.NCombatPredictionDamageIndicator");
        // Only the card's visible primary labels count. Turn-end effects can have a secondary label alone.
        var labels = (from node in Children(game)
                      where node.GetType() == indicator
                      from label in Children(node).OfType<RichTextLabel>()
                      where label.Name == "PrimaryDamageLabel" && label.IsVisibleInTree()
                      let creature = (NCreature)AccessTools.Field(indicator, "_creatureNode").GetValue(node)!
                      select (creature.Entity, Text: label.GetParsedText())).ToDictionary(p => p.Entity, p => p.Text);
        holder.EmitSignal(Control.SignalName.FocusExited);
        await Wait(0.3);
        start = Hits.Count;
        holder.EmitSignal(Control.SignalName.FocusEntered);
        await Wait(0.5);
        Assert(targets.SequenceEqual(Hits.Skip(start).Take(3).Select(h => h.Target)) && state.SequenceEqual(ForeseerState(run, combat)),
            "reopening the card preserves all three targets and live state");
        holder.EmitSignal(Control.SignalName.FocusExited);
        var history = CombatManager.Instance.History.Entries.Count();
        RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(card, null));
        IEnumerable<DamageReceivedEntry> Damage() => CombatManager.Instance.History.Entries.Skip(history).OfType<DamageReceivedEntry>();
        await Until(() => Damage().Count() >= 3, "queued card completed all three hits");
        Assert(targets.SequenceEqual(Damage().Select(hit => hit.Receiver.CombatId)), "rendered combat used the forecast target order");
        Assert(hp.All(p => labels.GetValueOrDefault(p.Key, "0") == (p.Value - p.Key.CurrentHp).ToString()),
            $"damage indicators match actual HP loss {string.Join(",", hp.Select(p => p.Value - p.Key.CurrentHp))}");
        await Wait(1);
        await Capture("played");

        var chaos = combat.CreateCard<Chaos>(player);
        await CardPileCmd.AddGeneratedCardToCombat(chaos, PileType.Hand, player);
        var channel = NPlayerHand.Instance!.GetCardHolder(chaos)!;
        await Wait(1);
        CheckDisabledFocus(channel, "CombatOrbGenerationPredictionEnabled");
        state = ForeseerState(run, combat);
        count = Channels.Count;
        channel.EmitSignal(Control.SignalName.FocusEntered);
        await Capture("chaos");
        Assert(Channels.Count > count && TipTitles().Contains(ModelDb.GetById<OrbModel>(Channels[^1]).Title.GetFormattedText()) &&
            state.SequenceEqual(ForeseerState(run, combat)), "Chaos shows the next orb without advancing live state");
        channel.EmitSignal(Control.SignalName.FocusExited);
        var predicted = Channels[^1];
        RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(chaos, null));
        await Until(() => player.PlayerCombatState!.OrbQueue.Orbs.Any(o => o.Id == predicted),
            "Ironclad gains a slot and channels the predicted orb");
    }
}
