using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunSummary;
using Difference = Seedline.DecisionComparison.Difference;
using Section = Seedline.DecisionComparison.Section;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    internal static string DecisionName(string key)
    {
        if (key == "Skipped") return Comparison("Skip");
        if (key == "Rerolled") return Comparison("Reroll");
        if (key == "Sacrificed") return Comparison("Sacrifice");
        if (key is "Attack" or "Skill" or "Power") return Enum.Parse<CardType>(key).ToLocString().GetFormattedText();
        if (key.StartsWith("rest/", StringComparison.Ordinal))
            return LocString.GetIfExists("rest_site_ui", $"OPTION_{key[5..]}.name")?.GetFormattedText() ?? Words(key[5..]);
        if (key.StartsWith("alternative/", StringComparison.Ordinal))
            return LocString.GetIfExists("card_reward_ui", $"OPTION_{key[12..].ToUpperInvariant()}.name")?.GetFormattedText() ?? key[12..];
        if (key.Contains(".pages.", StringComparison.Ordinal)) return EventOptionTitle(key);
        if (key.StartsWith("EVENT.", StringComparison.Ordinal))
            return SaveUtil.EventOrDeprecated(ModelId.Deserialize(key)).Title.GetFormattedText();
        if (key.StartsWith("ENCHANTMENT.", StringComparison.Ordinal))
            return SaveUtil.EnchantmentOrDeprecated(ModelId.Deserialize(key)).Title.GetFormattedText();
        return key.Contains('.') ? ModelName(key) : Comparison(key);
    }

    internal sealed record DecisionEntry(DecisionComparison.Line Line, PanelContainer Row, DecisionTargets Targets)
    {
        // A full shop can exceed the viewport. Keep tips next to the item and clear of its zoomed icon.
        internal Rect2 TipBounds(Control owner) =>
            Line.Section == Section.Shops ? owner.GetGlobalRect().Grow(6) : Row.GetGlobalRect();
    }

    private sealed class DecisionPage(string id, string title, string icon, params Section[][] columns)
    {
        internal readonly Section[][] Columns = columns;
        internal readonly List<DecisionEntry> Entries = [];
        internal readonly HashSet<(int Side, int Floor)> Floors = [];
        internal readonly Godot.Button Tab = Button("", "DecisionTab" + id);
        internal readonly string Title = title;
        internal readonly string IconPath = $"res://images/atlases/stats_screen_atlas.sprites/stats_{icon}.tres";
        internal readonly ScrollContainer Scroll = new()
        {
            Name = "DecisionScroll" + id,
            Visible = false,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Reserve
        };

        internal void AddFloors(DecisionComparison.Line line)
        {
            if (line.LeftFloor is int left) Floors.Add((0, left));
            if (line.RightFloor is int right) Floors.Add((1, right));
            if (line.LeftDetail.Ticket is { } a) Floors.Add((0, a.Floor));
            if (line.RightDetail.Ticket is { } b) Floors.Add((1, b.Floor));
            if (line.Shift is { } shift)
                foreach (var check in shift.Following) AddFloors(check);
        }
    }

    private sealed record DecisionSection(IEnumerable<DecisionComparison.Line> All, DecisionComparison.Line[] Measured);
    private readonly Dictionary<Section, DecisionSection> decisionSections = [];
    private readonly DecisionPage[] decisionPages =
    [
        new("Cards", "Cards", "cards", [Section.Cards]),
        new("Potions", "Potions", "potions_seen", [Section.PotionUse], [Section.PotionRewards]),
        new("Rooms", "Rooms & Rewards", "chest", [Section.Campfires, Section.Shops],
            [Section.Ancients, Section.Events, Section.Relics, Section.Rewards])
    ];
    private readonly HBoxContainer comparisonBar = Row(10);
    private readonly HBoxContainer decisionNotices = Row(18);
    private readonly Godot.Button inventoryTab = Button("", "InventoryTab");
    private readonly Godot.Button agreementButton = Button("", "RunAgreement");
    private readonly Godot.Button decisionFilter = Button("", "DecisionFilter");
    private readonly Label decisionFeedback = Text(Comparison("Experimental feature. Feedback welcome!"), 18, Muted);
    private DecisionPage? activePage;
    private Lazy<DecisionComparison.Report>? decisionLines;
    private bool differencesOnly;
    private readonly HashSet<Control> litDecisions = [];

    private void AddDecisionPages(VBoxContainer parent)
    {
        comparisonBar.Name = "ComparisonBar";
        comparisonBar.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        comparisonBar.Hide();
        parent.AddChild(comparisonBar);
        AddAgreementTip();
        comparisonBar.AddChild(BarDivider());
        AddTab(inventoryTab, "Inventory", null);
        foreach (var page in decisionPages)
        {
            page.Tab.Icon = GD.Load<Texture2D>(page.IconPath);
            AddTab(page.Tab, page.Title, page);
            parent.AddChild(page.Scroll);
            page.Scroll.ItemRectChanged += PlacePins;
        }

        comparisonBar.AddChild(BarDivider());
        static Texture2D Funnel(Color left, Color right) => SvgIcon(
            $"<g stroke-linecap='butt'><path stroke='#{left.ToHtml(false)}' d='M16 5H3L13 16V28L16 26.5'/>" +
            $"<path stroke='#{right.ToHtml(false)}' d='M16 5H29L19 16V25L16 26.5'/></g>", size: 26);
        var unfiltered = Funnel(Neutral, Neutral);
        var filtered = Funnel(Gold, Blue);
        ConfigureBarButton(decisionFilter, "Differences only");
        BindFilterTip();
        decisionFilter.Icon = unfiltered;
        decisionFilter.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        decisionFilter.CustomMinimumSize = new(40, 40);
        decisionFilter.Pressed += () =>
        {
            differencesOnly = !differencesOnly;
            decisionFilter.SetPressedNoSignal(differencesOnly);
            decisionFilter.Icon = differencesOnly ? filtered : unfiltered;
            (activePage?.Tab ?? inventoryTab).QueueRedraw();
            ClearRoomDetails();
            ClearPreview();
            scroll.ScrollVertical = 0;
            RenderInventory();
            ClearDecisionRows();
            ShowPage(activePage);
        };
        comparisonBar.AddChild(decisionFilter);
        // Leave room for the native filter tip without shifting the tabs or their notice.
        decisionFeedback.Name = "DecisionFeedback";
        decisionFilter.AddChild(decisionFeedback);
        decisionFeedback.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        decisionFeedback.OffsetLeft = 204;
        decisionFeedback.VerticalAlignment = VerticalAlignment.Center;
        decisionNotices.Name = "DecisionNotices";
        decisionNotices.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        parent.AddChild(decisionNotices);
        ShowPage(null);
    }

    private static ColorRect BarDivider() => new()
    {
        Color = new Color("43576a"),
        CustomMinimumSize = new(1, 28),
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    private void AddAgreementTip()
    {
        var button = agreementButton;
        ConfigureBarButton(button, "Run agreement");
        button.ToggleMode = false;
        button.CustomMinimumSize = new(40, 40);
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        button.Icon = SvgIcon("<path d='M6 27L26 5'/><circle cx='9' cy='9' r='4'/><circle cx='23' cy='23' r='4'/>", Neutral, 26);
        comparisonBar.AddChild(button);
        void ShowTip()
        {
            if (decisionLines != null) ShowAgreementTip(button, decisionLines.Value.Agreement);
        }
        void HideTip() => NHoverTipSet.Remove(button);
        button.MouseEntered += ShowTip;
        button.FocusEntered += ShowTip;
        button.MouseExited += HideTip;
        button.FocusExited += HideTip;
        button.Hidden += HideTip;
    }

    internal static void ShowAgreementTip(Godot.Button button, DecisionComparison.Agreement totals)
    {
        var tip = new HoverTip(TipTitle([button.AccessibilityName]), AgreementText(totals));
        NHoverTipSet.CreateAndShow(button, tip, HoverTipAlignment.Left)?.SetFollowOwner();
    }

    private static string AgreementText(DecisionComparison.Agreement totals)
    {
        static string Rate(DecisionComparison.Rate rate, string format = "0") => rate.Total == 0 ? "—" :
            $"{rate.Matches}/{rate.Total} ({(100.0 * rate.Matches / rate.Total).ToString(format)}%)";
        static string Detail(string label, int count) => count == 0 ? "" : $"\n    · {Comparison(label)}  {count}";
        var changes = totals.Breakdown;
        var differences = totals.Rewards.Total == totals.Rewards.Matches ? "" :
            $"\n{Comparison("Unexplained")} {totals.Unexplained} · {Comparison("Unchecked")} {totals.Unchecked}" +
            Detail("Upgrades only", changes.UpgradesOnly) +
            Detail("Enchantments only", changes.EnchantmentsOnly) +
            Detail("Cards or quantities", changes.DifferentCards) +
            Detail("Relic state", changes.RelicState) +
            Detail("Gold amount", changes.GoldAmount) +
            Detail("Other", totals.Other);
        var route = totals.Route;
        static string Percent(double? score) => score is double value ? $"{100 * value:0.#}%" : "—";
        return $"[gold]{Comparison("Route")}[/gold]  {Percent(route.Score)}" +
            $"\n{Comparison("Node mix")}  {Rate(route.Composition, "0.#")}" +
            $"\n{Comparison("In order")}  {Rate(route.Order, "0.#")}" +
            $"\n[gold]{Comparison("Rewards")}[/gold]  {Rate(totals.Rewards)}" +
            $"\n{Comparison("Coverage")}  {Rate(totals.RewardCoverage)}" +
            $"\n{Comparison("Card coverage")}  {Rate(totals.CardCoverage)}" +
            $"\n{Comparison("Exact offers")}  {Rate(totals.Details.CardOffers)}" +
            $"\n{Comparison("Base card overlap")}  {Percent(totals.Details.OptionOverlap)}" +
            $"\n{Comparison("Items and gold")}  {Rate(totals.ItemsAndGold)}" + differences +
            $"\n[gold]{Comparison("Decisions")}[/gold]  {Rate(totals.Decisions)}" +
            $"\n{Comparison("Take or skip")}  {Rate(totals.Choices.TakeOrSkip)}" +
            $"\n{Comparison("Same pick")}  {Rate(totals.Choices.SamePick)}" +
            $"\n{Comparison("Events/Ancients")} {Rate(totals.Choices.Prompts)}";
    }

    private readonly StyleBoxFlat tabArc = TabArc(Neutral, 6, 6);
    private readonly StyleBoxFlat leftTabArc = TabArc(Gold, 6, 0);
    private readonly StyleBoxFlat rightTabArc = TabArc(Blue, 0, 6);

    private static StyleBoxFlat TabArc(Color color, int left, int right) => new()
    {
        DrawCenter = false,
        BorderWidthBottom = 3,
        BorderColor = color,
        CornerRadiusBottomLeft = left,
        CornerRadiusBottomRight = right
    };

    private void AddTab(Godot.Button tab, string label, DecisionPage? page)
    {
        ConfigureBarButton(tab, label);
        tab.CustomMinimumSize = new(56, 44);
        tab.Draw += () =>
        {
            if (!tab.ButtonPressed) return;
            if (!differencesOnly)
            {
                tab.DrawStyleBox(tabArc, new Rect2(Vector2.Zero, tab.Size));
                return;
            }
            var half = new Vector2(tab.Size.X / 2, tab.Size.Y);
            tab.DrawStyleBox(leftTabArc, new Rect2(Vector2.Zero, half));
            tab.DrawStyleBox(rightTabArc, new Rect2(half.X, 0, half.X, half.Y));
        };
        tab.Pressed += () =>
        {
            autoPair = false;
            ClearRoomDetails();
            ClearPreview();
            ResetHighlights();
            RecordNavigation(() => ShowPage(page));
        };
        comparisonBar.AddChild(tab);
    }

    private static ColorRect DecisionRule() => new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore,
        Color = new Color("354352"),
        CustomMinimumSize = new(0, 1),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
    };

    private void LightDecision(Control target)
    {
        target.SelfModulate = new Color(2, 2, 2);
        litDecisions.Add(target);
    }

    private void HighlightDecisions(MapNode[] visits)
    {
        if (activePage == null) return;
        foreach (var page in decisionPages)
            if (page != activePage && visits.Any(m => page.Floors.Contains((m.Side, m.Floor)))) LightDecision(page.Tab);
        foreach (var entry in activePage.Entries)
        {
            if (!visits.Any(m => entry.Targets.Contains(m.Side, m.Floor))) continue;
            if (entry.Line.Shift == null) LightDecision(entry.Row);
            else foreach (var band in entry.Targets.DropBands)
                if (visits.Any(m => m.Floor == (m.Side == 0 ? band.Left : band.Right))) LightDecision(band.Fill);
        }
    }

    private void ClearDecisionHighlights()
    {
        foreach (var control in litDecisions) control.SelfModulate = Colors.White;
        litDecisions.Clear();
    }

    private void ResetDecisions()
    {
        comparisonBar.Hide();
        decisionLines = null;
        ClearDecisionRows();
    }

    private void ClearDecisionRows()
    {
        ClearDecisionHighlights();
        ClearChildren(decisionNotices);
        decisionSections.Clear();
        foreach (var page in decisionPages)
        {
            ClearChildren(page.Scroll);
            page.Entries.Clear();
            page.Floors.Clear();
            page.Scroll.ScrollVertical = 0;
        }
    }

    private void UpdateSelectionVisibility() =>
        selectionFrame.Modulate = showingHp || activePage != null ? Colors.Transparent : Colors.White;

    private void ShowPage(DecisionPage? page)
    {
        if (page != null && page.Scroll.GetChildCount() == 0)
        {
            if (decisionSections.Count == 0) PrepareDecisionRows();
            page.Scroll.AddChild(DecisionRows(page, runs[left.Selected], runs[right.Selected]));
        }
        activePage = page;
        inventoryTab.SetPressedNoSignal(page == null);
        scroll.Visible = page == null;
        work.ShowInventory(scroll.Visible);
        NHoverTipSet.Remove(agreementButton);
        NHoverTipSet.Remove(decisionFilter);
        decisionFeedback.Visible = page != null;
        decisionNotices.Visible = page != null && decisionNotices.GetChildCount() > 0;
        foreach (var candidate in decisionPages)
        {
            candidate.Tab.SetPressedNoSignal(candidate == page);
            candidate.Scroll.Visible = candidate == page;
        }
        UpdateSelectionVisibility();
        PlacePins();
    }

    private void ConfigureBarButton(Godot.Button button, string label)
    {
        button.ToggleMode = true;
        button.AccessibilityName = Comparison(label);
        StyleIconButton(button, 32, ItemStyle(), .12f, button == decisionFilter ? ItemStyle(Neutral) : null);
        button.MouseEntered += ClearRoomDetails;
        button.FocusEntered += ClearRoomDetails;
        ComparisonButton.ReleaseFocusOnClick(button);
    }

    private void BindFilterTip()
    {
        var button = decisionFilter;
        void ShowTip()
        {
            var tip = new HoverTip(TipTitle([button.AccessibilityName])) { ShouldOverrideTextOverflow = true };
            if (NHoverTipSet.CreateAndShow(button, tip) is not { } set) return;
            var flow = set.GetNode<VFlowContainer>("textHoverTipContainer");
            var panel = flow.GetChild<Control>(0);
            // Fit the native frame between the route and the list, including when rooms are pinned.
            var description = panel.GetNode<RichTextLabel>("%Description");
            description.CustomMinimumSize = Vector2.Zero;
            description.HorizontalAlignment = HorizontalAlignment.Center;
            panel.ResetSize();
            flow.Size = new(panel.Size.X, panel.Size.Y + 5);
            var bounds = button.GetGlobalRect();
            // Pinned panels can start immediately below the bar, inside the usual spacing.
            var height = comparisonBar.Size.Y + (pinnedBox == null ? 10 : 0);
            flow.Scale = Vector2.One * Math.Min(1, height / panel.Size.Y);
            var size = panel.Size * flow.Scale;
            var anchor = new Vector2(bounds.End.X + 8, bounds.GetCenter().Y - size.Y / 2);
            if (pinnedBox?.GetGlobalRect() is { } rooms && rooms.Intersects(new Rect2(anchor, size)))
            {
                // A dragged pin can occupy the gap. Native overflow uses the unscaled width and flips left.
                anchor.X = rooms.End.X + 8;
                if (decisionFeedback.Visible) anchor.X = Math.Max(anchor.X, decisionFeedback.GetGlobalRect().End.X + 8);
                if (anchor.X + flow.Size.X > button.GetViewportRect().End.X)
                {
                    HideTip();
                    return;
                }
            }
            set.SetAlignment(new Rect2(anchor, Vector2.Zero), HoverTipAlignment.Right);
            set.SetFollowOwner();
        }
        void HideTip() => NHoverTipSet.Remove(button);
        button.MouseEntered += ShowTip;
        button.FocusEntered += ShowTip;
        button.MouseExited += HideTip;
        button.FocusExited += HideTip;
        button.Hidden += HideTip;
    }

    private void ConfigureDecisions(HistorySelection selection)
    {
        decisionLines = selection.Decisions;
        if (decisionLines == null)
        {
            ShowPage(null);
            return;
        }
        inventoryTab.Icon = CharacterIcon(selection.Left.History);
        comparisonBar.Show();
        ShowPage(activePage);
    }

    private bool HiddenMatch(DecisionComparison.Line line) => differencesOnly && line.Difference == Difference.Match;

    private void PrepareDecisionRows()
    {
        var sections = decisionLines!.Value.Lines.ToLookup(line => line.Section);
        foreach (var notice in sections[Section.Coverage])
        {
            if (notice.Left.Length > 0) decisionNotices.AddChild(Text(notice.Left, 20, Gold));
            if (notice.Right.Length > 0) decisionNotices.AddChild(Text(notice.Right, 20, Blue));
        }
        // Map hovers need the visible visits even on tabs that have no controls yet.
        foreach (var page in decisionPages)
        foreach (var section in page.Columns.SelectMany(c => c))
        {
            var all = sections[section];
            var lines = section == Section.Shops ? DecisionComparison.ShopRows(all) : all;
            // Hidden potion actions and repeating event steps still set column widths.
            var measured = lines.Where(line => !HiddenMatch(line) || DecisionComparison.IsPotion(section) || line.RepeatingEvent != null);
            var rows = (section == Section.Events ? DecisionComparison.EventRows(measured) : measured).ToArray();
            decisionSections.Add(section, new(all, rows));
            foreach (var line in rows)
                if (!HiddenMatch(line)) page.AddFloors(line);
        }
    }

    internal sealed class DecisionTarget(Control owner, TextureRect icon, Func<AbstractModel> read)
    {
        private AbstractModel? model;
        private Tween? hover;
        internal Control Owner => owner;
        internal AbstractModel Model => model ??= read();
        internal DecisionComparison.PotionTrace? Trace { get; init; }
        internal DecisionComparison.PotionTrace? RightTrace { get; init; }
        internal bool Left { get; init; }
        internal int? Floor { get; init; }
        internal Control? Highlight { get; set; }
        internal HashSet<DecisionTarget>? Peers { get; private set; }

        internal void Link(DecisionTarget other)
        {
            (Peers ??= []).Add(other);
            (other.Peers ??= []).Add(this);
        }

        internal string TraceText()
        {
            static string Description(DecisionComparison.PotionTrace trace, Color tint) =>
                $"\n[color=#{tint.ToHtml(false)}]{trace.Gained} {Comparison("Gained")} – {trace.Spent} {Comparison(trace.Action)}[/color]";
            if (Trace != null && RightTrace != null && Trace.Gained == RightTrace.Gained &&
                Trace.Spent == RightTrace.Spent && Trace.Action == RightTrace.Action)
                return Description(Trace, Colors.White);
            return (Trace == null ? "" : Description(Trace, Left ? Gold : Blue)) +
                (RightTrace == null ? "" : Description(RightTrace, Blue));
        }

        internal void Magnify(bool focused)
        {
            icon.PivotOffset = icon.Size / 2;
            hover = ComparisonInventorySlot.AnimateIcon(icon, hover, focused ? DecisionZoom : 1);
        }
    }

    private const int DecisionRowHeight = 40;
    private const int DecisionRowPadding = 3;
    private const int DecisionItemSize = 30;
    private const float DecisionZoom = 1.25f;

    internal sealed class DropBand(int? left, int? right)
    {
        internal readonly int? Left = left, Right = right;
        internal readonly Control Fill = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        internal Vector2[] Shape = [];
    }

    internal sealed class DecisionTargets(SavedRun a, SavedRun b, DecisionComparison.Line line)
    {
        internal List<DecisionTarget> Cells { get; } = [];
        internal Dictionary<Control, string> Marks { get; } = [];
        internal List<(Control Owner, int Side, int Floor)> Floors { get; } = [];
        internal bool ReserveRelicAction { get; init; }
        internal bool ReserveUnopened { get; init; }
        internal bool Shop => line.Section == Section.Shops;
        internal int SourceSlots { get; init; }
        internal float SubjectWidth { get; init; }
        internal Control? FirstChoiceSlot { get; set; }
        internal Control? RelicActionColumn { get; set; }
        internal PanelContainer? RerollFrame { get; set; }
        internal List<DropBand> DropBands { get; } = [];
        internal bool Contains(int side, int floor) => Floors.Any(f => f.Side == side && f.Floor == floor);

        internal SavedRun Run(bool left) => left ? a : b;

        internal CardModel ReadCard(JsonNode state, bool left)
        {
            var run = Run(left);
            var floor = left ? line.LeftFloor : line.RightFloor;
            var card = HistoryCards.Read(state, run.History, new HistoryCards.Floor(run.Room, floor!.Value));
            card.Owner = run.Previews.Owner;
            return card;
        }
    }

    private static HBoxContainer DecisionHeading(Section section)
    {
        var heading = Row(14);
        heading.MouseFilter = Control.MouseFilterEnum.Ignore;
        heading.CustomMinimumSize = new(0, 42);
        var caption = section switch
        {
            Section.PotionUse => "Usage",
            Section.PotionRewards => "Acquisition",
            Section.Ancients => "Ancients",
            Section.Events => "Events",
            Section.Relics => "Relic rewards",
            Section.Rewards => "Other rewards",
            Section.Campfires => "Rest sites",
            _ => "Shops"
        };
        var title = Text(Comparison(caption), 23, new Color("ece6d9"));
        heading.AddChild(title);
        var path = section switch
        {
            Section.Campfires => ImageHelper.GetRoomIconPath(MapPointType.RestSite, RoomType.RestSite, null),
            Section.Shops => ImageHelper.GetRoomIconPath(MapPointType.Shop, RoomType.Shop, null),
            Section.Events => ImageHelper.GetRoomIconPath(MapPointType.Unknown, RoomType.Event, null),
            _ => null
        };
        if (path != null) heading.AddChild(new RoomSource(path, title.Text).Icon("DecisionSectionIcon"));
        heading.AddChild(DecisionRule());
        return heading;
    }

    // Measure the unfiltered section so hiding matches can't move the remaining choices.
    private static float EventNameWidth(IEnumerable<DecisionComparison.Line> lines)
    {
        var label = Text("", 20, Neutral);
        var font = label.GetThemeFont("font");
        float width = 0;
        foreach (var line in lines)
        {
            var name = line.LeftDetail.Subject ?? line.RightDetail.Subject ?? "";
            width = Math.Max(width, font.GetStringSize(name, fontSize: 20).X);
        }
        label.Free();
        return Math.Min(Mathf.Ceil(width) + 2, 156);
    }

    private const int DecisionColumnGap = 32;
    private const int VisitSlot = FloorNumberWidth + 8 + RoomSource.Size + 8;
    private const int DropBend = 52;

    internal sealed class PotionTables
    {
        internal readonly List<(Control Row, Control Side, int Offset)> LeftSides = [];
        internal readonly List<(Control Verb, HFlowContainer? Flow, bool Left, bool Shared, bool Shift)> Actions = [];

        internal void Arrange(Control root, ScrollContainer scroll, HBoxContainer content)
        {
            var verbWidth = Actions.Select(a => a.Verb.GetCombinedMinimumSize().X).DefaultIfEmpty().Max();
            float leftWidth = 0, rightWidth = 0, sharedWidth = 0;
            foreach (var (verb, flow, left, shared, shift) in Actions)
            {
                verb.CustomMinimumSize = new(verbWidth, DecisionItemSize);
                if (flow == null) continue;
                // The flow minimum fits only its widest item. Prefer room for the whole exchange.
                var items = flow.GetChildren().OfType<Control>().ToArray();
                var width = verbWidth + 4 + items.Sum(item => item.GetCombinedMinimumSize().X) +
                    flow.GetThemeConstant("h_separation") * (items.Length - 1);
                // A shifted check needs room for the bend and the second visit before the right action.
                if (shared) sharedWidth = Math.Max(sharedWidth, width);
                else if (left) leftWidth = Math.Max(leftWidth, width + (shift ? DropBend + VisitSlot - 8 : 0));
                else rightWidth = Math.Max(rightWidth, width);
            }
            var minimumLeft = LeftSides.Select(s => s.Side.GetCombinedMinimumSize().X - s.Offset).DefaultIfEmpty().Max();
            leftWidth = Math.Max(leftWidth, minimumLeft);
            // Filtered rows contribute to the measurements but leave the tree before the next resize.
            Actions.Clear();
            LeftSides.RemoveAll(s => s.Row.IsQueuedForDeletion());
            var lanes = content.GetChildren().OfType<VBoxContainer>().ToArray();
            content.Alignment = BoxContainer.AlignmentMode.Center;
            foreach (var lane in lanes) lane.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            var minimum = lanes.Max(lane => lane.GetCombinedMinimumSize().X);
            const int fixedWidth = 2 * VisitSlot + 8 + 32 + 8; // visits and verdict
            var preferred = fixedWidth + Math.Max(sharedWidth, leftWidth + 8 + rightWidth);
            void Fit()
            {
                var available = root.Size.X - 2 * PageSideMargin - scroll.GetVScrollBar().GetCombinedMinimumSize().X;
                var half = (available - DecisionColumnGap) / 2;
                var width = Mathf.Floor(Math.Max(minimum, Math.Min(half, Math.Max(available / 3, preferred))));
                foreach (var lane in lanes) lane.CustomMinimumSize = new(width, 0);
                var space = width - fixedWidth - 8;
                var first = Math.Max(minimumLeft, Mathf.Floor(space / 2));
                if (space >= leftWidth + rightWidth) first = Math.Clamp(first, leftWidth, space - rightWidth);
                foreach (var (_, side, offset) in LeftSides)
                    side.CustomMinimumSize = new(first + offset, 0);
            }
            Fit();
            root.Resized += Fit;
            content.TreeExiting += () => root.Resized -= Fit;
        }
    }

    private Control DecisionRows(DecisionPage page, SavedRun a, SavedRun b)
    {
        var singleColumn = page.Columns.Length == 1;
        var content = Row(singleColumn ? DecisionColumnGap / 2 : DecisionColumnGap);
        var potions = page.Columns[0].Contains(Section.PotionUse) ? new PotionTables() : null;
        content.Name = "DecisionRows";
        content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var leftFloors = a.Room.MapPointHistory.SelectMany(act => act).ToArray();
        var rightFloors = b.Room.MapPointHistory.SelectMany(act => act).ToArray();
        var endpoints = new Dictionary<DecisionComparison.PotionTrace, DecisionTarget>();
        var choiceSlots = new List<(string Event, Control Slot)>();
        var cards = decisionSections[Section.Cards].All;
        var reserveRelicAction = page.Columns.Any(c => c.Contains(Section.Cards)) &&
            cards.Any(l => l.LeftDetail.RelicAction != null || l.RightDetail.RelicAction != null);
        var reserveUnopened = singleColumn && cards.Any(l => l.HasUnopened);
        foreach (var column in page.Columns)
        {
            var lane = Column(0);
            lane.MouseFilter = Control.MouseFilterEnum.Ignore;
            lane.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            content.AddChild(lane);
            foreach (var section in column)
            {
                var first = true;
                var (all, measured) = decisionSections[section];
                var sourceSlots = all.Select(l =>
                {
                    var (x, y) = RoomSources(l, leftFloors, rightFloors);
                    return x == null && y == null ? 0 : x == null || y == null || x == y ? 1 : 2;
                }).DefaultIfEmpty().Max();
                var subjectWidth = section == Section.Events ? EventNameWidth(all) : 0;
                foreach (var line in measured)
                {
                    var target = new DecisionTargets(a, b, line)
                    {
                        ReserveRelicAction = reserveRelicAction,
                        ReserveUnopened = reserveUnopened,
                        SourceSlots = sourceSlots,
                        SubjectWidth = subjectWidth
                    };
                    var row = DecisionRow(line, page.Entries.Count, leftFloors, rightFloors, target, potions);
                    if (line.RepeatingEvent is { } key && target.FirstChoiceSlot is { } slot)
                        choiceSlots.Add((key, slot));
                    if (HiddenMatch(line))
                    {
                        row.Name = "HiddenStep";
                        row.Visible = false;
                        lane.AddChild(row);
                        row.QueueFree();
                        continue;
                    }
                    if (first && section != Section.Cards) lane.AddChild(DecisionHeading(section));
                    first = false;
                    lane.AddChild(row);
                    page.Entries.Add(new(line, row, target));
                    foreach (var cell in target.Cells)
                    {
                        if (cell.Trace == null && cell.RightTrace == null) continue;
                        cell.Highlight = target.DropBands.Find(b => (cell.Left ? b.Left : b.Right) == cell.Floor)?.Fill ?? row;
                        // Two independent traces may meet again at the same displayed peer.
                        void Connect(DecisionComparison.PotionTrace? trace)
                        {
                            if (trace != null && !endpoints.TryAdd(trace, cell)) cell.Link(endpoints[trace]);
                        }
                        Connect(cell.Trace);
                        Connect(cell.RightTrace);
                    }
                }
            }
        }
        // Keep card offers centered, using more of the margins when both extra columns are needed.
        if (singleColumn)
        {
            var margin = reserveRelicAction && reserveUnopened ? .4f : .5f;
            content.AddSpacer(true).SizeFlagsStretchRatio = margin;
            content.AddSpacer(false).SizeFlagsStretchRatio = margin;
        }
        if (potions != null) content.Ready += () => potions.Arrange(root, page.Scroll, content);
        // The localized font metrics are available only after entering the tree.
        if (choiceSlots.Count > 0) content.Ready += () =>
        {
            foreach (var group in choiceSlots.GroupBy(c => c.Event, c => c.Slot))
            {
                var width = group.Max(slot => slot.GetCombinedMinimumSize().X);
                foreach (var slot in group) slot.CustomMinimumSize = new(width, 0);
            }
        };
        if (reserveRelicAction)
            foreach (var link in DecisionComparison.RerollLinks(page.Entries.Select(e => e.Line).ToArray()))
                LinkReroll(page.Entries[link.From], page.Entries[link.To], link);
        if (page.Entries.Count == 0)
        {
            var filtered = page.Columns.SelectMany(c => c).Any(s => decisionSections[s].All.Any());
            var firstLane = content.GetChildren().OfType<VBoxContainer>().First();
            firstLane.AddChild(Text(Comparison(filtered ? "No recorded differences" : "Nothing to compare"), 24, Muted));
            return content;
        }

        // Scrolling moves rows under a stationary pointer. Let the list own the hover
        // so the highlighted visit always follows the visible row, even between mouse events.
        DecisionEntry? active = null;
        DropBand? highlighted = null;
        DecisionTarget? related = null;
        void HighlightRow(DecisionEntry? entry, Vector2 mouse = default, DecisionTarget? linked = null)
        {
            var band = entry?.Targets.DropBands.Find(b => b.Shape.Length > 0 &&
                Geometry2D.IsPointInPolygon(mouse - b.Fill.GlobalPosition, b.Shape));
            if (entry == active && band == highlighted && linked == related) return;
            ResetHighlights();
            active = entry;
            highlighted = band;
            related = linked;
            if (entry == null || band is { Left: null, Right: null }) return;
            LightDecision(band?.Fill ?? entry.Row);
            if (linked?.Peers != null)
                foreach (var peer in linked.Peers) LightDecision(peer.Highlight!);
            // A miss still belongs to the horizontal check. The reverse map hover
            // lights only the side that actually owns the miss.
            var check = entry.Line.Shift is { } shift && mouse.Y > entry.Row.GetGlobalRect().GetCenter().Y
                ? shift.Following[^1] : entry.Line;
            var (left, right) = band is { Left: not null, Right: not null }
                ? (band.Left, band.Right) : (check.LeftFloor, check.RightFloor);
            HighlightNodes(maps.Where(m => m.Floor == (m.Side == 0 ? left : right)));
        }
        Control? hovered = null;
        DecisionTarget? item = null;
        DecisionTarget? pressed = null;
        void Hover(Control? owner, DecisionTarget? target = null)
        {
            if (owner == hovered) return;
            if (hovered != null) NHoverTipSet.Remove(hovered);
            item?.Magnify(false);
            if (item?.Peers != null)
                foreach (var peer in item.Peers) peer.Magnify(false);
            pressed = null;
            hovered = owner;
            item = target;
            content.MouseDefaultCursorShape = item == null ? Control.CursorShape.Arrow : Control.CursorShape.Help;
            item?.Magnify(true);
            if (item?.Peers != null)
                foreach (var peer in item.Peers) peer.Magnify(true);
            if (owner != null && active != null) ShowDecisionTip(active, owner, item);
        }
        Control? floorOwner = null;
        Rect2 PreviewBounds(Control owner, float previewWidth, bool beforeBend)
        {
            // A shared reroll marker belongs to both rows. Inside a curved group
            // the visit already spans its own strip, not the other drop checks.
            var anchor = owner.GetGlobalRect();
            var bounds = anchor;
            foreach (var entry in page.Entries)
                if (entry.Line.Shift == null && entry.Targets.Floors.Any(f => f.Owner == owner))
                    bounds = bounds.Merge(entry.Row.GetGlobalRect());
            var clip = page.Scroll.GetGlobalRect();
            var top = Math.Max(bounds.Position.Y, clip.Position.Y);
            var bottom = Math.Min(bounds.End.Y, clip.End.Y);
            // Open away from the bend so the other end of the same drop stays reachable.
            var x = beforeBend ? anchor.End.X - previewWidth : anchor.Position.X;
            return new(x, top, anchor.Size.X, bottom - top);
        }
        void Locate()
        {
            var mouse = content.GetGlobalMousePosition();
            var entry = page.Entries.Find(e => e.Row.GetGlobalRect().HasPoint(mouse));
            var target = entry?.Targets.Cells.Find(t => t.Owner.GetGlobalRect().HasPoint(mouse));
            HighlightRow(entry, mouse, target?.Peers == null ? null : target);
            var tip = target?.Owner ?? active?.Targets.Marks.Keys.FirstOrDefault(mark => mark.GetGlobalRect().HasPoint(mouse));
            var floor = active == null ? default : active.Targets.Floors.Find(f => f.Owner.GetGlobalRect().HasPoint(mouse));
            if (floor.Owner != floorOwner)
            {
                if (floorOwner != null) LeaveRoomDetails(floorOwner, page.Scroll);
                floorOwner = floor.Owner;
                if (floorOwner != null)
                {
                    var visits = active!.Targets.Floors.Where(f => f.Owner == floorOwner)
                        .Select(f => maps.Find(m => m.Side == f.Side && m.Floor == f.Floor)?.Visit)
                        .OfType<Visit>().ToArray();
                    var beforeBend = active.Line.Shift != null && floor.Side == 0;
                    if (visits.Length > 0) QueueRoomDetails(floorOwner, visits, listBounds: width => PreviewBounds(floor.Owner, width, beforeBend));
                }
            }
            if (tip != null && roomOwner != null) ClearRoomDetails();
            Hover(tip, target);
        }
        content.MouseEntered += Locate;
        content.GuiInput += input =>
        {
            if (input is InputEventMouseMotion) Locate();
            if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
            Locate();
            if (click.Pressed) pressed = item;
            else if (pressed != null && active != null)
            {
                InspectDecision(active, pressed);
                pressed = null;
            }
        };
        content.MouseExited += () =>
        {
            if (floorOwner != null) LeaveRoomDetails(floorOwner, page.Scroll);
            floorOwner = null;
            Hover(null);
            HighlightRow(null);
        };
        content.ItemRectChanged += () =>
        {
            if (content.IsVisibleInTree() && content.GetViewport().GuiGetHoveredControl() == content) Locate();
        };
        return content;
    }

    private static void InspectDecision(DecisionEntry entry, DecisionTarget selected)
    {
        // Keep the inspector arrows within this decision, in display order.
        var models = entry.Targets.Cells.Select(cell => cell.Model);
        switch (selected.Model)
        {
            case CardModel card:
                var cards = models.OfType<CardModel>().ToList();
                NGame.Instance!.GetInspectCardScreen().Open(cards, cards.IndexOf(card));
                break;
            case RelicModel relic:
                NGame.Instance!.GetInspectRelicScreen().Open(models.OfType<RelicModel>().ToList(), relic);
                break;
            case PotionModel potion:
                InspectDecisionPotion(selected.Owner, entry.TipBounds(selected.Owner), potion);
                break;
        }
    }

    private static float TipTop(Rect2 row, float height, float bottom) =>
        row.End.Y + 4 + height <= bottom ? row.End.Y + 4 : Math.Max(0, row.Position.Y - height - 4);

    // Native tips carrying a canonical model mark it as discovered on the active profile.
    // Keep the native containers but supply only read-only artwork and text.
    private static void ShowCardTip(Control owner, Rect2 row, CardModel card)
    {
        if (NHoverTipSet.CreateAndShow(owner, Array.Empty<IHoverTip>()) is not { } preview) return;
        var face = MiniCard(card);
        face.Size = face.CustomMinimumSize;
        preview.GetNode<NHoverTipCardContainer>("cardHoverTipContainer").AddChild(face);
        var bounds = owner.GetViewportRect();
        var x = Mathf.Clamp(owner.GetGlobalRect().GetCenter().X - face.Size.X / 2, 0, bounds.End.X - face.Size.X);
        preview.SetAlignmentBelow(new(x, TipTop(row, face.Size.Y, bounds.End.Y)));
        preview.SetFollowOwner();
    }

    private static void ShowRelicTip(Control owner, Rect2 row, RelicModel relic)
    {
        var tip = new HoverTip(relic.Title, relic.HoverTip.Description, relic.Icon);
        if (ShowTextTip(owner, row, [tip]) is { } panel)
            ComparisonRelicSlot.ApplyState(panel.GetNode<TextureRect>("%Icon"), relic);
    }

    private static void ShowDecisionTip(DecisionEntry entry, Control owner, DecisionTarget? item)
    {
        var model = item?.Model;
        var row = entry.TipBounds(owner);
        if (model is CardModel card)
        {
            ShowCardTip(owner, row, card);
            return;
        }
        if (model is RelicModel relic)
        {
            ShowRelicTip(owner, row, relic);
            return;
        }
        var tip = model is PotionModel potion
            ? new HoverTip(potion.Title, potion.HoverTip.Description + item!.TraceText(), potion.Image)
            : new HoverTip(TipTitle([owner.AccessibilityName]), Comparison(entry.Targets.Marks[owner]));
        ShowTextTip(owner, row, [tip]);
    }

    // The Potion Lab uses native tips rather than a standalone inspector.
    internal static void InspectDecisionPotion(Control owner, Rect2 row, PotionModel potion)
    {
        var description = potion.HoverTip.Description;
        if (potion.Rarity != PotionRarity.None)
            description = $"[gold]{potion.Rarity.ToLocString().GetFormattedText()}[/gold]\n{description}";
        var tip = new HoverTip(potion.Title, description, potion.Image);
        ShowTextTip(owner, row, [tip, .. potion.ExtraHoverTips.Select(ReadOnlyTip)], enlargeIcon: true);
    }

    private static Control? ShowTextTip(Control owner, Rect2 row, IHoverTip[] tips, bool enlargeIcon = false)
    {
        // Native alignment lays out any accompanying cards before we measure the preview.
        var alignment = HoverTip.GetHoverTipAlignment(owner);
        if (NHoverTipSet.CreateAndShow(owner, tips, alignment) is not { } set) return null;
        var flow = set.GetNode<VFlowContainer>("textHoverTipContainer");
        var panel = flow.GetChild<Control>(0);
        if (enlargeIcon)
        {
            var original = panel.Size.Y;
            panel.GetNode<TextureRect>("%Icon").CustomMinimumSize = new(72, 72);
            panel.ResetSize();
            flow.Size += Vector2.Down * (panel.Size.Y - original);
        }
        var icon = owner.GetGlobalRect();
        var height = Math.Max(flow.Size.Y, set.GetNode<NHoverTipCardContainer>("cardHoverTipContainer").Size.Y);
        var top = TipTop(row, height, owner.GetViewportRect().End.Y);
        set.SetAlignment(new Rect2(icon.Position.X, top, icon.Size.X, 0), alignment);
        set.SetFollowOwner();
        return panel;
    }

    private static Color DecisionStripe(int index) => index % 2 == 0 ? new Color("152130") : new Color("101a27");

    internal static PanelContainer DecisionRow(DecisionComparison.Line line, int index,
        MapPointHistoryEntry[] leftFloors, MapPointHistoryEntry[] rightFloors, DecisionTargets? targets = null, PotionTables? potions = null)
    {
        var row = new PanelContainer
        {
            Name = $"DecisionRow{index}",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new(0, DecisionRowHeight)
        };
        var padding = line.Section == Section.Shops ? 12 : DecisionRowPadding;
        row.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = DecisionStripe(index),
            ContentMarginTop = padding,
            ContentMarginBottom = padding,
            ContentMarginRight = 8
        });
        var cells = Row(8);
        cells.MouseFilter = Control.MouseFilterEnum.Ignore;
        cells.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        void Side(HBoxContainer pair, int? floor, string value, DecisionComparison.Detail detail, MapPointHistoryEntry[] floors,
            bool left, bool shared = false)
        {
            if (line.Section == Section.Relics && floor == null) return;
            var tint = shared ? Colors.White : left ? Gold : Blue;
            const int potionVerbSize = 17;
            var side = Row(line.Shift == null ? 9 : 8);
            side.MouseFilter = Control.MouseFilterEnum.Ignore;
            side.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            pair.AddChild(side);
            if (left && !shared && potions != null)
            {
                side.SizeFlagsHorizontal = Control.SizeFlags.Fill;
                potions.LeftSides.Add((row, side, line.Shift != null ? VisitSlot : 0));
            }
            if (floor == null && line.Shift != null) return;
            if (line.Shift != null)
            {
                DecisionFloor(side, floor, detail, floors, left, targets);
                // The other floor moves across the bend. Keep its usual slot
                // empty so both action columns still line up with ordinary rows.
                if (left)
                    side.AddChild(new Control
                    {
                        CustomMinimumSize = new(FloorNumberWidth + 8 + RoomSource.Size, 0),
                        MouseFilter = Control.MouseFilterEnum.Ignore
                    });
            }
            if (line.Section == Section.Relics && detail.Parts is { } relics)
            {
                // A shared draw can have a different source or claim on each side.
                static string? Caption(DecisionComparison.Detail d) =>
                    d.RelicSource == null ? d.Status : d.Status == null ? d.RelicSource : $"{d.RelicSource} · {d.Status}";
                var first = Caption(detail);
                var last = shared ? Caption(line.RightDetail) : first;
                var flow = DecisionFlow(9);
                AppendParts(flow, relics, left, targets, tint, floor, null);
                if (first != last && first != null) flow.AddChild(InlineLabel(Text(first, 17, Gold)));
                if (last != null) flow.AddChild(InlineLabel(Text(last, 17, first != last ? Blue : tint)));
                side.AddChild(flow);
                return;
            }
            var text = Column(0);
            text.MouseFilter = Control.MouseFilterEnum.Ignore;
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            text.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            side.AddChild(text);
            if (left && line.Shift != null)
                side.AddChild(new Control
                {
                    CustomMinimumSize = new(DropBend - 2 * 8, 0),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                });
            Label Item(string label)
            {
                var missedDrop = line.Section == Section.PotionRewards && label == Comparison("No drop");
                var quiet = missedDrop || label.Length == 0 || label == "—" || label == Comparison("None") || label == Comparison("Unknown");
                var item = Text(label.Length == 0 ? "—" : label, missedDrop ? potionVerbSize : 20, quiet ? Muted : tint);
                if (missedDrop)
                {
                    item.CustomMinimumSize = new(0, DecisionItemSize);
                    item.VerticalAlignment = VerticalAlignment.Center;
                }
                item.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                item.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                return item;
            }
            if (detail.Potions != null)
            {
                for (int i = 0; i < detail.Potions.Length; i++)
                {
                    var action = detail.Potions[i];
                    var other = shared ? line.RightDetail.Potions![i] : null;
                    var actionRow = Row(4);
                    actionRow.MouseFilter = Control.MouseFilterEnum.Ignore;
                    var discarded = action.Verb == "Discarded";
                    Control verb;
                    if (discarded)
                    {
                        var slot = Row(0);
                        slot.MouseFilter = Control.MouseFilterEnum.Ignore;
                        slot.Alignment = BoxContainer.AlignmentMode.End;
                        slot.AddChild(DecisionTrash(action.Verb));
                        verb = slot;
                    }
                    else
                    {
                        var label = Text(Comparison(action.Automatic ? "Auto" : action.Verb), potionVerbSize, tint);
                        label.VerticalAlignment = VerticalAlignment.Center;
                        verb = label;
                    }
                    verb.Name = "PotionVerb";
                    verb.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
                    verb.CustomMinimumSize = new(0, DecisionItemSize);
                    actionRow.AddChild(verb);
                    HFlowContainer? flow = null;
                    if (action.Parts == null) actionRow.AddChild(Item(action.Text));
                    else
                    {
                        flow = Inline(action.Parts, other?.Parts, discarded);
                        if (action.Replaced != null)
                        {
                            AppendParts(flow, action.Replaced, left, targets, tint, floor, other?.Replaced,
                                [Text("←", 20, Muted), DecisionTrash("Discarded")], discarded: true);
                        }
                        if (action.Early)
                        {
                            var suffix = Text($"({Comparison("Early drop")})", potionVerbSize, Muted);
                            suffix.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                            flow.AddChild(suffix);
                        }
                        actionRow.AddChild(flow);
                    }
                    potions?.Actions.Add((verb, flow, left, shared, line.Shift != null));
                    text.AddChild(actionRow);
                }
                return;
            }
            HFlowContainer Inline(DecisionComparison.Part[] parts, DecisionComparison.Part[]? other = null, bool discarded = false)
            {
                var flow = DecisionFlow(6);
                AppendParts(flow, parts, left, targets, tint, floor, other, discarded: discarded);
                return flow;
            }
            text.AddChild(detail.Parts == null ? Item(value) : Inline(detail.Parts));
        }
        void Pair(HBoxContainer pair, DecisionComparison.Line check)
        {
            Side(pair, check.LeftFloor, check.Left, check.LeftDetail, leftFloors, true);
            Side(pair, check.RightFloor, check.Right, check.RightDetail, rightFloors, false);
        }
        if (line.Section == DecisionComparison.Section.Cards) CardMenu(cells, line, leftFloors, rightFloors, targets);
        else if (line.Section == Section.Shops)
            ShopDecision(cells, line, leftFloors, rightFloors, targets);
        else if (line.Shift is { } shift)
        {
            var block = Column(2 * DecisionRowPadding);
            block.Name = "DropShift";
            block.MouseFilter = Control.MouseFilterEnum.Ignore;
            block.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            cells.AddChild(block);
            var checks = shift.Following.Prepend(line).ToArray();
            for (int i = 0; i < checks.Length; i++)
            {
                var pair = Row(8);
                pair.MouseFilter = Control.MouseFilterEnum.Ignore;
                pair.CustomMinimumSize = new(0, DecisionRowHeight - 2 * DecisionRowPadding);
                block.AddChild(pair);
                Pair(pair, checks[i]);
                // Put the choice symbol at the right end of its curved band.
                // The remaining row carries the check difference for the group.
                var closing = shift.LeftEarly ? i : (i + 1) % checks.Length;
                pair.AddChild(DecisionMark(checks[closing], targets, closing != 0));
            }
            AddDropBands(row, block, checks, shift.LeftEarly, index, targets);
        }
        else if (line.LeftDetail.Menus != null || line.RightDetail.Menus != null)
            RoomMenu(cells, line, leftFloors, rightFloors, targets);
        else
        {
            DecisionVisits(cells, line, leftFloors, rightFloors, targets);
            if (DecisionComparison.SharedActivity(line))
                Side(cells, line.LeftFloor, line.Left, line.LeftDetail, leftFloors, true, shared: true);
            else Pair(cells, line);
        }
        if (line.Shift == null && line.Section != Section.Shops) cells.AddChild(DecisionMark(line, targets));
        row.AddChild(cells);
        return row;
    }

    // The group keeps the check order on both sides. Each band joins one draw
    // to its occurrence on the next visible check in the other run.
    private static void AddDropBands(PanelContainer row, VBoxContainer block, DecisionComparison.Line[] checks,
        bool leftEarly, int index, DecisionTargets? targets)
    {
        Vector2[] Edge(float left, float right)
        {
            // Leave the left action and its early-drop label clear of the bend.
            var bend = block.GetChild(0).GetChild<Control>(0).GetCombinedMinimumSize().X + 8;
            var edge = new Vector2[19];
            edge[0] = new(0, left);
            for (int i = 0; i <= 16; i++)
            {
                var t = i / 16f;
                edge[i + 1] = new(bend - DropBend * (1 - t), Mathf.Lerp(left, right, t * t * (3 - 2 * t)));
            }
            edge[^1] = new(row.Size.X, right);
            return edge;
        }
        void Add(int i)
        {
            var (left, right) = leftEarly ? (i - 1, i) : (i, i - 1);
            var band = new DropBand(checks.ElementAtOrDefault(left)?.LeftFloor, checks.ElementAtOrDefault(right)?.RightFloor);
            var end = i == 0 || i == checks.Length;
            // The exposed ends lie behind the curved bands, so test them last.
            if (end) targets?.DropBands.Add(band);
            else targets?.DropBands.Insert(0, band);
            band.Fill.Name = $"DropBand{i}";
            row.AddChild(band.Fill);
            // Wrapping can move strip boundaries without changing the block's size.
            block.SortChildren += band.Fill.QueueRedraw;
            band.Fill.Draw += () =>
            {
                var last = checks.Length - 1;
                var a = block.GetChild<Control>(Math.Clamp(left, 0, last)).GetRect();
                var b = block.GetChild<Control>(Math.Clamp(right, 0, last)).GetRect();
                var top = Edge(a.Position.Y - DecisionRowPadding, b.Position.Y - DecisionRowPadding);
                var bottom = Edge(a.End.Y + DecisionRowPadding, b.End.Y + DecisionRowPadding);
                band.Shape = [.. top, .. bottom.Reverse()];
                band.Fill.DrawColoredPolygon(band.Shape, DecisionStripe(index + i));
            };
        }
        Add(0);
        Add(checks.Length);
        for (int i = 1; i < checks.Length; i++) Add(i);

        // Draw each shared edge once above the fills, independent of hover tint.
        block.SortChildren += block.QueueRedraw;
        block.Draw += () =>
        {
            foreach (var strip in block.GetChildren().OfType<Control>())
            {
                var bounds = strip.GetRect();
                var top = bounds.Position.Y - DecisionRowPadding;
                var bottom = bounds.End.Y + DecisionRowPadding;
                var edge = leftEarly ? Edge(top, bottom) : Edge(bottom, top);
                block.DrawPolyline(edge, new Color("65707e"), 1.25f, true);
            }
        };
    }

    private static readonly Dictionary<Difference, (Texture2D Icon, string Meaning)> DecisionSymbols = new()
    {
        [Difference.Match] = (Symbol("M5 17l7 7L27 7", "99df9e"), "Decisions and results match."),
        [Difference.Choice] = (Symbol("M7 7l18 18M25 7L7 25", "f09b8d"), "Decisions differ. Results may match."),
        [Difference.Partial] = (Symbol("M4 12q6-6 12-1t12-1M4 22q6-6 12-1t12-1", "d6d6d6"), "Decisions partly match."),
        [Difference.Offer] = (OfferSymbol(), "Offers differ. Choices can’t be compared."),
        [Difference.Result] = (Symbol("M5 16H13L26 7M13 16L26 25", "d3c5b2"), "Results differ."),
        [Difference.Extra] = (Symbol("M5 16h22M16 5v22", "ffffff"), "Only one run had this opportunity."),
        [Difference.Unknown] = (Symbol("M9 10a7 7 0 1 1 10 6q-3 2-3 5M16 27v1", "aeb7c4"), "Incomplete records or uncertain pairing.")
    };

    private static Texture2D Symbol(string path, string color) =>
        SvgIcon($"<path stroke-width='3.5' d='{path}'/>", new Color(color));

    private static readonly Dictionary<Difference, (Texture2D Icon, string Meaning)> OfferChoices = new()
    {
        [Difference.Match] = (OfferSymbol("M13 19l4 4 8-9", "99df9e"), "Offers differ. Choices match."),
        [Difference.Choice] = (OfferSymbol("M14 14l10 10M24 14L14 24", "f09b8d"), "Offers differ. Choices differ."),
        [Difference.Partial] = (OfferSymbol("M13 16q3-3 6-1t6-1M13 23q3-3 6-1t6-1", "d6d6d6"), "Offers differ. Choices partly match.")
    };

    private static Texture2D OfferSymbol(string? mark = null, string? color = null) =>
        SvgIcon(Marks.CopiesOutline +
            (mark == null ? "" : $"<path stroke='#{color}' stroke-width='2.8' d='{mark}'/>"), new Color("c8b8ef"));

    private static Control DecisionMark(DecisionComparison.Line line, DecisionTargets? targets, bool pickup = false)
    {
        var symbol = line.OfferChoice is { } choice ? OfferChoices[choice] : DecisionSymbols[line.Difference];
        var icon = Icon(symbol.Icon, Comparison(line.Difference.ToString()));
        if (line.Difference == Difference.Extra)
            icon.SelfModulate = line.LeftFloor != null ? Gold : Blue;
        icon.Name = pickup ? "DropChoiceMark" : "DecisionMark";
        var relicGrant = line.LeftDetail.RelicSource != null || line.RightDetail.RelicSource != null;
        targets?.Marks.Add(icon, line.ResultAfterMatch ? "Decisions match, but results differ." :
            relicGrant && line.Difference == Difference.Match ? "Results match." : symbol.Meaning);
        icon.MouseFilter = Control.MouseFilterEnum.Ignore;
        icon.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        icon.CustomMinimumSize = new(32, 25);
        return icon;
    }

    private static void DecisionVisits(Container strip, DecisionComparison.Line line, MapPointHistoryEntry[] leftFloors,
        MapPointHistoryEntry[] rightFloors, DecisionTargets? targets, bool split = false)
    {
        var visits = Column(2);
        visits.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (line.Section == Section.Shops) visits.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        strip.AddChild(visits);
        void Visit(int? a, int? b)
        {
            var row = Row(8);
            row.MouseFilter = Control.MouseFilterEnum.Ignore;
            row.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            visits.AddChild(row);
            var perRun = line.Section is Section.Cards or Section.Relics || DecisionComparison.IsPotion(line.Section);
            if (line.Section == Section.Shops)
            {
                ShopFloor(row, a, line.LeftDetail, line.RightDetail, leftFloors, true, targets);
                ShopFloor(row, b, line.RightDetail, line.LeftDetail, rightFloors, false, targets);
            }
            else
            {
                DecisionFloor(row, a, line.LeftDetail, leftFloors, true, targets, perRun);
                DecisionFloor(row, b, line.RightDetail, rightFloors, false, targets, perRun);
            }
            var status = a != null ? line.LeftDetail.Status : line.RightDetail.Status;
            if (line.Section == Section.Cards && status != null) row.AddChild(Text(status, 17, Muted));
        }
        Visit(line.LeftFloor, split ? null : line.RightFloor);
        if (split) Visit(null, line.RightFloor);

        if (targets is not { SourceSlots: > 0 }) return;
        var (x, y) = RoomSources(line, leftFloors, rightFloors);
        var sources = Row(4);
        sources.Name = "DecisionSources";
        sources.Alignment = BoxContainer.AlignmentMode.Center;
        sources.CustomMinimumSize = new(targets.SourceSlots == 1 ? RoomSource.Size : 2 * RoomSource.Size + 4, 0);
        sources.MouseFilter = Control.MouseFilterEnum.Ignore;
        strip.AddChild(sources);
        void Add(RoomSource source, bool left, bool right)
        {
            var icon = source.Icon();
            sources.AddChild(icon);
            if (left) targets.Floors.Add((icon, 0, line.LeftFloor!.Value));
            if (right) targets.Floors.Add((icon, 1, line.RightFloor!.Value));
        }
        if (x != null) Add(x, true, x == y);
        if (y != null && y != x) Add(y, false, true);
        // Separate the Ancient portrait from the adjacent row of relic icons.
        if (line.Section == Section.Ancients)
            strip.AddChild(new Control { CustomMinimumSize = new(4, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
    }

    private const int FloorNumberWidth = 36;
    private static void DecisionFloor(Container row, int? floor, DecisionComparison.Detail detail,
        MapPointHistoryEntry[] floors, bool left, DecisionTargets? targets, bool withIcon = true)
    {
        var number = Text(floor?.ToString() ?? "", 20, left ? Gold : Blue);
        number.Name = left ? "DecisionFloorLeft" : "DecisionFloorRight";
        number.HorizontalAlignment = HorizontalAlignment.Right;
        number.CustomMinimumSize = new(FloorNumberWidth, 0);
        // One hover target keeps the room open while moving between the number and icon.
        var visit = Row(row.GetThemeConstant("separation"));
        visit.MouseFilter = Control.MouseFilterEnum.Ignore;
        visit.AddChild(number);
        if (withIcon)
        {
            var point = floor is int n ? floors.ElementAtOrDefault(n - 1) : null;
            visit.AddChild(RoomSource.From(point, detail.Room)?.Icon() ??
                new Control { CustomMinimumSize = new(RoomSource.Size, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
        }
        row.AddChild(visit);
        if (floor is int value) targets?.Floors.Add((visit, left ? 0 : 1, value));
    }

    private static void RoomMenu(HBoxContainer cells, DecisionComparison.Line line, MapPointHistoryEntry[] leftFloors,
        MapPointHistoryEntry[] rightFloors, DecisionTargets? targets)
    {
        var a = line.LeftDetail;
        var b = line.RightDetail;
        var left = a.Menus ?? [];
        var right = b.Menus ?? [];
        var steps = Enumerable.Range(0, Math.Max(left.Length, right.Length))
            .Select(i => DecisionComparison.MenuSlots(left.ElementAtOrDefault(i) ?? [], right.ElementAtOrDefault(i) ?? [])).ToArray();
        var split = left.Length > 0 && right.Length > 0 &&
            steps.Any(step => step.Any(slot => !slot.Shared));
        DecisionVisits(cells, line, leftFloors, rightFloors, targets, split);
        if ((a.Subject ?? b.Subject) is { } subject)
        {
            var title = Text(subject, 20, a.Subject == null ? Blue : b.Subject == null ? Gold : Neutral);
            title.Name = "DecisionSubject";
            if (targets is { SubjectWidth: > 0 })
            {
                var font = title.GetThemeFont("font");
                var size = 20;
                while (size > 17 && font.GetStringSize(subject, fontSize: size).X > targets.SubjectWidth) size--;
                title.AddThemeFontSizeOverride("font_size", size);
                title.CustomMinimumSize = new(targets.SubjectWidth, 0);
                title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
            cells.AddChild(title);
        }

        var sequence = steps.Length > 1;
        var flow = DecisionFlow(sequence ? 3 : 5);
        cells.AddChild(flow);
        void Add(Control item)
        {
            item.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            flow.AddChild(item);
        }

        int optionIndex = 0;
        Control Choice(DecisionComparison.Part[] parts, bool pickedLeft, bool pickedRight, bool onLeft)
        {
            var picked = pickedLeft || pickedRight;
            var color = PickColor(pickedLeft, pickedRight);
            var content = Row(3);
            content.MouseFilter = Control.MouseFilterEnum.Ignore;
            foreach (var part in parts)
                content.AddChild(DecisionPart(part, onLeft, targets, picked ? color : Neutral,
                    onLeft ? line.LeftFloor : line.RightFloor, fontSize: sequence ? 18 : 20));
            if (!picked) content.Modulate = Unchosen;
            // A lone icon needs the same inset on all sides, selected or not.
            var iconOnly = parts is [{ Item: { } item, Prefix: null, Suffix: null }] &&
                !((string)item["id"]!).StartsWith("CARD.", StringComparison.Ordinal);
            return DecisionChoiceFrame(content, picked ? PickOutline(pickedLeft, pickedRight) : null, $"DecisionChoice{optionIndex++}",
                iconOnly ? 2 : sequence ? 3 : ChoicePadding);
        }

        IEnumerable<Control> Options(DecisionComparison.MenuSlot[] slots, bool stack)
        {
            foreach (var slot in slots)
            {
                if (slot.Shared)
                {
                    yield return Choice(slot.Left!.Parts, slot.Left.Picked, slot.Right!.Picked, slot.Left.Picked || !slot.Right.Picked);
                    continue;
                }
                Control Version(DecisionComparison.MenuOption? option, bool onLeft)
                {
                    var item = option != null ? Choice(option.Parts, onLeft && option.Picked, !onLeft && option.Picked, onLeft)
                        : new Control { CustomMinimumSize = new(0, DecisionItemSize), MouseFilter = Control.MouseFilterEnum.Ignore };
                    item.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                    return item;
                }
                if (stack)
                {
                    var versions = Column(2);
                    versions.MouseFilter = Control.MouseFilterEnum.Ignore;
                    versions.AddChild(Version(slot.Left, true));
                    versions.AddChild(Version(slot.Right, false));
                    yield return versions;
                }
                else
                {
                    if (slot.Left != null) yield return Version(slot.Left, true);
                    if (slot.Right != null) yield return Version(slot.Right, false);
                }
            }
        }

        for (int i = 0; i < steps.Length; i++)
        {
            var options = Options(steps[i], split).ToArray();
            if (line.RepeatingEvent != null && targets != null && options.Length == 2)
            {
                // Pad the slot, not the choice outline or its hover target.
                var slot = Row(0);
                slot.MouseFilter = Control.MouseFilterEnum.Ignore;
                slot.AddChild(options[0]);
                targets.FirstChoiceSlot = slot;
                Add(slot);
                Add(options[1]);
                continue;
            }
            if (!sequence || options.Length == 0)
            {
                foreach (var option in options) Add(option);
                continue;
            }
            // Keep short prompts together and attach the slash to the following option
            // even when a longer menu must wrap within the step.
            var group = Row(2);
            group.MouseFilter = Control.MouseFilterEnum.Ignore;
            if (i > 0) group.AddChild(Text("/", 18, Muted));
            var count = options.Sum(o => o.GetCombinedMinimumSize().X) <= 420 ? options.Length : 1;
            foreach (var option in options.Take(count)) group.AddChild(option);
            Add(group);
            foreach (var option in options.Skip(count)) Add(option);
        }
        var firstTarget = true;
        foreach (var target in Options(DecisionComparison.TargetSlots(line), false))
        {
            if (firstTarget && line.Section == Section.Campfires)
            {
                var gap = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                gap.AddThemeConstantOverride("margin_left", 12);
                gap.AddChild(target);
                Add(gap);
            }
            else Add(target);
            firstTarget = false;
        }

        var hasTicket = a.Ticket != null || b.Ticket != null;
        var sharedOutcome = !hasTicket && DecisionComparison.SharedActivity(line);
        // Wrap two short payouts together so the second never sits under an unrelated option.
        static bool ShortRelics(DecisionComparison.Part[]? parts) => parts is { Length: 1 or 3 } &&
            parts.All(p => p.Text == "·" || ((string?)p.Item?["id"])?.StartsWith("RELIC.", StringComparison.Ordinal) == true);
        var payouts = !hasTicket && !sharedOutcome && ShortRelics(a.Outcomes) && ShortRelics(b.Outcomes) ? Row(10) : null;
        void Details(DecisionComparison.Detail detail, bool onLeft, int? floor, string value)
        {
            if (floor == null) return;
            var tint = onLeft ? Gold : Blue;
            if (detail.Menus == null && detail.Parts == null)
            {
                var missingMenu = line.Section is Section.Ancients or Section.Events;
                Add(InlineLabel(Text(missingMenu ? Comparison("Unknown") : value, 19, tint)));
            }
            if (detail.Status != null) Add(Text(detail.Status, 17, tint));
            var outcomes = detail.Menus == null ? detail.Parts : detail.Outcomes;
            if (detail.Ticket is { } ticket)
            {
                var payout = Row(4);
                payout.MouseFilter = Control.MouseFilterEnum.Ignore;
                if (outcomes != null)
                    AppendParts(payout, outcomes, onLeft, targets, tint, floor, null, [Text("(", 20, tint)], suffix: Text(")", 20, tint));
                payout.AddChild(Text("→", 20, tint));
                DecisionFloor(payout, ticket.Floor, new(ticket.Room), onLeft ? leftFloors : rightFloors, onLeft, targets);
                payout.AddChild(Text(Comparison("Offered"), 17, tint));
                foreach (var relic in ticket.Offers) payout.AddChild(DecisionPart(relic, onLeft, targets, tint, ticket.Floor));
                Add(payout);
                return;
            }
            if (outcomes == null || sharedOutcome && !onLeft) return;
            if (sharedOutcome) tint = Colors.White;
            if (line.Section == Section.Campfires)
            {
                var healing = Row(5);
                healing.MouseFilter = Control.MouseFilterEnum.Ignore;
                foreach (var part in outcomes) healing.AddChild(DecisionPart(part, onLeft, targets, tint, floor));
                Add(healing);
            }
            else AppendParts((Container?)payouts ?? flow, outcomes, onLeft, targets, tint, floor, null, [Text("(", 20, tint)], suffix: Text(")", 20, tint));
        }
        Details(a, true, line.LeftFloor, line.Left);
        Details(b, false, line.RightFloor, line.Right);
        if (payouts != null)
        {
            payouts.MouseFilter = Control.MouseFilterEnum.Ignore;
            Add(payouts);
        }
    }

    private static HFlowContainer DecisionFlow(int gap)
    {
        var flow = new HFlowContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        flow.AddThemeConstantOverride("h_separation", gap);
        flow.AddThemeConstantOverride("v_separation", 2);
        return flow;
    }

    // Wrap separators with the item they introduce. Only the item owns the preview.
    private static void AppendParts(Container flow, DecisionComparison.Part[] parts, bool left,
        DecisionTargets? targets, Color tint, int? floor, DecisionComparison.Part[]? other,
        Control[]? prefix = null, bool discarded = false, Control? suffix = null)
    {
        HBoxContainer? group = null;
        void Attach(Control control)
        {
            if (group == null)
            {
                group = Row(flow.GetThemeConstant(flow is HBoxContainer ? "separation" : "h_separation"));
                group.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                group.MouseFilter = Control.MouseFilterEnum.Ignore;
                flow.AddChild(group);
            }
            group.AddChild(control);
        }
        foreach (var control in prefix ?? []) Attach(control);
        for (int i = 0; i < parts.Length; i++)
        {
            var item = DecisionPart(parts[i], left, targets, tint, floor, other?[i].Trace, discarded: discarded);
            if (parts[i] is { Item: null, Text: "·" or "→" }) Attach(item);
            else
            {
                if (i == parts.Length - 1 && suffix != null)
                {
                    Attach(item);
                    Attach(suffix);
                }
                else if (group != null) group.AddChild(item);
                else flow.AddChild(item);
                group = null;
            }
        }
    }

    private static Control DecisionPart(DecisionComparison.Part part, bool left, DecisionTargets? targets, Color tint,
        int? floor, DecisionComparison.PotionTrace? rightTrace = null, int fontSize = 20, bool discarded = false)
    {
        Control item = part.Item != null
            ? Decorate(DecisionItem(part.Item, left, targets, false, trace: part.Trace, floor: floor,
                rightTrace: rightTrace, lost: part.Removed || discarded), part, tint)
            : part.Text == "·" ? ItemDot() : InlineLabel(Text(part.Text, fontSize, tint));
        item.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        item.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return item;
    }

    private static Label InlineLabel(Label label)
    {
        if (label.GetMinimumSize().X > 280)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new(280, 0);
        }
        return label;
    }

    private static TextureRect DecisionTrash(string action)
    {
        var mark = TrashIcon(action);
        mark.Name = "TrashMark";
        mark.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        mark.MouseFilter = Control.MouseFilterEnum.Ignore;
        return mark;
    }

    private static Control Decorate(Control item, DecisionComparison.Part part, Color color)
    {
        if (!part.Removed && part.Prefix == null && part.Suffix == null) return item;
        // Keep prices and action labels with the item but outside its title style and hover target.
        var group = Row(5);
        group.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (part.Removed) group.AddChild(DecisionTrash("Removed from deck"));
        else if (part.Prefix is "↑" or "↓") group.AddChild(UpgradeMark(part.Prefix == "↑", color));
        else if (part.Prefix != null) AppendItemText(group, part.Prefix, 20, color);
        group.AddChild(item);
        if (part.Suffix != null) AppendItemText(group, part.Suffix, 20, color);
        return group;
    }

    private const int ChoicePadding = 6;
    private static PanelContainer DecisionChoiceFrame(Control content, Color? edge, string name, int padding = ChoicePadding)
    {
        var frame = new PanelContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore };
        var style = ItemStyle(edge);
        style.ContentMarginLeft = style.ContentMarginRight = padding;
        style.ContentMarginTop = style.ContentMarginBottom = 2;
        frame.AddThemeStyleboxOverride("panel", style);
        frame.AddChild(content);
        return frame;
    }

    private static Control DecisionItem(JsonNode state, bool left, DecisionTargets? targets, bool dimmed, Color? choiceColor = null,
        DecisionComparison.PotionTrace? trace = null, int? floor = null, DecisionComparison.PotionTrace? rightTrace = null,
        bool lost = false)
    {
        var cell = Row(5);
        cell.MouseFilter = Control.MouseFilterEnum.Ignore;
        cell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        cell.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        var id = ModelId.Deserialize((string)state["id"]!);
        Label? label = null;
        TextureRect icon;
        Func<AbstractModel> read;
        if (id.Category == "RELIC")
        {
            var relic = RelicModel.FromSerializable(state.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!);
            if (targets != null) relic.Owner = targets.Run(left).Previews.Owner;
            icon = RelicIcon(relic, DecisionItemSize);
            icon.Name = "DecisionRelicIcon";
            read = () => relic;
        }
        else if (id.Category == "POTION")
        {
            var potion = SaveUtil.PotionOrDeprecated(id).ToMutable();
            if (targets != null) potion.Owner = targets.Run(left).Previews.Owner;
            icon = Icon(potion.Image, potion.Title.GetFormattedText(), DecisionItemSize);
            icon.Name = "DecisionPotionIcon";
            read = () => potion;
        }
        else
        {
            CardModel ReadCard() => targets?.ReadCard(state, left) ?? HistoryCards.Read(state);
            read = ReadCard;
            var display = ComparisonCardRow.Describe(state, ReadCard);
            label = ComparisonInventorySlot.ItemTitle(display.Title,
                lost ? ComparisonInventorySlot.LostText : ComparisonCardRow.TitleColor(display.Upgrade));
            icon = ComparisonCardRow.CardIcon(display, 26);
            icon.Name = "DecisionCardIcon";
            icon.CustomMinimumSize = icon.Size;
            if (display.Enchantment != null)
            {
                // The inventory badge overhangs the back. Keep it inside the row and
                // reserve its zoomed width before laying out either kind of card title.
                var badge = icon.GetChildren().OfType<TextureRect>().Single();
                var center = icon.Size / 2;
                badge.Position = new(badge.Position.X, center.Y * (1 + 1 / DecisionZoom) - badge.Size.Y);
                var right = center.X + (badge.GetRect().End.X - center.X) * DecisionZoom;
                cell.AddThemeConstantOverride("separation", Mathf.CeilToInt(right - icon.Size.X) + 3);
            }
        }
        icon.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (lost) icon.Modulate = Unavailable;
        if (dimmed) cell.Modulate = Unchosen;
        icon.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (lost && choiceColor != null) cell.AddChild(DecisionTrash("Removed from deck"));
        cell.AddChild(icon);
        var inline = choiceColor == null;
        if (label != null)
        {
            label.Name = inline ? "DecisionCardName" : "CardOption";
            label.AddThemeFontSizeOverride("font_size", 20);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            if (inline) InlineLabel(label);
            cell.AddChild(label);
        }
        if (label == null || inline)
        {
            targets?.Cells.Add(new(cell, icon, read) { Trace = trace, RightTrace = rightTrace, Left = left, Floor = floor });
            return cell;
        }
        var frame = DecisionChoiceFrame(cell, dimmed ? null : choiceColor, "DecisionCardFrame");
        targets?.Cells.Add(new(frame, icon, read));

        // Equal-width menu columns, but keep the outline and hover area close to the card.
        var slot = new Control
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        slot.AddChild(frame);
        slot.Ready += () =>
        {
            var width = frame.GetCombinedMinimumSize().X;
            var chrome = width - label.GetCombinedMinimumSize().X;
            void Fit()
            {
                // Fit narrow card and shop slots before wrapping long titles.
                var size = 20;
                var fitted = width;
                if (targets is { ReserveRelicAction: true } or { ReserveUnopened: true } or { Shop: true })
                {
                    while (fitted > slot.Size.X && size > 16)
                        fitted = chrome + label.GetThemeFont("font").GetStringSize(label.Text, fontSize: --size).X;
                    if (size != label.GetThemeFontSize("font_size")) label.AddThemeFontSizeOverride("font_size", size);
                }
                label.AutowrapMode = slot.Size.X < fitted ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
                frame.Size = new(Math.Min(fitted, slot.Size.X), 0);
                frame.Position = new(targets?.Shop == true ? (slot.Size.X - frame.Size.X) / 2 : 0,
                    (slot.Size.Y - frame.Size.Y) / 2);
                slot.CustomMinimumSize = new(0, frame.Size.Y);
            }
            slot.Resized += Fit;
            frame.MinimumSizeChanged += Fit;
            Fit();
        };
        return slot;
    }

    internal static void LinkReroll(DecisionEntry original, DecisionEntry replacement, DecisionComparison.RerollLink link)
    {
        var frame = original.Targets.RerollFrame!;
        var column = replacement.Targets.RelicActionColumn!;
        var connected = !link.Separate && link.From + 1 == link.To;

        // The rows keep independent hover and filter behavior. Share just the rerolling
        // visit, drawing it on the second row so its stripe cannot cover the marker.
        void CenterVisit(int side)
        {
            var before = original.Targets.Floors;
            var after = replacement.Targets.Floors;
            var i = before.FindIndex(f => f.Side == side);
            var j = after.FindIndex(f => f.Side == side);
            var visit = before[i].Owner;
            Control Space(Control owner)
            {
                var parent = owner.GetParent();
                var slot = new Control { CustomMinimumSize = owner.GetCombinedMinimumSize(), MouseFilter = Control.MouseFilterEnum.Ignore };
                parent.AddChild(slot);
                parent.MoveChild(slot, owner.GetIndex());
                parent.RemoveChild(owner);
                return slot;
            }
            var first = Space(visit);
            var slot = Space(after[j].Owner);
            after[j].Owner.Free();
            after[j] = before[i];
            slot.AddChild(visit);
            slot.Ready += () =>
            {
                first.CustomMinimumSize = slot.CustomMinimumSize = visit.Size = visit.GetCombinedMinimumSize();
            };
            // A differing upgrade can split either menu. Use the bounds of both
            // complete rows after layout, not the height of a single version.
            original.Row.Resized += slot.QueueRedraw;
            replacement.Row.Resized += slot.QueueRedraw;
            slot.Draw += () =>
            {
                var top = original.Row.GlobalPosition.Y - slot.GlobalPosition.Y;
                var bottom = replacement.Row.GetGlobalRect().End.Y - slot.GlobalPosition.Y;
                visit.Position = new(0, (top + bottom - visit.Size.Y) / 2);
                // Adjacent pairs share one edge. Preblend the tint so overdrawing
                // that edge doesn't double its opacity.
                var rule = DecisionStripe(0).Lerp(side == 0 ? Gold : Blue, .34f);
                slot.DrawLine(new(6, top), new(slot.Size.X - 2, top), rule, 1);
                slot.DrawLine(new(6, bottom), new(slot.Size.X - 2, bottom), rule, 1);
            };
        }
        if (connected && link.Left) CenterVisit(0);
        if (connected && link.Right) CenterVisit(1);

        var arrow = new Control { Name = "RerollArrow", MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddChild(arrow);
        original.Row.Resized += arrow.QueueRedraw;
        column.Resized += arrow.QueueRedraw;
        arrow.Draw += () =>
        {
            var middle = column.GetGlobalRect().GetCenter().Y - arrow.GlobalPosition.Y;
            var start = frame.GetGlobalRect().End.X - arrow.GlobalPosition.X + 4;
            var top = frame.GetGlobalRect().GetCenter().Y - arrow.GlobalPosition.Y;
            // Leave space for an outgoing arrow. An unused reroll on the other
            // run's half of a split menu must not pull this arrow toward it.
            var bottom = middle;
            if (replacement.Line.LeftDetail.Rerolled || replacement.Line.RightDetail.Rerolled)
                bottom = Math.Min(middle, replacement.Targets.RerollFrame!.GetGlobalRect().GetCenter().Y - arrow.GlobalPosition.Y - 6);
            // Where the runs branch, mark each replacement locally in its own
            // run's color instead of drawing a shared arrow across unrelated rows.
            if (!connected)
            {
                start = column.GlobalPosition.X - arrow.GlobalPosition.X +
                    (replacement.Targets.RerollFrame != null ? 59 : link.Left ? 14 : 47);
                top = middle - 9;
                bottom = middle + 9;
            }
            DrawRerollArrow(arrow, start, top, bottom, PickColor(link.Left, link.Right));
        };
    }

    private static void DrawRerollArrow(Control arrow, float x, float top, float bottom, Color ink)
    {
        // The last Bézier handle and the arrowhead share a tangent, pointing down and left.
        var back = new Vector2(.8f, -.6f);
        var tip = new Vector2(x + 2, bottom);
        var start = new Vector2(x, top);
        var reach = Math.Min(19, (bottom - top) * .7f);
        var first = start + new Vector2(reach, 0);
        var last = tip + back * reach;
        var curve = new Vector2[25];
        for (var i = 0; i < curve.Length; i++)
        {
            var t = i / (float)(curve.Length - 1);
            var u = 1 - t;
            curve[i] = start * (u * u * u) + first * (3 * u * u * t) + last * (3 * u * t * t) + tip * (t * t * t);
        }
        var head = tip + back * 7;
        var wing = new Vector2(-back.Y, back.X) * 6;
        arrow.DrawPolyline(curve, ink, 1.8f, true);
        arrow.DrawPolyline([head - wing, tip, head + wing], ink, 1.8f, true);
    }

    private static Color PickColor(bool a, bool b) =>
        a && b ? Colors.White : a ? LeftOutline : b ? RightOutline : new Color("92a1b3");

    private static Color PickOutline(bool a, bool b) => a && b ? new Color("9ca6b2") : PickColor(a, b);

    private static GridContainer DecisionGrid(int columns)
    {
        var grid = new GridContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Columns = columns
        };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 0);
        return grid;
    }

    private static void CardMenu(HBoxContainer cells, DecisionComparison.Line line,
        MapPointHistoryEntry[] leftFloors, MapPointHistoryEntry[] rightFloors, DecisionTargets? targets)
    {
        var left = line.LeftDetail.Cards;
        var right = line.RightDetail.Cards;
        var slots = DecisionComparison.CardSlots(line);
        var actionLeft = line.LeftDetail.RelicAction;
        var actionRight = line.RightDetail.RelicAction;
        var reserveRelicAction = targets?.ReserveRelicAction == true || actionLeft != null || actionRight != null;
        bool split = left != null && right != null && (line.LeftDetail.Status != null || line.RightDetail.Status != null ||
            slots.Any(s => !s.Shared));
        // Keep the floor pair beside each band of stacked options, even on large grid rewards.
        var bands = Column(2);
        bands.MouseFilter = Control.MouseFilterEnum.Ignore;
        bands.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        cells.AddChild(bands);
        foreach (var band in slots.Chunk(split ? 5 : slots.Length))
        {
            var strip = Row(8);
            strip.MouseFilter = Control.MouseFilterEnum.Ignore;
            bands.AddChild(strip);
            DecisionVisits(strip, line, leftFloors, rightFloors, targets, split);
            var grid = DecisionGrid(split ? band.Length : CardColumns(band.Length));
            strip.AddChild(grid);
            foreach (var slot in band)
            {
                if (slot.Shared || !split)
                    grid.AddChild(Option(slot.Left ?? slot.Right!, slot.Left?.Picked == true, slot.Right?.Picked == true, slot.Left != null));
                else
                {
                    var versions = Column(2);
                    versions.MouseFilter = Control.MouseFilterEnum.Ignore;
                    versions.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    versions.AddChild(Option(slot.Left, slot.Left?.Picked == true, false, true));
                    versions.AddChild(Option(slot.Right, false, slot.Right?.Picked == true, false));
                    grid.AddChild(versions);
                }
            }
        }
        if (reserveRelicAction)
        {
            var column = ActionColumn(96);
            if (targets != null) targets.RelicActionColumn = column;
            // Driftwood and Pael's Wing come from different Act 2 Ancients.
            if ((actionLeft ?? actionRight) is { } action)
                Alternative(column, action.Reroll ? "Reroll" : "Sacrifice", actionLeft, actionRight);
        }
        if (line.HasUnopened || targets?.ReserveUnopened == true)
        {
            var column = ActionColumn(100);
            if (line.HasUnopened) column.AddChild(ActionFrame("Unopened", line.LeftDetail.Unopened, line.RightDetail.Unopened));
        }
        var endLeft = left?.FirstOrDefault(o => o.Skip || o.ConfirmedEmpty);
        var endRight = right?.FirstOrDefault(o => o.Skip || o.ConfirmedEmpty);
        var empty = (endLeft ?? endRight)?.ConfirmedEmpty == true;
        Alternative(ActionColumn(reserveRelicAction && !empty ? 52 : 100), empty ? "No cards" : "Skip", endLeft, endRight);

        HBoxContainer ActionColumn(int width)
        {
            var column = Row(0);
            column.MouseFilter = Control.MouseFilterEnum.Ignore;
            column.CustomMinimumSize = new(width, 0);
            cells.AddChild(column);
            return column;
        }

        static PanelContainer ActionFrame(string key, bool a, bool b, Color? available = null)
        {
            var label = Text(Comparison(key), 19, a || b ? PickColor(a, b) : available ?? PickColor(false, false));
            label.Name = $"Decision{key}";
            if (!a && !b) label.Modulate = Unchosen;
            var frame = DecisionChoiceFrame(label, a || b ? PickOutline(a, b) : null, $"Decision{key}Frame");
            frame.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            return frame;
        }

        void Alternative(HBoxContainer column, string key, DecisionComparison.CardOption? a, DecisionComparison.CardOption? b)
        {
            if ((a ?? b) is not { } action) return;
            var frame = ActionFrame(key, a?.Picked == true, b?.Picked == true,
                a == null && left != null ? Blue : b == null && right != null ? Gold : null);
            if (targets != null && action.Reroll) targets.RerollFrame = frame;
            if (!split || a != null && b != null)
            {
                column.AddChild(frame);
                return;
            }
            var versions = Column(2);
            versions.MouseFilter = Control.MouseFilterEnum.Ignore;
            frame.SizeFlagsVertical |= Control.SizeFlags.Expand;
            var blank = new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            versions.AddChild(a == null ? blank : frame);
            versions.AddChild(b == null ? blank : frame);
            column.AddChild(versions);
        }

        Control Option(DecisionComparison.CardOption? option, bool a, bool b, bool onLeft)
        {
            var outline = PickOutline(a, b);
            if (option?.Faces is [var state]) return DecisionItem(state, onLeft, targets, !a && !b, outline);
            if (option?.Faces is { } bundle)
            {
                var group = Column(2);
                group.MouseFilter = Control.MouseFilterEnum.Ignore;
                group.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                group.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                foreach (var face in bundle) group.AddChild(DecisionItem(face, onLeft, targets, !a && !b, outline));
                return group;
            }
            var label = Text(option?.Text ?? "", 19, PickColor(a, b));
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return label;
        }
    }

    // The heading supplies the ordinary room type. A ? shop or Fake Merchant still
    // needs its source, as does the specific Ancient or a reward from a mixed section.
    private static (RoomSource? Left, RoomSource? Right) RoomSources(DecisionComparison.Line line,
        MapPointHistoryEntry[] leftFloors, MapPointHistoryEntry[] rightFloors)
    {
        if (line.Section is not (Section.Ancients or Section.Shops or Section.Rewards)) return default;
        var a = line.LeftFloor is int left ? leftFloors.ElementAtOrDefault(left - 1) : null;
        var b = line.RightFloor is int right ? rightFloors.ElementAtOrDefault(right - 1) : null;
        static bool Ordinary(MapPointHistoryEntry? point) => point == null || point.MapPointType == MapPointType.Shop;
        if (line.Section == Section.Shops && Ordinary(a) && Ordinary(b)) return default;
        return (RoomSource.From(a, line.LeftDetail.Room), RoomSource.From(b, line.RightDetail.Room));
    }
}
