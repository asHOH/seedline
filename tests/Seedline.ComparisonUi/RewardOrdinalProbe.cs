using System.Diagnostics;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using Seedline;
using static Seedline.NoticeText;

public static partial class Probe
{
    private static void CheckRewardFloors(RichTextLabel body, (int? Left, int? Right)? floors, int detailLines = 2,
        bool optionsDiffer = false)
    {
        var lines = body.GetParsedText().Split('\n');
        if (floors is not { } pair)
        {
            Check(lines.Length == detailLines && !body.Text.Contains("top_bar_floor"), $"no floor comparison: {body.Text}");
            return;
        }
        const string slash = "[font_size=15][color=#aeb7c4] / [/color][/font_size]";
        var left = pair.Left?.ToString() ?? "-";
        var right = pair.Right?.ToString() ?? "-";
        var numbers = $"[color=#dfbb72]{left}[/color]{slash}[color=#82cbd8]{right}[/color]";
        var note = optionsDiffer ? Comparison("(Options differ)") : "";
        var suffix = optionsDiffer ? $" [color=#aeb7c4]{note}[/color]" : "";
        Check(lines.Length == detailLines + 1 && lines[^1].Trim() == $"{left} / {right} {note}".TrimEnd() &&
            body.Text.EndsWith($"top_bar_floor.tres[/img] {numbers}{suffix}", StringComparison.Ordinal),
            $"the floor icon precedes the gold and blue floors in run order: {body.Text}");
    }

    private static Control ShopStock(Node room, int row, int index) =>
        room.FindChild("ShopShelves", true, false).GetChild(4).GetChild(row).GetChild(index).GetChild<Control>(0);

    private static void CheckRelicHighlight(Control screen, string? expected)
    {
        var lit = Descendants(screen).OfType<ComparisonRelicSlot>()
            .Where(c => ((StyleBoxFlat)c.GetParent<PanelContainer>().GetThemeStylebox("panel")).BorderWidthLeft > 0)
            .Select(c => c.Name.ToString()).ToArray();
        Check(expected == null ? lit.Length == 0 : lit is [var name] && name == expected,
            $"room hover highlights {expected ?? "no relic"} only, found {string.Join(", ", lit)}");
    }

    private static bool IsRoomProbe(string scenario) =>
        scenario is "fight-ordinals" or "event-ordinals" or "unknown-ordinals" or "potion-effects" or "potion-checks";

