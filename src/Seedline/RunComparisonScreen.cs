using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Localization.Fonts;
using static Seedline.NoticeText;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.InspectScreens;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline;

// A read-only prototype built from the same interactive controls as vanilla history.
internal sealed partial class RunComparisonScreen
{
    internal sealed class SavedRun(RunHistory history, HistoryFile? file = null)
    {
        private JsonObject? json;
        private List<SerializableModifier>? settings;
        private RunComparisonData.Setup? setup;
        internal RunHistory History => history;
        internal List<SerializableModifier> Settings => settings ??= RunModifiers.Settings(history.Modifiers);
        internal HistoryId HistoryId { get; } = HistoryId.From(history.StartTime, file);
        internal bool Defeated => !history.Win && !history.WasAbandoned;
        internal JsonObject Json => json ??= DisplayHistory();
        internal JsonObject? Records { get; } = RunHistoryLabels.ComparisonRecords(history) is { } records &&
            RunComparisonData.KnownSchema(records) ? records : null;
        internal HistoryView View => new(Json, Records);
        private RunComparisonInventory? inventory;
        internal RunComparisonInventory Inventory => inventory ??= new(View, HistoryId.File.Name);
        private Player? inventoryOwner;
        internal Player InventoryOwner => inventoryOwner ??= CreatePreviewOwner(history.Players[0].Character);
        private RoomRun? room;
        internal RoomRun Room => room ??= RoomRun.FromHistory(history, Records);
        internal RunComparisonPair.Side ComparisonSide() => RunComparisonPair.Side.History(Json, Records);
        private SerializableCard[]? finalDeck;
        private SerializableRelic[]? finalRelics;
        private Dictionary<(string Relic, int Floor), int>? ancientActs;

        internal int? AncientAct(string relic, int floor)
        {
            if (ancientActs == null)
            {
                var choices = new Dictionary<(string, int), int>();
                var visited = 0;
                for (int act = 0; act < history.MapPointHistory.Count; act++)
                {
                    var points = history.MapPointHistory[act];
                    for (int i = 0; act > 0 && i < points.Count; i++)
                        if (points[i].MapPointType == MapPointType.Ancient)
                            foreach (var choice in points[i].GetEntry(history.Players[0].Id).AncientChoices)
                                if (choice.WasChosen) choices.TryAdd((choice.TextKey, visited + i + 1), act);
                    visited += points.Count;
                }
                ancientActs = choices;
            }
            return ancientActs.TryGetValue((relic, floor), out var found) ? found : null;
        }

        // Checkpoints share state nodes across floors. Cache by that state, not by the displayed floor.
        private readonly Dictionary<JsonNode, CardModel> cardModels = new();
        private readonly Dictionary<(JsonNode State, int Occurrence), RelicModel> relicModels = [];

        internal CardModel Card(RunComparisonInventory.Copy copy)
        {
            if (cardModels.TryGetValue(copy.Value, out var model)) return model;
            var saved = copy.FinalIndex is int i ? (finalDeck ??= history.Players[0].Deck.ToArray())[i]
                : copy.Value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
            var state = copy.Lost is int floor ? HistoryCards.Find(Room, floor, saved.Id) : copy.Value;
            using (HistoryCards.Enter(history, state))
                model = CardModel.FromSerializable(saved);
            model.Owner = InventoryOwner;
            return cardModels[copy.Value] = model;
        }

        internal RelicModel Relic(RunComparisonInventory.Copy copy, int occurrence)
        {
            var key = (copy.Value, occurrence);
            if (relicModels.TryGetValue(key, out var model)) return model;
            var saved = copy.FinalIndex is int i ? (finalRelics ??= history.Players[0].Relics.ToArray())[i]
                : copy.Value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!;
            model = RelicModel.FromSerializable(saved);
            model.Owner = InventoryOwner;
            // Lost relics are reconstructed separately at each checkpoint, not shared state-table entries.
            if (copy.Lost == null) relicModels[key] = model;
            return model;
        }
        private JsonObject DisplayHistory()
        {
            // Routes and inventory read the migrated player's items and room history.
            static JsonNode Project<T>(T value) => JsonSerializer.SerializeToNode(value, JsonSerializationUtility.GetTypeInfo<T>())!;
            return new JsonObject
            {
                ["start_time"] = history.StartTime,
                ["ascension"] = history.Ascension,
                ["players"] = Project(history.Players),
                ["map_point_history"] = Project(history.MapPointHistory),
                ["modifiers"] = Setup.Modifiers
            };
        }
        internal RunComparisonData.Setup Setup => setup ??= new(RunHistoryLabels.IsSeedline(history), history.Players.Count,
            history.Players[0].Character.ToString(), history.Seed, SupportsMode(history.GameMode), history.Ascension, RunComparisonData.BuildFromRecords(Records),
            JsonSerializer.SerializeToNode(Settings, JsonSerializationUtility.GetTypeInfo<List<SerializableModifier>>())!.AsArray());

