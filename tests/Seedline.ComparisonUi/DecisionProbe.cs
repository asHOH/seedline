using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private sealed partial class DecisionProbe
    {
        private readonly Control screen;
        private readonly string scenario;
        private readonly string fixture;
        private readonly Button agreement, state, filter;
        private readonly Label feedback;
        private readonly Control heart;
        private readonly ScrollContainer inventory;
        private readonly string[] pages = ["Cards", "Potions", "Rooms"];
        private readonly Button[] tabs, controls;
        private ScrollContainer list;

        internal DecisionProbe(Control screen, string scenario)
        {
            this.screen = screen;
            this.scenario = scenario;
            // Focused scenarios use the same recordings and expectations as decisions.
            fixture = scenario is "decisions-branch" or "decisions-long" ? scenario : "decisions";
            agreement = (Button)At("RunAgreement");
            state = (Button)At("InventoryTab");
            filter = (Button)At("DecisionFilter");
            feedback = (Label)At("DecisionFeedback");
            heart = At("HpTrend");
            inventory = (ScrollContainer)At("ComparisonScroll");
            tabs = [state, .. pages.Select(Tab)];
            controls = [agreement, .. tabs, filter];
            list = Page("Cards");
        }

        private bool LongPair => fixture == "decisions-long";
        private Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        private void Hover(string name) => Move(At(name).GetGlobalRect().GetCenter());
        private Button Tab(string id) => (Button)At("DecisionTab" + id);
        private ScrollContainer Page(string id) => DecisionPage(screen, id);
        private PanelContainer[] PageRows(string id) => DecisionRows(Page(id));
        private PanelContainer[] Rows() => pages.SelectMany(PageRows).ToArray();
        private void ToggleCards() => Click((inventory.Visible ? Tab("Cards") : state).GetGlobalRect().GetCenter());
        private void Filter() => Click(filter.GetGlobalRect().GetCenter());
        private bool On() => list.IsVisibleInTree() && !inventory.Visible && !filter.Disabled && !state.ButtonPressed &&
            pages.All(id => Tab(id).ButtonPressed == (Page(id) == list));
        private float FilterEdge() => BrightnessAt(filter.GetGlobalTransform() * new Vector2(filter.Size.X / 2, 1));
        private string[] Inventory() => Descendants(At("InventoryBody")).Select(node => node switch
        {
            ComparisonCardRow c => $"{c.CardId}/{c.Upgrade}/{c.Amount}",
            ComparisonRelicSlot r => r.RelicId.ToString(),
            _ => null
        }).OfType<string>().ToArray();
        private string[] Totals() => new[] { "RelicsCount0", "RelicsCount1", "DeckCount0", "DeckCount1" }
            .Select(name => ((Label)At(name)).Text).ToArray();

        internal async Task Run(RunPicker[] picks)
        {
            await WaitForComparison(screen);
            switch (scenario)
            {
                case "decisions-agreement":
                    await CheckAgreement();
                    break;
                case "decisions-cards":
                    await SwitchTo("Cards");
                    await CheckCards(SaveManager.Instance.Progress.DiscoveredCards.ToHashSet());
                    await CheckCrossActOffer();
                    await CheckClippedCard();
                    break;
                case "decisions-potions":
                    await SwitchTo("Potions");
                    var before = Discovery();
                    await CheckPotions(SaveManager.Instance.Progress.DiscoveredCards.ToHashSet());
                    await CheckGroupedPotions();
                    CheckDiscovery(before);
                    break;
                case "decisions-rooms":
                    PrepareRelicInspector();
                    await SwitchTo("Rooms");
                    var seen = Discovery();
                    await CheckRooms(seen.Relics);
                    CheckDiscovery(seen);
                    await CheckRestSites();
                    break;
                case "decisions" or "decisions-branch" or "decisions-long":
                    await CheckJourney(picks);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown decision scenario '{scenario}'.");
            }
        }

        private async Task CheckAgreement()
        {
            var original = await ReadAgreement("agreement");
            await CheckBreakdown(original);
            await SwitchTo("Cards");
            Hover("MapHover0_0_11");
            await Delay(.1);
            Check(new[] { "Potions", "Rooms" }.All(id => Tab(id).SelfModulate != Colors.White && Page(id).GetChildCount() == 0),
                "the floor 12 elite highlights both unopened tabs without building them");
            await DismissRoom("filter");
            await Select("DecisionFilter");
            Check(At("InventoryBody").GetChildCount() == 0, "filtering Cards defers the hidden inventory");
            Hover("MapHover0_1_12");
            await Delay(.1);
            Check(Tab("Potions").SelfModulate != Colors.White && Page("Potions").GetChildCount() == 0,
                "floor 30 in a shifted drop group still lights unopened Potions after filtering");
            await DismissRoom("Potions");
            await SwitchTo("Potions");
            var first = ((RunPicker)At("LeftRun")).Selected;
            await Select("SwapRuns");
            Check(At("InventoryBody").GetChildCount() == 0, "swapping on Potions defers the hidden inventory");
            Check(((RunPicker)At("RightRun")).Selected == first && filter.ButtonPressed && Tab("Potions").ButtonPressed &&
                PageRows("Potions").Length > 0 && Page("Cards").GetChildCount() == 0 && Page("Rooms").GetChildCount() == 0,
                "swapping the filtered pair builds only the selected Potions tab");
            await CheckSwappedAgreement(original);
            Hover("MapHover0_0_4");
            await Delay(.1);
            Check(Tab("Cards").SelfModulate != Colors.White && Page("Cards").GetChildCount() == 0,
                "the swapped floor 5 pick lights unopened Cards");
            await DismissRoom("Cards");
            await VisitOtherTabs();
            Check(!Rows().Any(r => Is(r, "Match")), "swapping the filtered pair keeps matches hidden on every tab");
            await Select("InventoryTab");
            Check(Inventory().Length > 0 && filter.ButtonPressed, "the swapped inventory builds on return with the filter active");
        }

        private async Task CheckBreakdown(string original)
        {
            var compact = original.Replace("  ", " ");
            bool Shows(string label, string value) => compact.Contains(NoticeText.Comparison(label) + " " + value);
            Check(Shows("Coverage", "57/79") && Shows("Card coverage", "20/26") && Shows("Exact offers", "18/20") &&
                Shows("Base card overlap", "100%") && Shows("Items and gold", "37/37"),
                "reward coverage, exact offers and option overlap distinguish extra offers from upgrades");
            Check(Shows("Decisions", "19/23") && Shows("Take or skip", "17/18") &&
                Shows("Same pick", "12/15") && Shows("Events/Ancients", "5/5"),
                "equivalent offers distinguish passing, card selection and event choices");
            string[] labels = ["Upgrades only", "Enchantments only", "Cards or quantities", "Relic state", "Gold amount", "Other"];
            Check(original.Contains(NoticeText.Comparison(labels[0]) + "  2") &&
                labels.Skip(1).All(key => !original.Contains(NoticeText.Comparison(key))),
                "the two changed offers show only the upgrade subtotal");

            // Exercise the tallest tip without editing the recordings.
            var text = await ReadAgreement("agreement-breakdown",
                new(new(new(22, 33), new(17, 22), .581), new(12, 94), new(19, 23), 1, new(11, 12, 13, 14, 15),
                    new(new(10, 48), .845, 10, 12), new(new(8, 9), new(5, 6), new(12, 14))));
            Check(text.Contains(NoticeText.Comparison("Unchecked") + " 81") &&
                labels.Select((key, i) => NoticeText.Comparison(key) + "  " + (i + 11)).All(text.Contains),
                "every unchecked subtotal is shown with its own count");
        }

        private async Task CheckSwappedAgreement(string originalAgreement) =>
            Check(await ReadAgreement("agreement-swapped") == originalAgreement,
                "swapping runs, filtering and changing tabs preserve the full-pair agreement");

        private async Task<string> ReadAgreement(string shot, DecisionComparison.Agreement? sample = null)
        {
            if (sample == null) Hover("RunAgreement");
            else RunComparisonScreen.ShowAgreementTip(agreement, sample);
            await Screenshot(shot);
            var panel = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            var text = panel.GetNode<RichTextLabel>("%Description").GetParsedText();
            Check(agreement.AccessibilityName == NoticeText.Comparison("Run agreement") && agreement.TooltipText == "" &&
                new[] { "Route", "Node mix", "In order", "Rewards", "Coverage", "Card coverage", "Exact offers",
                    "Base card overlap", "Items and gold", "Decisions", "Take or skip", "Same pick", "Events/Ancients" }
                    .All(key => text.Contains(NoticeText.Comparison(key))) &&
                (fixture != "decisions" || text.StartsWith($"{NoticeText.Comparison("Route")}  {58.1:0.#}%") &&
                    text.Contains("22/33") && text.Contains("17/22")) &&
                (LongPair || text.Contains(NoticeText.Comparison("Unexplained")) && text.Contains(NoticeText.Comparison("Unchecked"))) &&
                text.Count(c => c == '%') == 13 && screen.GetGlobalRect().Encloses(panel.GetGlobalRect()) &&
                !panel.GetGlobalRect().Intersects(agreement.GetGlobalRect()), "the native agreement tip shows all scores beside its trigger");
            if (sample == null)
            {
                Check(panel.GetGlobalRect().Position.Y >= At("FrozenRoutes").GetGlobalRect().End.Y,
                    "the agreement tip leaves the route visible");
                Move(new(20, 20));
            }
            else NHoverTipSet.Remove(agreement);
            await Delay(.2);
            Check(!Tips().Any(), "leaving agreement clears its tip");
            return text;
        }

        private async Task Select(string name)
        {
            Click(At(name).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await WaitForComparison(screen);
        }

        private async Task SwitchTo(string id)
        {
            Click(Tab(id).GetGlobalRect().GetCenter());
            await Delay(.25);
            list = Page(id);
            Check(feedback.IsVisibleInTree() && pages.All(p => Tab(p).ButtonPressed == (p == id) && Page(p).Visible == (p == id)) &&
                !Tips().Any() && !NGame.Instance!.HoverTipsContainer!.HasNode("RoomDetails"),
                $"selecting {id} leaves just its page active with no stale preview");
        }

        private async Task VisitOtherTabs()
        {
            var current = pages.Single(id => Page(id) == list);
            foreach (var id in pages)
                if (id != current) await SwitchTo(id);
            await SwitchTo(current);
        }

        private async Task HoverTab(Button tab, string label)
        {
            Move(tab.GetGlobalRect().GetCenter());
            await Delay(.25);
            Check(PointerViewport.GuiGetHoveredControl() == tab && !Tips().Any() &&
                tab.TooltipText == "" && tab.AccessibilityName == NoticeText.Comparison(label),
                $"{label} keeps its accessible name without showing a tip");
        }

        private async Task CheckFilterTip(string shot, bool inventorySelected = false)
        {
            var bounds = filter.GetGlobalRect();
            var before = feedback.GetGlobalRect();
            Move(bounds.GetCenter());
            await Screenshot(shot);
            var panel = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            var description = panel.GetNode<RichTextLabel>("%Description");
            var tip = panel.GetGlobalRect();
            var expectedTip = NoticeText.Comparison("Differences only");
            Check(filter.TooltipText == "" && filter.AccessibilityName == expectedTip &&
                description.GetParsedText() == expectedTip && description.GetLineCount() == 1 &&
                description.GetContentWidth() <= description.Size.X + 1 && panel.Size.X < NHoverTipSet.hoverTipWidth,
                "the funnel has a compact native tip and an accessible name");
            Check(inventorySelected ? !feedback.Visible :
                feedback.IsVisibleInTree() && feedback.GetGlobalRect() == before && !tip.Intersects(before),
                "hovering the filter leaves the decision notice in place and unobscured on decision tabs only");
            Check(tip.Position.X > bounds.End.X && Math.Abs(tip.GetCenter().Y - bounds.GetCenter().Y) <= 1 &&
                tip.Position.Y >= At("FrozenRoutes").GetGlobalRect().End.Y &&
                tip.End.Y <= At(inventorySelected ? "ComparisonScroll" : "DecisionScrollCards").GlobalPosition.Y &&
                screen.GetGlobalRect().Encloses(tip) && (screen.GetNodeOrNull<Control>("PinnedRooms") is not { } pins || !tip.Intersects(pins.GetGlobalRect())),
                $"the filter tip {tip} stays right of the funnel {bounds}, clear of routes, rows and pins");
        }

        private void CheckTabArc(Button selected, bool filtered)
        {
            using var image = PointerViewport.GetTexture().GetImage();
            var scale = image.GetSize() / PointerViewport.GetVisibleRect().Size;
            Color Sample(Button tab, float fraction)
            {
                var rect = tab.GetGlobalRect();
                var point = (Vector2I)(new Vector2(rect.Position.X + rect.Size.X * fraction, rect.End.Y - 1.5f) * scale);
                return image.GetPixel(point.X, point.Y);
            }
            var left = Sample(selected, .25f);
            var right = Sample(selected, .75f);
            Check(left.IsEqualApprox(new Color(filtered ? "dfbb72" : "d4d7db")) &&
                right.IsEqualApprox(new Color(filtered ? "82cbd8" : "d4d7db")) &&
                tabs.Where(t => t != selected).All(t => Sample(t, .25f).G < .5f && Sample(t, .75f).G < .5f),
                $"only {selected.Name} has an underline (filtered {filtered}, left {left}, right {right})");
        }

        private void CheckDecisionLayout(PanelContainer[] laidOutRows)
        {
            var icons = pages.SelectMany(id => Descendants(Page(id))).OfType<TextureRect>()
                .Where(t => ItemIcon(t) || RoomIcon(t) || t.Name == "DecisionSectionIcon" || t.Name == "DecisionCardIcon")
                .GroupBy(t => RoomIcon(t) || t.Name == "DecisionSectionIcon" ? "room" : t.Name.ToString());
            foreach (var group in icons)
            {
                Check(group.All(t => t.SelfModulate.A == 1 && (t.Modulate == Colors.White ||
                    (t.Name == "DecisionCardIcon" || t.Name == "DecisionPotionIcon") && t.Modulate == RemovedIcon)),
                    $"{group.Key} icons have no base tint beyond the removal fade");
                var size = group.First().Size;
                Check(size.X > 0 && size.X == size.Y && group.All(t => t.Size == size && t.Scale.X == t.Scale.Y &&
                    t.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered),
                    $"{group.Key} icons preserve proportions and share one square size within their layout");
            }
            // Rebuilt tabs have no reliable positions until first displayed.
            Check(laidOutRows.All(row =>
            {
                var symbols = Descendants(row).OfType<TextureRect>()
                    .Where(t => t.Name == "DecisionMark" || t.Name == "DropChoiceMark").ToArray();
                var right = row.GetGlobalRect().End.X - row.GetThemeStylebox("panel").ContentMarginRight;
                var strips = row.FindChild("DropShift", true, false)?.GetChildCount() ?? 1;
                return symbols.Count(t => t.Name == "DecisionMark") == 1 && symbols.Length == strips &&
                    symbols.Select(t => t.GetParent()).Distinct().Count() == strips &&
                    symbols.All(t => t.Texture != null && !string.IsNullOrEmpty(t.AccessibilityName) &&
                        Math.Abs(t.GetGlobalRect().End.X - right) < 1 &&
                        Math.Abs(t.GetGlobalRect().GetCenter().Y - t.GetParent<Control>().GetGlobalRect().GetCenter().Y) <= 1);
            }), "each row and shifted potion strip has a named symbol centered at its right edge");
            var frames = Choices(Page("Rooms"));
            Check(Descendants(Page("Rooms")).OfType<Label>().Where(l => l.Text.Contains('·')).All(NeutralItemDot),
                "every item separator uses a small neutral dot, including enchantments and selected options");
            Check(frames.Any(f => Outlined(f, null)) && frames.All(f =>
                f.GetChild<Control>(0).Modulate.A == (Outlined(f, null) ? .6f : 1f)) &&
                !Choices(Page("Potions")).Any(), "room menus dim only unselected options and potion traces stay unframed");
            Check(Page("Potions").FindChild("DecisionCardFrame", true, false) == null &&
                PageRows("Rooms").Where(r => r.FindChild("ShopVisit", true, false) == null)
                    .All(r => r.FindChild("DecisionCardFrame", true, false) == null) &&
                pages.SelectMany(id => Descendants(Page(id))).OfType<Label>().Where(l => l.Name == "CardOption").All(l =>
                    l.GetParent().GetParent() is PanelContainer frame && frame.Name == "DecisionCardFrame" &&
                    frame.GetThemeStylebox("panel") is StyleBoxFlat style &&
                    l.GetParent<Control>().Modulate.A == (style.BorderWidthLeft > 0 ? 1f : .6f)),
                "only selected cards have outlines, and inline results never use selection frames");
        }

        private (float X, float Width)[] LaneBounds(string id) => Page(id).GetChild<HBoxContainer>(0).GetChildren()
            .OfType<VBoxContainer>().Select(lane => (lane.GlobalPosition.X, lane.Size.X)).ToArray();

        private (float Width, float Third, float Half) CheckPotionTables()
        {
            var area = Page("Potions").GetChild<HBoxContainer>(0);
            var lanes = LaneBounds("Potions");
            var third = area.Size.X / 3;
            var half = (area.Size.X - area.GetThemeConstant("separation")) / 2;
            Check(lanes.Length == 2 && lanes[0].Width == lanes[1].Width &&
                Math.Abs((lanes[0].X + lanes[1].X + lanes[1].Width) / 2 - area.GetGlobalRect().GetCenter().X) <= 1 &&
                lanes[0].Width >= third - 1 && lanes[0].Width <= half + 1,
                "potion tables are centered, equal and between a third and a half of the list");
            return (lanes[0].Width, third, half);
        }

        private IEnumerable<float> VerbWidths() => Descendants(Page("Potions")).OfType<Control>()
            .Where(c => c.Name == "PotionVerb").Select(c => c.Size.X);

        private async Task CheckRerolls(bool swapped)
        {
            var offers = PageRows("Cards");
            var labels = Descendants(Page("Cards")).OfType<Label>().Where(l => l.Name == "DecisionReroll").ToArray();
            var skip = NoticeText.Comparison("Skip");
            var side = swapped ? "DecisionFloorLeft" : "DecisionFloorRight";
            var other = swapped ? "DecisionFloorRight" : "DecisionFloorLeft";
            var replacements = offers.Where(r => r.FindChild("RerollArrow", true, false) != null).ToArray();
            Label? Floor(Control row, string name) => row.FindChild(name, true, false) as Label;
            Check(replacements.Length == 9 && labels.Length == 11 && labels.All(l =>
                Math.Abs(l.GlobalPosition.X - labels[0].GlobalPosition.X) < 1 && l.Text == NoticeText.Comparison("Reroll") &&
                l.GetParent() is PanelContainer frame && Outlined(frame, l.Modulate.A < 1 ? null : swapped ? LeftPick : RightPick)) &&
                labels.Count(l => l.Modulate.A == 1) == replacements.Length &&
                offers.All(r => Descendants(r).OfType<Label>().Single(l => l.Text == skip).GlobalPosition.X > labels[0].GetGlobalRect().End.X),
                "all rerolls align before Skip and only the nine recorded replacements have arrows");
            var replacement = replacements.First();
            var first = offers[Array.IndexOf(offers, replacement) - 1];
            var number = Floor(replacement, side)!;
            var pair = number.GetParent<Control>();
            Check(Floor(first, side) == null && number.Text == "19" &&
                Floor(first, other)?.Text == "19" && Floor(replacement, other)?.Text == "23" &&
                pair.FindChild("DecisionRoom", true, false) != null &&
                Math.Abs(pair.GetGlobalRect().GetCenter().Y - (first.GlobalPosition.Y + replacement.GetGlobalRect().End.Y) / 2) < 1 &&
                Is(first, "Choice") && Is(replacement, "Match") && Tinted(first, labels[0].Text, swapped ? LeftPick : RightPick),
                "one centered Driftwood visit spans the original and replacement opposite floors 19 and 23");
            var normal = offers[0];
            var skipped = offers.Single(r => Floor(r, other)?.Text == "29");
            Check(Is(skipped, "Match") && Tinted(skipped, skip, swapped ? RightPick : LeftPick) &&
                Tinted(skipped, labels[0].Text, swapped ? LeftPick : RightPick),
                "reroll and plain skip agree on floor 29 without changing which action each run chose");
            var unused = offers.Single(r => Floor(r, side)?.Text == "33");
            Check(Is(unused, "Match") && unused.FindChild("DecisionReroll", true, false) is Label { Modulate.A: < 1 },
                "the unused reroll on floor 33 remains visible on a matched offer");
            Check(CardPositions(first).Length == 3 && CardPositions(first).SequenceEqual(CardPositions(normal)) &&
                CardPositions(replacement).SequenceEqual(CardPositions(normal)) &&
                Math.Abs(first.Size.Y - normal.Size.Y) < 1 && Math.Abs(replacement.Size.Y - normal.Size.Y) < 1 &&
                (MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language != "zhs" || offers.All(r => Math.Abs(r.Size.Y - normal.Size.Y) < 1)),
                $"aligned card columns and single-line menus (ordinary {string.Join(",", CardPositions(normal))}, " +
                $"first {string.Join(",", CardPositions(first))}, next {string.Join(",", CardPositions(replacement))}, " +
                $"heights {string.Join(",", offers.Select(r => r.Size.Y).Distinct())})");
            list.ScrollVertical = Mathf.RoundToInt(first.GlobalPosition.Y - list.GlobalPosition.Y - 75);
            await Screenshot(swapped ? "decisions-reroll-left" : "decisions-reroll-right");
            using (var pixels = PointerViewport.GetTexture().GetImage())
            {
                var scale = pixels.GetSize() / PointerViewport.GetVisibleRect().Size;
                float Peak(Control visit, float y)
                {
                    var center = (Vector2I)(new Vector2(visit.GetGlobalRect().GetCenter().X, y) * scale);
                    return Enumerable.Range(-2, 5).Max(offset =>
                    {
                        var pixel = pixels.GetPixel(center.X, center.Y + offset);
                        return swapped ? pixel.R : pixel.B;
                    });
                }
                var otherVisit = Floor(first, other)!.GetParent<Control>();
                foreach (var edge in new[] { first.GlobalPosition.Y, replacement.GetGlobalRect().End.Y })
                    Check(Peak(pair, edge) is > .21f and < .55f && Peak(otherVisit, edge) < .21f,
                        "a thin muted rule spans only the two-row visit at the pair boundary");
            }
            var position = pair.GetGlobalRect().GetCenter();
            Move(position - new Vector2(0, 5));
            await Delay(.5);
            var preview = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
            Move(position + new Vector2(0, 5));
            await Delay(.2);
            Check(NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails") == preview &&
                RoomFloorLabel(preview.GetChild(0)).Text == "19" &&
                !preview.GetGlobalRect().Intersects(first.GetGlobalRect().Merge(replacement.GetGlobalRect())) &&
                replacement.SelfModulate != Colors.White &&
                first.SelfModulate == Colors.White, "both halves of the centered marker inspect one room while the row highlight moves");
            Move(new(20, 20));
            list.ScrollVertical = 0;
            await Delay(.3);
        }

        private void CheckExtraColors()
        {
            var extras = Rows().Where(r => Is(r, "Extra")).ToArray();
            Check(extras.Any(r => Values(r)[0] == "") && extras.Any(r => Values(r)[0] != "") &&
                extras.All(r => Mark(r)!.SelfModulate == (Values(r)[0] == "" ? RightInk : LeftInk)),
                "each plus uses the run color of its sole floor");
        }

        private async Task CheckRoutePreview(string node, string shot, params string[] floors)
        {
            Hover(node);
            await Screenshot(shot);
            var box = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
            var bounds = box.GetGlobalRect();
            foreach (var room in box.GetChildren().Cast<Control>())
                CheckRoomFrame(room, room.Name == "RoomPanel0" ? 0 : 1, .96f);
            var tabsTop = At("ComparisonBar").GlobalPosition.Y;
            var fits = RoomDetailsBox.ViewportMargin + bounds.Size.Y + RoomDetailsBox.HoverGap <= tabsTop;
            Check(box.GetChildren().Select(panel => RoomFloorLabel(panel).Text).SequenceEqual(floors) &&
                !bounds.Intersects(At(node).GetGlobalRect()) && screen.GetGlobalRect().Encloses(bounds) &&
                (fits ? bounds.End.Y <= tabsTop : Mathf.IsEqualApprox(bounds.Position.Y, RoomDetailsBox.ViewportMargin)),
                $"{node} shows its rooms beside the trigger and clears the decision tabs when space permits");
        }

        private async Task CheckShortPair()
        {
            var discovered = SaveManager.Instance.Progress.DiscoveredCards.ToHashSet();
            await CheckCards(discovered);
            await SwitchTo("Potions");
            PrepareRelicInspector();
            var seen = Discovery();
            await CheckPotions(discovered);
            if (fixture == "decisions")
            {
                await SwitchTo("Cards");
                await CheckCrossActOffer();
                await SwitchTo("Rooms");
                await CheckRooms(seen.Relics);
                await SwitchTo("Potions");
                await CheckGroupedPotions();
            }
            CheckDiscovery(seen);
            await SwitchTo("Rooms");
            await CheckRestSites();
            await SwitchTo("Cards");
            await CheckClippedCard();
        }

        private async Task CheckJourney(RunPicker[] picks)
        {
            var bar = At("ComparisonBar").GetGlobalRect();
            var positions = controls.Select(b => b.GetGlobalRect()).ToArray();
            CheckBar(bar, positions);
            var originalAgreement = await ReadAgreement("agreement");
            await CheckFilterTip("inventory-filter-tip", inventorySelected: true);
            var final = Inventory();
            var totals = Totals();
            var filteredFinal = await CheckInventoryFilter(final, totals);

            var boss = At("SharedMap_0_16").GetGlobalRect().GetCenter();
            Click(boss);
            await WaitForComparison(screen);
            var entry = Inventory();
            Check(!entry.SequenceEqual(final), "selected inventory differs from the final inventory");
            DoubleClick(boss);
            await Delay(.4);
            var pin = screen.GetNode("PinnedRooms/RoomPanel0");
            Check(At("SharedMap_0_16").GetCursorShape() == Control.CursorShape.Help &&
                Descendants(screen).OfType<ComparisonButton>().All(b => b.GetCursorShape() == Control.CursorShape.Arrow),
                "route nodes use inspect while tabs, filter, floor, pins and other actions keep the game pointer");
            var frame = At("RouteSelection").GetGlobalRect();
            var route = At("FrozenRoutes").GetGlobalRect();
            await CheckPinnedTabs(pin, bar, positions, route);
            await CheckFilterTip("decisions-filter-tip");
            var hoverEdge = FilterEdge();
            if (fixture == "decisions") await CheckDraggedPin(pin, bar);
            else DoubleClick(boss);
            await Delay(.3);
            Check(!screen.HasNode("PinnedRooms") && On(), "rooms can still be unpinned while decisions are open");
            await CheckToolFocus(originalAgreement, bar);

            var bottom = list.GetGlobalRect().End.Y;
            var rows = Rows();
            CheckDecisionLayout(rows);
            var originalLanes = pages.ToDictionary(id => id, LaneBounds);
            CheckInitialRows(rows, originalLanes["Rooms"]);
            var verbWidth = VerbWidths().Distinct().SingleOrDefault();
            var cardsScroll = list.GetVScrollBar().Visible;
            if (LongPair) await CheckRerolls(false);
            CheckMarks(rows);
            if (!LongPair) await CheckShortPair();

            Hover("HpTrend");
            await Delay(.3);
            Check(At("HpChart0").Visible && On(), "HP preview leaves the decision list in place");
            Move(new(20, 20));
            await Delay(.3);
            Check(!At("HpChart0").Visible && On() && At("RouteSelection").Modulate.A == 0 &&
                Descendants(screen).OfType<NMapPointHistoryEntry>().All(n => n.GetNode<TextureRect>("%Outline").Modulate.R < .9f),
                "leaving a row clears the highlight and hides the inventory selection");
            var wheel = rows[0].GetGlobalRect().GetCenter();
            Click(wheel, MouseButton.WheelDown);
            await Delay(.3);
            Check(list.ScrollVertical > 0 && At("FrozenRoutes").GetGlobalRect() == route, "scroll over the rows keeps the map fixed");
            var target = PageRows("Cards").SingleOrDefault(r => r.GetGlobalRect().HasPoint(wheel));
            var hovered = rows.SingleOrDefault(r => r.SelfModulate != Colors.White);
            Check(target != null && hovered == target,
                $"the hovered row follows scrolling under a stationary pointer ({wheel}, {target?.Name}, {hovered?.Name})");
            var offset = list.ScrollVertical;
            var cardsContent = list.GetChild(0);
            await SwitchTo("Rooms");
            await CheckRewardSections(screen, fixture, filtered: false);
            list.ScrollVertical = 90;
            await Delay(.2);
            var roomsOffset = list.ScrollVertical;
            await SwitchTo("Cards");
            Check(list.GetChild(0) == cardsContent && list.ScrollVertical == offset && roomsOffset > 0,
                "scrolling Rooms preserves the Cards controls and scroll position");
            ToggleCards();
            Move(new(20, 20));
            await Screenshot("decisions-off");
            Check(state.ButtonPressed && !Tab("Cards").ButtonPressed && !state.HasFocus() && !Tips().Any() && !list.Visible &&
                !filter.Disabled && controls.Select(b => b.GetGlobalRect()).SequenceEqual(positions) &&
                inventory.Visible && Inventory().SequenceEqual(entry) && At("RouteSelection").Visible &&
                At("RouteSelection").Modulate.A == 1 && At("RouteSelection").GetGlobalRect() == frame,
                "toggling back restores the selected inventory and frame");
            ToggleCards();
            await Delay(.3);
            Check(On() && list.ScrollVertical == offset, "returning to the list restores its scroll position");
            Click(boss);
            await WaitForComparison(screen);
            Check(!list.Visible && Inventory().SequenceEqual(entry), "the same node opens its entry inventory from the list");
            Click(boss);
            await WaitForComparison(screen);
            Check(Inventory().SequenceEqual(final), "a repeated node click in inventory mode restores the final deck");
            inventory.ScrollVertical = 80;
            await Delay(.2);
            var inventoryOffset = inventory.ScrollVertical;
            if (fixture == "decisions")
            {
                await Screenshot("inventory-boss");
                var preview = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
                Check(!preview.GetGlobalRect().HasPoint(Tab("Cards").GetGlobalRect().GetCenter()), "the boss preview leaves the center of Cards visible");
            }
            ToggleCards();
            await Delay(.3);
            Check(On(), "Cards opens with one click after visiting the boss inventory");
            for (var i = 0; i < 30; i++) Click(wheel, MouseButton.WheelDown);
            await Screenshot("decisions-bottom");
            Check(PageRows("Cards").Max(r => r.GetGlobalRect().End.Y) <= bottom + 1, "scrolling the list reaches the final row");
            Check(!rows[0].GetGlobalRect().HasPoint(wheel) && rows[0].SelfModulate == Colors.White,
                "scrolling away releases the old row");
            ToggleCards();
            await Delay(.3);
            Check(inventory.ScrollVertical == inventoryOffset && (LongPair || inventoryOffset > 0),
                $"restoring the final inventory retains its scroll offset ({inventoryOffset})");
            ToggleCards();
            await Delay(.3);

            await CheckFiltering(bar, route, hoverEdge, filteredFinal, originalLanes, verbWidth, cardsScroll);
            if (LongPair)
            {
                Click(At("SwapRuns").GetGlobalRect().GetCenter());
                await WaitForComparison(screen);
                list = Page("Cards");
                await CheckRerolls(true);
                await CheckTwoDriftwoods(screen, PageRows("Cards")[0]);
                return;
            }
            Click(At("MapHover0_0_6").GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_6", "dfb35c", ("Map1_0_4", "67c7d8"));
            ToggleCards();
            await Delay(.3);
            await CheckSwappedPair(picks, originalAgreement, filteredFinal, totals);
        }

        private void CheckBar(Rect2 bar, Rect2[] positions)
        {
            Check(Descendants(At("ComparisonBar")).OfType<Button>().SequenceEqual(controls) &&
                controls.All(b => b.IsVisibleInTree() && b.Icon != null && b.Text == "" && b.GetGlobalRect().GetCenter().Y == bar.GetCenter().Y) &&
                positions.Zip(positions.Skip(1)).All(p => p.First.End.X <= p.Second.Position.X) &&
                Math.Abs((positions[0].Position.X + positions[^1].End.X) / 2 - screen.GetGlobalRect().GetCenter().X) <= 1 &&
                heart.GetGlobalRect().End.Y < bar.Position.Y && At("FrozenRoutes").GetGlobalRect().End.Y <= bar.Position.Y,
                "agreement, the four tabs and the filter form one centered row below the route");
            Check(state.Icon == ((Button)At("LeftRun")).Icon && tabs.All(t => t.ButtonPressed == (t == state) && t.Size == state.Size) &&
                !filter.Disabled && !filter.ButtonPressed && filter.Size.X == filter.Size.Y,
                "the shared character selects Inventory with an enabled square funnel");
            Check(!feedback.Visible, "Inventory has no experimental notice");
        }

        private async Task<string[]> CheckInventoryFilter(string[] final, string[] totals)
        {
            await Select("DecisionFilter");
            await Screenshot("inventory-filtered");
            var filteredFinal = Inventory();
            Check(filter.ButtonPressed && state.ButtonPressed && filteredFinal.Length > 0 && filteredFinal.Length < final.Length &&
                HasInventoryMarks(At("InventoryBody")) && Totals().SequenceEqual(totals), "filtering Final hides matches and preserves totals");
            CheckTabArc(state, true);
            if (fixture == "decisions")
            {
                var visible = Descendants(At("RelicSlots0")).OfType<ComparisonRelicSlot>().ToArray();
                Click(visible[1].GetGlobalRect().GetCenter());
                await Delay(.5);
                var inspector = NGame.Instance!.GetInspectRelicScreen();
                var models = Traverse.Create(inspector).Field("_relics").GetValue<IReadOnlyList<RelicModel>>();
                Check(inspector.IsVisibleInTree() && inspector.Get("_index").AsInt32() == 1 &&
                    models.Select(r => r.Id).SequenceEqual(visible.Select(r => r.RelicId)),
                    "the relic inspector opens the clicked copy and navigates only visible relics");
                inspector.Close();
                await Delay(.5);
                await Select("DecisionTabCards");
                var cards = PageRows("Cards");
                Check(filter.ButtonPressed && cards.Length > 0 && !cards.Any(row => Is(row, "Match")),
                    "the filter enabled in Inventory carries over to Cards");
                CheckTabArc(Tab("Cards"), true);
                await Select("SharedMap_0_0");
                await Screenshot("inventory-filtered-match");
                Check(Inventory().Length == 0 && ((Button)At("InventoryFloor")).Text == "1" &&
                    Descendants(At("InventoryBody")).OfType<Label>().Any(l => l.Text == NoticeText.Comparison("No recorded differences")),
                    "identical recorded entries show an empty result and keep the floor control");
                await Select("SharedMap_0_16");
                await Screenshot("inventory-filtered-entry");
                var alternatives = Descendants(At("InventoryBody")).OfType<ComparisonCardRow>()
                    .Where(c => c.AccessibilityName.StartsWith('×')).Select(c => c.CardId.Entry);
                Check(filter.ButtonPressed && state.ButtonPressed && alternatives.SequenceEqual(["EVIL_EYE", "HEADBUTT"]),
                    "the filtered floor 17 entry links the opposite picks from floors 7 and 5");
                await Select("InventoryFloor");
                Check(Inventory().SequenceEqual(filteredFinal), "returning to Final restores the filtered inventory");
            }
            await Select("DecisionFilter");
            await Screenshot("inventory-final");
            Check(!filter.ButtonPressed && state.ButtonPressed && Inventory().SequenceEqual(final),
                "clearing the filter restores the full inventory in its original order");
            await HoverTab(state, "Inventory");
            CheckTabArc(state, false);
            return filteredFinal;
        }

        private async Task CheckPinnedTabs(Node pin, Rect2 bar, Rect2[] positions, Rect2 route)
        {
            var inventoryTop = inventory.GlobalPosition.Y;
            Hover("HpTrend");
            await Delay(.3);
            Check(At("HpChart0").Visible && heart.GetCursorShape() == Control.CursorShape.Arrow,
                "the hover-only HP chart appears before decisions and keeps the game pointer");
            await HoverTab(Tab("Cards"), "Cards");
            Check(!list.Visible && inventory.Visible && !At("HpChart0").Visible, "hover alone does not open the list");
            foreach (var tool in new[] { agreement, filter })
            {
                Tab("Cards").GrabFocus();
                Move(tool.GetGlobalRect().GetCenter());
                await Delay(.2);
                Check(Tips().Any(), $"{tool.Name} shows its tip before activating the focused tab");
                foreach (var down in new[] { true, false })
                    PointerViewport.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
                await Delay(.4);
                Check(On() && feedback.IsVisibleInTree() && !Tips().Any(), $"activating Cards clears {tool.Name} under a stationary pointer");
                if (tool == agreement) await Select("InventoryTab");
            }
            Check(filter.IsVisibleInTree() && !filter.ButtonPressed &&
                At("FrozenRoutes").GetGlobalRect() == route && screen.GetNode("PinnedRooms/RoomPanel0") == pin,
                "the list replaces inventories without moving the route or losing the pin");
            Check(At("ComparisonBar").GetGlobalRect() == bar && inventoryTop == list.GlobalPosition.Y &&
                controls.Select(b => b.GetGlobalRect()).SequenceEqual(positions) && bar.End.Y <= At("PinnedRooms").GlobalPosition.Y,
                "opening Cards keeps the comparison controls fixed above rooms pinned from inventory");
            Check(pages.Select(id => Tab(id).Icon!.ResourcePath).SequenceEqual(
                new[] { "cards", "potions_seen", "chest" }.Select(name => $"res://images/atlases/stats_screen_atlas.sprites/stats_{name}.tres")),
                "Cards, Potions and Rooms use the game's cards, flask and chest in order");
            await HoverTab(Tab("Potions"), "Potions");
            await HoverTab(Tab("Rooms"), "Rooms & Rewards");
            var neutral = new Color("d4d7db");
            Check(new[] { "hover", "focus", "pressed" }.All(s =>
                At("ExportComparison").GetThemeStylebox(s) is StyleBoxFlat { BorderWidthBottom: > 0 } style && style.BorderColor == neutral),
                "Export keeps a neutral outline on hover, focus and press");
            Check(controls.All(button => button.GetThemeStylebox("hover") is StyleBoxFlat hover && hover.BgColor.A > 0 &&
                new[] { "pressed", "hover_pressed" }.All(s => button.GetThemeStylebox(s) is StyleBoxFlat active && active.BgColor == hover.BgColor)),
                "each tab and the funnel keep the hover highlight while active");
            CheckTabArc(Tab("Cards"), false);
            await VisitOtherTabs();
            Check(screen.GetNode("PinnedRooms/RoomPanel0") == pin, "changing tabs retains the pinned room");
        }

        private async Task CheckDraggedPin(Node pin, Rect2 bar)
        {
            var number = Descendants(list).OfType<Label>().First(l => l.Name == "DecisionFloorLeft" && l.Text == "7");
            var partner = screen.GetNode("PinnedRooms/RoomPanel1");
            Move(number.GetGlobalRect().GetCenter());
            await Delay(.35);
            Check(screen.GetNode("PinnedRooms/RoomPanel0") == pin && screen.GetNode("PinnedRooms/RoomPanel1") == partner &&
                !screen.HasNode("PinnedRooms/RoomPreview") && !NGame.Instance!.HoverTipsContainer!.HasNode("RoomDetails"),
                "two pins keep their rooms when hovering a decision floor");
            Click(At("PinRoom1").GetGlobalRect().GetCenter());
            await Delay(.25);
            ToggleCards();
            await Delay(.3);
            await CheckRoomDrag(pinned: true);
            ToggleCards();
            await Delay(.3);
            Check(screen.GetNode("PinnedRooms/RoomPanel0") == pin &&
                At("ComparisonBar").GetGlobalRect().End.Y <= At("PinnedRooms").GlobalPosition.Y,
                "reopening with a dragged pin keeps the decision tabs reachable");
            // A pin just below the bar must leave the native tip clear.
            var pinned = At("PinnedRooms");
            var origin = pinned.GlobalPosition;
            pinned.ResetSize();
            pinned.GlobalPosition = new(bar.End.X + 10, bar.End.Y + 1);
            await CheckFilterTip("decisions-filter-beside-pin");
            pinned.GlobalPosition = new(bar.End.X + 10, bar.Position.Y);
            await SwitchTo("Potions");
            Check(!pinned.GetGlobalRect().Intersects(feedback.GetGlobalRect()), "switching tabs clears a dragged pin from the feedback notice");
            await SwitchTo("Cards");
            pinned.GlobalPosition = origin;
            Move(number.GetGlobalRect().GetCenter());
            await Delay(.35);
            Check(screen.GetNode("PinnedRooms/RoomPanel0") == pin && RoomFloorLabel(screen.GetNode("PinnedRooms/RoomPreview")).Text == "7",
                "a decision floor previews beside a single pin from the same run");
            Click(At("PinRoom0").GetGlobalRect().GetCenter());
        }

        private async Task CheckToolFocus(string originalAgreement, Rect2 bar)
        {
            await CheckFilterTip("decisions-filter-hover");
            Move(new(20, 20));
            var caption = feedback.GetGlobalRect();
            foreach (var control in controls)
            {
                control.GrabFocus();
                await Delay(.2);
                Check(control.HasFocus() && (control == filter || control == agreement
                    ? Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetNode<RichTextLabel>("%Description").GetParsedText() ==
                        (control == filter ? filter.AccessibilityName : originalAgreement)
                    : !Tips().Any()), $"{control.Name} takes focus and only the two tools show tips");
            }
            Check(feedback.IsVisibleInTree() && feedback.GetGlobalRect() == caption &&
                !Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetGlobalRect().Intersects(caption),
                "focusing the filter keeps the decision notice visible and clear of the tip");
            filter.ReleaseFocus();
            await Screenshot("decisions");
            Check(!Tips().Any(), "leaving the decision controls clears the focus tip");
            Check(feedback.IsVisibleInTree() && feedback.Text == NoticeText.Comparison("Experimental feature. Feedback welcome!") &&
                feedback.GetThemeColor("font_color").IsEqualApprox(new Color("aeb7c4")) && caption.Position.X > bar.End.X &&
                Math.Abs(caption.GetCenter().Y - bar.GetCenter().Y) <= 1 && screen.GetGlobalRect().Encloses(caption),
                "the muted decision notice sits to the right of the funnel");
        }

        private void CheckInitialRows(PanelContainer[] rows, (float X, float Width)[] roomLanes)
        {
            var cardCenter = Page("Cards").GetChild<Control>(0).GetGlobalRect().GetCenter().X;
            Check(PageRows("Cards").All(r => Math.Abs(r.GetGlobalRect().GetCenter().X - cardCenter) <= 1),
                "card offers are centered in the scrollable area");
            var roomList = Page("Rooms").GetChild<HBoxContainer>(0);
            var columnWidth = (roomList.Size.X - roomList.GetThemeConstant("separation")) / 2;
            Check(roomLanes.Length == 2 && roomLanes.All(l => Math.Abs(l.Width - columnWidth) <= 1),
                "Rooms keeps two equal full-width columns");
            CheckPotionTables();
            Check(pages.All(id => PageRows(id).Min(r => r.Size.Y) == DecisionRowHeight),
                "all three tabs share the same single-line row height");
            var singleOffer = PageRows("Cards").First(r => r.Size.Y == DecisionRowHeight);
            Check(Descendants(singleOffer).OfType<PanelContainer>().Where(p => p.Name == "DecisionCardFrame" || p.Name == "DecisionSkipFrame" || p.Name == "DecisionUnopenedFrame")
                .All(p => Math.Abs(p.GetGlobalRect().GetCenter().Y - singleOffer.GetGlobalRect().GetCenter().Y) <= 1),
                "single-line card choices and Skip are vertically centered in the row");
            void CheckTotals(string tab, int total, int matches)
            {
                var items = PageRows(tab);
                Check(items.Length == total && items.Count(r => Is(r, "Match")) == matches,
                    $"{tab} shows {total} rows with {matches} matches");
            }
            if (fixture == "decisions")
            {
                CheckTotals("Cards", 26, 14);
                CheckTotals("Potions", 23, 4);
                CheckTotals("Rooms", 36, 17);
                Check(PageRows("Cards").All(r => Math.Abs(r.Size.X - columnWidth) <= 1),
                    "card offers keep the width of one Rooms column");
            }
            else if (fixture == "decisions-branch") CheckTotals("Cards", 23, 13);
            var ordinary = PageRows("Rooms").Concat(PageRows("Potions")).Where(row =>
                row.FindChild("DropShift", true, false) == null);
            Check(ordinary.All(row =>
            {
                var labels = Descendants(row).OfType<Label>().Where(l => l.Name.ToString().StartsWith("DecisionFloor")).ToArray();
                return labels.Length >= 2 && labels[0].Name == "DecisionFloorLeft" && labels[1].Name == "DecisionFloorRight" &&
                    labels.All(l => l.GetGlobalRect().End.X < row.GlobalPosition.X + 125);
            }), "both floor slots lead ordinary potion and room rows");
            Check(HasVisitIcons(PageRows("Potions")), "each potion visit keeps its source beside its own floor");
            Check(rows.All(r => Descendants(r).OfType<Control>().Where(ItemIcon).All(icon =>
                    !string.IsNullOrEmpty(icon.AccessibilityName) && !Descendants(r).OfType<Label>().Any(l => l.Text == icon.AccessibilityName))),
                "relic and potion icons keep accessible names without repeating them in the row");
        }

        private void CheckMarks(PanelContainer[] rows)
        {
            CheckExtraColors();
            var marks = rows.Select(r => Mark(r)!).ToLookup(m => m.AccessibilityName, m => m.Texture);
            Check(marks.All(group => group.Distinct().Count() == 1) &&
                marks.Select(group => group.First()).Distinct().Count() == marks.Count,
                "each comparison mark has one distinct icon");
            using var partial = Mark(rows.First(r => Is(r, "Partial")))!.Texture.GetImage();
            var stroke = Enumerable.Range(0, partial.GetWidth()).SelectMany(x =>
                Enumerable.Range(0, partial.GetHeight()).Select(y => partial.GetPixel(x, y))).First(c => c.A > .9f);
            Check(stroke.R == stroke.G && stroke.G == stroke.B, "the partial-match symbol uses neutral gray");
            Check(rows.All(r => Descendants(r).OfType<Label>().All(l => l.GetGlobalRect().End.Y <= r.GetGlobalRect().End.Y + 1)),
                "wrapped text stays in its own row");
        }

        private async Task CheckFiltering(Rect2 bar, Rect2 route, float hoverEdge, string[] filteredFinal,
            Dictionary<string, (float X, float Width)[]> originalLanes, float verbWidth, bool cardsScroll)
        {
            (string Tab, int Column, string Mark, string Values)[] Snapshot(bool filtering = false) =>
                pages.SelectMany(id => PageRows(id).Select(row =>
                {
                    // A shared reroll floor returns to its own row when its partner is hidden.
                    var values = filtering && LongPair && id == "Cards"
                        ? Descendants(row).OfType<Label>().Where(l => !l.Name.ToString().StartsWith("DecisionFloor")).Select(l => l.Text)
                        : Values(row);
                    return (id, row.GetParent().GetIndex(), Mark(row)!.AccessibilityName, string.Join("/", values));
                })).ToArray();
            var unfiltered = Snapshot();
            var expected = Snapshot(filtering: true).Where(r => r.Mark != NoticeText.Comparison("Match")).ToArray();
            var plainFunnel = filter.Icon;
            Filter();
            await Delay(.2);
            Check(FilterEdge() > hoverEdge + .4f, "the active filter has an outline even under the pointer");
            Move(new(20, 20));
            await Screenshot("decisions-filtered");
            Check(FilterEdge() > hoverEdge + .4f && feedback.Visible, "the active filter keeps its outline and feedback after the pointer leaves");
            CheckTabArc(Tab("Cards"), true);
            using (var plain = plainFunnel!.GetImage())
            using (var split = filter.Icon!.GetImage())
            {
                var pixels = from x in Enumerable.Range(0, split.GetWidth())
                             from y in Enumerable.Range(0, split.GetHeight())
                             select (x, y, color: split.GetPixel(x, y));
                var ink = pixels.Where(p => p.color.A == 1).ToArray();
                Check(pixels.All(p => p.color.A == plain.GetPixel(p.x, p.y).A) && ink.Length > 0 &&
                    ink.All(p => p.color.IsEqualApprox(p.x < split.GetWidth() / 2 ? LeftInk : RightInk)) &&
                    At("ComparisonBar").GetGlobalRect() == bar, "filtering splits the same funnel between run colors without adding a tick or moving the controls");
            }
            ToggleCards();
            Move(new(20, 20));
            await WaitForComparison(screen);
            Check(FilterEdge() > hoverEdge + .4f && state.ButtonPressed && !filter.Disabled && filter.ButtonPressed && !feedback.Visible,
                "Inventory keeps the active funnel outline and hides the decision feedback");
            Check(inventory.ScrollVertical == 0 && Inventory().SequenceEqual(filteredFinal),
                "filtering from Cards resets Inventory to the same filtered result");
            CheckTabArc(state, true);
            ToggleCards();
            await Delay(.2);
            Check(On() && filter.ButtonPressed && At("FrozenRoutes").GetGlobalRect() == route,
                "returning to Cards keeps Differences only active and the route fixed");
            if (!LongPair)
            {
                Hover("MapHover1_0_4");
                await Delay(.1);
                Check(CardRow().SelfModulate != Colors.White && Tab("Potions").SelfModulate == Colors.White &&
                    Page("Potions").GetChildCount() == 0, "filtering excludes the matching floor 5 pickup before opening Potions");
                await DismissRoom("Potions tab");
            }
            if (LongPair)
                Check(Values(PageRows("Cards")[0]) is ["19", "19", ..] &&
                    !PageRows("Cards").Any(r => Values(r)[0] == "29") &&
                    !PageRows("Cards").Any(r => Values(r) is ["33", "33", ..]) &&
                    PageRows("Cards").Count(r => r.FindChild("RerollArrow", true, false) != null) == 3,
                    "filtering hides used and unused reroll matches, restores floor markers and links only visible pairs");
            if (fixture == "decisions-branch")
                Check(cardsScroll && !list.GetVScrollBar().Visible, "filtering the branching pair removes the Cards scrollbar");
            await SwitchTo("Potions");
            await SwitchTo("Rooms");
            if (fixture == "decisions")
                Check(!Descendants(Page("Rooms")).OfType<Label>().Any(l => l.Text == NoticeText.Comparison("Ancients")),
                    "filtering hides the empty Ancients section");
            Check(pages.All(id => Page(id).ScrollVertical == 0) && Snapshot(filtering: true).SequenceEqual(expected) &&
                unfiltered.Length > expected.Length, "Differences only keeps each difference in its tab, column and order");
            Check(pages.All(id => LaneBounds(id).SequenceEqual(originalLanes[id])),
                "filtering keeps each tab's column positions and widths even when the scrollbar disappears");
            Check(VerbWidths().All(w => w == verbWidth), "filtering keeps potion icons aligned after the action labels");
            CheckDecisionLayout(Rows());
            await CheckRewardSections(screen, fixture, filtered: true);
            await SwitchTo("Cards");
            if (!LongPair)
            {
                Hover("MapHover1_0_4");
                await Delay(.1);
                Check(CardRow().SelfModulate != Colors.White && Tab("Potions").SelfModulate == Colors.White,
                    "the matching pickup on floor 5 no longer lights the Potions tab after filtering");
                if (fixture == "decisions")
                {
                    await DismissRoom("Act 3 visit");
                    await CheckRoutePreview("MapHover0_2_1", "decisions-cross-act-visit", "35");
                    var offer = PageRows("Cards").Single(r => Values(r) is ["35", "27", ..]);
                    Check(offer.SelfModulate != Colors.White && list.GetGlobalRect().Encloses(offer.GetGlobalRect()),
                        "hovering floor 35 keeps the paired offer on floors 35 and 27 highlighted in view");
                    await DismissRoom("differences only");
                }
            }
            Filter();
            await Screenshot("decisions-filter-cleared");
            CheckTabArc(Tab("Cards"), false);
            await VisitOtherTabs();
            Check(!filter.ButtonPressed && Snapshot().SequenceEqual(unfiltered),
                "turning off the filter restores all rows in their original tabs, columns and order");
        }

        private async Task CheckSwappedPair(RunPicker[] picks, string originalAgreement, string[] filteredFinal, string[] totals)
        {
            var original = captureViewport!.Size2DOverride;
            captureViewport.Size2DOverride = new(original.X + 400, original.Y);
            await Delay(.4);
            Check(screen.Size.X > original.X && list.GetChild<Control>(0).Size.X > original.X, "list fits after changing aspect ratio");
            CheckHeartPlacement(screen);
            captureViewport.Size2DOverride = original;
            await Delay(.4);
            Filter();
            await Delay(.3);
            await SwitchTo("Potions");
            if (fixture == "decisions")
            {
                captureViewport.Size2DOverride = new(original.X + 1000, original.Y);
                await Delay(.3);
                var wide = CheckPotionTables();
                Check(Math.Abs(wide.Width - wide.Third) <= 1, "each potion table takes a third when all actions fit");
                captureViewport.Size2DOverride = new(1440, 1260);
                await Screenshot("decisions-potions-narrow");
                var narrow = CheckPotionTables();
                Check(Math.Abs(narrow.Width - narrow.Half) <= 1, "tight potion tables reclaim the side margins");
                var strips = list.FindChild("DropShift", true, false)!.GetChildren().OfType<HBoxContainer>().ToArray();
                var bendStart = strips[0].GetChild<Control>(1).GlobalPosition.X - 52;
                var exchange = strips.Single(s => Values(s)[0] == "38");
                var exchanged = Descendants(exchange.GetChild(0)).OfType<TextureRect>().Where(ItemIcon).ToArray();
                Check(exchanged.Length == 2 && exchanged.All(icon => icon.GetGlobalRect().End.X <= bendStart + 1),
                    "the pickup and discarded potion stay clear of the bend when the exchange wraps");
                captureViewport.Size2DOverride = original;
                await Delay(.3);
            }
            Click(At("SwapRuns").GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            await Screenshot("decisions-swapped");
            await CheckSwappedAgreement(originalAgreement);
            CheckPotionTables();
            CheckTabArc(Tab("Potions"), true);
            if (fixture == "decisions") await CheckSwappedPotionLinks(screen, Page("Potions"));
            Check(On() && Tab("Potions").ButtonPressed && filter.ButtonPressed, "swapping keeps the filtered Potions tab open");
            await VisitOtherTabs();
            CheckDecisionLayout(PageRows("Potions"));
            CheckExtraColors();
            Check(On() && Tab("Potions").ButtonPressed && filter.ButtonPressed && !Rows().Any(r => Is(r, "Match")) &&
                Values(CardRow()) is ["5", "7", ..] && Framed(CardRow(), Headbutt, LeftPick) && Framed(CardRow(), Eye, RightPick),
                "swapping keeps the filter and reverses the displayed picks and floors");
            if (fixture == "decisions")
            {
                await Select("InventoryTab");
                await Screenshot("inventory-filtered-swapped");
                Check(filter.ButtonPressed && Inventory().Order().SequenceEqual(filteredFinal.Order()) &&
                    Totals().SequenceEqual([totals[1], totals[0], totals[3], totals[2]]),
                    "swapping preserves the filtered inventory and reverses totals");
                await Select("DecisionTabPotions");
            }
            Move(new(20, 20));
            picks.Single(p => p.Name == "RightRun").Choose(-1);
            await WaitForComparison(screen);
            Check(!At("ComparisonBar").IsVisibleInTree() && controls.All(b => !b.IsVisibleInTree()) &&
                At("HpTrend").Visible && inventory.Visible && !list.Visible && !HasInventoryMarks(At("InventoryBody")) && Inventory().Length > 0,
                "solo inspection restores inventory and keeps only HP");
        }
    }
}
