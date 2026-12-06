using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static readonly Color Gain = new("99df9e");
    private static readonly Color Loss = new("ff8a84");
    private static readonly Color ImageTint = new(1, 1, 1, .9f);

    internal static Control RoomPanel(SavedRun run, int side, int act, int index, float maxHeight)
    {
        var point = run.History.MapPointHistory[act][index];
        var stats = point.GetEntry(run.History.Players[0].Id);
        var floor = run.History.MapPointHistory.Take(act).Sum(p => p.Count) + index + 1;
        var allOffers = run.Json["seedline_comparison"]?["offers"] as JsonArray ?? [];
        // A reroll may have been recorded after other rewards on the same screen.
        int ChainStart(int i)
        {
            while (allOffers[i]?["parent"] is JsonObject parent && parent["item"] == null &&
                (int)parent["offer"]! is var previous && previous >= 0 && previous < i && (string?)allOffers[previous]?["state"] == "rerolled")
                i = previous;
            return i;
        }
        var offers = Enumerable.Range(0, allOffers.Count)
            .Where(i => allOffers[i]?["at"] is JsonArray at && (int)at[0]! == act && (int)at[1]! == index)
            .OrderBy(ChainStart).Select(i => allOffers[i]!.AsObject()).ToArray();
        var shop = offers.Any(IsStock);
        var color = side == 0 ? Gold : Blue;
        var fill = Ink.Lerp(color, .17f);
        var panel = new PanelContainer { Name = $"RoomPanel{side}", SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        panel.AddThemeStyleboxOverride("panel", Panel(new Color(fill, .7f), fill.Lerp(color, .48f), 4));
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        var body = Column(5);
        scroll.AddChild(body);
        var header = Row(7);
        header.Name = "RoomHeader";
        body.AddChild(header);
        header.AddChild(RoomMetric("floor", floor.ToString(), "Floor", Muted));
        foreach (var room in point.Rooms)
        {
            var special = point.MapPointType is MapPointType.Ancient or MapPointType.Boss;
            var path = ImageHelper.GetRoomIconPath(point.MapPointType, room.RoomType, special ? room.ModelId : null);
            var name = room.RoomType switch
            {
                RoomType.Event when room.ModelId != null => SaveUtil.EventOrDeprecated(room.ModelId).Title.GetFormattedText(),
                _ when room.RoomType.IsCombatRoom() && room.ModelId != null => SaveUtil.EncounterOrDeprecated(room.ModelId).Title.GetFormattedText(),
                _ => room.RoomType.ToString()
            };
            if (path != null) header.AddChild(RoomIcon(GD.Load<Texture2D>(path), name, 34));
            if (room.RoomType.IsCombatRoom()) header.AddChild(Text($"{room.TurnsTaken} turns", 17, Muted));
        }
        RoomVitals(body, stats, point.Rooms.Any(r => r.RoomType.IsCombatRoom()));
        var player = Owner(run);
        if (shop) Shop(body, offers, player);
        foreach (var offer in offers.Where(o => !IsStock(o)))
            DrawOffer(body, offer, player);
        RoomActions(body, point, stats, offers, player);

        void Fit() => scroll.CustomMinimumSize = new(Math.Max(shop ? 510 : 300, Math.Min(body.GetCombinedMinimumSize().X + 16, 630)),
            Math.Min(body.GetCombinedMinimumSize().Y, maxHeight));
        body.MinimumSizeChanged += Fit;
        Fit();
        return panel;
    }

    private static Control RoomMetric(string icon, string value, string hint, Color color)
    {
        var metric = Metric("top_bar_" + icon, value, hint, color);
        metric.GetChild<TextureRect>(0).SelfModulate = ImageTint;
        return metric;
    }

    private static TextureRect RoomIcon(Texture2D texture, string name, float size)
    {
        var icon = Icon(texture, name);
        icon.CustomMinimumSize = new(size, size);
        icon.SelfModulate = ImageTint;
        return icon;
    }

    private static void RoomVitals(VBoxContainer body, PlayerMapPointHistoryEntry stats, bool combat)
    {
        var spent = stats.GoldSpent + stats.GoldLost + stats.GoldStolen;
        if (!combat && stats.DamageTaken + stats.HpHealed + stats.MaxHpLost + stats.MaxHpGained + stats.GoldGained + spent == 0) return;
        HBoxContainer Changes(string icon, int lost, int gained, string hint, bool gold = false)
        {
            var row = Row(8);
            row.AddChild(RoomIcon(GD.Load<Texture2D>($"res://images/atlases/ui_atlas.sprites/top_bar/top_bar_{icon}.tres"), hint, 24));
            if (lost > 0) row.AddChild(Text($"−{lost}", 23, gold ? Gold : Loss));
            if (gained > 0) row.AddChild(Text($"+{gained}", 23, gold ? Gold : Gain));
            if (lost == 0 && gained == 0) row.AddChild(Text("0", 21, Muted));
            return row;
        }
        var hp = Changes("heart", stats.DamageTaken, stats.HpHealed, "Damage / healing");
        hp.Name = "HpChange";
        if (stats.MaxHpGained + stats.MaxHpLost != 0)
        {
            hp.AddChild(Text("Max", 17, Muted));
            if (stats.MaxHpLost != 0) hp.AddChild(Text($"−{stats.MaxHpLost}", 23, Loss));
            if (stats.MaxHpGained != 0) hp.AddChild(Text($"+{stats.MaxHpGained}", 23, Gain));
        }
        body.AddChild(hp);
        var gold = Changes("gold", spent, stats.GoldGained, "Gold lost / gained", true);
        gold.Name = "GoldChange";
        body.AddChild(gold);
        var end = Row(14);
        end.Name = "RoomTotals";
        end.AddChild(RoomMetric("heart", $"{stats.CurrentHp}/{stats.MaxHp}", "Resulting HP", Muted));
        end.AddChild(RoomMetric("gold", stats.CurrentGold.ToString(), "Resulting gold", Gold));
        body.AddChild(end);
    }

    private static bool IsStock(JsonObject offer) =>
        (string?)offer["kind"] is "shop_removal" or "fake_merchant" ||
        (string?)offer["kind"] == "shop" && offer["items"]!.AsArray().Any(i => i?["slot"] != null);

    private static void RoomActions(VBoxContainer body, MapPointHistoryEntry point, PlayerMapPointHistoryEntry stats, JsonObject[] offers, Player player)
    {
        // Offers own the candidate list. Native history also has acquisitions and changes that were never offers.
        var taken = offers.SelectMany(o => o["items"]!.AsArray().Select((item, i) => (item, action: LastAction(o, i))))
            .Where(p => (string?)p.item?["type"] != "removal" && (string?)p.action?["result"] is "success" or "bought" or "combat_reward")
            .Select(p => (string?)(p.item?["value"] is JsonObject v ? (v["relic"] ?? v)["id"] : null)).ToList();
        foreach (var card in stats.CardsGained)
            if (!taken.Remove(card.Id?.ToString())) body.AddChild(Marked(MiniCard(card, player, 82), "success", "Added to deck"));
        var actions = new HFlowContainer();
        body.AddChild(actions);
        void Symbol(string text, Color color) => actions.AddChild(Text(text, 20, color));
        void Relic(ModelId id, string outcome)
        {
            var relic = SaveUtil.RelicOrDeprecated(id);
            actions.AddChild(Marked(RoomIcon(relic.Icon, relic.Title.GetFormattedText(), 38), outcome, outcome));
        }
        foreach (var choice in stats.RelicChoices.Where(c => c.wasPicked))
            if (!taken.Remove(choice.choice.ToString())) Relic(choice.choice, "success");
        foreach (var choice in stats.PotionChoices.Where(c => c.wasPicked))
            if (!taken.Remove(choice.choice.ToString()))
            {
                var potion = SaveUtil.PotionOrDeprecated(choice.choice);
                actions.AddChild(Marked(RoomIcon(potion.Image, potion.Title.GetFormattedText(), 36), "success", "Obtained"));
            }
        foreach (var (ids, discard) in new[] { (stats.PotionUsed, false), (stats.PotionDiscarded, true) })
            foreach (var id in ids)
            {
                var change = Row(0);
                var potion = SaveUtil.PotionOrDeprecated(id);
                change.AddChild(discard ? TrashIcon() : Text("−", 24, Loss));
                change.AddChild(RoomIcon(potion.Image, potion.Title.GetFormattedText(), 36));
                actions.AddChild(change);
            }
        foreach (var id in stats.RelicsRemoved) { Symbol("−", Loss); Relic(id, "removed"); }
        foreach (var id in stats.UpgradedCards) Symbol("↑ " + SaveUtil.CardOrDeprecated(id).Title, Gain);
        foreach (var id in stats.DowngradedCards) Symbol("↓ " + SaveUtil.CardOrDeprecated(id).Title, Loss);
        foreach (var card in stats.CardsRemoved)
            if (!offers.Any(o => (string?)o["kind"] == "shop_removal" && o["actions"]!.AsArray().Count > 0 && (string?)o["items"]![0]!["value"]?["id"] == card.Id?.ToString()))
                Symbol("− " + CardModel.FromSerializable(card).Title, Loss);
        foreach (var card in stats.CardsTransformed)
            Symbol($"{CardModel.FromSerializable(card.OriginalCard).Title} → {CardModel.FromSerializable(card.FinalCard).Title}", Muted);
        foreach (var card in stats.CardsEnchanted) Symbol($"{CardModel.FromSerializable(card.Card).Title} · {SaveUtil.EnchantmentOrDeprecated(card.Enchantment).Title.GetFormattedText()}", Blue);
        foreach (var quest in stats.CompletedQuests) Symbol("✓ " + SaveUtil.CardOrDeprecated(quest).Title, Gain);
        foreach (var rest in stats.RestSiteChoices)
            Symbol(new LocString("rest_site_ui", $"OPTION_{rest}.name").GetFormattedText(), Muted);
        if (stats.IsAffectedByFurCoat) Relic(ModelDb.GetId<MegaCrit.Sts2.Core.Models.Relics.FurCoat>(), "success");
        if (point.MapPointType != MapPointType.Ancient && point.FirstRoomOfType(RoomType.Event)?.ModelId is { } eventId)
            foreach (var choice in stats.EventChoices)
            {
                SaveUtil.EventOrDeprecated(eventId).DynamicVars.AddTo(choice.Title);
                if (choice.Variables != null)
                    foreach (var (key, value) in choice.Variables) choice.Title.AddObj(key, value);
                Symbol(choice.Title.GetFormattedText(), Muted);
            }
        actions.Visible = actions.GetChildCount() > 0;
    }

    private static JsonObject? LastAction(JsonObject offer, int index) => offer["actions"]!.AsArray().OfType<JsonObject>()
        .Where(a => a["items"]!.AsArray().Any(i => (int)i! == index)).MaxBy(a => (int)a["order"]!);

    private static Control Marked(Control content, string outcome, string hint)
    {
        var frame = new PanelContainer { TooltipText = hint, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        frame.SetMeta("outcome", outcome);
        frame.MouseFilter = Control.MouseFilterEnum.Pass;
        var stroke = outcome switch
        {
            "bought" or "success" or "combat_reward" => Gain,
            "failed" => Loss,
            "rerolled" => Blue,
            _ => Colors.Transparent
        };
        var style = ItemStyle(stroke);
        style.SetBorderWidthAll(3);
        style.ContentMarginTop = style.ContentMarginBottom = 4;
        style.ContentMarginLeft = style.ContentMarginRight = 4;
        frame.AddThemeStyleboxOverride("panel", style);
        frame.AddChild(content);
        return frame;
    }

    private static Control MiniCard(SerializableCard saved, Player player, int width)
    {
        var model = CardModel.FromSerializable(saved);
        model.Owner = player;
        var face = GD.Load<PackedScene>("res://scenes/cards/card.tscn").Instantiate<NCard>();
        face.Model = model;
        var size = NCard.defaultSize * (width / NCard.defaultSize.X);
        var holder = new Control { CustomMinimumSize = size, MouseFilter = Control.MouseFilterEnum.Ignore };
        face.Scale = Vector2.One * (width / NCard.defaultSize.X);
        face.Position = size / 2;
        face.Modulate = ImageTint;
        face.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled;
        face.Ready += () => face.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
        holder.AddChild(face);
        return holder;
    }

    private static Control OfferItem(JsonObject offer, int index, Player player, int cardWidth, bool price = false)
    {
        var item = offer["items"]![index]!;
        var value = item["value"];
        var type = (string)item["type"]!;
        var action = LastAction(offer, index);
        var outcome = (string?)action?["result"] ?? ((string?)offer["state"] == "closed" ? "skipped" : (string)offer["state"]!);
        Control visual;
        string title;
        if (type == "card" || type == "removal" && value != null)
        {
            var card = value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
            title = CardModel.FromSerializable(card).Title;
            visual = MiniCard(card, player, cardWidth);
        }
        else if (type == "relic" || type == "option" && value?["relic"] != null)
        {
            var relic = RelicModel.FromSerializable((type == "option" ? value!["relic"] : value).Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!);
            title = relic.Title.GetFormattedText();
            visual = RoomIcon(relic.Icon, title, 46);
        }
        else if (type == "potion")
        {
            var potion = SaveUtil.PotionOrDeprecated(ModelId.Deserialize((string)value!["id"]!));
            title = potion.Title.GetFormattedText();
            visual = RoomIcon(potion.Image, title, 42);
        }
        else
        {
            title = type switch { "option" => ((string)value!["option_id"]!).Split('.').Last().Replace('_', ' '), "gold" => value!.ToString(), _ => "Removal" };
            visual = type == "removal" ? TrashIcon() : Text(title, 18, Muted);
        }
        var marked = Marked(visual, outcome, $"{title} · {outcome}");
        if (!price || item["initial_price"] == null) return marked;
        var column = Column(0);
        column.AddChild(marked);
        var cost = Text((action?["paid"] ?? item["initial_price"])!.ToString(), 17, Gold);
        cost.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(cost);
        return column;
    }

    private static TextureRect TrashIcon() => RoomIcon(SvgIcon("<path d='M7 9h18M12 9V6h8v3M9 10l1 16h12l1-16M14 13v9m4-9v9'/>"), "Discard / remove", 28);

    private static void DrawOffer(VBoxContainer body, JsonObject offer, Player player)
    {
        var items = offer["items"]!.AsArray();
        if (items.Count == 0 || items.All(i => (string?)i?["type"] == "gold") && offer["actions"]!.AsArray().Count > 0) return;
        var groups = offer["bundles"] is JsonArray bundles
            ? bundles.Select(b => b!.AsArray().Select(i => (int)i!).ToArray())
            : [Enumerable.Range(0, items.Count).ToArray()];
        foreach (var group in groups)
        {
            var grid = new GridContainer { Columns = Math.Min(4, Math.Max(1, group.Length)) };
            grid.SetMeta("offer_items", true);
            foreach (var i in group) grid.AddChild(OfferItem(offer, i, player, 103));
            body.AddChild(grid);
        }
        if (!items.Any(i => (string?)i?["type"] == "card")) return;
        var actions = offer["actions"]!.AsArray().OfType<JsonObject>().OrderBy(a => (int)a["order"]!).ToArray();
        var alternative = (string?)actions.LastOrDefault()?["alternative"];
        var state = (string?)offer["state"];
        Control? mark = state == "rerolled" ? RoomIcon(SvgIcon("<path d='M24 14a9 9 0 1 0-1 9m1-16v8h-8'/>"), "Rerolled", 28) : alternative?.ToUpperInvariant() switch
        {
            "SACRIFICE" => RoomIcon(ModelDb.Relic<MegaCrit.Sts2.Core.Models.Relics.PaelsWing>().Icon, "Sacrificed to Pael’s Wing", 32),
            "SKIP" => SkipMark(),
            not null => Text(alternative, 17, Muted),
            _ when state == "unresolved" => Text("Unresolved", 17, Muted),
            _ when !actions.Any(a => (string?)a["result"] is "success" or "bought" or "combat_reward") => SkipMark(),
            _ => null
        };
        if (mark != null)
        {
            mark.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            body.AddChild(mark);
        }
    }

    private static TextureRect SkipMark() => RoomIcon(SvgIcon("<path d='M5 16h16m-7-7 7 7-7 7M26 7v18'/>"), "Skipped", 28);

    private static void Shop(VBoxContainer body, JsonObject[] offers, Player player)
    {
        var stock = offers.Where(IsStock).ToArray();
        var lower = Row(8);
        var accessories = Column(2);
        var top = Row(3); var colorless = Row(3); var relics = Row(2); var potions = Row(2);
        var removal = Column(0); var courier = Row(3);
        foreach (var offer in stock)
        {
            var items = offer["items"]!.AsArray();
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i]!;
                var row = offer["parent"]?["item"] != null ? (Container)courier : (string?)item["type"] switch
                {
                    "card" => (int?)item["slot"] < 5 ? top : colorless,
                    "relic" => relics, "potion" => potions, _ => removal
                };
                row.AddChild(OfferItem(offer, i, player, 92, true));
            }
        }
        if (top.GetChildCount() > 0) body.AddChild(top); else top.Free();
        lower.AddChild(colorless);
        accessories.AddChild(relics);
        accessories.AddChild(potions);
        lower.AddChild(accessories);
        lower.AddChild(removal);
        body.AddChild(lower);
        if (courier.GetChildCount() == 0) { courier.Free(); return; }
        var strip = new ScrollContainer { Name = "CourierStock", VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto, CustomMinimumSize = new(490, 170) };
        strip.AddChild(courier);
        body.AddChild(strip);
    }
}