        internal CheckpointInventory? Entry(int? floor) => floor == null ? null : Inventory.Entry(floor.Value);
    }
    private sealed record MapNode(Visit Visit, int Floor, NMapPointHistoryEntry Node, IEnumerable<string> MatchKeys)
    {
        internal int Side => Visit.Side;
    }
    private sealed record ItemNode(int Side, string Id, PanelContainer Frame, int[] Floors, int? AncientAct = null, int[]? UpgradeFloors = null);
    internal static readonly Color Gold = new("dfbb72");
    internal static readonly Color Blue = new("82cbd8");
    private static readonly Color Neutral = new("d4d7db");
    private static readonly Color LeftOutline = new("dfb35c");
    private static readonly Color RightOutline = new("67c7d8");
    private static readonly Color Background = new("0b111b");
    private static readonly Color PickerEdge = new("526170");
    internal static readonly Color ButtonText = new("ede7d9");
    private static readonly Color Ink = new("121b26");
    private static readonly Color Muted = new("aeb7c4");
    private static readonly Color SeparatorGray = new("b3b3b3");
    private static readonly Color Unchosen = new(1, 1, 1, .6f);
    internal static readonly Color Unavailable = new(1, 1, 1, .45f);
    private readonly ComparisonRoot root = new() { Name = "SeedlineComparison", MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly Catalog catalog;
    private List<SavedRun> runs => catalog.Runs;
    private const int SingleRun = -1;
    private const int PageSideMargin = 40;
    private const int InventoryHeadingWidth = 104;
    private static string SingleRunLabel => Comparison("Single run");
    private readonly Label screenTitle = Text(Comparison("Run comparison"), 32, Gold);
    private readonly Godot.Button swap = Button("", "SwapRuns");
    private readonly Godot.Button export = Button(NoticeText.Get("ExportDiagnostics"), "ExportComparison");
    private readonly List<MapNode> maps = [];
    private readonly List<ItemNode> items = [];
    private sealed record SelectedRoom(int Act, int Slot, int? FloorA, int? FloorB);
    private SelectedRoom? selectedRoom;
    private RewardFloorLinks? rewardFloors;
    private readonly RouteSelectionFrame selectionFrame = new() { Name = "RouteSelection", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private VBoxContainer body = null!;
    private readonly ScrollContainer scroll = new()
    {
        Name = "ComparisonScroll",
        SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        VerticalScrollMode = ScrollContainer.ScrollMode.Reserve
    };
    private readonly VBoxContainer routes = Column(8);
    private readonly NBackButton close = GD.Load<PackedScene>("res://scenes/ui/back_button.tscn").Instantiate<NBackButton>();
    private readonly HBoxContainer shared = Row(16);
    private readonly RunPicker left = new() { Name = "LeftRun", KeepRows = true };
    private readonly RunPicker right = new() { Name = "RightRun" };
    private readonly Control menuBackdrop = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly HBoxContainer leftSummary = Row(12);
    private readonly HBoxContainer rightSummary = Row(12);
    private readonly Control parent;
    private readonly Control entryButton;

    private RunComparisonScreen(Control parent, Control entryButton, Catalog catalog)
    {
        this.parent = parent;
        this.entryButton = entryButton;
        this.catalog = catalog;
        root.Navigate = Navigate;
    }

    private static bool SupportsMode(GameMode mode) => mode is GameMode.Standard or GameMode.Dread;
    private static bool SupportsHistory(RunHistory history) => history.Players.Count == 1 && SupportsMode(history.GameMode) &&
        RunHistoryLabels.IsSeedline(history) && history.Modifiers?.All(m => m != null) == true;
    internal static bool CanCompare(RunHistory history) => SupportsHistory(history) && Floors(history) != 1;

    internal static IEnumerable<SavedRun> LocalHistories()
    {
        foreach (var file in HistoryLibrary.Current.Files(HistorySource.Personal))
            if (LoadInspectable(file) is { } run) yield return run;
    }

    internal static SavedRun? LoadInspectable(HistoryFile file, long? expectedStart = null) =>
        HistoryLibrary.Current.Load(file, expectedStart) is { } history && CanCompare(history) ? new(history, file) : null;

    private void Build(int initial, int partner = SingleRun)
    {
        long started = Stopwatch.GetTimestamp();
        parent.AddChild(root);
        root.AddToGroup(ComparisonScreens);
        root.AddChild(hoverDelay);
        root.AddChild(roomClick);
        roomClick.Timeout += () =>
        {
            if (GodotObject.IsInstanceValid(pendingNode) && pendingNode!.IsVisibleInTree() && OwnsNavigation())
                pendingEntry?.Invoke();
            pendingEntry = null;
            pendingNode = null;
        };
        hoverDelay.Timeout += () => { var show = pendingRoom; pendingRoom = null; show?.Invoke(); };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var background = new ColorRect { Color = Background, MouseFilter = Control.MouseFilterEnum.Stop };
        root.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var margin = new MarginContainer();
        root.AddChild(margin);
        root.AddChild(menuBackdrop);
        menuBackdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        menuBackdrop.GuiInput += input =>
        {
            var open = left.Menu.Visible ? left : right;
            var other = open == left ? right : left;
            if (open.DismissOnBackdropClick(menuBackdrop, input) is { ButtonIndex: MouseButton.Left } click &&
                other.GetGlobalRect().HasPoint(click.GlobalPosition))
                other.EmitSignal(Godot.Button.SignalName.Pressed);
        };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var edge in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + edge, edge is "top" or "bottom" ? 18 : PageSideMargin);
        var page = Column(8);
        margin.AddChild(page);
        var heading = Row(20);
        page.AddChild(heading);
        heading.AddChild(screenTitle);
        shared.Name = "ComparisonMetadata";
        shared.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(shared);
        heading.AddChild(loading);
        if (parent is NRunHistory && !RunManager.Instance.IsInProgress)
            heading.AddChild(Text(Comparison("Right-click to replay  ·  Double-click to pin"), 17, Muted));
        heading.AddChild(export);
        export.Hide();
        export.Pressed += () =>
        {
            int? PinnedFloor(int side) => pins[side]?.Visit is { } visit
                ? visit.Run.History.MapPointHistory.Take(visit.Act).Sum(points => points.Count) + visit.Point + 1 : null;
            if (right.Selected != SingleRun)
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(DiagnosticExport.ExportComparison(export,
                    runs[left.Selected], runs[right.Selected], selectedRoom?.FloorA, selectedRoom?.FloorB, PinnedFloor(0), PinnedFloor(1)));
        };
        var pickers = Row(16);
        page.AddChild(pickers);
        ConfigurePicker(left, leftSummary, pickers);
        swap.CustomMinimumSize = new(46, 38);
        swap.AccessibilityName = Comparison("Swap runs");
        swap.Icon = SvgIcon($"<path d='M5 10h22m-6-6 6 6-6 6'/><path stroke='#{Blue.ToHtml(false)}' d='M27 23H5m6-6-6 6 6 6'/>");
        swap.IconAlignment = HorizontalAlignment.Center;
        swap.ExpandIcon = false;
        swap.Hide();
        ComparisonButton.ReleaseFocusOnClick(swap);
        swap.Pressed += () => { var index = left.Selected; left.Select(right.Selected); right.Select(index); Refresh(); };
        // Keep both selectors in place when single-run inspection hides Swap.
        var swapSlot = new MarginContainer { CustomMinimumSize = swap.GetCombinedMinimumSize() };
        pickers.AddChild(swapSlot);
        swapSlot.AddChild(swap);
        ConfigurePicker(right, rightSummary, pickers);
        var routeCenter = new CenterContainer { Name = "FrozenRoutes" };
        root.AddChild(selectionFrame);
        page.AddChild(routeCenter);
        routeCenter.AddChild(routes);
        AddDecisionPages(page);
        page.AddChild(scroll);
        scroll.GetVScrollBar().ValueChanged += _ => autoPair = false;
        var hotkeys = NHotkeyManager.Instance!;
        hotkeys.AddBlockingScreen(root);
        close.Name = "CloseComparison";
        close.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft, Control.LayoutPresetMode.KeepSize);
        root.AddChild(close);
        close.Released += _ => Close();
        close.Enable();
        // Keep Back stationary at Act 2 height. Short routes must still clear it before the tabs.
        close.Get("_moveTween").As<Tween>().Kill();
        var window = root.GetWindow();
        void ReserveBackSpace() => routeCenter.CustomMinimumSize = new(0,
            Math.Max(close.Size.Y, close.GetGlobalRect().End.Y - routeCenter.GlobalPosition.Y));
        void PlaceBack()
        {
            close.Position = new(-40, window.GetVisibleRect().Size.Y * .24f - close.Size.Y / 2);
            ReserveBackSpace();
        }
        routeCenter.ItemRectChanged += ReserveBackSpace;
        window.SizeChanged += PlaceBack;
        PlaceBack();
        root.TreeExiting += () =>
        {
            window.SizeChanged -= PlaceBack;
            RenderingServer.FramePreDraw -= work.BeginDraw;
            work.Routes = work.Inventory = null;
            ClearRoomDetails();
            hotkeys.RemoveBlockingScreen(root);
        };
        root.FocusMode = Control.FocusModeEnum.All;
        root.GrabFocus();
        left.Select(initial);
        right.Select(partner);
        autoPair = partner == SingleRun;
        left.ChoiceMade += ChooseLeft;
        right.ChoiceMade += Refresh;
        screenTitle.Text = Comparison(autoPair ? "Run inspection" : "Run comparison");
        loading.Name = "HistorySearch";
        loading.Hide();
        root.AddChild(work);
        RenderingServer.FramePreDraw += work.BeginDraw;
        work.Timeout += () =>
        {
            if (!root.IsQueuedForDeletion() && root.IsVisibleInTree()) Discover();
        };
        var knownPartner = autoPair ? catalog.KnownPartner(initial) : partner;
        if (knownPartner is int selection)
        {
            right.Select(selection);
            rendered = true;
            left.Disabled = right.Disabled = catalog.Complete && runs.Count == 1;
            RefreshView();
            ContinueRender(started);
            return;
        }
        RefreshPickers();
        // Unknown partner: draw Back before reading other histories from disk.
        root.Draw += StartAfterDraw;
        void StartAfterDraw()
        {
            root.Draw -= StartAfterDraw;
            work.Start();
        }
    }

    private void Close()
    {
        if (menuBackdrop.Visible)
        {
            (left.Menu.Visible ? left : right).Menu.Hide();
            return;
        }
        if (pinnedBox != null)
        {
            RecordNavigation(ClearPins);
            return;
        }
        ClearRoomDetails();
        NHoverTipSet.Clear();
        root.QueueFree();
        entryButton.TryGrabFocus();
    }

    private void ConfigurePicker(RunPicker picker, HBoxContainer summary, HBoxContainer row)
    {
        var column = Row(10);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        column.SizeFlagsStretchRatio = 1;
        row.AddChild(column);
        var accent = picker == right ? Blue : Gold;
        StylePicker(picker, accent);
        root.AddChild(picker.Menu);
        picker.Disabled = true;
        picker.Pressed += () =>
        {
            if (picker.Menu.Visible) { picker.Menu.Hide(); return; }
            (picker == left ? right : left).Menu.Hide();
            autoPair = false;
            if (picker == right)
            {
                rightScan = new();
                picker.AddOption(SingleRun, SingleRunLabel, false, accent).AddChild(Text(SingleRunLabel, 22, Muted));
            }
            menuBackdrop.MoveToFront();
            menuBackdrop.Show();
            picker.OpenMenu(root.Size.Y / 2, revealSelection: picker == right);
            work.Start();
            ResetSearchNotice();
        };
        picker.Menu.Hidden += () => { menuBackdrop.Hide(); ResetSearchNotice(); };
        column.AddChild(picker);
        summary.Name = "RunSummary";
        picker.AttachSummary(summary);
    }

    internal static void StylePicker(RunPicker picker, Color accent)
    {
        StyleButton(picker, accent);
        picker.CustomMinimumSize = new(0, 38);
        picker.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        picker.Alignment = HorizontalAlignment.Left;
        picker.AddThemeConstantOverride("icon_max_width", 28);
        picker.Menu.AddThemeStyleboxOverride("panel", Panel(Ink, PickerEdge));
        var arrow = Icon(DisclosureClosedIcon, "");
        arrow.Name = "SelectorDisclosure";
        arrow.MouseFilter = Control.MouseFilterEnum.Ignore;
        picker.Menu.VisibilityChanged += () => arrow.Texture = picker.Menu.Visible ? DisclosureOpenIcon : DisclosureClosedIcon;
        picker.AddChild(arrow);
        arrow.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        arrow.OffsetLeft = -32;
        arrow.OffsetRight = -4;
        arrow.OffsetTop = -14;
        arrow.OffsetBottom = 14;
    }

    internal static Texture2D? CharacterIcon(RunHistory run) => run.Players.Count == 1
        ? SaveUtil.CharacterOrDeprecated(run.Players[0].Character).IconTexture : null;

    internal static Label ResultLabel(RunHistory run) => Text(Result(run), 22, run.Win ? Gain : Loss);

    private void Refresh()
    {
        autoPair = false;
        long started = Stopwatch.GetTimestamp();
        RefreshView();
        ContinueRender(started);
    }

    private void ContinueRender(long started)
    {
        work.RenderSlice(started);
        if (work.Building) work.Start();
    }

    private void AttachInventoryBody() => scroll.AddChild(body);

    private void ResetInventoryBody()
    {
        if (body != null)
        {
            scroll.RemoveChild(body);
            body.QueueFree();
        }
        body = Column(8);
        body.Name = "InventoryBody";
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var content = body;
        content.Draw += () =>
        {
            if (right.Selected != SingleRun && content.GetChildren().OfType<HBoxContainer>().FirstOrDefault() is { } firstRow)
                content.DrawLine(new(content.Size.X / 2, firstRow.Position.Y), new(content.Size.X / 2, content.Size.Y), new Color("35414e"), 1);
        };
        content.Resized += content.QueueRedraw;
        AttachInventoryBody();
    }

