using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using Seedline;

public static partial class Probe
{
    // English BOOTSCOMPASS197 pair on the final inventory, older run on the left.
    private static async Task CheckMillisecondReplay(Control screen, JsonObject[] records)
    {
        Check(records.All(r => (int)r["ascension"]! == 10 && (string)r["seed"]! == "BOOTSCOMPASS197" &&
            r["seedline_comparison"]!["elapsed_ms"] != null && r["seedline_comparison"]!["run_time_ds"] == null &&
            r["seedline_comparison"]!["floor_times_ms"]!.AsArray().Count == r["map_point_history"]!.AsArray().Sum(a => a!.AsArray().Count)),
            "both new A10 histories have native millisecond timing for every floor");
        await Screenshot("overview");
        await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == "SharedMap_0_0"), "neow-potion-slots");
        var neow = Descendants(Tree.Root).OfType<PanelContainer>().Where(c => c.IsVisibleInTree() && c.Name.ToString().StartsWith("RoomPanel")).ToArray();
        Check(neow.Length == 2 && neow.All(p => Descendants(p).OfType<NPotionHolder>().Count() == 2),
            "Neow shows the two unchanged empty slots once in each run");
        var room = Descendants(screen).OfType<Control>().Single(c => c.Name == "SharedMap_1_0");
        await Hover(room, "act-two-ancient");
        var ordered = records.OrderBy(r => (long)r["start_time"]!).ToArray();
        async Task<PanelContainer> RightActThree(int index, string shot)
        {
            var id = VisitTargetName(ordered[0], ordered[1], 1, 2, index);
            await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == id), shot);
            return Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel1" && c.IsVisibleInTree());
        }
        var mapNodes = Descendants(screen).ToArray();
        await RightActThree(7, "third-chest");
        CheckMapHighlights(mapNodes, "Map1_2_7", "67c7d8", ("Map0_1_10", "dfb35c"));
        await RightActThree(13, "smith-pyre");
        CheckMapHighlights(mapNodes, "Map0_2_13", "ffffff", ("Map0_2_9", "dfb35c"));
        Check(mapNodes.OfType<ComparisonCardRow>().Where(c => c.Name.ToString().StartsWith("Card1_") && c.Name.ToString().EndsWith("_PYRE"))
            .Any(c => ((StyleBoxFlat)c.GetParent<PanelContainer>().GetThemeStylebox("panel")).BorderWidthLeft > 0),
            "hovering Smith highlights Pyre in the deck");
        CheckRecoveredStampede(ordered[0], ordered[1]);
        var trader = await RightActThree(11, "relic-trader");
        await CheckInventoryLosses(screen, ordered, mapNodes, trader);

        int finalIndex = ordered[1]["map_point_history"]![2]!.AsArray().Count - 1;
        var firstBoss = await RightActThree(finalIndex - 1, "first-boss-timers");
        string[] TimerHints(Control panel) => Descendants(panel).OfType<TextureRect>().Select(t => t.AccessibilityName)
            .Where(h => h is "Combat duration" or "Time from victory to leaving the floor").ToArray();
        Check(TimerHints(firstBoss).SequenceEqual(new[] { "Combat duration", "Time from victory to leaving the floor" }),
            "the first A10 boss keeps its post-victory timer");
        var lastBoss = await RightActThree(finalIndex, "final-boss-potions");
        Check(TimerHints(lastBoss).SequenceEqual(new[] { "Combat duration" }), "the final boss shows only combat duration");
        CheckCompactHp(lastBoss, maxOnly: false);
        var boss = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        Check(!Descendants(boss).OfType<TextureRect>().Any(t => t.AccessibilityName == "Blood Potion") &&
            Descendants(boss).OfType<NPotionHolder>().Any(h => h.Potion?.Model.Title.GetFormattedText() == "Blood Potion"),
            "Aeonglass retains the victory belt without listing the later Architect potion use");
    }

    private static void CheckRecoveredStampede(JsonObject left, JsonObject right)
    {
        var hopperRecords = right["seedline_comparison"]!.AsObject();
        var linked = new RewardCorrespondence(left["seedline_comparison"]!.AsObject(), hopperRecords);
        var hopperKeys = RunComparisonData.HoverMatches(right, hopperRecords, linked)[(1, 1)].ToArray();
        var hopperOffers = hopperRecords["offers"]!.AsArray().OfType<JsonObject>()
            .Where(o => o["at"] is JsonArray at && (int)at[0]! == 1 && (int)at[1]! == 1).ToArray();
        Check(!hopperKeys.Contains((string)hopperOffers.Single(RunComparisonOffer.IsReturnedCard)["address"]!) &&
            hopperKeys.Contains((string)hopperOffers.Single(o => (string?)o["source"] == "CardReward.OnSelect")["address"]!),
            "Hopper matches the ordinary card offer, not the recovered Stampede's original offer");
        var inventory = RunComparisonInventory.Final(right, null).Left;
        var stampedes = inventory.Traces.Where((_, i) => (string?)inventory.Cards[i].Value["id"] == "CARD.STAMPEDE").ToArray();
        Check(stampedes.Length == 2 && stampedes.Any(c => c.AcquisitionFloor == 14 && c.UpgradeFloors.SequenceEqual(new[] { 16 })) &&
            stampedes.Any(c => c.AcquisitionFloor == 46 && c.UpgradeFloors.Length == 0),
            "returned Stampede keeps its original acquisition and Smith floors, separate from the later shop copy");
    }

    // The right run's Relic Trader panel is open over the final inventory.
    private static async Task CheckInventoryLosses(Control screen, JsonObject[] ordered, Node[] mapNodes, PanelContainer trader)
    {
        var exchanges = Descendants(trader).OfType<HBoxContainer>().Where(c => c.Name.ToString().StartsWith("RelicExchange")).ToArray();
        Check(exchanges.Length == 3 && exchanges.Select(r => r.GetChild<Label>(0).Text).SequenceEqual(new[] { "✓", "×", "×" }) &&
            exchanges.Select(r => r.GetChild<PanelContainer>(1).GetChild<TextureRect>(0).AccessibilityName).SequenceEqual(new[] { "Bowler Hat", "Festive Popper", "Meat on the Bone" }) &&
            exchanges.Select(r => r.GetChild<PanelContainer>(3).GetChild<TextureRect>(0).AccessibilityName).SequenceEqual(new[] { "Stone Calendar", "Lantern", "Game Piece" }) &&
            exchanges.All(r => r.GetChild<Label>(2).Text == "→") && !Descendants(trader).OfType<Label>().Any(l => l.Text is "Take the Top One" or "−"),
            "Relic Trader shows the three original exchanges in order without duplicating the selection or payment");
        Check(exchanges.Select(r => ((StyleBoxFlat)r.GetChild<PanelContainer>(3).GetThemeStylebox("panel")).BorderColor)
            .SequenceEqual(new[] { new Color("99df9e"), Colors.Transparent, Colors.Transparent }) &&
            !Descendants(trader).Any(c => c.Name == "SkippedReward"), "only the acquired outcome has a green outline, with no skip crosses on relics");
        var costs = exchanges.Select(r => r.GetChild<PanelContainer>(1)).ToArray();
        Check(costs.Select(c => ((StyleBoxFlat)c.GetThemeStylebox("panel")).BorderColor)
            .SequenceEqual(new[] { new Color("626d7a"), Colors.Transparent, Colors.Transparent }) &&
            costs.Select(c => Descendants(c).Any(n => n.Name == "TrashMark")).SequenceEqual(new[] { true, false, false }),
            "only the relic paid to Relic Trader has the discard frame and trash mark");
        CheckTrashCorner(costs[0]);
        Check(Descendants(trader).OfType<Control>().All(c => c.TooltipText == ""), "room controls expose no text tooltips");
        var hat = mapNodes.OfType<ComparisonRelicSlot>().Single(c => c.Name == "Relic1_BOWLER_HAT");
        Check(Mathf.IsEqualApprox(hat.Modulate.A, .45f) && ((StyleBoxFlat)hat.GetParent<PanelContainer>().GetThemeStylebox("panel")).BorderWidthLeft > 0,
            "the traded Bowler Hat is 45% opaque and highlighted by its loss floor");
        Move(costs[0].GetGlobalRect().GetCenter());
        await Screenshot("trader-payment", .3);
        CheckRelicHighlight(screen, "Relic1_BOWLER_HAT");
        Move(exchanges[0].GetChild<Control>(3).GetGlobalRect().GetCenter());
        await Screenshot("trader-replacement", .3);
        CheckRelicHighlight(screen, "Relic1_STONE_CALENDAR");
        await Hover(hat, "lost-relic-hover");
        bool RightFloorLit(int act, int index)
        {
            var col = RunComparisonData.RouteColumns(ordered[0], ordered[1], act).Single(c => c.B == index);
            var name = col.Shared ? $"Map0_{act}_{col.A}" : $"Map1_{act}_{index}";
            return mapNodes.OfType<NMapPointHistoryEntry>().Single(n => n.Name == name).GetNode<TextureRect>("%Outline").Modulate.R > .9f;
        }
        Check(RightFloorLit(0, 10) && RightFloorLit(2, 11), "hovering the lost Bowler Hat traces its acquisition and trade");
        var strike = mapNodes.OfType<ComparisonCardRow>().Single(c => c.Name.ToString().StartsWith("Card1_") && c.CardId.Entry == "STRIKE_IRONCLAD");
        var strikeTitle = strike.Title;
        var ordinary = mapNodes.OfType<ComparisonCardRow>().First(c => c.CardId.Entry == "DEFEND_IRONCLAD").Title;
        Check(strikeTitle.GetThemeFontSize("font_size") == ordinary.GetThemeFontSize("font_size") &&
            strikeTitle.GetNode<Label>("LostCount").GetThemeFontSize("font_size") == ordinary.GetThemeFontSize("font_size"),
            $"the surviving stack ({strikeTitle.GetThemeFontSize("font_size")}) and gray loss count ({strikeTitle.GetNode<Label>("LostCount").GetThemeFontSize("font_size")}) both use the normal deck text size ({ordinary.GetThemeFontSize("font_size")})");
        Check(strikeTitle.Text == "2x Strike" && strikeTitle.Size.X >= strikeTitle.GetThemeFont("font").GetStringSize(strikeTitle.Text,
            fontSize: strikeTitle.GetThemeFontSize("font_size")).X, "the surviving count and full Strike title fit before the loss count");
        Check(Descendants(strike).OfType<Label>().Any(l => l.Text == "(-3)" && l.GetThemeColor("font_color") == new Color("78828d")),
            "three removed Strikes share their surviving stack with a gray loss count");
        await Hover(strike, "removed-card-hover");
        Check(RightFloorLit(0, 0) && RightFloorLit(1, 2) && RightFloorLit(1, 3) && RightFloorLit(2, 4),
            "hovering the Strike stack traces acquisition and all three removals");
    }
}
