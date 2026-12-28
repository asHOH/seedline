using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private sealed partial class DecisionProbe
    {
        private static string Headbutt => SaveUtil.CardOrDeprecated(new("CARD", "HEADBUTT")).Title;
        private static string Eye => SaveUtil.CardOrDeprecated(new("CARD", "EVIL_EYE")).Title;
        private Control CardRow() => Rows().Single(row => Values(row).Contains(Headbutt) && Values(row).Contains(Eye));
        private static NCard Preview() => Descendants(Tips().Single()).OfType<NCard>().Single();
        private static TextureRect[] FloorIcons(Control row) => Descendants(row).OfType<TextureRect>().Where(RoomIcon).ToArray();
        private readonly Lazy<SavedRun[]> recordings = new(() => LocalHistories().Take(2).ToArray());

        private async Task InspectFloor(Control row, int side, int floor, Control? trigger = null)
        {
            trigger ??= Descendants(row).OfType<Label>().Single(l =>
                l.Name == (side == 0 ? "DecisionFloorLeft" : "DecisionFloorRight") && l.Text == floor.ToString());
            Move(trigger.GetGlobalRect().GetCenter());
            await Delay(.35);
            var box = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
            var bands = row.FindChild("DropShift", true, false) as VBoxContainer;
            var backgrounds = bands != null ? row.GetChildren().OfType<Control>().Where(c => c.Name.ToString().StartsWith("DropBand")) : [row];
            var strip = bands != null ? bands.GetChildren().OfType<Control>().Single(c => c.IsAncestorOf(trigger)) : row;
            var visible = strip.GetGlobalRect();
            var panel = box.GetGlobalRect();
            Check(box.GetChildCount() == 1 && RoomFloorLabel(box.GetNode($"RoomPanel{side}")).Text == floor.ToString() &&
                screen.GetGlobalRect().Encloses(panel) && (panel.End.Y <= Math.Max(visible.Position.Y, list.GlobalPosition.Y) ||
                    panel.Position.Y >= Math.Min(visible.End.Y, list.GetGlobalRect().End.Y)) &&
                backgrounds.Count(c => c.SelfModulate == new Color(2, 2, 2)) == 1 && !Tips().Any(),
                $"{trigger.Name} inspects run {side} floor {floor} on screen and clear of both sides of the visible row");
        }

        private async Task CheckCardRoutes(Control card, PanelContainer[] rows)
        {
            Hover("MapHover0_0_6");
            await Delay(.1);
            var highlighted = rows.Where(r => r.SelfModulate != Colors.White).ToArray();
            Check(highlighted.Contains(card) && highlighted.All(r => Values(r)[0] == "7"),
                "a separate node highlights only the hovered run and floor");
            await Screenshot("decisions-map-hover");
            var previewBox = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
            Check(!previewBox.GetGlobalRect().Intersects(At("MapHover1_0_4").GetGlobalRect()),
                "the preview leaves the other highlighted visit reachable");
            await CheckRoutePreview("MapHover1_0_4", "decisions-lower-visit", "5");
            Check(card.SelfModulate != Colors.White, "either visit highlights a choice paired across floors");
            if (fixture == "decisions")
            {
                Hover("MapHover1_0_5");
                await Delay(.4);
                Check(RoomFloorLabel(NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel1")).Text == "6",
                    "the next floor opens directly without dismissing the lower visit");
            }
            await DismissRoom("elite visit");
            Hover("MapHover0_0_11");
            await Delay(.1);
            var eliteRows = PageRows("Cards").Where(r => Values(r)[0] == "12").ToArray();
            Check(eliteRows.Length > 0 && rows.Where(r => r.SelfModulate != Colors.White).SequenceEqual(eliteRows) &&
                Tab("Potions").SelfModulate != Colors.White && Tab("Rooms").SelfModulate != Colors.White &&
                Tab("Cards").ButtonPressed && list.ScrollVertical == 0,
                "the floor 12 elite lights its card rows and both related tabs without navigating");
            if (fixture == "decisions")
            {
                await DismissRoom("shared boss");
                await CheckRoutePreview("SharedMap_0_16", "decisions-boss-visit", "17", "17");
                var rooms = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
                var firstRoom = rooms.GetChild<Control>(0);
                var collapsed = firstRoom.GetGlobalRect();
                bool BothFit() => screen.GetGlobalRect().Encloses(rooms.GetGlobalRect()) &&
                    rooms.GetChildren().All(RoomFitsWithoutScrolling);
                Check(BothFit(), "both boss rewards are fully visible without a scrollbar");
                var disclosure = (Button)firstRoom.FindChild("HpHistoryToggle", true, false)!;
                Click(disclosure.GetGlobalRect().GetCenter());
                await Screenshot("decisions-boss-hp");
                Check(firstRoom.Size.Y > collapsed.Size.Y && Mathf.IsEqualApprox(rooms.GlobalPosition.Y, RoomDetailsBox.ViewportMargin) &&
                    BothFit(), "expanding the boss HP history grows the preview down from the top and keeps both rewards visible");
                Click(disclosure.GetGlobalRect().GetCenter());
                await Delay(.3);
                Check(firstRoom.GetGlobalRect() == collapsed && BothFit(),
                    "collapsing the HP history restores the original reward panel");
            }
            await DismissRoom("card options");
            await Delay(.1);
            Check(rows.All(r => r.SelfModulate == Colors.White) && pages.All(p => Tab(p).SelfModulate == Colors.White), "leaving the route clears row and tab highlights");
        }

        private async Task CheckCards(HashSet<ModelId> discovered)
        {
            var rows = Rows();
            var card = CardRow();
            await CheckCardRoutes(card, rows);
            var stampede = SaveUtil.CardOrDeprecated(new("CARD", "STAMPEDE")).Title;
            var impervious = SaveUtil.CardOrDeprecated(new("CARD", "IMPERVIOUS")).Title;
            Check(Values(card) is ["7", "5", _, _, _, _] && Is(card, "Choice") && Values(card).Contains(stampede) &&
                Framed(card, Eye, LeftPick) && Framed(card, Headbutt, RightPick) && Framed(card, stampede, null),
                "one shared offer outlines both picks and dims the unpicked card on floors 7 and 5");
            var menus = PageRows("Cards");
            var skip = NoticeText.Comparison("Skip");
            Check(menus.All(r => r.FindChild("CardOption", true, false) != null && Values(r).Count(v => v == skip) == 1),
                "every card offer shows Skip once, even without a skip");
            Check(menus.All(r =>
            {
                var label = Descendants(r).OfType<Label>().Single(l => l.Text == skip);
                var color = label.GetThemeColor("font_color");
                Color? outline = color == new Color("92a1b3") ? null : color == Colors.White ? SharedPickOutline : color;
                return label.GetParent() is PanelContainer frame && Outlined(frame, outline) &&
                    label.HorizontalAlignment == HorizontalAlignment.Left && Mark(r)!.GlobalPosition.X - frame.GetGlobalRect().End.X >= 50 &&
                    Math.Abs(frame.GetGlobalRect().GetCenter().Y - r.GetGlobalRect().GetCenter().Y) <= 1;
            }), "selected skips have a rounded run or silver outline, centered with a gap before the symbol");
            Check(Tinted(card, skip, new Color("92a1b3")), "Skip stays quiet when both runs picked a card");
            Check(rows.Any(r => Values(r) is ["15", "13", ..] && Is(r, "Match") && Framed(r, impervious, SharedPickOutline)),
                "the same reordered choice has a silver outline and a check");
            Check(rows.Any(r => Values(r) is ["12", "7", ..] && Tinted(r, skip, LeftPick)) &&
                rows.Any(r => Values(r) is ["23", "19", ..] && Is(r, "Match") && Tinted(r, skip, Colors.White)),
                "a one-sided skip uses the run color and a shared skip has a white label and a check");
            var sources = FloorIcons(card);
            var labels = Descendants(card).OfType<Label>().Where(l => l.Name == "CardOption").ToArray();
            var deckFont = Descendants(At("InventoryBody")).OfType<ComparisonCardRow>().First().Title.GetThemeFont("font");
            Check(labels.Length == 3 && labels.All(l => l.GetThemeFont("font") == deckFont && l.GetThemeColor("font_color") == new Color("fff6e2") &&
                l.GetLineCount() == 1 && l.GetParent().GetParent() is Control frame &&
                frame.GetGlobalRect().End.X - l.GetGlobalRect().End.X is >= 4 and <= 10 &&
                l.GetParent().GetNode<TextureRect>("DecisionCardIcon") is { } icon &&
                icon.GetChild(0) is ComparisonCardFace && icon.Modulate == Colors.White &&
                icon.GetGlobalRect().End.X < l.GlobalPosition.X &&
                Math.Abs(icon.GetGlobalRect().GetCenter().Y - l.GetGlobalRect().GetCenter().Y) <= 1),
                "all three card names have a centered deck icon and the inventory font and color");
            Check(sources.Length == 2 && sources.All(t => t.Texture == At("Map0_0_6").GetNode<TextureRect>("%Icon").Texture &&
                t.AccessibilityName == NoticeText.Comparison("Monster")), "both card picks show the recorded normal fight");
            var resolved = menus.Single(r => Values(r) is ["5", "3", ..]);
            var resolvedFight = At("Map0_0_4").GetNode<TextureRect>("%Icon").Texture;
            Check(resolvedFight != sources[0].Texture &&
                FloorIcons(resolved).Select(t => t.Texture).SequenceEqual([resolvedFight, sources[0].Texture]),
                "floor 5 keeps the route's question-mark fight beside the ordinary floor 3 fight");
            var pact = SaveUtil.CardOrDeprecated(new("CARD", "BURNING_PACT")).Title;
            var changed = menus.Single(r => Values(r).Contains(pact));
            if (fixture == "decisions-branch")
            {
                Hover("SharedMap_1_1");
                await Delay(.1);
                var sharedVisit = menus.Where(r => r.SelfModulate != Colors.White).ToArray();
                Check(sharedVisit.Contains(changed) && sharedVisit.Any(r => Values(r) is ["23", "19", ..]) &&
                    sharedVisit.All(r => Values(r).Take(2).Contains("19")),
                    "a shared visit lights up distinct card offers paired to other floors on either side");
                Move(new(20, 20));
                await Delay(.1);
            }
            var wind = SaveUtil.CardOrDeprecated(new("CARD", "SECOND_WIND")).Title;
            var thunder = SaveUtil.CardOrDeprecated(new("CARD", "THUNDERCLAP")).Title;
            Rect2 Bounds(string text) => Descendants(changed).OfType<Label>().Single(l => l.Text == text).GetGlobalRect();
            Vector2 Center(string text) => Bounds(text).GetCenter();
            var middle = changed.GetGlobalRect().GetCenter().Y;
            Check(Is(changed, "Offer") && menus.Count(r => Is(r, "Offer")) == 2 &&
                new[] { wind, thunder, skip }.All(text => Math.Abs(Center(text).Y - middle) <= 1) &&
                Center(pact + "+").Y < middle && Center(pact).Y > middle && Bounds(pact).Position.X == Bounds(pact + "+").Position.X &&
                Framed(changed, pact + "+", LeftPick) && Tinted(changed, skip, RightPick) &&
                Tinted(changed, pact + "+", MegaCrit.Sts2.Core.Helpers.StsColors.green) && Tinted(changed, pact, new Color("fff6e2")),
                $"floors 19 and 11 stack only the changed upgrade and center shared options " +
                $"({middle}, {Center(wind)}, {Center(thunder)}, {Center(skip)}, {Center(pact + "+")}, {Center(pact)})");
            var histories = recordings.Value;
            await CheckWideOffer(card, histories, wind, thunder, pact, skip);
            CheckRemovalAndEventCards(histories);
            Move(Mark(card)!.GetGlobalRect().GetCenter());
            await Delay(.3);
            var cardTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            Check(!cardTip.GetGlobalRect().Intersects(card.GetGlobalRect()) && screen.GetGlobalRect().Encloses(cardTip.GetGlobalRect()),
                "a card symbol opens its tip on screen without covering the offer");
            Move(sources[0].GetGlobalRect().GetCenter());
            await Screenshot("decisions-highlight");
            Check(!Tips().Any(), "leaving the symbol hides the tip without leaving the row");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_6", "dfb35c", ("Map1_0_4", "67c7d8"));
            await InspectFloor(card, 0, 7, sources[0]);
            var fromIcon = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails");
            await InspectFloor(card, 0, 7);
            Check(NGame.Instance.HoverTipsContainer.GetNode("RoomDetails") == fromIcon,
                "moving from the icon to its floor keeps the same room preview");
            await InspectFloor(card, 1, 5);
            await Screenshot("decisions-floor");
            await InspectFloor(changed, 1, 11);
            await Screenshot("decisions-stacked-floor");
            var room = NGame.Instance.HoverTipsContainer.GetNode<Control>("RoomDetails");
            Move(room.GetGlobalRect().GetCenter());
            await Delay(.35);
            Check(NGame.Instance.HoverTipsContainer.GetNodeOrNull<Control>("RoomDetails") == room,
                "the stacked offer's preview stays open when entered");
            await DismissRoom("card hover");
            await CheckOfferTip(changed, "offer-choice", "Offers differ. Choices differ.");
            var secondStack = menus.Single(r => r != changed && Is(r, "Offer"));
            await InspectFloor(secondStack, 1, 14);
            await Screenshot("decisions-second-stack");
            await DismissRoom("stacked offer");
            if (fixture == "decisions")
            {
                // Simulate a wrapped offer taller than the visible list.
                var minimum = secondStack.CustomMinimumSize;
                secondStack.CustomMinimumSize = new(minimum.X, list.Size.Y * 1.5f);
                await Delay(.2);
                var lower = Descendants(secondStack).OfType<Label>().Single(l => l.Text == "14");
                list.ScrollVertical += Mathf.RoundToInt(lower.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
                await Delay(.2);
                await InspectFloor(secondStack, 1, 14);
                await DismissRoom("scrolled offer");
                secondStack.CustomMinimumSize = minimum;
                list.ScrollVertical = 0;
                await Delay(.25);
            }
            Move(Center(pact + "+"));
            await Screenshot("decisions-card");
            var upgraded = Preview();
            var upgradedIcon = Descendants(changed).OfType<Label>().Single(l => l.Text == pact + "+")
                .GetParent().GetNode<Control>("DecisionCardIcon");
            Check(upgraded.Model is { Id.Entry: "BURNING_PACT", CurrentUpgradeLevel: 1 } && upgraded.Modulate.A == 1 &&
                upgradedIcon.Scale.X > 1 && PointerViewport.GuiGetHoveredControl()?.MouseDefaultCursorShape == Control.CursorShape.Help &&
                !upgraded.GetParent<Control>().GetGlobalRect().Intersects(changed.GetGlobalRect()),
                "hovering a title magnifies the icon and shows an opaque upgraded card clear of the offer");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_1_1", "dfb35c", ("Map1_0_10", "67c7d8"));
            var previewTop = upgraded.GetParent<Control>().GlobalPosition.Y;
            list.ScrollVertical += 10;
            await Delay(.2);
            Check(Preview() == upgraded && Math.Abs(upgraded.GetParent<Control>().GlobalPosition.Y - (previewTop - 10)) <= 1,
                "small scrolls keep the miniature attached to the hovered card");
            list.ScrollVertical -= 10;
            await Delay(.2);
            Click(Center(pact + "+"));
            await Screenshot("decisions-card-inspect");
            var cardInspector = NGame.Instance!.GetInspectCardScreen();
            CardModel? InspectedCard() => Descendants(cardInspector).OfType<NCard>().First(c => c.IsVisibleInTree()).Model;
            Check(cardInspector.IsVisibleInTree() && InspectedCard() is { Id.Entry: "BURNING_PACT", CurrentUpgradeLevel: 1 },
                "clicking the upgraded name opens that version in the native card inspector");
            cardInspector.GetNode<NButton>("RightArrow").ForceClick();
            Check(InspectedCard() is { Id.Entry: "BURNING_PACT", CurrentUpgradeLevel: 0 },
                "the next card in the decision is the other run's base version");
            cardInspector.Close();
            await Delay(.5);
            // The inspector also renders cards named by the inspected card, even across profiles.
            var dance = SaveUtil.CardOrDeprecated(new("CARD", "BLADE_DANCE")).ToMutable();
            dance.Owner = histories[0].Previews.Owner;
            cardInspector.Open([dance], 0);
            await Delay(.3);
            Check(Preview().Model?.Id.Entry == "SHIV" && discovered.SetEquals(SaveManager.Instance.Progress.DiscoveredCards),
                "the native inspector previews the Shiv from Blade Dance without discovering it");
            cardInspector.Close();
            await Delay(.5);
            Move(Center(pact));
            await Delay(.2);
            Check(Preview().Model is { Id.Entry: "BURNING_PACT", CurrentUpgradeLevel: 0 },
                "the lower version previews the unupgraded card");
            var icon = labels.Single(l => l.Text == Headbutt).GetParent().GetNode<Control>("DecisionCardIcon");
            Move(icon.GetGlobalRect().GetCenter());
            await Delay(.2);
            Check(Preview().Model?.Id.Entry == "HEADBUTT" && icon.Scale.X > 1 && discovered.SetEquals(SaveManager.Instance.Progress.DiscoveredCards),
                "the card icon magnifies and previews its card without changing discoveries");
            var skipLabel = Descendants(changed).OfType<Label>().Single(l => l.Text == skip);
            Move(new(skipLabel.GlobalPosition.X + 10, Center(skip).Y));
            await WaitForIconReset(icon);
            Check(!Tips().Any() &&
                PointerViewport.GuiGetHoveredControl()?.MouseDefaultCursorShape == Control.CursorShape.Arrow,
                "moving to Skip resets the icon and cursor and clears the card preview");
        }

        private async Task CheckWideOffer(Control card, SavedRun[] histories, string wind, string thunder, string pact, string skip)
        {
            // Lasting Candy and a reroll can both be exclusive to the top offer.
            DecisionComparison.CardOption Option(string text, string id) =>
                new(id, id, text, false, [new JsonObject { ["id"] = "CARD." + id }]);
            var common = new[] { Option(wind, "SECOND_WIND"), Option(thunder, "THUNDERCLAP"), Option(pact, "BURNING_PACT") };
            var reroll = NoticeText.Comparison("Reroll");
            var power = SaveUtil.CardOrDeprecated(new("CARD", "DEMON_FORM")).Title;
            common[0].Faces![0]["enchantment"] = new JsonObject { ["id"] = "ENCHANTMENT.NIMBLE", ["amount"] = 1 };
            var wideLine = new DecisionComparison.Line(DecisionComparison.Section.Cards, DecisionComparison.Difference.Offer,
                19, "", 11, "", new(0, Cards: [.. common, Option(power, "DEMON_FORM"), new("alternative/REROLL", "REROLL", reroll, false)]),
                new(0, Cards: [.. common, new("alternative/Skip", "Skip", skip, false)]));
            var wideTargets = new RunComparisonScreen.DecisionTargets(histories[0], histories[1], wideLine) { ReserveRelicAction = true };
            var wide = RunComparisonScreen.DecisionRow(wideLine, 0, [], [], wideTargets);
            wide.Size = new(card.Size.X, 0);
            screen.AddChild(wide);
            await Delay(.2);
            var center = wide.GetGlobalRect().GetCenter().Y;
            float RelativeY(string text) => Descendants(wide).OfType<Label>().Single(l => l.Text == text).GetGlobalRect().GetCenter().Y - center;
            Check(RelativeY(skip) > 0 && Tinted(wide, skip, RightInk),
                "only the lower menu offers Skip");
            Check(common.All(o => Math.Abs(RelativeY(o.Text)) <= 1) && RelativeY(power) < 0 && RelativeY(reroll) < 0,
                $"an extra Power and reroll stay above the centered options beside the gold floor " +
                $"({RelativeY(wind)}, {RelativeY(thunder)}, {RelativeY(pact)}, {RelativeY(power)}, {RelativeY(reroll)})");
            var enchanted = wideTargets.Cells[0];
            var gridName = (Label)enchanted.Owner.FindChild("CardOption", true, false)!;
            var gridBadge = enchanted.Owner.FindChild("DecisionCardIcon", true, false).GetChildren().OfType<TextureRect>().Single();
            enchanted.Magnify(true);
            await Delay(.15);
            Check(gridBadge.GetParent<Control>().Scale.X > 1 && enchanted.Owner.GetGlobalRect().Grow(-2).Encloses(gridBadge.GetGlobalRect()) &&
                gridBadge.GetGlobalRect().End.X + 2 <= gridName.GetGlobalRect().Position.X,
                "a zoomed reward badge clears the card name in a four-card offer with a reroll");
            wide.QueueFree();
            var bundle = new DecisionComparison.CardOption("bundle", "bundle", "", true,
                [common[0].Faces![0], common[1].Faces![0]]);
            var bundled = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Cards, DecisionComparison.Difference.Extra,
                1, "", null, "", new(0, Cards: [bundle, common[2]])), 0, [], []);
            Check(bundled.FindChild("DecisionSkipFrame", true, false) == null, "a mandatory bundle has no Skip");
            Check(Framed(bundled, wind, LeftPick) && Framed(bundled, thunder, LeftPick) && Framed(bundled, pact, null),
                "each card in the selected bundle has the picking run's outline");
            bundled.Free();
        }

        private static void CheckRemovalAndEventCards(SavedRun[] histories)
        {
            var dagger = new JsonObject { ["id"] = "CARD.DINGY_DAGGER", ["current_upgrade_level"] = 3 };
            var removalLabel = NoticeText.Comparison("Removed from deck");
            var daggerReceipt = new DecisionComparison.Detail(0)
            {
                Shop = new([new("removal", 13, dagger, 75, new("bought", 1, 75), false)], [], "Dingy Dagger", false)
            };
            var removal = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Shops, DecisionComparison.Difference.Extra,
                1, "", null, "", daggerReceipt), 0, [], []);
            var removedCard = (Label)removal.FindChild("CardOption", true, false)!;
            Check(removedCard.Text == HistoryCards.Read(dagger).Title &&
                removal.FindChild("TrashMark", true, false) is TextureRect { MouseFilter: Control.MouseFilterEnum.Ignore } trash &&
                trash.AccessibilityName == removalLabel && OpacityWithin(trash, removal) == 1 &&
                removedCard.GetThemeColor("font_color") == new Color("78828d") && OpacityWithin(removedCard, removal) == 1 &&
                removal.FindChild("DecisionCardIcon", true, false) is TextureRect back && OpacityWithin(back, removal) == .45f &&
                Tinted(removal, "75", LeftInk) && Outlined((PanelContainer)removal.FindChild("DecisionCardFrame", true, false)!, LeftPick),
                "only the removed dagger icon fades to 45%, keeping its gray tier name, trash mark, purchase outline and fee");
            removal.Free();
            var sharedReceipt = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Shops, DecisionComparison.Difference.Match,
                3, "", 4, "", daggerReceipt, daggerReceipt), 0, [], []);
            Check(Descendants(sharedReceipt).OfType<Label>().Count(l => l.Name == "CardOption") == 1 &&
                Outlined((PanelContainer)sharedReceipt.FindChild("DecisionCardFrame", true, false)!, SharedPickOutline) &&
                Tinted(sharedReceipt, "75", Colors.White), "a shared removal has one card, a silver outline and one white fee");
            sharedReceipt.Free();
            var defend = new JsonObject { ["id"] = "CARD.DEFEND_IRONCLAD" };
            var bridge = new DecisionComparison.Line(DecisionComparison.Section.Events, DecisionComparison.Difference.Offer,
                22, "Hold on", 22, "Hold on",
                new(0, Menus: [[new("hold", true, [new("Hold on")])]]),
                new(0, Menus: [[new("overcome", false, [new("Overcome"), new("·"), new("Defend", defend)]),
                    new("hold", true, [new("Hold on")])]]));
            var targets = new RunComparisonScreen.DecisionTargets(histories[0], histories[1], bridge);
            var offered = RunComparisonScreen.DecisionRow(bridge, 0, [], [], targets);
            Check(targets.Cells is [var unchosen] && unchosen.Model is CardModel { Id.Entry: "DEFEND_IRONCLAD" } unchosenCard &&
                unchosenCard.Owner == histories[1].Previews.Owner &&
                offered.FindChild("TrashMark", true, false) == null &&
                unchosen.Owner.FindChild("DecisionCardIcon", true, false) is TextureRect offeredIcon &&
                offeredIcon.GetChild(0) is ComparisonCardFace &&
                Choices(offered) is [var held, var declined] && Outlined(held, SharedPickOutline) && Tinted(held, "Hold on", Colors.White) &&
                Outlined(declined, null) &&
                declined.IsAncestorOf(unchosen.Owner) && OpacityWithin(offeredIcon, declined) == .6f,
                "an unchosen event card stays at 60% without an outline or a second fade");
            offered.Free();
            var missing = RunComparisonScreen.DecisionRow(bridge with
            {
                LeftDetail = bridge.LeftDetail with { Subject = "Bridge" },
                Right = "Bridge",
                RightDetail = default,
                Difference = DecisionComparison.Difference.Unknown
            }, 0, [], []);
            Check(Values(missing).Count(t => t == "Bridge") == 1 && Tinted(missing, NoticeText.Comparison("Unknown"), RightInk),
                "a missing event menu shows Unknown for that run without repeating the event title");
            missing.Free();
        }

        private async Task CheckCrossActOffer()
        {
            var menus = PageRows("Cards");
            var crossAct = menus.Single(r => Values(r) is ["35", "27", ..]);
            list.ScrollVertical += Mathf.RoundToInt(crossAct.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
            await Delay(.2);
            await InspectFloor(crossAct, 1, 27);
            await InspectFloor(crossAct, 0, 35);
            await Screenshot("decisions-routes");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_2_1", "dfb35c", ("Map1_1_9", "67c7d8"));
            await DismissRoom("shop preview");
        }

        private async Task CheckClippedCard()
        {
            var card = CardRow();
            list.ScrollVertical = 0;
            await Delay(.2);
            var clipped = (Label)card.FindChild("DecisionFloorLeft", true, false)!;
            list.ScrollVertical = Mathf.RoundToInt(clipped.GetGlobalRect().GetCenter().Y - list.GlobalPosition.Y);
            await Delay(.2);
            var edge = new Vector2(clipped.GetGlobalRect().GetCenter().X, list.GlobalPosition.Y);
            Move(edge + new Vector2(0, 4));
            await Delay(.35);
            Check(NGame.Instance!.HoverTipsContainer!.HasNode("RoomDetails"), "a partially visible floor still opens the room");
            Move(edge - new Vector2(0, 4));
            await Delay(.5);
            await DismissRoom("tab strip");
            list.ScrollVertical = 0;
            await Delay(.2);
        }

        private static void PrepareRelicInspector()
        {
            // The native inspector conceals relics the active profile hasn't seen.
            SaveManager.Instance.Progress.MarkRelicAsSeen(new("RELIC", "LANTERN"));
            SaveManager.Instance.Progress.MarkRelicAsSeen(new("RELIC", "TOUCH_OF_OROBAS"));
        }

        private static (HashSet<ModelId> Potions, HashSet<ModelId> Relics) Discovery() =>
            (SaveManager.Instance.Progress.DiscoveredPotions.ToHashSet(), SaveManager.Instance.Progress.DiscoveredRelics.ToHashSet());

        private static void CheckDiscovery((HashSet<ModelId> Potions, HashSet<ModelId> Relics) seen) =>
            Check(seen.Potions.SetEquals(SaveManager.Instance.Progress.DiscoveredPotions) &&
                seen.Relics.SetEquals(SaveManager.Instance.Progress.DiscoveredRelics), "item previews leave both discovery lists unchanged");

        private PanelContainer[] PotionActions() => PageRows("Potions")
            .Where(r => !Is(r, "Match") && r.FindChild("PotionVerb", true, false) != null).ToArray();

        private async Task CheckPotions(HashSet<ModelId> discovered)
        {
            var histories = recordings.Value;
            list.ScrollVertical = 0;
            await Delay(.2);
            await Screenshot("decisions-potions");
            var potionRows = PageRows("Potions");
            var potionActions = PotionActions();
            var eliteUse = CheckPotionActions(potionActions, fixture, histories);
            var (shifted, bands) = CheckPotionDropLayout(screen, fixture, potionActions);
            var elites = Descendants(eliteUse).OfType<TextureRect>().Where(RoomIcon).ToArray();
            Check(elites.Length == 2 && elites.All(t => t.AccessibilityName == NoticeText.Comparison("Elite") &&
                t.Texture == At("Map0_0_11").GetNode<TextureRect>("%Icon").Texture),
                "both potion uses show the elite fight icon");
            Check(Tinted(eliteUse, "—", new Color("aeb7c4")) && Tinted(eliteUse, "7", RightInk),
                "potion floors use the run colors and leave an empty side quiet");
            if (fixture == "decisions")
            {
                await CheckDropBandReflow(shifted, bands);
                await CheckSharedPickups(potionRows, potionActions, eliteUse);
            }
            Control LitBand() => shifted.GetChildren().OfType<Control>().Single(c => c.SelfModulate != Colors.White);
            Move(Mark(shifted)!.GetGlobalRect().GetCenter());
            await Delay(.3);
            var dropTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            Check(dropTip.GetNode<RichTextLabel>("%Description").GetParsedText() == NoticeText.Comparison("Results differ."),
                "an automatic drop difference does not claim the pickup decisions match");
            var firstChoice = bands.GetChild(0).GetNode<Control>("DropChoiceMark");
            Move(firstChoice.GetGlobalRect().GetCenter());
            await Delay(.4);
            var choiceTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            Check(choiceTip.GetNode<Label>("%Title").Text == NoticeText.Comparison("Choice") &&
                choiceTip.GetNode<RichTextLabel>("%Description").GetParsedText().Contains(NoticeText.Comparison("Decisions differ. Results may match.")),
                "the band symbol explains the pickup choice rather than the timing difference");
            await InspectFloor(shifted, 0, 19);
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_1_1", "dfb35c", ("Map1_0_13", "67c7d8"));
            await InspectFloor(shifted, 0, 21);
            var firstBand = LitBand();
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_1_3", "dfb35c", ("Map1_0_13", "67c7d8"));
            await InspectFloor(shifted, 1, 14);
            Check(LitBand() == firstBand, "both ends light the same drop band");
            var rightSide = bands.GetChild(1).GetChild<Control>(1).GetGlobalRect();
            Move(new(rightSide.Position.X - 26, rightSide.GetCenter().Y + 6));
            await Screenshot("decisions-linked-drops");
            Check(LitBand() != firstBand, "following the bend lights just the second drop band");
            var nextDrop = fixture == "decisions" ? "Map0_1_12" : "Map0_1_11";
            CheckMapHighlights(Descendants(screen).ToArray(), nextDrop, "dfb35c", ("Map0_0_16", "67c7d8"));
            await InspectFloor(shifted, 1, 17);
            CheckMapHighlights(Descendants(screen).ToArray(), nextDrop, "dfb35c", ("Map0_0_16", "67c7d8"));
            await DismissRoom("later potion drop");
            await InspectFloor(eliteUse, 1, 7, elites[1]);
            await DismissRoom("potion use");
            Move(eliteUse.GetGlobalRect().GetCenter() - new Vector2(55, 0));
            await Delay(.4);
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_11", "dfb35c", ("Map1_0_6", "67c7d8"));
            await CheckPotionUsePreview(screen, eliteUse);
            if (fixture == "decisions")
                await CheckPotionReplacement(screen, list, bands, histories[0], discovered);
        }

        private async Task CheckAdjacentItems(Control row, IEnumerable<TextureRect> icons)
        {
            list.ScrollVertical += Mathf.RoundToInt(row.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
            await Delay(.2);
            foreach (var item in icons)
            {
                await HoverItem(item);
                var panel = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
                Check(panel.GetNode<Label>("%Title").Text == item.AccessibilityName,
                    $"hovering a grouped item previews {item.AccessibilityName} individually");
            }
        }

        private async Task CheckGroupedPotions()
        {
            var grouped = PotionActions().Single(r => Values(r) is ["37", ..] && Values(r).Contains("36"));
            await CheckAdjacentItems(grouped, Descendants(grouped).OfType<TextureRect>().Where(i => i.Name == "DecisionPotionIcon").TakeLast(2));
        }

        private void CheckRelicClaims()
        {
            var rows = PageRows("Rooms");
            var anchor = SaveUtil.RelicOrDeprecated(new("RELIC", "ANCHOR")).Title.GetFormattedText();
            var book = SaveUtil.RelicOrDeprecated(new("RELIC", "BOOK_OF_FIVE_RINGS")).Title.GetFormattedText();
            Check(new[] { anchor, book }.All(relic => rows.Any(r => Is(r, "Match") && Values(r) is [_, _, var item] &&
                item == relic && FloorIcons(r).Length == 2 && Choices(r).Length == 0)),
                "matching claims show both visits and one unframed relic with no extra label");
            var unclaimed = NoticeText.Comparison("Unclaimed");
            var prize = new DecisionComparison.Detail(0, Parts: [new(anchor, new JsonObject { ["id"] = "RELIC.ANCHOR" })]);
            var wing = RunComparisonScreen.DecisionName("RELIC.PAELS_WING");
            var automatic = prize with { RelicSource = wing };
            foreach (var onLeft in new[] { true, false })
            {
                var reward = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Relics,
                    DecisionComparison.Difference.Match, 10, "", 12, "", onLeft ? automatic : prize, onLeft ? prize : automatic),
                    0, [], []);
                Check(Values(reward).SequenceEqual(["10", "12", anchor, wing]) &&
                    Tinted(reward, wing, onLeft ? LeftInk : RightInk), "the Wing source follows the shared relic in its run's color");
                reward.Free();
            }
            var unresolved = NoticeText.Comparison("unresolved");
            foreach (var (a, b) in new[] { (unclaimed, null), (null, unclaimed), (unclaimed, unclaimed), (unresolved, unclaimed) })
            {
                var reward = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Relics,
                    a == b ? DecisionComparison.Difference.Match : DecisionComparison.Difference.Choice, 10, "", 12, "",
                    prize with { Status = a }, prize with { Status = b }), 0, [], []);
                var claimLabels = new[] { "10", "12", anchor, a == b ? null : a, b }.OfType<string>();
                Check(Values(reward).SequenceEqual(claimLabels) && Choices(reward).Length == 0 &&
                    (a == null || Tinted(reward, a, a == b ? Colors.White : LeftInk)) &&
                    (b == null || Tinted(reward, b, a == b ? Colors.White : RightInk)),
                    "a shared relic precedes different statuses in run order or a common status once");
                reward.Free();
            }
        }

        private async Task CheckRooms(HashSet<ModelId> seenRelics)
        {
            var rows = Rows();
            var histories = recordings.Value;
            await Screenshot("decisions-rooms");
            var extras = PageRows("Rooms").Where(r => Is(r, "Extra")).ToArray();
            var mantle = SaveUtil.CardOrDeprecated(new("CARD", "CRIMSON_MANTLE")).Title;
            var holes = PageRows("Rooms").Single(r => Values(r) is ["22", "20", ..]);
            Check(Is(holes, "Match") && Values(holes).Count(v => v == mantle) == 1 && Outlined(Choices(holes)[^1], SharedPickOutline),
                "the same enchanted target matches and shares one silver outline despite different acquisition orders");
            var reflections = extras.Single(r => Values(r)[0] == "39" && LevelMarks(r, true).Any());
            var gold = " " + NoticeText.Comparison("Gold");
            Check(!PageRows("Rooms").SelectMany(Values).Any(text => text.EndsWith(gold, StringComparison.Ordinal)),
                "the extra fights and chest do not repeat collected gold in Other rewards");
            var mirrorName = SaveUtil.EventOrDeprecated(new("EVENT", "REFLECTIONS")).Title.GetFormattedText();
            var vice = SaveUtil.RelicOrDeprecated(new("RELIC", "OBSIDIAN_VICE")).Title.GetFormattedText();
            var museum = extras.Single(r => Values(r).Contains(vice));
            Check(Values(museum).Count(v => v == vice) == 1 &&
                Values(museum).Contains(SaveUtil.CardOrDeprecated(new("CARD", "INJURY")).Title),
                "the museum shows the selected relic once with its Injury");
            Check(Descendants(reflections).OfType<Label>().Count(l => l.Name == "DecisionCardName") == 6 &&
                LevelMarks(reflections, false).Any() && Values(reflections).Any(v => v.StartsWith(mirrorName, StringComparison.Ordinal)),
                "Reflections keeps its six card changes with the event choice");
            list.ScrollVertical += Mathf.RoundToInt(reflections.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
            await Screenshot("decisions-extra-rewards");
            await InspectFloor(holes, 1, 20);
            await Screenshot("decisions-enchantment");
            var enchantedRoom = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails/RoomPanel1");
            var enchantment = SaveUtil.EnchantmentOrDeprecated(new("ENCHANTMENT", "PERFECT_FIT")).Title.GetFormattedText();
            Check(Descendants(enchantedRoom).OfType<Label>().Any(l => NeutralItemDot(l) &&
                Values(l.GetParent<Control>()).SequenceEqual([mantle, "·", enchantment])),
                "room details separate the enchanted card and effect with the same neutral dot");
            await DismissRoom("enchantment preview");
            var separators = Descendants(reflections).OfType<Label>().Where(l => l.Text is "·" or "(").ToArray();
            var closing = Descendants(reflections).OfType<Label>().Single(l => l.Text == ")");
            Check(!Values(reflections).Contains("→") && Values(reflections)[^1] == ")" &&
                closing.GetParent() == separators[^1].GetParent() &&
                separators.Length == 6 && separators.All(l =>
            {
                if (l.GetIndex() != 0 || l.GetParent() is not HBoxContainer group || group.GetChildCount() < 2 ||
                    group.GetChild(1).FindChild("DecisionCardName", true, false) == null) return false;
                var item = group.GetChild<Control>(1).GetGlobalRect();
                return Math.Abs(item.GetCenter().Y - l.GetGlobalRect().GetCenter().Y) <= 1;
            }), "a wrapped event separator always shares a line with the result it introduces");
            var moltenFist = SaveUtil.CardOrDeprecated(new("CARD", "MOLTEN_FIST")).Title;
            var fist = Descendants(reflections).OfType<Label>().Single(l => l.Name == "DecisionCardName" && l.Text == moltenFist + "+");
            Move(fist.GetGlobalRect().GetCenter());
            await Screenshot("decisions-reward-card");
            Check(Preview().Model is { Id.Entry: "MOLTEN_FIST", CurrentUpgradeLevel: 1 } &&
                fist.GetThemeColor("font_color") == ComparisonCardRow.TitleColor(1) &&
                fist.GetParent().GetNode<Control>("DecisionCardIcon").Scale.X > 1,
                "a green Reflections upgrade previews the upgraded card and magnifies its icon");
            var aggression = SaveUtil.CardOrDeprecated(new("CARD", "AGGRESSION")).Title;
            var downgraded = Descendants(reflections).OfType<Label>().Single(l => l.Text == aggression);
            Move(downgraded.GetGlobalRect().GetCenter());
            await Delay(.3);
            Check(Preview().Model is { Id.Entry: "AGGRESSION", CurrentUpgradeLevel: 0 } &&
                downgraded.GetThemeColor("font_color") == ComparisonCardRow.TitleColor(0),
                "a Reflections downgrade shows and previews the base card");
            Move(new(20, 20));
            list.ScrollVertical = 0;
            await Delay(.2);
            var ancientHeading = Descendants(list).OfType<Label>().Single(l => l.Text == NoticeText.Comparison("Ancients")).GetParent();
            var eventHeading = Descendants(list).OfType<Label>().Single(l => l.Text == NoticeText.Comparison("Events")).GetParent();
            var ancientRows = PageRows("Rooms").Where(r => r.GetParent() == ancientHeading.GetParent() &&
                r.GetIndex() > ancientHeading.GetIndex() && r.GetIndex() < eventHeading.GetIndex()).ToArray();
            Check(ancientRows.Select(r => Values(r)[0]).SequenceEqual(["1", "18", "34"]) &&
                ancientHeading.GetParent() == eventHeading.GetParent() && !ancientHeading.GetChildren().OfType<TextureRect>().Any(),
                "Ancients has its own section before ordinary events with no generic event icon");
            var ancientIds = new[] { "NEOW", "PAEL", "NONUPEIPE" };
            for (var act = 0; act < ancientIds.Length; act++)
            {
                var ancient = SaveUtil.EventOrDeprecated(new("EVENT", ancientIds[act])).Title.GetFormattedText();
                var mapIcon = At($"Map0_{act}_0").GetNode<TextureRect>("%Icon").Texture;
                var ancientIcons = Descendants(ancientRows[act]).OfType<TextureRect>().Where(RoomIcon).ToArray();
                Check(ancientIcons is [var portrait] && portrait.Texture == mapIcon && portrait.AccessibilityName == ancient &&
                    portrait.GlobalPosition.X > ancientRows[act].FindChild("DecisionFloorRight", true, false).GetParent<Control>().GetGlobalRect().End.X &&
                    Choices(ancientRows[act]).First().GlobalPosition.X - portrait.GetGlobalRect().End.X >= 16,
                    $"both floors share one {ancient} portrait with a gap before the offers");
                if (act == 0)
                {
                    Move(ancientIcons[0].GetGlobalRect().GetCenter());
                    await Delay(.35);
                    var panels = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails");
                    Check(panels.HasNode("RoomPanel0") && panels.HasNode("RoomPanel1"), "the shared portrait inspects both rooms");
                    await InspectFloor(ancientRows[act], 0, 1);
                    await InspectFloor(ancientRows[act], 1, 1);
                    await DismissRoom("shared Ancient");
                }
            }
            var purchase = Descendants(list).OfType<Label>().Single(l =>
                l.Name == "CardOption" && l.Text == RunComparisonScreen.DecisionName("CARD.INFLAME"));
            var shopFrame = purchase.GetParent().GetParent<PanelContainer>();
            var price = shopFrame.GetParent().GetParent().GetNode<Control>("ShopPrice");
            Check(Outlined(shopFrame, RightPick) && Tinted(price, "77", LeftInk) && Tinted(price, "38", RightInk) &&
                price.GlobalPosition.Y >= purchase.GetGlobalRect().End.Y,
                "Inflame shows the unsold price and the buyer's payment after Membership Card");
            var receipt = rows.Single(r => r.IsAncestorOf(purchase));
            var shopFloor = Descendants(receipt).OfType<Label>().Single(l => l.Name == "DecisionFloorRight");
            list.ScrollVertical += Mathf.RoundToInt(shopFloor.GetGlobalRect().GetCenter().Y - screen.Size.Y * .55f);
            await Delay(.2);
            await InspectFloor(receipt, 1, int.Parse(shopFloor.Text));
            await DismissRoom("clipped floor");
            list.ScrollVertical += Mathf.RoundToInt(receipt.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
            await Delay(.2);
            Move(purchase.GetGlobalRect().GetCenter());
            await Delay(.2);
            Check(Preview().Model?.Id.Entry == "INFLAME" &&
                shopFrame.FindChild("DecisionCardIcon", true, false) is TextureRect enlarged && enlarged.Scale.X > 1,
                "the shop card name previews its own card and enlarges the decision icon");
            Move(price.GetGlobalRect().GetCenter());
            await Delay(.2);
            var prices = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0)
                .GetNode<RichTextLabel>("%Description").GetParsedText();
            Check(prices.Contains(NoticeText.Comparison("Offered for {0}", 77)) &&
                prices.Contains(NoticeText.Comparison("Paid {0}", 38)), "native price tips distinguish initial and paid prices");
            var popper = SaveUtil.RelicOrDeprecated(new("RELIC", "FESTIVE_POPPER"));
            var relicIcon = Descendants(list).OfType<TextureRect>()
                .Single(i => i.Name == "DecisionRelicIcon" && i.AccessibilityName == popper.Title.GetFormattedText());
            await CheckItem(relicIcon, "Relic", popper.Icon, "decisions-relic");
            var trade = rows.Single(r => Is(r, "Extra") && Values(r).Contains("31") && Values(r).Contains("→"));
            var traderName = SaveUtil.EventOrDeprecated(new("EVENT", "RELIC_TRADER")).Title.GetFormattedText();
            Check(Values(trade) is ["", "31", var eventName, ..] &&
                eventName == traderName && Tinted(trade, traderName, RightInk),
                "Relic Trader shows the localized event name before the exchange in the visiting run’s color");
            var relics = Descendants(trade).OfType<TextureRect>().Where(i => i.Name == "DecisionRelicIcon").ToArray();
            var exchanges = Choices(trade);
            Check(relics.Length == 6 && exchanges.Length == 3 && Outlined(exchanges[2], RightPick) &&
                exchanges.Take(2).All(f => Outlined(f, null)) && relics[4].Texture != relics[5].Texture,
                "all three exchanges appear in menu order and only the selected pair has a cyan outline");
            await CheckAdjacentItems(trade, relics);
            Click(relics[5].GetGlobalRect().GetCenter());
            await Screenshot("decisions-relic-inspect");
            var relicInspector = NGame.Instance!.GetInspectRelicScreen();
            var inspected = Traverse.Create(relicInspector).Field("_relics").GetValue<IReadOnlyList<RelicModel>>();
            Check(relicInspector.IsVisibleInTree() && relicInspector.Get("_index").AsInt32() == 5 &&
                relicInspector.GetNode<Label>("%RelicName").Text == relics[5].AccessibilityName &&
                inspected.Select(r => r.Icon).SequenceEqual(relics.Select(i => i.Texture)),
                "the selected exchange opens on the received relic with the entire menu in order");
            relicInspector.Close();
            await Delay(.5);
            var orobas = (MegaCrit.Sts2.Core.Models.Relics.TouchOfOrobas)SaveUtil.RelicOrDeprecated(new("RELIC", "TOUCH_OF_OROBAS")).ToMutable();
            orobas.SetupForTests(new("RELIC", "BURNING_BLOOD"), new("RELIC", "BLACK_BLOOD"));
            orobas.Owner = histories[0].Previews.Owner;
            relicInspector.Open([orobas], orobas);
            await Delay(.3);
            Check(Tips().Single().GetNode("textHoverTipContainer").GetChildCount() == 2 &&
                seenRelics.SetEquals(SaveManager.Instance.Progress.DiscoveredRelics),
                "inspecting Touch of Orobas shows both starter relics without discovering them");
            relicInspector.Close();
            await Delay(.5);
        }

        private async Task CheckRestSites()
        {
            CheckRelicClaims();
            var rows = Rows();
            var bottom = list.GetGlobalRect().End.Y;
            var restName = RunComparisonScreen.DecisionName("rest/HEAL");
            var smithName = RunComparisonScreen.DecisionName("rest/SMITH");
            var extra = rows.Single(r => Values(r) is ["6", "", ..] && Values(r).Contains(smithName) && Is(r, "Extra"));
            list.ScrollVertical += Mathf.RoundToInt(extra.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
            await Delay(.2);
            var smith = (Label)extra.FindChild("DecisionCardName", true, false)!;
            Move(smith.GetGlobalRect().GetCenter());
            await Delay(.3);
            Check(Framed(extra, restName, null) && Framed(extra, smithName, LeftPick) &&
                Outlined(Choices(extra)[^1], LeftPick) && Preview().Model is { CurrentUpgradeLevel: 1 } forged && forged.Title == smith.Text &&
                smith.GetThemeColor("font_color") == ComparisonCardRow.TitleColor(1) &&
                Choices(extra)[^1].GlobalPosition.X - Choices(extra)[^2].GetGlobalRect().End.X >= 15,
                "an unpaired Smith dims Rest and separates the upgraded target and its preview from the options");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_5", "dfb35c");
            var shared = rows.Single(r => Values(r) is ["16", "16", _, _, _] && Is(r, "Choice"));
            Hover("SharedMap_0_15");
            await Delay(.1);
            Check(shared.SelfModulate != Colors.White, "a shared map node highlights the paired rest-site decision");
            Move(new(20, 20));
            await Delay(.1);
            Check(Framed(shared, Values(shared)[2], LeftPick) && Framed(shared, Values(shared)[3], RightPick),
                "campfire actions use the run colors");
            list.ScrollVertical = Math.Max(0, list.ScrollVertical + Mathf.CeilToInt(shared.GetGlobalRect().End.Y - bottom) + 8);
            await Delay(.2);
            await InspectFloor(shared, 0, 16);
            await InspectFloor(shared, 1, 16);
            var sameRest = PageRows("Rooms").Single(r => Is(r, "Match") && Values(r) is ["9", "9", ..] &&
                Framed(r, restName, SharedPickOutline) && Framed(r, smithName, null));
            Move(Mark(sameRest)!.GetGlobalRect().GetCenter());
            await Screenshot("decisions-symbol-match");
            var matchTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            Check(matchTip.GetNode<Label>("%Title").Text == NoticeText.Comparison("Match") &&
                matchTip.GetNode<RichTextLabel>("%Description").GetParsedText().Contains(NoticeText.Comparison("Decisions and results match.")),
                "a matching Rest explains the decision and result together");
            Move(Mark(shared)!.GetGlobalRect().GetCenter());
            await Screenshot("decisions-symbol");
            var originalTip = Tips().Single();
            var tip = originalTip.GetNode("textHoverTipContainer").GetChild<Control>(0);
            var symbol = Mark(shared)!.GetGlobalRect();
            Check(!NGame.Instance!.HoverTipsContainer!.HasNode("RoomDetails") && !tip.GetGlobalRect().Intersects(shared.GetGlobalRect()) &&
                (Math.Abs(tip.GetGlobalRect().End.X - symbol.Position.X) < 20 ||
                    Math.Abs(tip.GlobalPosition.X - symbol.End.X) < 20) &&
                tip.GetNode<Label>("%Title").Text == NoticeText.Comparison("Choice") &&
                tip.GetNode<RichTextLabel>("%Description").GetParsedText().Contains(NoticeText.Comparison("Decisions differ. Results may match.")),
                "the localized native tip explains the symbol without covering either choice");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_15", "ffffff");
            Click(Mark(shared)!.GetGlobalRect().GetCenter(), MouseButton.WheelDown);
            await Delay(.3);
            Check(shared.SelfModulate == Colors.White && !Tips().Contains(originalTip),
                "scrolling on an icon clears the old symbol tip and row highlight");
            list.ScrollVertical = 0;
        }
    }
}