    internal static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void RefreshView()
    {
        ResetDecisions();
        work.Routes = work.Inventory = null;
        selectedRoom = null;
        ResetNavigation();
        rewardFloors = null;
        selectionFrame.Clear();
        ClearPins();
        NHoverTipSet.Clear();
        ClearChildren(shared);
        ResetInventoryBody();
        ClearChildren(routes);
        foreach (var summary in new[] { leftSummary, rightSummary })
        {
            ClearChildren(summary);
            summary.Visible = false;
        }
        maps.Clear();
        hpPreviews.Clear();
        showingHp = false;
        items.Clear();
        activeMap = null;
        activeItem = null;
        activeRoomRelic = null;
        litNodes.Clear();
        litItems.Clear();
        var a = runs[left.Selected];
        var b = runs.ElementAtOrDefault(right.Selected);
        swap.Visible = b != null;
        export.Visible = b != null;
        screenTitle.Text = Comparison(b == null ? "Run inspection" : "Run comparison");
        RefreshPickers();
        var showAscension = b != null && a.History.Ascension != b.History.Ascension;
        Summary(a, Gold, leftSummary, showAscension: showAscension);
        if (b != null) Summary(b, Blue, rightSummary, showAscension: showAscension);
        var setup = a.Setup;
        var partner = b?.Setup;
        var problems = partner == null ? [] : RunComparisonData.Problems(setup, partner);
        if (b == null || problems.Length > 0) ShowPage(null);
        if (problems.Length > 0)
        {
            shared.AddChild(Text(Comparison("These runs cannot be compared"), 22, Muted));
            foreach (var problem in problems) body.AddChild(Text(Comparison(problem), 26, Gold));
            return;
        }
        work.Routes = BuildRoutes(a, b, setup, partner);
        work.Inventory = BuildInventory(a, b);
    }

    private System.Collections.IEnumerator BuildRoutes(SavedRun a, SavedRun? b, RunComparisonData.Setup setup, RunComparisonData.Setup? partner)
    {
        var character = SaveUtil.CharacterOrDeprecated(a.History.Players[0].Character);
        shared.AddChild(Icon(character.IconTexture, character.Title.GetFormattedText()));
        var seedLabel = Text(a.History.Seed, 21, Muted);
        RunHistoryLabels.SetCopyableSeed(seedLabel, a.History.Seed);
        shared.AddChild(seedLabel);
        var unverifiedBuild = partner != null && !(setup.Build.Complete && partner.Build.Complete);
        if (!unverifiedBuild) shared.AddChild(Text(setup.Build.Complete ? setup.Build.Observed!.Split('/')[0] : Comparison("Unknown"), 21, Muted));
        if (b == null || a.History.Ascension == b.History.Ascension) shared.AddChild(AscensionBadge(a.History.Ascension.ToString()));
        if (b == null || a.History.GameMode == b.History.GameMode) shared.AddChild(Text(Comparison(a.History.GameMode.ToString()), 21, Muted));
        if (b != null && RunComparisonData.MismatchedRecordVersions(a.Records, b.Records) is { } versions) shared.AddChild(Text(Comparison("Seedline version mismatch ({0})", versions), 21, Gold));
        if (unverifiedBuild) shared.AddChild(Text(Comparison("Game build unverified"), 21, Gold));
        var settings = a.Settings;
        if (settings.Count > 0) shared.AddChild(Text(string.Join(", ", settings.Select(m => m.Id is { } id ? SaveUtil.ModifierOrDeprecated(id).Title.GetFormattedText() : Comparison("Unknown modifier"))), 21, Muted));
        yield return null;
        // Project each history in its own render slice before assembling the selection.
        _ = a.Json;
        yield return null;
        _ = b?.Json;
        yield return null;
        var selection = new HistorySelection(a, b, new DecisionComparison(DecisionName, PaymentTitle));
        rewardFloors = selection.RewardFloors;
        ConfigureDecisions(selection);
        yield return null;
        var slots = selection.Columns.Select(c => c.Length).DefaultIfEmpty().Max();
        var peakHp = Math.Max(1, Math.Max(PeakHp(a.Room), b == null ? 0 : PeakHp(b.Room)));
        for (var act = 0; act < selection.Columns.Length; act++)
        {
            var title = act < a.History.Acts.Count ? SaveUtil.ActOrDeprecated(a.History.Acts[act]).Title.GetFormattedText() :
                SaveUtil.ActOrDeprecated(b!.History.Acts[act]).Title.GetFormattedText();
            Route(selection, act, title, slots, peakHp);
            yield return null;
        }
    }

    private void RenderInventory(SavedRun a, SavedRun? b)
    {
        long started = Stopwatch.GetTimestamp();
        // Controller selection can rebuild the inventory while the pointer stays on a pinned relic.
        var hovered = (activeMap, activeRoomRelic);
        ResetHighlights();
        (activeMap, activeRoomRelic) = hovered;
        items.Clear();
        ResetInventoryBody();
        work.Inventory = BuildInventory(a, b);
        ContinueRender(started);
    }

    private System.Collections.IEnumerator BuildInventory(SavedRun a, SavedRun? b)
    {
        var selected = selectedRoom;
        var inventory = catalog.Inventory(a, b, selected);
        yield return null;
        var first = inventory.Left;
        var second = inventory.Right;
        Control progress;
        if (selected == null)
        {
            selectionFrame.Clear();
            var final = Text(Comparison("Final"), 34, Colors.White);
            final.HorizontalAlignment = HorizontalAlignment.Center;
            final.VerticalAlignment = VerticalAlignment.Center;
            progress = final;
        }
        else
        {
            var numbers = new[] { selected.FloorA, selected.FloorB }.OfType<int>().Distinct().ToArray();
            var floors = string.Join("/", numbers);
            var size = numbers.Length == 2 ? 24 : 34;
            var heading = new ComparisonButton
            {
                Name = "InventoryFloor",
                Text = floors,
                AccessibilityName = Comparison("Floor {0}, show final inventory", floors),
                Icon = GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_floor.tres"),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
            };
            StyleButton(heading, Neutral);
            heading.AddThemeConstantOverride("icon_max_width", size);
            heading.AddThemeFontSizeOverride("font_size", size);
            heading.AddThemeColorOverride("font_color", Colors.White);
            heading.Pressed += () => RecordNavigation(() => SelectRoom(null));
            progress = heading;

            if (!first.Recorded || second is { Recorded: false })
            {
                var notes = Row(0);
                body.AddChild(notes);
                AddNote(selected.FloorA, first, Gold);
                if (second != null) AddNote(selected.FloorB, second, Blue);
                void AddNote(int? floor, RunComparisonInventory.Side side, Color color)
                {
                    var note = Text(floor == null ? Comparison("No node") : !side.Recorded ? Comparison("Entry not recorded") : "", 22, color);
                    note.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    note.HorizontalAlignment = HorizontalAlignment.Center;
                    notes.AddChild(note);
                }
            }
        }
        // Reserve the padded floor button's height in both views, including with the Chinese font.
        progress.CustomMinimumSize = new(0, 58);
        if (selected == null && (Floors(a.History) == 0 || b != null && Floors(b.History) == 0))
        {
            var last = Pair();
            body.AddChild(last);
            UnvisitedStart(last, a, 0);
            if (b != null) UnvisitedStart(last, b, 1);
        }
        GridContainer? solo = null;
        if (b == null)
        {
            solo = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            solo.AddThemeConstantOverride("h_separation", 28);
            solo.AddThemeConstantOverride("v_separation", body.GetThemeConstant("separation"));
            body.AddChild(solo);
        }
        HBoxContainer Section(string title, int? count, Control? floor = null)
        {
            var row = Pair();
            if (solo != null)
            {
                var heading = Column(2);
                heading.CustomMinimumSize = new(InventoryHeadingWidth, 0);
                heading.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
                if (floor != null) heading.AddChild(floor);
                var label = Text(Comparison(title), 26, Muted);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                heading.AddChild(label);
                var total = Text(count?.ToString() ?? "—", 22, Gold);
                total.HorizontalAlignment = HorizontalAlignment.Center;
                heading.AddChild(total);
                solo.AddChild(heading);
                solo.AddChild(row);
            }
            else body.AddChild(row);
            return row;
        }
        var relics = Section("Relics", first.RelicCount, progress);
        var decks = Section("Deck", first.DeckCount);
        var leftRelic = RelicSlots(a, 0, relics, inventory.RelicSlots, first.Relics);
        if (second != null) relics.AddChild(InventoryHeading("Relics", first.RelicCount, second.RelicCount, progress));
        yield return null;
        var leftCard = CardSlots(a, 0, decks, inventory.CardSlots, first);
        if (second != null) decks.AddChild(InventoryHeading("Deck", first.DeckCount, second.DeckCount));
        yield return null;
        Action<int>? rightRelic = null, rightCard = null;
        if (b != null && second != null)
        {
            rightRelic = RelicSlots(b, 1, relics, inventory.RelicSlots, second.Relics);
            yield return null;
            rightCard = CardSlots(b, 1, decks, inventory.CardSlots, second);
            yield return null;
        }
        for (int i = 0; i < inventory.RelicSlots.Length; i++)
        {
            leftRelic(i);
            rightRelic?.Invoke(i);
            yield return null;
        }
        for (int i = 0; i < inventory.CardSlots.Length; i++)
        {
            leftCard(i);
            rightCard?.Invoke(i);
            yield return null;
        }
        // Focus may have arrived before the matching controls were attached.
        if (activeMap != null) HighlightMap(activeMap);
        else if (activeItem != null) HighlightItem(activeItem);
        else if (activeRoomRelic is { } relic) HighlightRoomRelic(relic.Owner, relic.Side, relic.Floor, relic.Id);
    }

    private static string ReloadLabel(int count) => count == 0 ? "NoSL" : $"SL {count}";

    internal static string RunDuration(SavedRun run)
    {
        var record = run.Records;
        var ms = (long?)record?["elapsed_ms"] ?? (long?)record?["run_time_ds"] * 100;
        var duration = ms.HasValue ? TimeSpan.FromMilliseconds(ms.Value) : TimeSpan.FromSeconds(run.History.RunTime);
        var hours = duration.Ticks / TimeSpan.TicksPerHour;
        var remainder = duration.ToString(ms.HasValue ? @"mm\:ss\.f" : @"mm\:ss");
        return $"{hours}:{remainder}";
    }

