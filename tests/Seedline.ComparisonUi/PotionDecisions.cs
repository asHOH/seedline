using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private static async Task CheckDropBandReflow(Control shifted, VBoxContainer bands)
    {
        // Move a wrap to the next strip without resizing the group.
        var first = bands.GetChild<Control>(0);
        var second = bands.GetChild<Control>(1);
        var minimum = first.CustomMinimumSize;
        first.CustomMinimumSize = minimum + Vector2.Down * 20;
        await Delay(.2);
        var size = bands.Size;
        second.CustomMinimumSize = first.CustomMinimumSize;
        first.CustomMinimumSize = minimum;
        await Delay(.2);
        var edge = new Vector2(bands.GlobalPosition.X + 5, (first.GetGlobalRect().End.Y + second.GlobalPosition.Y) / 2);
        var brightness = BrightnessAt(edge);
        Move(edge + Vector2.Down * 8);
        await Delay(.2);
        var lit = shifted.GetNode<Control>("DropBand1").SelfModulate != Colors.White;
        Check(bands.Size == size && brightness > .22f && lit,
            $"separator and hover follow a moved strip boundary (size {size} to {bands.Size}, brightness {brightness}, lit {lit})");
        Move(new(20, 20));
        second.CustomMinimumSize = minimum;
        await Delay(.2);
    }

    private static float[] PotionOpacities(Control r) => Descendants(r).OfType<TextureRect>().Where(ItemIcon)
        .Select(icon => OpacityWithin(icon, r)).ToArray();

    private static bool HasTrace(int from, int to, string action) =>
        Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetNode<RichTextLabel>("%Description")
            .GetParsedText().Contains($"{from} {NoticeText.Comparison("Gained")} – {to} {NoticeText.Comparison(action)}");

    // Both short pairs, before filtering or swapping. The branch has a spare shop slot.
    private static PanelContainer CheckPotionActions(PanelContainer[] actions, string scenario, SavedRun[] histories)
    {
        var eliteUse = actions.Single(r => Values(r) is ["12", "7", _, _, _]);
        var used = NoticeText.Comparison("Used");
        var discard = NoticeText.Comparison("Discarded");
        Check(actions.All(r => Descendants(r).OfType<TextureRect>().All(t =>
                t.Name == "DecisionRoom" || t.Name == "DecisionPotionIcon" || t.Name == "DropChoiceMark" ||
                t.Name == "TrashMark" || t == Mark(r))),
            "potion rows keep room, potion and comparison icons without a separate combat marker");
        Check(Values(eliteUse) is ["12", "7", "—", var verb, _] && verb == used &&
            actions.Any(r => Values(r) is [_, _, var a, _, "—"] && a == used) &&
            actions.All(r => !Values(r).Contains(NoticeText.Comparison("None"))),
            "absent uses show a dash alone on either side");
        string PotionName(string id) => SaveUtil.PotionOrDeprecated(new("POTION", id)).Title.GetFormattedText();
        var cure = PotionName("CURE_ALL");
        var powerPotion = PotionName("POWER_POTION");
        var acquired = NoticeText.Comparison("Gained");
        DecisionComparison.Detail SamePickup() => new(0, Potions: [new("Gained", cure,
            [new(cure, new JsonObject { ["id"] = "POTION.CURE_ALL" }, Trace: new(7, 14, "Used"))])]);
        var twin = new DecisionComparison.Line(DecisionComparison.Section.PotionRewards, DecisionComparison.Difference.Match,
            7, cure, 7, cure, SamePickup(), SamePickup());
        var twinTargets = new RunComparisonScreen.DecisionTargets(histories[0], histories[1], twin);
        var twinRow = RunComparisonScreen.DecisionRow(twin, 0, [], [], twinTargets);
        Check(twinTargets.Cells is [var sharedIcon] &&
            sharedIcon.TraceText() == $"\n[color=#{Colors.White.ToHtml(false)}]7 {acquired} – 14 {used}[/color]",
            "two identical pickup and use links share one neutral line in the potion tip");
        twinRow.Free();
        if (scenario == "decisions-branch")
            Check(actions.Any(r => Values(r).SequenceEqual(["37", "37", acquired, powerPotion,
                acquired, powerPotion, cure, discard, PotionName("BLOCK_POTION")]) && Is(r, "Partial") &&
                PotionOpacities(r) is [1, 1, 1, .45f]),
                "a spare slot leaves the muted discard separate from the recorded purchases");
        else
        {
            var shop = actions.Single(r => Values(r) is ["37", ..] && Values(r).Contains("36"));
            Check(actions.Count(r => Values(r).SequenceEqual(["20", "21", "—", acquired, PotionName("DEXTERITY_POTION")]) &&
                    Is(r, "Choice")) == 1, "the second shop shows the Dexterity Potion purchase once without a replacement arrow");
            Check(actions.Where(r => Is(r, "Extra") && Values(r).Contains(used)).SelectMany(Values).SequenceEqual([
                    "", "11", "—", used, PotionName("BLOCK_POTION"),
                    "", "44", "—", used, PotionName("FIRE_POTION")]),
                "uses in fights unique to the route keep the recorded potion and floor");
            Check(actions.Where(r => Is(r, "Extra") && Values(r).Contains(acquired)).SelectMany(Values).SequenceEqual([
                    "", "35", "—", acquired, PotionName("DUPLICATOR"),
                    "", "40", "—", acquired, PotionName("FIRE_POTION"),
                    "", "45", "—", acquired, PotionName("COLORLESS_POTION")]),
                "the three extra pickups show their own floors and no invented miss in the other run");
            Check(Values(shop).SequenceEqual(["37", "36", acquired, powerPotion, "←", discard, cure,
                acquired, cure, powerPotion, "←", discard, PotionName("DUPLICATOR"), cure]) && Is(shop, "Partial") &&
                PotionOpacities(shop) is [1, .45f, 1, 1, .45f, .45f],
                "the third shop groups replacements once per run and mutes every discarded potion");
        }
        return eliteUse;
    }

    private static (PanelContainer Row, VBoxContainer Bands) CheckPotionDropLayout(Control screen,
        string scenario, PanelContainer[] actions)
    {
        var skip = NoticeText.Comparison("Skip");
        var used = NoticeText.Comparison("Used");
        var miss = NoticeText.Comparison("No drop");
        var shifted = actions.Single(r => r.FindChild("DropShift", true, false) != null);
        var early = $"({NoticeText.Comparison("Early drop")})";
        var bands = (VBoxContainer)shifted.FindChild("DropShift", true, false)!;
        Check(bands.GetChildren().OfType<Control>().All(strip =>
            strip.GetGlobalRect().GetCenter().Y == shifted.GlobalPosition.Y + (strip.GetIndex() + .5f) * DecisionRowHeight),
            "each curved potion strip follows the single-line row spacing");
        Check(bands.GetChildren().OfType<Control>().All(strip =>
            Descendants(strip).OfType<Control>().Where(c => c is Label or TextureRect).All(c =>
                Math.Abs(c.GetGlobalRect().GetCenter().Y - strip.GetGlobalRect().GetCenter().Y) <= 1)),
            "shifted floors, room icons, actions, misses and marks center on each check");
        if (scenario == "decisions")
            Check(Values(bands.GetChild<Control>(bands.GetChildCount() - 1)) is ["44", var finalAction, _] && finalAction == skip,
                "the last paired skip faces a blank, not a new drop or an invented miss");
        Check(Values(shifted) is ["19", var m, "14", var start, var item, var suffix, "21", var later, var paired, "17", ..] &&
                m == miss && start == NoticeText.Comparison("Gained") && suffix == early && later == skip && item == paired &&
                Tinted(shifted, miss, new Color("aeb7c4")) && Values(shifted).Count(v => v == early) == 1 &&
                bands.GetChild(0).FindChild("DropChoiceMark", true, false) is TextureRect choice &&
                choice.AccessibilityName == NoticeText.Comparison("Choice") &&
                !actions.Any(r => Values(r) is ["21", "14", _, _, _, _]),
            "the early pickup and subsequent skip share one band, with an early suffix and one choice symbol");
        var verbs = actions.SelectMany(r => Descendants(r).OfType<Label>()).Where(l => l.Name == "PotionVerb" || l.Text == miss);
        Check(verbs.All(l => l.VerticalAlignment == VerticalAlignment.Center) &&
            verbs.Select(l => l.GetThemeFontSize("font_size")).Distinct().Count() == 1,
            "missed drops and potion verbs center their text at the same font size");
        float[] Positions(Control r) => Descendants(r).OfType<Control>()
            // Compare the action columns, not the inline arrow of a potion exchange.
            .Where(c => c.Name == "PotionVerb" || c is Label && c.GetParent() is not HFlowContainer && c.GetParent().GetParent() is not HFlowContainer ||
                ItemIcon(c) && c.GetParent().GetParent() is HFlowContainer && c.GetParent().GetIndex() == 0)
            .Select(c => c.GetGlobalRect().Position.X - r.GlobalPosition.X).Distinct().ToArray();
        var columns = Positions(actions.Single(r => Values(r) is ["14", "14", _, _, _, _]));
        Check(bands.GetChildren().OfType<Control>().All(strip =>
            Descendants(strip).OfType<Control>().Where(c => c.Name == "PotionVerb" || c is Label l && l.Text == miss)
                .All(c => c.GlobalPosition.X - shifted.GlobalPosition.X == columns[c.GlobalPosition.X < shifted.GetGlobalRect().GetCenter().X ? 2 : 4])),
            "shifted checks use the same two action columns as ordinary potion rows");
        Check(actions.All(r => Values(r).Contains(used) == (r.GlobalPosition.X < screen.Size.X / 2)),
            "only uses sit on the left, with discards, drops and skips under acquisition");
        var rows = DecisionRows(DecisionPage(screen, "Potions"));
        Check(rows.All(row => !Values(row).Contains("·")),
            "potion usage and acquisition show adjacent icons without separator dots");
        Check(rows.All(row => Descendants(row).OfType<Label>().Where(l => l.Name == "PotionVerb").All(l =>
            l.GetThemeColor("font_color") == (Is(row, "Match") ? Colors.White :
                l.GlobalPosition.X < row.GetGlobalRect().GetCenter().X + 24 ? LeftInk : RightInk))),
            "potion verbs use the run color or white for shared actions");
        Check(actions.Except([shifted]).All(r => Positions(r).SequenceEqual(Values(r) switch
        {
            [_, _, "—", ..] => columns.Where((_, i) => i != 3),
            [_, _, var label, ..] when label == miss => columns.Where((_, i) => i != 3),
            [.., "—"] => columns.Take(5),
            _ => columns
        })), "potion actions, icons and empty states line up across rooms");
        return (shifted, bands);
    }

    // The unfiltered decisions fixture is at the top of the Potions tab.
    private static async Task CheckSharedPickups(PanelContainer[] rows, PanelContainer[] actions, Control eliteUse)
    {
        var acquired = NoticeText.Comparison("Gained");
        var used = NoticeText.Comparison("Used");
        var sharedPickup = rows.Single(r => Is(r, "Match") && Values(r) is ["7", "5", ..]);
        var flask = Descendants(sharedPickup).OfType<TextureRect>().Single(ItemIcon);
        var firstUse = actions.Single(r => Values(r) is ["14", "14", ..] && Values(r).Contains(used));
        var firstIcon = Descendants(firstUse).OfType<TextureRect>().First(ItemIcon);
        var secondIcon = Descendants(eliteUse).OfType<TextureRect>().Single(ItemIcon);
        await HoverItem(flask);
        await Screenshot("decisions-shared-pickup");
        Check(Values(sharedPickup) is [_, _, var gain, _] && gain == acquired &&
            HasTrace(7, 14, "Used") && HasTrace(5, 7, "Used") && firstIcon.Scale.X > 1 && secondIcon.Scale.X > 1 &&
            firstUse.SelfModulate != Colors.White && eliteUse.SelfModulate != Colors.White,
            "one shared pickup shows both traces and highlights both uses");
        await HoverItem(firstIcon, flask);
        await WaitForIconReset(secondIcon);
        Check(flask.Scale.X > 1 && sharedPickup.SelfModulate != Colors.White && eliteUse.SelfModulate == Colors.White &&
            HasTrace(7, 14, "Used") && !HasTrace(5, 7, "Used"),
            "a single use leads back to the shared pickup without highlighting the other run’s use");
        var curePickup = rows.Single(r => Is(r, "Match") && Values(r) is ["12", "7", ..]);
        await HoverItem(Descendants(curePickup).OfType<TextureRect>().Single(ItemIcon));
        Check(HasTrace(12, 37, "Discarded") &&
            Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0)
                .GetNode<RichTextLabel>("%Description").GetParsedText().Count(c => c == '–') == 1,
            "a shared pickup with one uncertain history shows only the known trace");
    }

    private static async Task CheckPotionUsePreview(Control screen, Control eliteUse)
    {
        var radiant = SaveUtil.PotionOrDeprecated(new("POTION", "RADIANT_TINCTURE"));
        var useVerb = (Label)eliteUse.FindChild("PotionVerb", true, false)!;
        var useIcon = (TextureRect)eliteUse.FindChild("DecisionPotionIcon", true, false)!;
        Check(Math.Abs(useVerb.GetGlobalRect().GetCenter().Y - useIcon.GetGlobalRect().GetCenter().Y) <= 1,
            "the action verb lines up with the potion icon");
        await CheckItem(useIcon, "Potion", radiant.Image, "decisions-potion-used");
        Click(useIcon.GetGlobalRect().GetCenter());
        await Screenshot("decisions-potion-inspect");
        var details = Tips().Single().GetNode("textHoverTipContainer").GetChildren().Cast<Control>().ToArray();
        var detail = details[0];
        Check(details.Length == 2 && detail.GetNode<TextureRect>("%Icon").Size.X > useIcon.Size.X * 2 &&
            detail.GetNode<RichTextLabel>("%Description").GetParsedText().Contains(radiant.Rarity.ToLocString().GetFormattedText()) &&
            details.All(t => !t.GetGlobalRect().Intersects(eliteUse.GetGlobalRect()) && screen.GetGlobalRect().Encloses(t.GetGlobalRect())),
            "a potion click shows artwork, rarity and the energy tip outside the row");
        CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_11", "dfb35c", ("Map1_0_6", "67c7d8"));
    }

    private static async Task CheckPotionReplacement(Control screen, ScrollContainer list, VBoxContainer bands,
        SavedRun left, HashSet<ModelId> discovered)
    {
        var discard = NoticeText.Comparison("Discarded");
        var replacement = bands.GetChild<Control>(4);
        list.ScrollVertical += Mathf.RoundToInt(replacement.GetGlobalRect().End.Y - list.GetGlobalRect().End.Y + 30);
        await Delay(.2);
        var gained = NoticeText.Comparison("Gained");
        var attack = SaveUtil.PotionOrDeprecated(new("POTION", "ATTACK_POTION"));
        var blood = SaveUtil.PotionOrDeprecated(new("POTION", "BLOOD_POTION"));
        var partner = bands.GetChild<Control>(3);
        Check(Values(replacement) is ["38", var g, var kept, "←", var d, var old, ..] &&
            Values(partner) is [.., "27", var take, var same] &&
            d == discard && g == gained && take == gained && old == attack.Title.GetFormattedText() &&
            kept == same && kept == blood.Title.GetFormattedText() &&
            partner.GetNode<Control>("DropChoiceMark").AccessibilityName == NoticeText.Comparison("Partial"),
            "discarding Attack for Blood and taking Blood outright share one partial decision");
        var icons = Descendants(replacement).OfType<TextureRect>().Where(ItemIcon).ToArray();
        var arrow = Descendants(replacement).OfType<Label>().Single(l => l.Text == "←");
        Check(arrow.GetParent() is HBoxContainer exchange && exchange.IsAncestorOf(icons[1]) &&
            !exchange.IsAncestorOf(icons[0]) && exchange.GetChild(1) is TextureRect bin && bin.Name == "TrashMark" &&
            bin.AccessibilityName == discard && arrow.GetThemeColor("font_color") == new Color("aeb7c4") &&
            OpacityWithin(bin, replacement) == 1 && PotionOpacities(replacement) is [1, .45f, ..],
            "the gray arrow, trash mark and muted discard wrap together after the full-color pickup");
        await CheckItem(icons[0], "Potion", blood.Image, "decisions-potion-gained");
        Check(HasTrace(38, 49, "Used"), "the replacement Blood Potion leads to its final fight");
        await Screenshot("decisions-replacement-gained");
        await CheckItem(icons[1], "Potion", attack.Image, "decisions-potion-discarded");
        await WaitForIconReset(icons[0]);
        Check(HasTrace(17, 38, "Discarded"),
            "moving to the discarded Attack Potion follows only its pickup");
        await Screenshot("decisions-replacement-discarded");
        // Exercise a taller Potion Lab preview at the same lower-row anchor.
        var euphoria = SaveUtil.PotionOrDeprecated(new("POTION", "CRYSTALLINE_EUPHORIA")).ToMutable();
        euphoria.Owner = left.Previews.Owner;
        RunComparisonScreen.InspectDecisionPotion(icons[1].GetParent<Control>(), replacement.GetGlobalRect(), euphoria);
        await Delay(.3);
        var related = Tips().Single().GetNode<NHoverTipCardContainer>("cardHoverTipContainer");
        Check(related.GetChildCount() == 2 && related.GetGlobalRect().End.Y <= replacement.GlobalPosition.Y &&
            screen.GetGlobalRect().Encloses(related.GetGlobalRect()) && discovered.SetEquals(SaveManager.Instance.Progress.DiscoveredCards),
            "both potion cards fit above a low row without changing discoveries");
    }

    // After the swap, extras are on the left and matching rows are hidden.
    private static async Task CheckSwappedPotionLinks(Control screen, ScrollContainer list)
    {
        var rows = DecisionRows(list);
        var duplicate = rows.Single(r => Is(r, "Extra") && Values(r)[0] == "35");
        var pickup = Descendants(duplicate).OfType<TextureRect>().Single(ItemIcon);
        var replacement = rows.Single(r => Values(r) is ["36", "37", ..]);
        Check(replacement.Size.Y == DecisionRowHeight, "the longest exchange fits on one line at normal width");
        var discarded = Descendants(replacement).OfType<TextureRect>().Single(t => ItemIcon(t) && t.Texture == pickup.Texture);
        await HoverItem(pickup, discarded);
        Check(HasTrace(35, 36, "Discarded"), "the extra Duplication Potion traces floor 35 to its shop discard on 36");
        Check(replacement.SelfModulate != Colors.White && duplicate.SelfModulate != Colors.White,
            $"both shifted potion rows light up (pickup {duplicate.SelfModulate}, discard {replacement.SelfModulate})");
        var fire = rows.Single(r => Is(r, "Extra") && Values(r)[0] == "40");
        list.ScrollVertical += Mathf.RoundToInt(fire.GetGlobalRect().End.Y - list.GetGlobalRect().End.Y + 60);
        await Delay(.2);
        var flask = Descendants(fire).OfType<TextureRect>().Single(ItemIcon);
        var use = rows.Single(r => Is(r, "Extra") && Values(r)[0] == "44");
        var usedFlask = Descendants(use).OfType<TextureRect>().Single(ItemIcon);
        await HoverItem(flask, usedFlask);
        await Screenshot("decisions-extra-potion");
        Check(Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetNode<Label>("%Title").Text ==
            SaveUtil.PotionOrDeprecated(new("POTION", "FIRE_POTION")).Title.GetFormattedText() &&
            HasTrace(40, 44, "Used") && use.SelfModulate != Colors.White && fire.SelfModulate != Colors.White &&
            flask.Scale.X > 1 && usedFlask.Scale.X > 1,
            "after swapping and filtering, the floor 40 Fire Potion highlights its use on floor 44");
        CheckMapHighlights(Descendants(screen).ToArray(), "Map0_2_6", "dfb35c");
        await HoverItem(usedFlask, flask);
        await Screenshot("decisions-extra-use");
        Check(usedFlask.Texture == flask.Texture && use.SelfModulate != Colors.White && fire.SelfModulate != Colors.White &&
            HasTrace(40, 44, "Used") && flask.Scale.X > 1 && usedFlask.Scale.X > 1,
            "the use on floor 44 also highlights the floor 40 pickup");
        CheckMapHighlights(Descendants(screen).ToArray(), "Map0_2_10", "dfb35c");
        Move(((Control)use.FindChild("PotionVerb", true, false)!).GetGlobalRect().GetCenter());
        await WaitForIconReset(flask, usedFlask);
        Check(use.SelfModulate != Colors.White && fire.SelfModulate == Colors.White,
            "moving off the icon inside the same row clears the link and leaves the row highlighted");
    }
}