    private static async Task<string> CheckRewardOrdinals(Control screen, string scenario, JsonObject[] pair)
    {
        async Task<Control> Room(int act, int point, string name, int side = 0)
        {
            var node = VisitTargetName(pair[0], pair[1], side, act, point);
            await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == node), name + "-room");
            return NGame.Instance!.HoverTipsContainer!.GetNode<Control>($"RoomDetails/RoomPanel{side}");
        }

        static NHoverTipSet[] VisibleTips() => Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
            .Where(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion()).ToArray();

        static Control TipPanel(NHoverTipSet tip) => tip.GetNode("textHoverTipContainer").GetChild<Control>(0);

        static void Floors((int?, int?)? floors, int detailLines = 2) =>
            CheckRewardFloors(TipPanel(VisibleTips().Single()).GetNode<RichTextLabel>("%Description"), floors, detailLines);

        static async Task<string> Inspect(Control owner, string name, params string[] expected)
        {
            var point = owner.GetGlobalRect().GetCenter();
            Move(point);
            var clock = Stopwatch.StartNew();
            Control? previous = null;
            Rect2 bounds = default;
            Control panel;
            while (true)
            {
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var tips = VisibleTips();
                if (clock.Elapsed.TotalSeconds > 4)
                {
                    SaveScreenshot(name);
                    throw new TimeoutException($"No settled tooltip at {point} for {name} ({tips.Length} visible).");
                }
                // The native owner can be a whole potion shelf or an overlay across several cards.
                if (tips is not [var tip] || tip.Get(NHoverTipSet.PropertyName._owner).AsGodotObject() is not Control source ||
                    PointerViewport.GuiGetHoveredControl() is not { } hovered || (source != hovered && !source.IsAncestorOf(hovered)) ||
                    !source.GetGlobalRect().HasPoint(point))
                {
                    previous = null;
                    continue;
                }
                panel = TipPanel(tip);
                var rect = panel.GetGlobalRect();
                var visible = panel.IsVisibleInTree() && rect.HasArea();
                if (visible && panel == previous && rect.IsEqualApprox(bounds)) break;
                previous = visible ? panel : null;
                bounds = rect;
            }
            SaveScreenshot(name);
            var body = panel.GetNode<RichTextLabel>("%Description").GetParsedText();
            Check(expected.All(body.Contains), $"{name} shows {string.Join(", ", expected)} in {body}");
            Check(owner.GetViewportRect().Encloses(panel.GetGlobalRect()) && !panel.GetGlobalRect().Intersects(owner.GetGlobalRect()),
                $"{name} is on screen beside its owner");
            return body;
        }

        static Control Reward(Control room, int index) =>
            room.FindChild("RoomRewards", true, false).GetChild<Control>(index);

        static Node? Flask(Control room) => room.FindChild("PotionDrop", true, false);
        static string PotionDraw(string rarity, int number) => Comparison("Reward pool") + "\n" +
            Comparison("{0} · Potion {1}", Comparison(rarity), number);
        static async Task CheckDrop(Control room, string name, string check, string draw, int floor)
        {
            Check(Flask(room) == null, $"{name} has no separate flask");
            var reward = Reward(room, 0);
            var tip = await Inspect(reward, name);
            Check(tip.StartsWith(check + "\n" + draw + "\n", StringComparison.Ordinal), $"{name} combines the check and the draw on the potion");
            Floors((floor, floor), 3);
        }
        var expectedSeed = scenario switch
        {
            "potion-discard" or "permanent-ordinals" => "ORDINAL52976",
            "potion-cards" => "FLASK378",
            "potion-grants" => "BELT981556",
            "dish-ordinals" => "BELT357",
            "compass-ordinals" => "BOOTSCOMPASS197",
            _ when IsRoomProbe(scenario) => "SEEDLINEIRONCLADFAST3",
            "transform-ordinals" => "LEAFDRAW31",
            "decisions-unclaimed" => "DOCKS7",
            "reward-ordinals" => "CANDYGEM2330",
            _ => throw new ArgumentException($"Unknown reward probe '{scenario}'.")
        };
        Check(pair.Length == 2 && pair.All(run => (string?)run["seed"] == expectedSeed), $"{scenario} uses {expectedSeed}");
        async Task Position(int act, int point, string name, params string[] expected)
        {
            var room = await Room(act, point, name);
            var text = Comparison("Act {0} · {1}", act + 1, string.Join("\n", expected));
            await Inspect((Control)room.FindChild("RoomPosition", true, false), name, text);
        }
        static Control Card(Control room, string id) =>
            Descendants(room).OfType<NCard>().Single(c => c.Model!.Id.Entry == id).GetParent<Control>();

        if (scenario == "decisions-unclaimed")
        {
            var anger = Descendants(screen.FindChild("CardSlots1", true, false)).OfType<ComparisonCardRow>()
                .Where(c => c.CardId.Entry == "ANGER").ToArray();
            Check(anger.Select(c => (c.Upgrade, c.Title.GetThemeColor("font_color") == StsColors.purple))
                .SequenceEqual([(0, false), (1, false), (0, true), (1, true)]),
                "Final shows Anger as original, upgraded, enchanted, then upgraded and enchanted");
            await Screenshot("final-card-variants");
            var room = await Room(1, 1, "unclaimed-gold", 1);
            var caption = $"13 {Comparison("Gold")} · {Comparison("Unclaimed")}";
            var gold = Descendants(room).OfType<PanelContainer>().Single(p => p.AccessibilityName == caption);
            Check(!Descendants(room).OfType<Label>().Any(l => l.Text == Comparison(RunComparisonOffer.HopperEscape)),
                "leaving the Hopper rewards unclaimed is not an escape");
            Check(gold.GetChild<Label>(0).Text == caption && room.GetGlobalRect().Encloses(gold.GetGlobalRect()),
                "the unclaimed gold reward shows its amount, unit and status inside the room");
            await Inspect(gold, "unclaimed-gold-tip", Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 5, 13));
            foreach (var (side, act, point) in new[] { (0, 1, 10), (1, 2, 1) })
            {
                var name = $"enchanted-offer-{side}";
                await Inspect(Card(await Room(act, point, name, side), "SHRUG_IT_OFF"), name);
                var body = TipPanel(VisibleTips().Single()).GetNode<RichTextLabel>("%Description");
                CheckRewardFloors(body, (28, 35), optionsDiffer: true);
                Check(body.GetLineCount() == 3, "the muted note fits beside both floors");
            }
            await CheckUnclaimedCards(screen);
            return "decisions-unclaimed";
        }
        if (scenario is "dish-ordinals" or "potion-grants")
        {
            static Control[] Dishes(Control room) =>
                Descendants(room).OfType<Control>().Where(c => c.Name == "DishPosition").ToArray();
            var room = await Room(0, 3, "conveyor");
            var chef = new MegaCrit.Sts2.Core.Localization.LocString("events", "ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF.title").GetFormattedText();
            Check(!Descendants(room).OfType<Label>().Any(l => l.Text == chef) && !Descendants(room).Any(c => c.Name == "ChoiceDivider"),
                "buying dishes hides Observe Chef and leaves no divider");
            var dishes = Dishes(room);
            Check(dishes.Length == 5, "five random dishes, no tip on the fixed Salad or the locked final offer");
            int[] numbers = [1, 3, 5, 6, 7];
            for (int i = 0; i < numbers.Length; i++)
                await Inspect(dishes[i], $"dish-{numbers[i]}", Comparison("Dish {0}", numbers[i]));
            var other = await Room(0, 3, "conveyor-declined", 1);
            Check(Descendants(other).OfType<Label>().Count(l => l.Text == chef) == 1 && !Descendants(other).Any(c => c.Name == "ChoiceDivider"),
                "choosing Observe Chef keeps it beside the declined dish without a divider");
            var declined = Dishes(other);
            await Inspect(declined.Single(), "dish-declined", Comparison("Dish {0}", 1));
            if (scenario == "dish-ordinals")
            {
                await DismissRoom("Rooms tab");
                Click(((Control)screen.FindChild("DecisionTabRooms", true, false)!).GetGlobalRect().GetCenter());
                Move(new(20, 20));
                await Screenshot("decisions-dishes");
                CheckRepeatedChoices(screen, "ENDLESS_CONVEYOR", 6);
                var lane = screen.FindChild("DecisionScrollRooms", true, false)!.GetChild(0).GetChild(1);
                var neow = lane.GetChildren().OfType<PanelContainer>().First();
                foreach (var id in new[] { "RELIC.WHETSTONE", "RELIC.CLOAK_CLASP" })
                {
                    var icon = Descendants(lane).OfType<TextureRect>().Single(c => c.AccessibilityName == RunComparisonScreen.DecisionName(id));
                    Check(neow.IsAncestorOf(icon), $"the confirmed Large Capsule reward {id} appears only beside Neow's choice");
                }
                return scenario;
            }
        }
        if (scenario is "potion-cards" or "potion-grants" or "potion-effects" or "potion-discard")
        {
            async Task Effect(int act, int point, string name, string label, int side = 0, int number = 1, string? chosen = null, params string[] cards)
            {
                var room = await Room(act, point, name, side);
                var owner = Descendants(room).OfType<Control>().Single(c => c.Name == "PotionEffect");
                var expected = Comparison(label, number);
                var titles = cards.Select(id => ModelDb.GetById<CardModel>(new("CARD", id)).Title).ToArray();
                if (titles.Length > 0) expected += "\n" + string.Join(" / ", titles);
                Check(await Inspect(owner, name) == expected, $"{name} shows only the recorded effect and card names in order");
                if (titles.Length == 0) return;
                var markup = TipPanel(VisibleTips().Single()).GetNode<RichTextLabel>("%Description").Text;
                var line = string.Join("[color=#aeb7c4] / [/color]", titles.Select((title, i) =>
                    $"[color=#{(cards[i] == chosen ? "99df9e" : "ffffff")}]{title}[/color]"));
                Check(markup.EndsWith(line, StringComparison.OrdinalIgnoreCase), $"{name} colors only {chosen ?? "no card"} green in {markup}");
            }
            if (scenario == "potion-cards")
            {
                await Effect(0, 2, "effect-cards", "Used · Effect {0}", 0, 1, null, "HEADBUTT", "ANGER", "WHIRLWIND");
                await Effect(0, 1, "effect-cards-first", "Used · Effect {0}", 1, 1, "ANGER", "HEADBUTT", "ANGER", "WHIRLWIND");
                await Effect(0, 2, "effect-cards-second", "Used · Effect {0}", 1, 2, "UPPERCUT", "DISMANTLE", "THUNDERCLAP", "UPPERCUT");
            }
            else if (scenario == "potion-grants")
            {
                await Effect(0, 2, "effect-grants", "Used · Effect {0}", 1, 1, null, "MOLTEN_FIST", "TAUNT", "BARRICADE");
                await CheckDecisionNotices(screen, scenario);
            }
            else if (scenario == "potion-discard")
                await Effect(2, 12, "effect-discard", "Discarded or traded · Effect {0}");
            else
            {
                await Effect(1, 11, "effect-attack", "Used · Effect {0}");
                await Effect(2, 14, "effect-power", "Used · Effect {0}");
                return "potion-effects";
            }
            return scenario;
        }
        if (scenario == "compass-ordinals")
        {
            await Position(1, 2, "compass-event", Comparison("Ordinary event {0}", 1));
            return "compass-ordinals";
        }
        if (scenario == "event-ordinals")
        {
            Check((await Room(0, 0, "event-ancient")).FindChild("RoomPosition", true, false) == null, "Ancients have no event number");
            await Position(0, 2, "event-first", Comparison("? roll {0}", 1), Comparison("Ordinary event {0}", 1));
            await Position(1, 12, "event-second", Comparison("? roll {0}", 3), Comparison("Ordinary event {0}", 2));
            await Position(2, 8, "event-third", Comparison("? roll {0}", 4), Comparison("Ordinary event {0}", 3));
            return "event-ordinals";
        }
        if (scenario == "unknown-ordinals")
        {
            await Position(0, 2, "unknown-event", Comparison("? roll {0}", 1));
            await Position(0, 4, "unknown-fight", Comparison("? roll {0}", 2), Comparison("Normal fight {0}", 2));
            await Position(1, 4, "unknown-reset", Comparison("? roll {0}", 1));
            await Position(2, 11, "unknown-chest", Comparison("? roll {0}", 5));
            return "unknown-ordinals";
        }
        if (scenario == "fight-ordinals")
        {
            await Position(0, 4, "fight-unknown", Comparison("? roll {0}", 2), Comparison("Normal fight {0}", 2));
            await Position(0, 6, "fight-normal", Comparison("Normal fight {0}", 3));
            await Position(1, 1, "fight-reset", Comparison("Normal fight {0}", 1));
            await Position(0, 7, "fight-fourth", Comparison("Normal fight {0}", 4));
            await Position(0, 13, "fight-second-elite", Comparison("Elite {0}", 2));
            await Position(1, 7, "fight-elite", Comparison("Elite {0}", 1));
            await Position(1, 13, "fight-fourth-elite", Comparison("Elite {0}", 4));
            Check((await Room(0, 16, "fight-boss")).FindChild("RoomPosition", true, false) == null, "boss has no position");
            return "fight-ordinals";
        }
        if (scenario == "potion-checks")
        {
            var miss = await Room(0, 1, "drop-miss");
            var slot = Reward(miss, 0);
            Check(Flask(miss) == slot, "a missed check occupies the potion reward slot");
            await Inspect(slot, "drop-miss", Comparison("Check {0} · {1}", 1, Comparison("No drop")));
            await CheckDrop(await Room(0, 6, "drop-hit"), "drop-hit",
                Comparison("Check {0} · {1}", 3, Comparison("Dropped")), PotionDraw("Uncommon", 1), 7);
            var skipped = await Room(1, 3, "drop-skipped");
            Check(Reward(skipped, 0).GetMeta("outcome").AsString() == "skipped", "a dropped potion can be skipped");
            await CheckDrop(skipped, "drop-skipped",
                Comparison("Check {0} · {1}", 10, Comparison("Dropped")), PotionDraw("Uncommon", 3), 21);
            return "potion-checks";
        }
        if (scenario is "permanent-ordinals" or "transform-ordinals")
        {
            var ironclad = ModelDb.AllCharacters.Single(c => c.Id.Entry == "IRONCLAD");
            var pool = Comparison("{0} pool", ironclad.Title.GetFormattedText());
            if (scenario == "transform-ordinals")
            {
                var neowPicks = Descendants(screen).OfType<ComparisonRelicSlot>()
                    .Where(r => r.RelicId.Entry is "LEAFY_POULTICE" or "ARCANE_SCROLL").ToArray();
                Check(neowPicks.Length == 2 && neowPicks.All(r => r.AccessibilityName.StartsWith('×')), "both Neow alternatives are marked");
                for (int side = 0; side < 2; side++)
                {
                    await Hover(neowPicks[side], $"neow-alternative-{side}");
                    CheckRoundedHighlight(neowPicks[1 - side]);
                }
                static Label Change(Control room, string id) => Descendants(room).OfType<Label>()
                    .Single(l => l.Text.EndsWith(" → " + ModelDb.GetById<CardModel>(new("CARD", id)).Title));
                var first = Comparison("{0} · Card {1}", pool, 1);
                var second = Comparison("{0} · Card {1}", pool, 2);
                await Inspect(Card(await Room(0, 0, "transform-pyre"), "PYRE"), "transform-pyre", first);
                Floors((1, 1), 3);
                await Inspect(Card(await Room(0, 0, "transform-shared", 1), "PYRE"), "transform-shared", first);
                Floors((1, 1));
                await Inspect(Card(await Room(0, 0, "transform-anger"), "ANGER"), "transform-anger", second);
                Floors((1, null), 3);
                await Inspect(Change(await Room(0, 0, "transform-label"), "ANGER"), "transform-label", second);
                var fixedTip = await Inspect(Change(await Room(0, 2, "transform-fixed"), "TORIC_TOUGHNESS"), "transform-fixed");
                Check(!fixedTip.Contains(pool), "fixed transformations stay unnumbered");
                await CheckDecisionNotices(screen, scenario);
                return "transform-ordinals";
            }
            static bool IsWax(TextureRect icon) =>
                icon.Material is ShaderMaterial material && material.GetShaderParameter("is_wax").AsBool();
            var lostMask = (ComparisonRelicSlot)screen.FindChild("Relic1_RED_MASK", true, false)!;
            await Hover(lostMask, "wax-inventory");
            Check(IsWax(lostMask.GetChild<TextureRect>(0)) && IsWax(TipPanel(VisibleTips().Single()).GetNode<TextureRect>("%Icon")),
                "the traded Red Mask keeps its wax appearance in Inventory and its preview");
            var toyRoom = await Room(1, 0, "toy-box");
            Check(Descendants(toyRoom.FindChild("RoomRewards", true, false)).OfType<TextureRect>().Count(IsWax) == 5,
                "Toy Box shows all five wax relics in room details");
            var ranwid = await Room(2, 11, "ranwid");
            var (give, potion, gold, mask, fork) = MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language switch
            {
                "zhs" => ("给他", "攻击药水", "给他100金币", "蜡制红面具", "音叉"),
                "zht" => ("給予", "攻擊藥水", "給予 100 枚金幣", "蠟製紅面具", "音叉"),
                _ => ("Give ", "Attack Potion", "Give 100 Gold", "Wax Red Mask", "Tuning Fork")
            };
            string[] titles = [give + potion, gold, give + mask, give + fork];
            Check(Descendants(ranwid).OfType<Label>().Select(l => l.Text).Where(titles.Contains)
                .SequenceEqual([titles[0], titles[1], titles[3]]), "Ranwid's room shows native titles with the offered items and gold amount");
            var wax = await Room(2, 9, "ranwid-wax", 1);
            Check(Descendants(wax).OfType<Label>().Any(l => l.Text == titles[2]), "Ranwid identifies the wax copy in the other room");
            var payment = Descendants(wax).OfType<TextureRect>().Single(i => i.AccessibilityName == mask);
            Check(IsWax(payment), "the removal in Ranwid's room shows the wax payment");
            CheckTrashCorner(payment.GetParent<PanelContainer>());
            var bin = payment.GetNode<TextureRect>("TrashMark").Texture;
            for (var side = 0; side < 2; side++)
            {
                var deck = screen.FindChild($"CardSlots{side}", true, false);
                var color = side == 0 ? ComparisonUi.Gold : ComparisonUi.Blue;
                Check(deck.FindChild("DifferenceCopies", true, false) is TextureRect copies &&
                    copies.Texture == ComparisonUi.Marks.Copies && copies.Modulate == color,
                    $"Final uses the shared copies texture in run {side}'s color");
                Check(deck.FindChild("DifferenceUpgrade", true, false) is TextureRect { FlipV: false } upgrade &&
                    upgrade.Texture == ComparisonUi.Marks.Upgrade && upgrade.Modulate == color,
                    $"Final uses the shared upgrade chevrons in run {side}'s color");
            }
            var doubt = Descendants(screen.FindChild("CardSlots1", true, false)).OfType<ComparisonCardRow>()
                .Single(c => c.CardId.Entry == "DOUBT");
            var back = doubt.GetChild<TextureRect>(0);
            Check(doubt.FindChild("UniqueMark", true, false) is TextureRect plus && plus.Rotation == 0 &&
                plus.Modulate == ComparisonUi.Blue && OpacityWithin(plus, doubt) == 1 &&
                OpacityWithin(back, doubt) == RemovedIcon.A && OpacityWithin(back.GetChild<ComparisonCardFace>(0), doubt) == RemovedIcon.A &&
                doubt.AccessibilityName.StartsWith("+ ") && doubt.Title.GetNodeOrNull<Control>("DifferenceRemoved") == null,
                "only one run had Doubt, so its dimmed card has a bright plus and no trash can");
            var strike = Descendants(screen.FindChild("CardSlots0", true, false)).OfType<ComparisonCardRow>()
                .Single(c => c.CardId.Entry == "STRIKE_IRONCLAD");
            var trash = strike.Title.GetNode<TextureRect>("DifferenceRemoved");
            Check(trash.Texture == bin && trash.Modulate == ComparisonUi.Gold &&
                strike.Title.GetNode<Label>("LostCount").GetGlobalRect().End.X < trash.GlobalPosition.X &&
                strike.GetGlobalRect().Encloses(trash.GetGlobalRect()), "Strike's gold trash can fits after its loss count and inside the row");
            Move(payment.GetGlobalRect().GetCenter());
            await Delay(.3);
            CheckRelicHighlight(screen, "Relic1_RED_MASK");
            await CheckDrop(await Room(0, 8, "drop-forced"), "drop-forced",
                Comparison("Guaranteed drop"), PotionDraw("Uncommon", 1), 9);
            await Inspect(Card(await Room(0, 0, "addition-scroll"), "FEED"), "addition-scroll",
                Comparison("{0} · Card {1}", pool, 4));
            await Inspect(Card(await Room(0, 0, "addition-bones", 1), "FEED"), "addition-bones",
                Comparison("{0} · Card {1}", pool, 4));
            Floors((1, 1));
            await Inspect(Card(await Room(0, 0, "addition-fixed", 1), "NEOWS_FURY"), "addition-fixed");
            Floors(null);
            await Inspect(Card(await Room(0, 0, "addition-curse", 1), "DOUBT"), "addition-curse",
                Comparison("{0} · Card {1}", Comparison("Curse pool"), 3));
            Floors((null, 1));
            await DismissRoom("Ranwid");
            Click(((Control)screen.FindChild("SwapRuns", true, false)!).GetGlobalRect().GetCenter());
            await WaitForComparison(screen);
            var swappedStrike = Descendants(screen.FindChild("CardSlots1", true, false)).OfType<ComparisonCardRow>()
                .Single(c => c.CardId.Entry == "STRIKE_IRONCLAD");
            var swappedTrash = swappedStrike.Title.GetNode<TextureRect>("DifferenceRemoved");
            Check(swappedTrash.Texture == bin && swappedTrash.Modulate == ComparisonUi.Blue,
                "Strike's trash can follows its run and turns blue after swapping");
            Click(((Control)screen.FindChild("DecisionTabRooms", true, false)!).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await Delay(.4);
            var page = (ScrollContainer)screen.FindChild("DecisionScrollRooms", true, false)!;
            var lane = page.GetChild(0).GetChild(1);
            var neow = lane.GetChildren().OfType<PanelContainer>().First();
            await Screenshot("neow-ancient");
            var torment = RunComparisonScreen.DecisionName("RELIC.NEOWS_TORMENT");
            var scroll = RunComparisonScreen.DecisionName("RELIC.ARCANE_SCROLL");
            var bonesIcons = Descendants(lane).OfType<TextureRect>().Where(c =>
                c.AccessibilityName == scroll || c.AccessibilityName == torment).ToArray();
            Check(bonesIcons.Length == 3 && bonesIcons.Count(c => c.AccessibilityName == scroll) == 2 &&
                bonesIcons.All(neow.IsAncestorOf),
                "Neow shows the mandatory Bones gains beside the choice, including the scroll also offered directly");
            var cards = Descendants(neow).OfType<Label>().Where(l => l.Name == "DecisionCardName").Select(l => l.Text);
            Check(cards.SequenceEqual(new[] { "CARD.FEED", "CARD.NEOWS_FURY", "CARD.DOUBT", "CARD.FEED" }
                .Select(RunComparisonScreen.DecisionName)), "Neow shows Feed from both scrolls and the other Bones card grants");
            var row = EventSteps(screen, RunComparisonScreen.DecisionName("EVENT.RANWID_THE_ELDER")).Single();
            page.ScrollVertical += Mathf.RoundToInt(row.GetGlobalRect().GetCenter().Y - page.GetGlobalRect().GetCenter().Y);
            await Screenshot("ranwid-decisions");
            await CheckOfferTip(row, "offer-partial", "Offers differ. Choices partly match.");
            var payments = Choices(row);
            Check(payments.Select(c => Descendants(c).OfType<Label>().First().Text).SequenceEqual(titles) &&
                payments.Select(c => Descendants(c).OfType<TextureRect>().SingleOrDefault()?.AccessibilityName)
                    .SequenceEqual([potion, null, mask, fork]),
                "Ranwid's comparison shows native titles for both runs and keeps the payment icons");
            Check(IsWax(Descendants(payments[2]).OfType<TextureRect>().Single()) &&
                !IsWax(Descendants(payments[3]).OfType<TextureRect>().Single()),
                "Ranwid shows wax on the Red Mask but not the Tuning Fork");
            var gains = Descendants(row).OfType<TextureRect>().Where(c => c.Name == "DecisionRelicIcon" &&
                !payments.Any(p => p.IsAncestorOf(c))).ToArray();
            Check(gains.Select(c => c.AccessibilityName).SequenceEqual(
                    new[] { "STRAWBERRY", "BRONZE_SCALES", "BRONZE_SCALES", "ODDLY_SMOOTH_STONE" }
                        .Select(id => RunComparisonScreen.DecisionName("RELIC." + id))) &&
                gains.Select(c => c.GlobalPosition.Y).Distinct().Count() == 1,
                "Ranwid keeps both pairs of confirmed gains together after the options");
            var toyBox = RunComparisonScreen.DecisionName("RELIC.TOY_BOX");
            var box = lane.GetChildren().OfType<PanelContainer>().Single(r =>
                Descendants(r).OfType<Label>().Any(l => l.Text == toyBox));
            page.ScrollVertical += Mathf.RoundToInt(box.GetGlobalRect().GetCenter().Y - page.GetGlobalRect().GetCenter().Y);
            await Screenshot("toy-box");
            var waxIcons = Descendants(box).OfType<TextureRect>().Where(c => c.Name == "DecisionRelicIcon").ToArray();
            static Texture2D[] Wax(JsonObject run) => run["map_point_history"]![1]![0]!["player_stats"]![0]!["relic_choices"]!
                .AsArray().Skip(1).Select(c => ModelDb.GetById<RelicModel>(ModelId.Deserialize((string)c!["choice"]!)).Icon).ToArray();
            var left = Wax(pair[1]);
            var right = Wax(pair[0]);
            var shared = left.SequenceEqual(right);
            Check(waxIcons.All(IsWax) && waxIcons.Select(i => i.Texture).SequenceEqual(shared ? left : left.Concat(right)) &&
                waxIcons.Select(i => i.GlobalPosition.Y).Distinct().Count() == 1 &&
                Descendants(box).OfType<TextureRect>().Single(c => c.Name == "DecisionMark").AccessibilityName ==
                    Comparison(shared ? "Match" : "Choice"), "Toy Box shows wax relics and one verdict for the recorded pickup order");
            Move(waxIcons[0].GetGlobalRect().GetCenter());
            await Screenshot("toy-box-hover");
            Check(IsWax(TipPanel(VisibleTips().Single()).GetNode<TextureRect>("%Icon")), "the Toy Box preview uses the wax icon");
            return "permanent-ordinals";
        }

        Check(Flask(await Room(0, 1, "drop-unknown")) == null, "no drop evidence shows no flask");
        await Inspect(Reward(await Room(0, 10, "relic-elite"), 0), "relic-elite", Comparison("Reward pool"),
            Comparison("{0} · Relic {1}", Comparison("Uncommon"), 2));
        CheckRelicHighlight(screen, "Relic0_HORN_CLEAT");
        Floors((11, 11));
        await Inspect(Reward(await Room(1, 13, "relic-shifted"), 0), "relic-shifted", Comparison("Reward pool"));
        Floors((31, 40));
        await Inspect(ShopStock(await Room(0, 3, "relic-shop"), 0, 0), "relic-shop", Comparison("Shop pool"),
            Comparison("{0} · Relic {1}", Comparison("Rare"), 1));
        var stockTip = TipPanel(VisibleTips().Single());
        Floors(null);
        Check(stockTip.GetNode<Label>("%Title").GetThemeColor("font_color") == Colors.White &&
            stockTip.GetNode<RichTextLabel>("%Description").Text.Contains("[color=#ffffff]1[/color]"),
            "an unbought relic and its draw number are white");
        CheckRelicHighlight(screen, null);
        await Inspect(ShopStock(await Room(1, 3, "relic-bought", 1), 0, 1), "relic-bought", Comparison("Shop pool"));
        Check(TipPanel(VisibleTips().Single()).GetNode<Label>("%Title").GetThemeColor("font_color").ToHtml(false) == "99df9e",
            "a purchased relic has a green title");
        CheckRelicHighlight(screen, "Relic1_PARRYING_SHIELD");
        var exclusive = await Inspect(ShopStock(await Room(1, 3, "relic-exclusive"), 0, 2), "relic-exclusive");
        Check(exclusive == Comparison("Shop {0} · Exclusive relic", 2), "the exclusive relic uses just the shop number");

        var unknown = await Inspect(Reward(await Room(0, 1, "potion-first"), 0), "potion-first");
        Check(unknown.StartsWith(PotionDraw("Common", 1) + "\n", StringComparison.Ordinal), "a missing check leaves the draw without a check");
        Floors((2, 2));
        await Inspect(Reward(await Room(1, 1, "potion-shifted"), 0), "potion-shifted", PotionDraw("Uncommon", 2));
        Floors((19, 18));
        await Inspect(Reward(await Room(0, 10, "potion-elite"), 1), "potion-elite", Comparison("Reward pool"),
            Comparison("{0} · Potion {1}", Comparison("Common"), 3));
        foreach (var (act, point, visit) in new[] { (0, 3, 1), (2, 2, 3) })
        {
            var name = $"potion-shop-{visit}";
            var room = await Room(act, point, name);
            var cells = Enumerable.Range(0, 3).Select(i => ShopStock(room, 1, i)).ToArray();
            var content = await Inspect(cells[0], name);
            Check(content == Comparison("Shop {0} · Potions", visit), "the potion row uses just the shop number");
            var shared = VisibleTips().Single();
            var title = shared.GetNode("textHoverTipContainer").GetChild(0).GetNode<Label>("%Title");
            Check(title.Text == string.Join(" / ", cells.Select(c => Descendants(c).OfType<TextureRect>().First().AccessibilityName)),
                "the shared tip lists all three potions in shelf order");
            for (var i = 1; i < cells.Length; i++)
            {
                var rect = cells[i].GetGlobalRect();
                Move(new((cells[i - 1].GetGlobalRect().End.X + rect.Position.X) / 2, rect.GetCenter().Y));
                await Delay(.1);
                Check(VisibleTips().Single() == shared, "the potion tip stays open between cells");
                Move(rect.GetCenter());
                await Delay(.1);
                Check(VisibleTips().Single() == shared, "the potion tip stays open across cells");
            }
        }

        static Control Gain(Control room) => Descendants(room.FindChild("RoomVitals", true, false))
            .OfType<Control>().Single(c => c.AccessibilityName == Comparison("Gained"));

        await Inspect(Gain(await Room(0, 1, "gold-normal")), "gold-normal",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 1, 10));
        await Inspect(Gain(await Room(0, 10, "gold-elite")), "gold-elite",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Elite"), 1, 38));
        await Inspect(Gain(await Room(1, 1, "gold-next-act")), "gold-next-act",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 6, 20));
        var blocked = (await Room(0, 6, "gold-blocked", 1)).FindChild("RoomVitals", true, false);
        await Inspect(blocked.GetChild<Control>(1), "gold-blocked",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 2, 10));

        await Inspect(Reward(await Room(0, 9, "chest-relic"), 0), "chest-relic", Comparison("Chest {0}", 1),
            Comparison("{0} · Relic {1}", Comparison("Uncommon"), 1));
        CheckRelicHighlight(screen, "Relic0_LASTING_CANDY");
        await Inspect(Gain(await Room(0, 9, "chest-gold")), "chest-gold",
            Comparison("{0} · {1} gold", Comparison("Chest {0}", 1), 46));
        await Inspect(Reward(await Room(1, 8, "chest-second"), 0), "chest-second", Comparison("Chest {0}", 2),
            Comparison("{0} · Relic {1}", Comparison("Common"), 1));

        var ancient = await Room(1, 0, "ancient-pin");
        Click(((Control)ancient.FindChild("PinRoom0", true, false)).GetGlobalRect().GetCenter());
        await Delay(.3);
        var pinned = screen.GetNode<Control>("PinnedRooms/RoomPanel0");
        var route = (Control)screen.FindChild("SharedMap_1_0", true, false);
        route.GrabFocus();
        await Delay(.3);
        var choices = Descendants(pinned).OfType<GridContainer>().First(g => g.HasMeta("offer_items"));
        Move(choices.GetChild<Control>(0).GetGlobalRect().GetCenter());
        await Screenshot("relic-ancient-pinned", .3);
        CheckRelicHighlight(screen, "Relic0_PRISMATIC_GEM");
        foreach (var entry in new[] { true, false })
        {
            foreach (var pressed in new[] { true, false })
                PointerViewport.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = pressed }, true);
            await WaitForComparison(screen);
            Check((screen.FindChild("InventoryFloor", true, false) != null) == entry, "controller toggles the displayed inventory");
            CheckRelicHighlight(screen, entry ? null : "Relic0_PRISMATIC_GEM");
        }
        Move(choices.GetChild<Control>(1).GetGlobalRect().GetCenter());
        await Delay(.2);
        CheckRelicHighlight(screen, null);
        return "reward-ordinals";
    }
}