    private static IEnumerable<(string Icon, string Value, string Hint)> SelectorMetrics(SavedRun run, bool showAscension)
    {
        if (!run.History.Win) yield return ("top_bar_floor", Floors(run.History).ToString(), "Floor");
        yield return ("timer_icon", RunDuration(run), "Duration");
        if ((int?)run.Records?["reloads"] is { } count)
            yield return ("", ReloadLabel(count), "");
        if (showAscension)
            yield return ("top_bar_ascension", run.History.Ascension.ToString(), "Ascension");
        if (RunPickerRows.ModeLabel(run.History.GameMode) is { } mode) yield return ("", mode, "");
    }

    private void RefreshPickers()
    {
        left.UpdateRetainedChoices(right.Selected);
        var first = runs[left.Selected];
        var second = runs.ElementAtOrDefault(right.Selected);
        var today = DateTime.Today;
        var showYear = NeedsYear(LocalStart(first.History), today) || (second != null && NeedsYear(LocalStart(second.History), today));
        Set(left, first);
        Set(right, second);

        void Set(RunPicker picker, SavedRun? run)
        {
            picker.Text = run == null ? SingleRunLabel : FormatDate(run.History, showYear);
            picker.AccessibilityName = run == null ? picker.Text : RunPickerRows.AccessibleName(picker.Text, run);
            picker.Icon = run == null ? null : CharacterIcon(run.History);
        }
    }

    internal static void Summary(SavedRun run, Color color, HBoxContainer metrics, bool showAscension = false, HBoxContainer? outcome = null, List<Control>[]? duration = null)
    {
        metrics.Visible = true;
        outcome ??= metrics;
        outcome.AddChild(ResultLabel(run.History));
        foreach (var (icon, value, hint) in SelectorMetrics(run, showAscension))
        {
            Control cell = icon switch
            {
                "" => Text(value, 22, color),
                "top_bar_ascension" => AscensionBadge(value),
                "top_bar_floor" when run.Defeated => Metric(icon, value, hint, Loss),
                _ => Metric(icon, value, hint, color, icon == "timer_icon" ? duration : null)
            };
            if (icon == "timer_icon") cell.Name = "Duration";
            (icon == "top_bar_floor" ? outcome : metrics).AddChild(cell);
        }
        RunPickerRows.AddProfile(metrics, run);
        void IgnoreMouse(Control control)
        {
            control.MouseFilter = Control.MouseFilterEnum.Ignore;
            foreach (var child in control.GetChildren().OfType<Control>()) IgnoreMouse(child);
        }
        IgnoreMouse(metrics);
    }

    private void Route(HistorySelection selection, int act, string title, int slots, int peakHp)
    {
        var a = selection.Left;
        var b = selection.Right;
        var columns = selection.Columns[act];
        var singleRow = b == null || columns.All(c => c.Shared);
        var layout = LayoutHpChart(b == null ? a.Room : null, act, peakHp);
        var row = Row(12);
        routes.AddChild(row);
        var label = Text(title, 22, Muted);
        label.CustomMinimumSize = new(170, 0);
        row.AddChild(label);
        BindActMap(label, a, b, act);
        var canvas = new Control
        {
            Name = $"RouteAct{act}",
            CustomMinimumSize = new(0, layout.Height),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        row.AddChild(canvas);
        canvas.SetMeta("single_row", singleRow);
        var edges = new Node2D();
        canvas.AddChild(edges);
        if (act == 0)
        {
            var heart = columns.Length > 0 ? ConfigureHpTrend(canvas) : null;
            var preferredWidth = 182 + 54 + 68 * Math.Max(0, slots - 1);
            void FitRoutes()
            {
                // Keep all acts centered and clear of both Back and the HP preview.
                var inset = Math.Max(close.GetRect().End.X, PageSideMargin + (heart?.Size.X ?? 0)) + 12;
                var width = Math.Min(preferredWidth, root.Size.X - 2 * inset);
                routes.CustomMinimumSize = new(width, 0);
                if (heart != null)
                {
                    var gutter = (root.Size.X - width) / 2 - PageSideMargin;
                    heart.Position = new(canvas.Size.X + gutter - heart.Size.X, (layout.Height - heart.Size.Y) / 2);
                }
            }
            root.Resized += FitRoutes;
            canvas.Resized += FitRoutes;
            canvas.TreeExiting += () => root.Resized -= FitRoutes;
            FitRoutes();
        }
        var positions = new List<(int Side, int Slot, Control Hover, NMapPointHistoryEntry Node, bool WideHover)>();
        int Floor(SavedRun r, int i) => r.Room.Floor(act, i);
        void Add(SelectedRoom room, params (SavedRun Run, int Side, int Index)[] entries)
        {
            var slot = room.Slot;
            var (run, side, index) = entries[0];
            var point = run.History.MapPointHistory[act][index];
            var node = NMapPointHistoryEntry.Create(run.History, point, Floor(run, index));
            node.Name = $"Map{side}_{act}_{index}";
            node.MouseFilter = Control.MouseFilterEnum.Ignore;
            node.FocusMode = Control.FocusModeEnum.None;
            canvas.AddChild(node);
            node.SetPlayer(run.History.Players[0]);
            node.PivotOffset = Vector2.Zero;
            node.Scale = Vector2.One * .9f;
            RoomType? unknownRoom = point.MapPointType == MapPointType.Unknown ? point.Rooms[0].RoomType : null;
            if (unknownRoom is RoomType.Monster or RoomType.Treasure)
            {
                var outline = node.GetNode<TextureRect>("%Outline");
                var center = outline.GetTransform() * (outline.Size / 2);
                outline.PivotOffset = outline.Size / 2;
                outline.Position = center - outline.PivotOffset;
                outline.Scale *= 1.19f;
            }
            var visits = entries.Select(e => new Visit(e.Run, e.Side, act, e.Index)).ToArray();
            foreach (var visit in visits)
                maps.Add(new(visit, Floor(visit.Run, visit.Point), node, selection.HoverMatches(visit.Side, act, visit.Point)));
            var hover = new Control
            {
                Name = entries.Length == 2 ? $"SharedMap_{act}_{slot}" : $"MapHover{side}_{act}_{index}",
                Size = new(54, 54),
                FocusMode = Control.FocusModeEnum.All,
                MouseDefaultCursorShape = Control.CursorShape.Help
            };
            canvas.AddChild(hover);
            void SelectEntry()
            {
                autoPair = false;
                if (pinnedBox != null)
                {
                    ClearRoomDetails();
                    PreviewBesidePin(visits);
                }
                var next = activePage == null && selectedRoom == room ? null : room;
                ShowPage(null);
                SelectRoom(next);
                scroll.ScrollVertical = 0;
            }
            hover.GuiInput += input =>
            {
                if (ReplayInput(input) && parent is NRunHistory && !RunManager.Instance.IsInProgress)
                {
                    hover.AcceptEvent();
                    roomClick.Stop();
                    autoPair = false;
                    ClearRoomDetails();
                    ChooseFloor(hover, visits.Select(v => HistoryVisit(v.Run, Floor(v.Run, v.Point),
                        visits.Length == 1 ? null : $"{(v.Side == 0 ? "A" : "B")} · {FormatDate(v.Run.History)}")).ToArray());
                    return;
                }
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                {
                    hover.AcceptEvent();
                    if (!roomClick.IsStopped() && pendingNode == hover)
                    {
                        roomClick.Stop();
                        TogglePins(visits);
                        return;
                    }
                    autoPair = false;
                    pendingNode = hover;
                    pendingEntry = () => RecordNavigation(SelectEntry);
                    roomClick.Start();
                    return;
                }
                if (input.IsActionPressed(MegaInput.select) || input is InputEventKey && input.IsActionPressed("ui_accept"))
                {
                    hover.AcceptEvent();
                    RecordNavigation(SelectEntry);
                }
            };
            var pairedUpper = side == 0 && entries.Length == 1 && columns[slot].HasB;
            positions.Add((side, slot, hover, node, pairedUpper && unknownRoom == RoomType.Treasure));
            void Focus()
            {
                if (roomDetails?.IsGrabbed == true || pinnedBox?.IsGrabbed == true) return;
                HighlightMap(node);
                QueueRoomDetails(hover, visits, besideOwner: pairedUpper);
            }
            void Unfocus() { LeaveRoomDetails(hover); ResetHighlights(); }
            hover.MouseEntered += Focus;
            hover.FocusEntered += Focus;
            hover.MouseExited += Unfocus;
            hover.FocusExited += Unfocus;
        }
        foreach (var column in columns)
        {
            if (!column.HasA && !column.HasB) continue;
            var room = new SelectedRoom(act, column.Index, column.A is int x ? Floor(a, x) : null,
                column.B is int y ? Floor(b!, y) : null);
            routeRooms.Add(room);
            if (column.Shared)
                Add(room, (a, 0, column.A!.Value), (b!, 1, column.B!.Value));
            else
            {
                if (column.A is { } ai) Add(room, (a, 0, ai));
                if (column.B is { } bi) Add(room, (b!, 1, bi));
            }
        }
        placeFrames.Add(PlaceFrame);
        void PlaceFrame()
        {
            if (selectedRoom is not { } selected || selected.Act != act) return;
            var col = columns[selected.Slot];
            var centers = positions.Where(p => p.Slot == selected.Slot)
                .Select(p => p.Hover.GetGlobalRect().GetCenter() - root.GlobalPosition).ToArray();
            var half = new Vector2(28, 28);
            var bounds = new Rect2(centers[0] - half, half * 2);
            foreach (var center in centers.Skip(1)) bounds = bounds.Merge(new Rect2(center - half, half * 2));
            selectionFrame.MoveTo(bounds, col.HasA ? LeftOutline : RightOutline, col.HasB ? RightOutline : LeftOutline);
        }
        float? arrangedGap = null;
        Control? chart = null;
        void ShowHp(bool show)
        {
            edges.Visible = !show;
            foreach (var position in positions) position.Node.Visible = !show;
            if (show && chart == null && arrangedGap is float gap)
            {
                var icons = positions.ToDictionary(p => (p.Side, p.Slot), p => p.Node.GetNode<TextureRect>("%Icon").Texture);
                chart = BuildHpChart(a, b, act, columns, icons, gap, layout);
                canvas.AddChild(chart);
            }
            if (chart != null) chart.Visible = show;
        }
        hpPreviews.Add(ShowHp);
        void Arrange()
        {
            if (!GodotObject.IsInstanceValid(canvas) || !canvas.IsInsideTree()) return;
            var gap = Math.Min(68, (canvas.Size.X - 54) / Math.Max(1, slots - 1));
            var middleY = layout.Height / 2f;
            if (arrangedGap == gap) return;
            arrangedGap = gap;
            ClearChildren(edges);
            if (chart != null)
            {
                canvas.RemoveChild(chart);
                chart.QueueFree();
                chart = null;
            }
            if (showingHp) ShowHp(true);
            bool SharedPath(int i) => columns[i].Shared || columns[i].DifferentResolution;
            Vector2 Center(int side, int i, bool path = false) => new(27 + i * gap,
                middleY + (singleRow || columns[i].Shared || path && SharedPath(i) ? 0 :
                    (side == 0 ? -1 : 1) * (columns[i].DifferentResolution ? 18 : 23)));
            foreach (var (side, slot, hover, node, wideHover) in positions)
            {
                var center = Center(side, slot);
                node.Position = center - new Vector2(27, 29);
                // Keep the side panel clear of the chest outline without a gap in pointer travel.
                if (wideHover) hover.Size = new(gap, 54);
                hover.Position = center - new Vector2(hover.Size.X / 2, 29);
            }
            PlaceFrame();
            for (var side = 0; side < 2; side++)
            {
                var visited = columns.Where(c => side == 0 ? c.HasA : c.HasB).Select(c => c.Index).ToArray();
                for (var n = 1; n < visited.Length; n++)
                {
                    var previous = visited[n - 1];
                    var i = visited[n];
                    var common = i == previous + 1 && SharedPath(previous) && SharedPath(i);
                    var start = Center(side, previous, true);
                    var end = Center(side, i, true);
                    var bendStart = new Vector2(end.X - gap, start.Y);
                    var line = side == 1 && common ? edges.GetNode<Line2D>($"RouteEdge0_{i}") : new Line2D
                    {
                        Name = $"RouteEdge{side}_{i}",
                        // Reserve a one-unit fringe on either side of a curved two-unit stroke.
                        Width = start.Y == end.Y ? 2 : 4,
                        TextureMode = Line2D.LineTextureMode.Stretch,
                        Material = start.Y == end.Y ? null : CurveCoverage,
                        DefaultColor = new Color(common ? Muted : side == 0 ? Gold : Blue, .6f),
                        Antialiased = true,
                        Points = RouteEdge(start, bendStart, end)
                    };
                    if (line.GetParent() == null) edges.AddChild(line);
                    var run = side == 0 ? a : b!;
                    var floor = run.History.MapPointHistory.Take(act).Sum(p => p.Count) + (side == 0 ? columns[i].A : columns[i].B)!.Value + 1;
                    AddBootsMarker(line, run.Records, floor, side, new Vector2((start.X + end.X) / 2, i == previous + 1 ? (start.Y + end.Y) / 2 : start.Y), common && columns[previous].Shared && columns[i].Shared);
                }
            }
        }
        canvas.Resized += Arrange;
        Callable.From(Arrange).CallDeferred();
    }

    // A four-unit strip leaves a one-unit antialiasing fringe on each side of the stroke.
    private static readonly ShaderMaterial CurveCoverage = new()
    {
        Shader = new Shader { Code = """
            shader_type canvas_item;
            void fragment() {
                float distance_to_edge = (0.25 - abs(UV.y - 0.5)) / max(fwidth(UV.y), 0.0001);
                COLOR.a *= clamp(distance_to_edge + 0.5, 0.0, 1.0);
            }
            """ }
    };

    private static Vector2[] RouteEdge(Vector2 start, Vector2 bendStart, Vector2 end)
    {
        if (Mathf.IsEqualApprox(start.Y, end.Y)) return [start, end];
        var points = new List<Vector2> { start };
        if (bendStart.X > start.X + .01f) points.Add(bendStart);
        for (int step = 1; step <= 16; step++)
        {
            var t = step / 16f;
            points.Add(new(Mathf.Lerp(bendStart.X, end.X, t),
                Mathf.Lerp(start.Y, end.Y, .5f - .5f * Mathf.Cos(Mathf.Pi * t))));
        }
        return points.ToArray();
    }


    private RoomDetailsBox? roomDetails;
    private Control? roomOwner;
    private readonly Godot.Timer hoverDelay = new() { WaitTime = .10, OneShot = true };
    private Action? pendingRoom;

    private void ClearRoomDetails()
    {
        hoverDelay.Stop();
        pendingRoom = null;
        roomDetails?.QueueFree();
        roomDetails = null;
        roomOwner = null;
    }

    private void QueueRoomDetails(Control owner, Visit[] visits, bool besideOwner = false, Func<float, Rect2>? listBounds = null)
    {
        if (roomOwner == owner || pins[0] != null && pins[1] != null) return;
        ClearRoomDetails();
        roomOwner = owner;
        pendingRoom = pinnedBox != null ? () => PreviewBesidePin(visits) :
            () => ShowRoomDetails(owner, visits, besideOwner, listBounds);
        hoverDelay.Start();
    }

    private void ShowRoomDetails(Control owner, Visit[] visits, bool besideOwner, Func<float, Rect2>? listBounds)
    {
        NHoverTipSet.Clear();
        autoPair = false;
        var tip = new RoomDetailsBox { Name = "RoomDetails" };
        tip.MouseFilter = Control.MouseFilterEnum.Pass;
        roomDetails = tip;
        roomOwner = owner;
        NGame.Instance!.HoverTipsContainer!.AddChild(tip);
        var height = root.GetViewportRect().Size.Y;
        Rect2 Bounds() => listBounds?.Invoke(tip.Size.X) ?? owner.GetGlobalRect();
        var bounds = Bounds();
        var fromList = listBounds != null;
        var above = fromList && bounds.Position.Y > height - bounds.End.Y;
        var maxHeight = height * RoomHeightFraction;
        if (fromList)
        {
            // Only a preview opened from the list must leave the entire hovered row clear.
            var space = above ? bounds.Position.Y : height - bounds.End.Y;
            maxHeight = Math.Min(maxHeight, space - RoomFrameTop - RoomFrameBottom - RoomDetailsBox.ViewportMargin - RoomDetailsBox.HoverGap);
        }
        foreach (var visit in visits)
            AddInspectionPanel(tip, visit, maxHeight, false);
        void Place()
        {
            if (fromList) tip.Place(Bounds(), besideOwner, above);
            else if (activePage != null) tip.PlaceBesideRoute(owner.GetGlobalRect(), comparisonBar.GlobalPosition.Y, litNodes);
            else
            {
                var clip = scroll.GetGlobalRect();
                var inventory = body.GetChildren().OfType<Control>().Select(c => c.GetGlobalRect())
                    .DefaultIfEmpty(clip).Aggregate((a, b) => a.Merge(b)).Intersection(clip);
                var linked = litItems.Select(i => i.Frame.GetGlobalRect().Intersection(clip))
                    .Concat(litNodes.Select(n => n.GetGlobalRect()));
                tip.PlaceInventory(Bounds(), besideOwner, routes.GlobalPosition.Y, inventory,
                    comparisonBar.Visible ? comparisonBar.GetGlobalRect() : null, linked);
            }
        }
        tip.Resized += Place;
        Place();
    }

    private async void LeaveRoomDetails(Control owner, Control? clip = null)
    {
        if (owner == roomOwner && pendingRoom != null) { ClearRoomDetails(); return; }
        var tip = roomDetails;
        if (tip == null || owner != roomOwner || !root.IsInsideTree()) return;
        // Scroll bars and card controls can consume mouse-exit events inside a room.
        // Keep the box while the pointer crosses into it, then dismiss even after scrolling.
        while (tip == roomDetails)
        {
            await root.ToSignal(root.GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
            if (tip != roomDetails || !GodotObject.IsInstanceValid(owner)) return;
            if (tip.IsGrabbed) continue;
            var mouse = owner.GetGlobalMousePosition();
            if (owner.GetGlobalRect().HasPoint(mouse) && (clip == null || clip.GetGlobalRect().HasPoint(mouse))) return;
            if (!tip.ContainsPointer(mouse)) ClearRoomDetails();
        }
    }

    // NCard discovers cards owned by the local player, even on the run-end screen.
    // Display models need a character for their text, but must never count as local.
    internal static Player CreatePreviewOwner(ModelId character) =>
        CreateOwner(character, LocalContext.NetId == 0 ? 1UL : 0UL);

    private static Player CreateOwner(ModelId character, ulong playerId) =>
        Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(character), UnlockState.all, playerId);

    private Action<int> RelicSlots(SavedRun run, int side, HBoxContainer row, RunComparisonInventory.Slot[] slots, RunComparisonInventory.Copy[] saved)
    {
        var column = InventoryColumn(row);
        var flow = new GridContainer { Name = $"RelicSlots{side}", Columns = 11 };
        if (right.Selected == SingleRun) flow.CustomMinimumSize = new(flow.Columns * 72 + flow.Columns - 1, 0);
        flow.AddThemeConstantOverride("h_separation", 1);
        flow.AddThemeConstantOverride("v_separation", 0);
        column.AddChild(flow);
        // The relic inspector uses instance identity for previous/next navigation.
        var occurrences = new Dictionary<JsonNode, int>();
        var occurrenceIndices = saved.Select(copy =>
        {
            int occurrence = occurrences.GetValueOrDefault(copy.Value);
            occurrences[copy.Value] = occurrence + 1;
            return occurrence;
        }).ToArray();
        List<RelicModel>? models = null;
        var startingRelics = SaveUtil.CharacterOrDeprecated(run.History.Players[0].Character).StartingRelics;
        return slotIndex =>
        {
            var slot = slots[slotIndex];
            var position = side == 0 ? slot.A : slot.B;
            if (selectedRoom != null && position == null) return;
            var frame = new PanelContainer { Name = $"RelicSlot{side}_{slotIndex}", CustomMinimumSize = new(72, 68) };
            frame.AddThemeStyleboxOverride("panel", inventoryRest);
            flow.AddChild(frame);
            if (position is not { } index) { EmptySlot(frame, false); return; }
            var copy = saved[index];
            var model = SaveUtil.RelicOrDeprecated(ModelId.Deserialize((string)copy.Value["id"]!));
            if (copy.Value["props"] != null || model.Id.Entry == "YUMMY_COOKIE" || model.ShowCounter)
                model = run.Relic(copy, occurrenceIndices[index]);
            var holder = new ComparisonRelicSlot();
            holder.Bind(model, copy.Lost != null);
            holder.Name = $"Relic{side}_{model.Id.Entry}";
            frame.AddChild(holder);
            var acquired = (int?)copy.Value["floor_added_to_deck"] ?? 0;
            var ancientAct = run.AncientAct(model.Id.Entry, acquired);
            if (acquired == 0 && startingRelics.Any(r => r.Id == model.Id)) acquired = 1;
            var item = new ItemNode(side, model.Id.ToString(), frame, saved[index].Lost is int loss ? [acquired, loss] : [acquired], ancientAct);
            items.Add(item);
            holder.FocusedItem = () =>
            {
                HighlightItem(item);
                ShowRelicTip(holder, frame.GetGlobalRect().Grow(4), run.Relic(copy, occurrenceIndices[index]));
            };
            holder.UnfocusedItem = ResetHighlights;
            holder.Activated = () =>
            {
                autoPair = false;
                models ??= saved.Select((c, i) => run.Relic(c, occurrenceIndices[i])).ToList();
                NGame.Instance!.GetInspectRelicScreen().Open(models, models[index]);
            };
        };
    }

    private Action<int> CardSlots(SavedRun run, int side, HBoxContainer row, RunComparisonInventory.CardSlot[] slots, RunComparisonInventory.Side inventory)
    {
        var column = InventoryColumn(row);
        var grid = new GridContainer { Name = $"CardSlots{side}", Columns = 3 };
        var gap = right.Selected == SingleRun ? 24 : 6;
        if (right.Selected == SingleRun) grid.CustomMinimumSize = new(grid.Columns * 270 + (grid.Columns - 1) * gap, 0);
        grid.AddThemeConstantOverride("h_separation", gap);
        grid.AddThemeConstantOverride("v_separation", 0);
        column.AddChild(grid);
        List<CardModel>? models = null;
        var nextModel = 0;
        return slotIndex =>
        {
            var slot = slots[slotIndex];
            var indices = side == 0 ? slot.A : slot.B;
            if (selectedRoom != null && indices.Length == 0) return;
            var frame = new PanelContainer
            {
                Name = $"CardSlot{side}_{slotIndex}",
                CustomMinimumSize = new(270, 40),
                SizeFlagsHorizontal = right.Selected == SingleRun ? Control.SizeFlags.ShrinkBegin : Control.SizeFlags.ExpandFill
            };
            frame.AddThemeStyleboxOverride("panel", inventoryRest);
            grid.AddChild(frame);
            if (indices.Length == 0) { EmptySlot(frame, true); return; }
            var group = indices.Select(i => inventory.Cards[i]).ToArray();
            var modelIndex = nextModel++;
            var display = ComparisonCardRow.Describe(run, group[0]);
            var histories = indices.Select(i => inventory.Traces[i]).ToArray();
            var floors = histories.Select(h => h.AcquisitionFloor).OfType<int>().Distinct().ToArray();
            var remaining = group.Count(c => c.Lost == null);
            var entry = new ComparisonCardRow();
            entry.Bind(display, remaining, group.Length - remaining);
            entry.Name = $"Card{side}_{modelIndex + 1}_{display.Model.Id.Entry}";
            frame.AddChild(entry);
            var tracedFloors = floors.Concat(group.Select(c => c.Lost).OfType<int>()).Distinct().ToArray();
            var item = new ItemNode(side, display.Model.Id.ToString(), frame, tracedFloors, UpgradeFloors: histories.SelectMany(h => h.UpgradeFloors).Distinct().ToArray());
            items.Add(item);
            entry.FocusedItem = () =>
            {
                HighlightItem(item);
                ShowCardTip(entry, frame.GetGlobalRect().Grow(4), run.Card(group[0]));
            };
            entry.UnfocusedItem = ResetHighlights;
            entry.Activated = () =>
            {
                autoPair = false;
                models ??= slots.Select(s => side == 0 ? s.A : s.B).Where(s => s.Length != 0)
                    .Select(s => run.Card(inventory.Cards[s[0]])).ToList();
                NGame.Instance!.GetInspectCardScreen().Open(models, modelIndex);
            };
        };
    }

    private void HighlightMap(NMapPointHistoryEntry selected)
    {
        ResetHighlights();
        activeMap = selected;
        var entries = maps.Where(m => m.Node == selected).ToArray();
        HighlightDecisions(entries);
        var highlighted = new List<MapNode>(entries);
        foreach (var map in entries)
        {
            foreach (var item in items.Where(i => i.Side == map.Side && (i.Floors.Contains(map.Floor) || i.UpgradeFloors?.Contains(map.Floor) == true))) Highlight(item);
            var otherHere = entries.FirstOrDefault(m => m.Side != map.Side);
            var keys = map.MatchKeys.Except(otherHere?.MatchKeys ?? []).ToHashSet();
            if (keys.Count > 0)
                highlighted.AddRange(maps.Where(m => m.Side != map.Side && m.MatchKeys.Any(keys.Contains)));
        }
        HighlightNodes(highlighted);
    }

    private static void EmptySlot(PanelContainer frame, bool card)
    {
        frame.MouseFilter = Control.MouseFilterEnum.Ignore;
        frame.SetMeta("vacant", true);
        var mark = new Control { Name = card ? "EmptyCardDash" : "EmptyRelicDot", MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddChild(mark);
        mark.Draw += () =>
        {
            var center = mark.Size / 2;
            var color = new Color("66717d");
            if (card) mark.DrawLine(new(0, center.Y), new(64, center.Y), color, 2, true);
            else mark.DrawCircle(center, 5, color, true, -1, true);
        };
        mark.Resized += mark.QueueRedraw;
    }

    private void HighlightItem(ItemNode selected)
    {
        ResetHighlights();
        activeItem = selected;
        var matching = items.Where(i => i.Id == selected.Id || selected.AncientAct != null && i.Side != selected.Side && i.AncientAct == selected.AncientAct).ToArray();
        foreach (var item in matching) Highlight(item);
        var acquisitions = maps.Where(m => matching.Any(i => i.Side == m.Side && i.Floors.Contains(m.Floor)));
        HighlightNodes(acquisitions);
    }

    private void HighlightRoomRelic(Control owner, int side, int floor, string id)
    {
        ResetHighlights();
        activeRoomRelic = (owner, side, floor, id);
        foreach (var item in items.Where(i => i.Side == side && i.Id == id && i.Floors.Contains(floor))) Highlight(item);
    }

    private readonly HashSet<NMapPointHistoryEntry> litNodes = [];
    private readonly List<ItemNode> litItems = [];
    private NMapPointHistoryEntry? activeMap;
    private ItemNode? activeItem;
    private (Control Owner, int Side, int Floor, string Id)? activeRoomRelic;
    private void HighlightNodes(IEnumerable<MapNode> nodes)
    {
        foreach (var group in nodes.GroupBy(m => m.Node))
        {
            var side = group.First().Side;
            group.Key.GetNode<TextureRect>("%Outline").SelfModulate = group.Any(m => m.Side != side) ? Colors.White : side == 0 ? LeftOutline : RightOutline;
            group.Key.Highlight();
            litNodes.Add(group.Key);
        }
    }

    private void Highlight(ItemNode item)
    {
        item.Frame.AddThemeStyleboxOverride("panel", item.Side == 0 ? inventoryLeft : inventoryRight);
        litItems.Add(item);
    }

    private void ResetHighlights()
    {
        ClearDecisionHighlights();
        activeMap = null;
        activeItem = null;
        activeRoomRelic = null;
        foreach (var node in litNodes)
        {
            node.Unhighlight();
        }
        foreach (var item in litItems) item.Frame.AddThemeStyleboxOverride("panel", inventoryRest);
        litNodes.Clear();
        litItems.Clear();
    }

    internal static string Result(RunHistory h) => Comparison(h.Win ? "Victory" : h.WasAbandoned ? "Abandoned" : "Defeat");
    private static int Floors(RunHistory h) => h.MapPointHistory.Sum(a => a.Count);
    internal static DateTime LocalStart(RunHistory h) => DateTimeOffset.FromUnixTimeSeconds(h.StartTime).LocalDateTime;
    internal static bool NeedsYear(DateTime start, DateTime today) =>
        start.Year < today.Year && start.Date <= today.AddMonths(-11);

    internal static string FormatDate(RunHistory h, bool? showYear = null)
    {
        var start = LocalStart(h);
        return start.ToString((showYear ?? NeedsYear(start, DateTime.Today)) ? "yyyy-MM-dd HH:mm" : "MM-dd HH:mm",
            CultureInfo.InvariantCulture);
    }
    private static VBoxContainer Column(int gap) { var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
    internal static HBoxContainer Row(int gap) { var box = new HBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
    private static HBoxContainer Pair() => Row(0);
    private MarginContainer InventoryColumn(HBoxContainer row)
    {
        var column = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("margin_left", right.Selected == SingleRun ? 0 : 40);
        row.AddChild(column);
        return column;
    }
    private static Control InventoryHeading(string title, int? a, int? b, Control? progress = null)
    {
        var gutter = Column(2);
        gutter.Name = title + "Heading";
        gutter.CustomMinimumSize = new(InventoryHeadingWidth, 0);
        gutter.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (progress != null)
        {
            var center = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            center.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Background });
            gutter.AddChild(center);
            center.AddChild(progress);
        }
        var section = new Control { CustomMinimumSize = new(81, 63), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        gutter.AddChild(section);
        var heading = new PanelContainer { Size = new(81, 34), MouseFilter = Control.MouseFilterEnum.Ignore };
        heading.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Background });
        var label = Text(Comparison(title), 26, Muted);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        heading.AddChild(label);
        section.AddChild(heading);
        foreach (var (count, side) in new[] { (a, 0), (b, 1) })
        {
            var value = Text(count?.ToString() ?? "—", 22, side == 0 ? Gold : Blue);
            value.Name = title + "Count" + side;
            value.Position = new(side == 0 ? 0 : 45, 35);
            value.Size = new(36, 28);
            value.HorizontalAlignment = HorizontalAlignment.Center;
            section.AddChild(value);
        }
        return gutter;
    }

    private static TextureRect RelicIcon(RelicModel relic, float size)
    {
        var icon = Icon(relic.Icon, relic.Title.GetFormattedText(), size);
        ComparisonRelicSlot.ApplyState(icon, relic);
        return icon;
    }

    internal static TextureRect Icon(Texture2D texture, string accessibleName, float size = 28) => new()
    {
        Texture = texture,
        AccessibilityName = accessibleName,
        CustomMinimumSize = new(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Pass
    };

    internal static TextureRect AscensionBadge(string level)
    {
        var flame = Icon(GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_ascension.tres"), "", 34);
        flame.Name = "AscensionBadge";
        flame.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        flame.MouseFilter = Control.MouseFilterEnum.Ignore;
        var number = Text(level, 16, new Color("fff6e2"));
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        number.MouseFilter = Control.MouseFilterEnum.Ignore;
        // Character select uses an 18 px outline on a 36 px number.
        number.AddThemeConstantOverride("outline_size", 8);
        number.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, .25f));
        number.AddThemeConstantOverride("shadow_offset_x", 2);
        number.AddThemeConstantOverride("shadow_offset_y", 2);
        number.AddThemeColorOverride("font_outline_color", new Color("593400"));
        flame.AddChild(number);
        number.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        number.OffsetTop = number.OffsetBottom = 5;
        return flame;
    }

    internal static HBoxContainer MenuTime(string value, int size, Color color, List<Control>[] columns)
    {
        var time = Row(0);
        time.Name = "Time";
        var parts = value.Split(':');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) time.AddChild(Text(":", size, color));
            var part = Text(parts[i], size, color);
            part.Name = $"Part{i}";
            part.HorizontalAlignment = i + 1 < parts.Length ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            time.AddChild(part);
            columns[i].Add(part);
        }
        return time;
    }

    private static HBoxContainer Metric(string icon, string value, string accessibleName, Color color, List<Control>[]? timeColumns = null)
    {
        var row = Row(5);
        row.AddChild(Icon(GD.Load<Texture2D>($"res://images/atlases/ui_atlas.sprites/top_bar/{icon}.tres"), Comparison(accessibleName)));
        row.AddChild(timeColumns != null ? MenuTime(value, 23, color, timeColumns) : Text(value, 23, color));
        return row;
    }

    private static Texture2D SvgIcon(string paths, Color? stroke = null, int size = 32)
    {
        var image = new Image();
        image.LoadSvgFromString($"<svg xmlns='http://www.w3.org/2000/svg' width='{size}' height='{size}' viewBox='0 0 32 32'><g fill='none' stroke='#{(stroke ?? Gold).ToHtml(false)}' stroke-width='2.5' stroke-linecap='round' stroke-linejoin='round'>{paths}</g></svg>");
        return ImageTexture.CreateFromImage(image);
    }

    private readonly StyleBoxFlat inventoryRest = ItemStyle(), inventoryLeft = ItemStyle(LeftOutline), inventoryRight = ItemStyle(RightOutline);

    private static StyleBoxFlat ItemStyle(Color? edge = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = Colors.Transparent,
            BorderColor = edge ?? Colors.Transparent,
            ContentMarginLeft = 2,
            ContentMarginRight = 2,
            ContentMarginTop = 0,
            ContentMarginBottom = 0
        };
        style.SetBorderWidthAll(edge.HasValue ? 2 : 0);
        style.SetCornerRadiusAll(6);
        return style;
    }

    internal static void SetComparisonFont(Control control, bool localize = true)
    {
        control.AddThemeFontOverride("font", GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
        if (localize) control.ApplyLocaleFontSubstitution(FontType.Bold, "font");
    }

    internal static Label Text(string value, int size, Color color, bool localizeFont = true)
    {
        var label = new Label { Text = value, MouseFilter = Control.MouseFilterEnum.Ignore };
        SetComparisonFont(label, localizeFont);
        if (!localizeFont) label.Language = "en";
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static Label ItemDot() => Text("·", 17, new Color("89929c"));

    private static void AppendItemText(HBoxContainer row, string text, int size, Color color)
    {
        var pieces = text.Split('·', StringSplitOptions.TrimEntries);
        for (int i = 0; i < pieces.Length; i++)
        {
            if (i > 0) row.AddChild(ItemDot());
            if (pieces[i].Length > 0) row.AddChild(Text(pieces[i], size, color));
        }
    }

    private static Label OutcomeMark(bool taken, int size, Color color) =>
        Text(taken ? "✓" : "×", size, color, localizeFont: false);

    private static StyleBoxFlat Panel(Color fill, Color edge, int width = 1)
    {
        var style = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = edge,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 5,
            ContentMarginBottom = 5
        };
        style.SetBorderWidthAll(width);
        style.SetCornerRadiusAll(8);
        return style;
    }

    private static void StyleIconButton(Godot.Button button, int iconSize, StyleBoxFlat highlight, float opacity,
        StyleBoxFlat? selected = null)
    {
        button.IconAlignment = HorizontalAlignment.Center;
        button.AddThemeConstantOverride("icon_max_width", iconSize);
        highlight.BgColor = new Color(Colors.White, opacity);
        button.AddThemeStyleboxOverride("hover", highlight);
        button.AddThemeStyleboxOverride("focus", highlight);
        if (selected != null) selected.BgColor = highlight.BgColor;
        button.AddThemeStyleboxOverride("pressed", selected ?? highlight);
        button.AddThemeStyleboxOverride("hover_pressed", selected ?? highlight);
    }

    private static void StyleButton(Godot.Button button, Color accent)
    {
        SetComparisonFont(button);
        button.AddThemeFontSizeOverride("font_size", 22);
        button.AddThemeColorOverride("font_color", ButtonText);
        button.AddThemeStyleboxOverride("normal", button is RunPicker ? Panel(Ink, PickerEdge) : ItemStyle());
        button.AddThemeStyleboxOverride("hover", Panel(new Color("29394a"), accent, 2));
        button.AddThemeStyleboxOverride("pressed", Panel(new Color("344c5d"), accent));
        button.AddThemeStyleboxOverride("focus", Panel(new Color(0, 0, 0, 0), accent, 2));
        if (button is not RunPicker)
            foreach (var state in new[] { "normal", "hover", "pressed", "focus" })
            {
                var style = button.GetThemeStylebox(state);
                style.ContentMarginLeft = style.ContentMarginRight = 4;
                style.ContentMarginTop = style.ContentMarginBottom = 4;
            }
    }

    internal static Godot.Button Button(string text, string name, Color? accent = null)
    {
        var button = new ComparisonButton { Text = text, Name = name, CustomMinimumSize = new(150, 38) };
        StyleButton(button, accent ?? Neutral);
        return button;
    }

    private static readonly StringName ComparisonScreens = new("SeedlineComparisonScreens");
    private static readonly StringName NoComparisonHoverTip = new("SeedlineNoComparisonHoverTip");

    [OptionalPatch("ComparisonHoverTip")]
    [HarmonyPatch(typeof(NHoverTipSet), nameof(NHoverTipSet.CreateAndShow), [typeof(Control), typeof(IEnumerable<IHoverTip>), typeof(HoverTipAlignment)])]
    private static class NativeComparisonHoverTip
    {
        private static bool Prefix(Control owner, ref IEnumerable<IHoverTip> hoverTips)
        {
            // Native potion holders create their own tips in OnFocus. Keep their focus behavior and clicks.
            if (owner.IsInGroup(NoComparisonHoverTip)) return false;
            if (owner is NInspectCardScreen or NInspectRelicScreen && owner.GetTree().HasGroup(ComparisonScreens))
                hoverTips = hoverTips.Select(ReadOnlyTip);
            return true;
        }
    }

    // Inspectors also show related items (e.g. Blade Dance shows a Shiv). NHoverTipSet
    // discovers their canonical models on the active profile, even for another run.
    private static IHoverTip ReadOnlyTip(IHoverTip tip) => tip switch
    {
        CardHoverTip card => new HistoryCardTip(card.Card),
        HoverTip { CanonicalModel: PotionModel potion } text => new HoverTip(potion.Title, text.Description, text.Icon),
        HoverTip { CanonicalModel: RelicModel relic } text => new HoverTip(relic.Title, text.Description, text.Icon),
        _ => tip
    };

    private sealed class HistoryCardTip(CardModel card) : CardHoverTip(card), IHoverTip
    {
        AbstractModel? IHoverTip.CanonicalModel => null;
    }

    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory._Ready))]
    private static class Entry
    {
        private static TextureRect Emblem(string name, Rect2 bounds)
        {
            using var png = typeof(RunComparisonScreen).Assembly.GetManifestResourceStream($"Seedline.Art.{name}.png")!;
            using var image = new Image();
            var bytes = new byte[png.Length];
            png.ReadExactly(bytes);
            image.LoadPngFromBuffer(bytes);
            return new TextureRect
            {
                Name = name,
                Texture = ImageTexture.CreateFromImage(image),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Position = bounds.Position,
                Size = bounds.Size,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
        }

        private static NConfirmButton HistoryBanner(NRunHistory history, string name, string action,
            int extraWidth, int offsetY, Color tint)
        {
            var button = GD.Load<PackedScene>("res://scenes/ui/confirm_button.tscn").Instantiate<NConfirmButton>();
            button.Name = name;
            button.FocusMode = Control.FocusModeEnum.All;
            // The native slide animation derives its resting position from these offsets in _Ready.
            button.OffsetRight += extraWidth;
            button.OffsetTop += offsetY;
            button.OffsetBottom += offsetY;
            button.PivotOffset += new Vector2(extraWidth, 0);
            button.OverrideHotkeys([]);
            button.Hide();
            history.AddChild(button);

            foreach (var layer in new[] { "Shadow", "Image", "Outline" })
                button.GetNode<TextureRect>(layer).StretchMode = TextureRect.StretchModeEnum.Scale;
            var banner = button.GetNode<TextureRect>("Image");
            banner.GetNode<Control>("Icon").Hide();
            banner.SelfModulate = tint;
            // Use the painted silhouette, including the pointed end, as the artwork mask.
            banner.ClipChildren = CanvasItem.ClipChildrenMode.AndDraw;
            button.AccessibilityName = Comparison(action);
            return button;
        }

        private static Label BannerWord(NConfirmButton button, string name, string value, int size, Color color, bool tighten = false)
        {
            var label = Text(value, size, color);
            label.Name = name;
            button.AddChild(label);
            if (tighten)
            {
                var font = label.GetThemeFont("font");
                var compact = font is FontVariation variation ? (FontVariation)variation.Duplicate() : new FontVariation { BaseFont = font };
                compact.SpacingGlyph -= 1;
                label.AddThemeFontOverride("font", compact);
            }
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Size = new(label.GetMinimumSize().X, button.Size.Y);
            return label;
        }

        private static void AddRebootArt(TextureRect banner, float centerX)
        {
            // The card's portrait uses a CanvasGroup. Render it before the banner's alpha mask;
            // nesting the two masks directly turns the portrait white.
            var render = new SubViewport
            {
                Name = "CardRender",
                Size = new(360, 484),
                TransparentBg = true,
                Disable3D = true,
                GuiDisableInput = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once
            };
            var size = (Vector2)render.Size * .27f;
            var art = new TextureRect
            {
                Name = "RebootArt",
                Position = new Vector2(centerX, 102) - size / 2,
                Size = size,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            banner.AddChild(art);
            art.AddChild(render);
            var card = GD.Load<PackedScene>("res://scenes/cards/card.tscn").Instantiate<NCard>();
            card.Name = "Reboot";
            card.Model = SaveUtil.CardOrDeprecated(new("CARD", "REBOOT")).ToMutable();
            card.Position = (Vector2)render.Size / 2;
            render.AddChild(card);
            card.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
            card.GetNode<Control>("%DescriptionLabel").Hide();
            art.Texture = render.GetTexture();
        }

        private static void Postfix(NRunHistory __instance)
        {
            __instance.GetNode<NShareButton>("ShareButton").Hide();
            const int trim = 14;
            var chinese = MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language is "zhs" or "zht";
            var button = HistoryBanner(__instance, "CompareSeedlineRuns", "Inspect / compare", 204 - trim, 0,
                new Color(.8f, 1.3f, .75f));
            var banner = button.GetNode<TextureRect>("Image");
            banner.AddChild(Emblem("door-maker", new Rect2(49, 26, 88, 120)));
            banner.AddChild(Emblem("punch-off", new Rect2(322, 47, 98, 74)));

            var replay = HistoryBanner(__instance, "ReplaySeedlineRun", "Play again", chinese ? 100 - trim : 100, 116,
                new Color(.8f, .95f, 1.55f));
            // Both native banners share a right edge. Measure labels around the same vertical guide.
            const int guideFromRight = 220 - trim;
            var fontSize = chinese ? 28 : 24;
            var cream = new Color("fff6e2");
            var words = button.AccessibilityName.Split('/', StringSplitOptions.TrimEntries);
            var inspect = BannerWord(button, "Inspect", words[0], fontSize, cream, tighten: !chinese);
            var slash = BannerWord(button, "Slash", "/", 17, SeparatorGray);
            var compare = BannerWord(button, "Compare", words[1], fontSize, cream, tighten: !chinese);
            slash.Position = new(button.Size.X - guideFromRight - slash.Size.X / 2, 0);
            inspect.Position = new(slash.Position.X - 4 - inspect.Size.X, 0);
            compare.Position = new(slash.Position.X + slash.Size.X + 4, 0);
            var caption = BannerWord(replay, "Caption", replay.AccessibilityName, fontSize, cream);
            caption.Position = new(replay.Size.X - guideFromRight - caption.Size.X / 2, 0);
            AddRebootArt(replay.GetNode<TextureRect>("Image"), replay.Size.X - 34);
            var profile = new ReplayProfileButton { Name = "ReplayProfile", Visible = false };
            replay.AddChild(profile);
            profile.Position = new(replay.Size.X - 128, (replay.Size.Y - profile.Size.Y) / 2);
            profile.FocusNeighborLeft = replay.GetPath();
            profile.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => RequestReplay(__instance, edit: true)));

            // Disabling the native banner slides it away. Let the hint take input while it stays on screen.
            var hint = new LockedReplayHint
            {
                Name = "LockedHint",
                Visible = false,
                FocusMode = Control.FocusModeEnum.All,
                AccessibilityName = replay.AccessibilityName
            };
            replay.AddChild(hint);
            hint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            replay.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => RequestReplay(__instance, edit: false)));
            var replayHint = Text(Comparison("Right-click a room to replay"), 19, Muted);
            replayHint.Name = "ReplayRoomHint";
            replayHint.Visible = false;
            __instance.AddChild(replayHint);
            replayHint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
            replayHint.Position -= new Vector2(0, 20);
            __instance.SubmenuClosed += () => catalogs.Remove(__instance);
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ =>
            {
                if (__instance.HasNode("SeedlineComparison") || !catalogs.TryGetValue(__instance, out var catalog) || catalog.Selected == null) return;
                new RunComparisonScreen(__instance, button, catalog).Build(catalog.Remember(catalog.Selected));
            }));
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NRunHistory, Catalog> catalogs = new();

    private sealed partial class LockedReplayHint : NClickableControl
    {
        public LockedReplayHint() => Ready += ConnectSignals;
        protected override void OnFocus() => NHoverTipSet.CreateAndShow(this, new HoverTip(
            new MegaCrit.Sts2.Core.Localization.LocString("main_menu_ui", "CHARACTER_SELECT.locked.title"),
            Comparison("Finish your current run before playing again.")), HoverTipAlignment.Left);
        protected override void OnUnfocus() => NHoverTipSet.Remove(this);
    }

    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NRunHistory), "RefreshAndSelectRun")]
    private static class SelectedHistory
    {
        private static void Finalizer(Exception? __exception, NRunHistory __instance, int index, List<string> ____runNames,
            RunHistory? ____history, Control ____outOfDateVisual)
        {
            var button = __instance.GetNodeOrNull<NConfirmButton>("CompareSeedlineRuns");
            if (button == null) return;
            if (index < 0 || index >= ____runNames.Count) return;
            var selected = __exception == null && !____outOfDateVisual.Visible && ____history != null && SupportsHistory(____history)
                ? new SavedRun(____history, HistoryFile.Personal(____runNames[index])) : null;
            button.Visible = selected != null && CanCompare(selected.History);
            button.SetEnabled(button.Visible);
            var replay = __instance.GetNode<NConfirmButton>("ReplaySeedlineRun");
            replay.Visible = selected != null && HistoryReplay.CanReplay(selected.History);
            replay.SetEnabled(replay.Visible);
            var catalog = catalogs.GetValue(__instance, _ => new());
            catalog.Selected = selected;
            var blocked = replay.Visible && RunManager.Instance.IsInProgress;
            __instance.GetNode<Label>("ReplayRoomHint").Visible = button.Visible && replay.Visible && !blocked;
            replay.Modulate = blocked ? new Color(.6f, .6f, .6f) : Colors.White;
            replay.MouseFilter = blocked ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
            replay.FocusMode = replay.Visible && !blocked ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
            replay.GetNode<LockedReplayHint>("LockedHint").Visible = blocked;
            if (replay.Visible && !blocked) UpdateReplayProfile(replay, catalog.Profiles ??= new());
            else UpdateReplayProfile(replay, null);
        }
    }
}
