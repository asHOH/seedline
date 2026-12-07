using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline;

// A read-only prototype built from the same interactive controls as vanilla history.
internal sealed partial class RunComparisonScreen
{
    internal sealed record SavedRun(RunHistory History, JsonObject Json)
    {
        private Dictionary<int, CheckpointInventory>? entries;
        internal CheckpointInventory? Entry(int? floor)
        {
            if (floor == null) return null;
            entries ??= CheckpointInventories.ReadHistory(Json["seedline_comparison"] as JsonObject)
                .Where(row => row.Kind == "entry").GroupBy(row => row.Floor).ToDictionary(g => g.Key, g => g.Last());
            return entries.GetValueOrDefault(floor.Value);
        }
    }
    private sealed record MapNode(int Side, int Floor, NMapPointHistoryEntry Node, IEnumerable<string> MatchKeys);
    private sealed record ItemNode(int Side, string Id, PanelContainer Frame, int[] Floors, int? AncientAct = null, int[]? UpgradeFloors = null);
    private static readonly Color Gold = new("dfbb72");
    private static readonly Color Blue = new("82cbd8");
    private static readonly Color LeftOutline = new("dfb35c");
    private static readonly Color RightOutline = new("67c7d8");
    private static readonly Color Ink = new("121b26");
    private static readonly Color Muted = new("aeb7c4");
    private readonly Control root = new() { Name = "SeedlineComparison", MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly List<SavedRun> runs;
    private const int SingleRun = -1;
    private const string SingleRunLabel = "Single run";
    private readonly Label screenTitle = Text("Run comparison", 32, Gold);
    private readonly Godot.Button swap = Button("", "SwapRuns");
    private readonly List<MapNode> maps = [];
    private readonly List<ItemNode> items = [];
    private (int Act, int Slot)? selectedRoom;
    private readonly RouteSelectionFrame selectionFrame = new() { Name = "RouteSelection", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer body = new();
    private readonly VBoxContainer routes = Column(8);
    private readonly HBoxContainer shared = Row(16);
    private readonly RunPicker left = new() { Name = "LeftRun" };
    private readonly RunPicker right = new() { Name = "RightRun" };
    private readonly Control menuBackdrop = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly HBoxContainer leftSummary = Row(12);
    private readonly HBoxContainer rightSummary = Row(12);
    private readonly Control parent;

    private RunComparisonScreen(Control parent, List<SavedRun> runs)
    {
        this.parent = parent;
        this.runs = runs;
    }

    private static List<SavedRun> LoadRuns()
    {
        var result = new List<SavedRun>();
        foreach (var file in SaveManager.Instance.GetAllRunHistoryNames().OrderDescending())
        {
            var read = SaveManager.Instance.LoadRunHistory(file);
            if (read.Success && read.SaveData is { Players.Count: 1, GameMode: GameMode.Standard or GameMode.Dread } history && RunHistoryLabels.IsSeedline(history))
                result.Add(new(history, JsonNode.Parse(JsonSerializationUtility.ToJson(history))!.AsObject()));
        }
        return result;
    }

    private void Build(int initial, int match)
    {
        parent.AddChild(root);
        root.AddChild(hoverDelay);
        hoverDelay.Timeout += () => { var show = pendingRoom; pendingRoom = null; show?.Invoke(); };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var background = new ColorRect { Color = new Color("0b111b"), MouseFilter = Control.MouseFilterEnum.Stop };
        root.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var margin = new MarginContainer();
        root.AddChild(margin);
        root.AddChild(menuBackdrop);
        menuBackdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        menuBackdrop.GuiInput += input =>
        {
            if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } mouse) return;
            var open = left.Menu.Visible ? left : right;
            var other = open == left ? right : left;
            menuBackdrop.AcceptEvent();
            open.Menu.Hide();
            if (mouse.ButtonIndex == MouseButton.Left && other.GetGlobalRect().HasPoint(mouse.GlobalPosition))
                other.EmitSignal(Godot.Button.SignalName.Pressed);
        };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var edge in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + edge, edge is "top" or "bottom" ? 18 : 40);
        var page = Column(8);
        margin.AddChild(page);
        var heading = Row(20);
        page.AddChild(heading);
        heading.AddChild(screenTitle);
        shared.Name = "ComparisonMetadata";
        shared.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(shared);
        var pickers = Row(16);
        page.AddChild(pickers);
        ConfigurePicker(left, leftSummary, pickers);
        swap.CustomMinimumSize = new(46, 38);
        swap.Icon = SvgIcon("<path d='M5 10h22m-6-6 6 6-6 6'/><path stroke='#82cbd8' d='M27 23H5m6-6-6 6 6 6'/>");
        swap.IconAlignment = HorizontalAlignment.Center;
        swap.ExpandIcon = false;
        swap.Disabled = runs.Count < 2;
        swap.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
                Callable.From(swap.ReleaseFocus).CallDeferred();
        };
        swap.Pressed += () => { var index = left.Selected; left.Select(right.Selected); right.Select(index); Refresh(); };
        pickers.AddChild(swap);
        ConfigurePicker(right, rightSummary, pickers);
        var routeCenter = new CenterContainer { Name = "FrozenRoutes" };
        root.AddChild(selectionFrame);
        page.AddChild(routeCenter);
        routeCenter.AddChild(routes);
        var scroll = new ScrollContainer
        {
            Name = "ComparisonScroll",
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        page.AddChild(scroll);
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        body.Name = "InventoryBody";
        body.AddThemeConstantOverride("separation", 8);
        body.Draw += () =>
        {
            if (right.Selected != SingleRun && body.GetChildren().OfType<HBoxContainer>().FirstOrDefault() is { } firstRow)
                body.DrawLine(new(body.Size.X / 2, firstRow.Position.Y), new(body.Size.X / 2, body.Size.Y), new Color("35414e"), 1);
        };
        body.Resized += body.QueueRedraw;
        scroll.AddChild(body);
        var hotkeys = NHotkeyManager.Instance!;
        hotkeys.AddBlockingScreen(root);
        var original = parent.GetNode<NBackButton>("BackButton");
        var close = GD.Load<PackedScene>(original.SceneFilePath).Instantiate<NBackButton>();
        close.Name = "CloseComparison";
        close.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        // NBackButton computes its resting position from its initial left and bottom offsets.
        close.OffsetLeft = -40;
        close.OffsetRight = close.OffsetLeft + original.Size.X;
        float BackY() => routeCenter.GetGlobalRect().GetCenter().Y - original.Size.Y / 2;
        routeCenter.CustomMinimumSize = new(0, original.Size.Y);
        // The native banner derives its resting Y from the initial bottom offset.
        Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(root)) { close.Free(); return; }
            close.OffsetBottom = BackY() - root.GetWindow().ContentScaleSize.Y + 110;
            close.OffsetTop = close.OffsetBottom - original.Size.Y;
            root.AddChild(close);
            close.Released += _ => Close();
            close.Enable();
            routeCenter.ItemRectChanged += () => close.Position = new(close.Position.X, BackY());
        }).CallDeferred();
        root.TreeExiting += () =>
        {
            ClearRoomDetails();
            hotkeys.RemoveBlockingScreen(root);
        };
        root.FocusMode = Control.FocusModeEnum.All;
        root.GrabFocus();
        left.Select(initial);
        right.Select(match);
        left.ChoiceMade += Refresh;
        right.ChoiceMade += Refresh;
        Refresh();
    }

    private void Close()
    {
        if (menuBackdrop.Visible)
        {
            (left.Menu.Visible ? left : right).Menu.Hide();
            return;
        }
        ClearRoomDetails();
        NHoverTipSet.Clear();
        root.QueueFree();
        parent.GrabFocus();
    }

    private void ConfigurePicker(RunPicker picker, HBoxContainer summary, HBoxContainer row)
    {
        var column = Row(10);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        column.SizeFlagsStretchRatio = 1;
        row.AddChild(column);
        var accent = picker == right ? Blue : Gold;
        StyleButton(picker, accent);
        picker.CustomMinimumSize = new(0, 38);
        picker.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        picker.Alignment = HorizontalAlignment.Left;
        picker.AddThemeConstantOverride("icon_max_width", 28);
        picker.Menu.AddThemeStyleboxOverride("panel", Panel(Ink, new Color("526170")));
        root.AddChild(picker.Menu);
        picker.Menu.AddChild(picker.Scroll);
        picker.Scroll.AddChild(picker.Rows);
        picker.Disabled = runs.Count == 1;
        picker.Pressed += () =>
        {
            if (picker.Menu.Visible) { picker.Menu.Hide(); return; }
            (picker == left ? right : left).Menu.Hide();
            var opposite = picker == left ? right.Selected : left.Selected;
            string? previousDate = null;
            var rows = new List<HBoxContainer>();
            if (picker == right)
                picker.AddOption(SingleRun, SingleRunLabel, false, accent).AddChild(Text(SingleRunLabel, 22, Muted));
            foreach (var (run, i) in runs.Select((run, i) => (run, i)))
            {
                var date = Date(run.History);
                var details = picker.AddOption(i, $"{date} · {Result(run.History)}", i == opposite, accent);
                rows.Add(details);
                Control portrait = CharacterIcon(run.History) is { } character ? Icon(character, "") : new Control();
                portrait.Name = "Character";
                details.AddChild(portrait);
                var dateCell = Row(0);
                dateCell.Name = "RunDate";
                details.AddChild(dateCell);
                var year = date[..5]; // Include the separator in the reserved prefix.
                var color = new Color("ede7d9");
                var prefix = Text(previousDate?.StartsWith(year, StringComparison.Ordinal) == true ? "" : year, 22, color);
                prefix.Name = "Year";
                dateCell.AddChild(prefix);
                var day = Text(previousDate == date[..10] ? "" : date[5..10], 22, color);
                day.Name = "MonthDay";
                dateCell.AddChild(day);
                previousDate = date[..10];
                var timestamp = MenuTime(date[10..], 22, color);
                dateCell.AddChild(timestamp);
                details.AddChild(AscensionBadge(run.History.Ascension.ToString()));
                Summary(run, runs.ElementAtOrDefault(opposite), color, details, menuRow: true);
            }
            foreach (var path in new[] { "Character", "RunDate/Year", "RunDate/MonthDay", "RunDate/Time/Part0", "RunDate/Time/Part1",
                "Outcome", "Duration/Time/Part0", "Duration/Time/Part1", "Duration/Time/Part2" })
            {
                var cells = rows.Select(row => row.GetNode<Control>(path)).ToArray();
                var width = cells.Max(cell => cell.GetCombinedMinimumSize().X);
                foreach (var cell in cells) cell.CustomMinimumSize = new(width, cell.CustomMinimumSize.Y);
            }
            var height = Math.Min(picker.Rows.GetCombinedMinimumSize().Y + 12, root.Size.Y / 2);
            picker.Menu.GlobalPosition = picker.GlobalPosition + new Vector2(0, picker.Size.Y);
            picker.Menu.Size = new(picker.Size.X, height);
            menuBackdrop.MoveToFront();
            menuBackdrop.Show();
            picker.Menu.MoveToFront();
            picker.Menu.Show();
            picker.Scroll.EnsureControlVisible(picker.Rows.GetChild<Control>(picker.Selected + (picker == right ? 1 : 0)));
        };
        picker.Menu.Hidden += () =>
        {
            menuBackdrop.Hide();
            foreach (var child in picker.Rows.GetChildren()) { picker.Rows.RemoveChild(child); child.QueueFree(); }
        };
        column.AddChild(picker);
        summary.Name = "RunSummary";
        AttachSummary(picker, summary);
        var arrow = Icon(DisclosureClosedIcon, "");
        arrow.Name = "SelectorDisclosure";
        arrow.MouseFilter = Control.MouseFilterEnum.Ignore;
        arrow.CustomMinimumSize = new(28, 28);
        picker.Menu.VisibilityChanged += () => arrow.Texture = picker.Menu.Visible ? DisclosureOpenIcon : DisclosureClosedIcon;
        picker.AddChild(arrow);
        arrow.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        arrow.OffsetLeft = -32;
        arrow.OffsetRight = -4;
        arrow.OffsetTop = -14;
        arrow.OffsetBottom = 14;
    }

    private static void AttachSummary(Godot.Button button, HBoxContainer summary)
    {
        button.AddChild(summary);
        void Arrange() => summary.Position = new(button.Size.X - summary.Size.X - 36, (button.Size.Y - summary.Size.Y) / 2);
        button.Resized += Arrange;
        summary.Resized += Arrange;
    }

    private static Texture2D? CharacterIcon(RunHistory run) => run.Players.Count == 1
        ? SaveUtil.CharacterOrDeprecated(run.Players[0].Character).IconTexture : null;

    private static Label ResultLabel(RunHistory run) => Text(Result(run), 22, run.Win ? Gain : Loss);

    private void Refresh()
    {
        selectedRoom = null;
        selectionFrame.Clear();
        ClearRoomDetails();
        NHoverTipSet.Clear();
        foreach (var child in shared.GetChildren()) { shared.RemoveChild(child); child.QueueFree(); }
        foreach (var child in body.GetChildren()) { body.RemoveChild(child); child.QueueFree(); }
        foreach (var child in routes.GetChildren()) { routes.RemoveChild(child); child.QueueFree(); }
        foreach (var summary in new[] { leftSummary, rightSummary })
        {
            foreach (var child in summary.GetChildren()) { summary.RemoveChild(child); child.QueueFree(); }
            summary.Visible = false;
        }
        maps.Clear();
        items.Clear();
        litNodes.Clear();
        litItems.Clear();
        body.QueueRedraw();
        var a = runs[left.Selected];
        var b = runs.ElementAtOrDefault(right.Selected);
        body.GetParent<ScrollContainer>().VerticalScrollMode = b == null
            ? ScrollContainer.ScrollMode.Reserve : ScrollContainer.ScrollMode.Auto;
        swap.Visible = b != null;
        screenTitle.Text = b == null ? "Run inspection" : "Run comparison";
        RefreshPicker(left);
        RefreshPicker(right);
        var problems = b == null ? [] : RunComparisonData.Problems(a.Json, b.Json);
        if (problems.Length > 0)
        {
            shared.AddChild(Text("These runs cannot be compared", 22, Muted));
            foreach (var problem in problems) body.AddChild(Text(problem, 26, Gold));
            return;
        }
        var character = SaveUtil.CharacterOrDeprecated(a.History.Players[0].Character);
        shared.AddChild(Icon(character.IconTexture, character.Title.GetFormattedText()));
        shared.AddChild(Text(a.History.Seed, 21, Muted));
        shared.AddChild(Text(RunComparisonData.DisplayBuild(a.Json), 21, Muted));
        if (b == null || a.History.Ascension == b.History.Ascension) shared.AddChild(AscensionBadge(a.History.Ascension.ToString()));
        if (b == null || a.History.GameMode == b.History.GameMode) shared.AddChild(Text(a.History.GameMode.ToString(), 21, Muted));
        if (b != null && RunComparisonData.VersionWarning(a.Json, b.Json) is { } warning) shared.AddChild(Text(warning, 21, Gold));
        if (a.History.Modifiers.Count > 0) shared.AddChild(Text(string.Join(", ", a.History.Modifiers.Select(m => m.Id is { } id ? SaveUtil.ModifierOrDeprecated(id).Title.GetFormattedText() : "Unknown modifier")), 21, Muted));
        Summary(a, b, Gold, leftSummary);
        if (b != null) Summary(b, a, Blue, rightSummary);
        var routeColumns = Enumerable.Range(0, Math.Max(a.History.MapPointHistory.Count, b?.History.MapPointHistory.Count ?? 0))
            .Select(act => RunComparisonData.RouteColumns(a.Json, b?.Json, act)).ToArray();
        var slots = routeColumns.Select(c => c.Length).DefaultIfEmpty().Max();
        var matches = new[] { RunComparisonData.HoverMatches(a.Json), b == null ? null : RunComparisonData.HoverMatches(b.Json) };
        routes.CustomMinimumSize = new(Math.Min(root.GetViewportRect().Size.X - 80, 182 + 54 + 68 * Math.Max(0, slots - 1)), 0);
        for (var act = 0; act < routeColumns.Length; act++)
        {
            var title = act < a.History.Acts.Count ? SaveUtil.ActOrDeprecated(a.History.Acts[act]).Title.GetFormattedText() :
                SaveUtil.ActOrDeprecated(b!.History.Acts[act]).Title.GetFormattedText();
            Route(a, b, act, title, slots, routeColumns[act], matches);
        }
        RenderInventory(a, b);
    }

    private void RenderInventory(SavedRun a, SavedRun? b, int? floorA = null, int? floorB = null)
    {
        ResetHighlights();
        items.Clear();
        foreach (var child in body.GetChildren()) { body.RemoveChild(child); child.QueueFree(); }
        var atEntry = selectedRoom != null;
        if (!atEntry) selectionFrame.Clear();
        var first = a.Entry(floorA);
        var second = b?.Entry(floorB);
        Control progress;
        if (!atEntry)
        {
            var final = Text("Final", 34, Colors.White);
            final.HorizontalAlignment = HorizontalAlignment.Center;
            progress = final;
        }
        else
        {
            var floors = string.Join(" / ", new[] { floorA, floorB }.OfType<int>().Distinct());
            var heading = new Godot.Button
            {
                Name = "InventoryFloor", Text = floors, AccessibilityName = $"Floor {floors}, show final inventory",
                Icon = GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_floor.tres"),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            StyleButton(heading, new Color("d4d7db"));
            heading.AddThemeConstantOverride("icon_max_width", 34);
            heading.AddThemeFontSizeOverride("font_size", 34);
            heading.AddThemeColorOverride("font_color", Colors.White);
            heading.Pressed += () => { selectedRoom = null; RenderInventory(a, b); };
            progress = heading;

            if (first == null || b != null && second == null)
            {
                var notes = Row(0);
                body.AddChild(notes);
                foreach (var (floor, entry, color) in new[] { (floorA, first, Gold), (floorB, second, Blue) })
                {
                    if (b == null && color == Blue) continue;
                    var note = Text(floor == null ? "No node" : entry == null ? "Entry not recorded" : "", 22, color);
                    note.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    note.HorizontalAlignment = HorizontalAlignment.Center;
                    notes.AddChild(note);
                }
            }
        }
        if (!atEntry && (Floors(a.History) == 0 || b != null && Floors(b.History) == 0))
        {
            var last = Pair();
            body.AddChild(last);
            UnvisitedStart(last, a, 0, BeltBackground);
            if (b != null) UnvisitedStart(last, b, 1, BeltBackground);
        }
        var relicCount = atEntry ? first?.Relics.Length : a.History.Players[0].Relics.Count();
        var deckCount = atEntry ? first?.Deck.Length : a.History.Players[0].Deck.Count();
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
                // Reserve room for the floor icon and two digits, even on Final.
                heading.CustomMinimumSize = new(104, 0);
                heading.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
                if (floor != null) heading.AddChild(floor);
                var label = Text(title, 26, Muted);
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
        var relics = Section("Relics", relicCount, progress);
        var relicSlots = atEntry ? Positions(first?.Relics.Length ?? 0, second?.Relics.Length ?? 0)
            : b == null ? Positions(RunComparisonInventory.Inventory(a.Json, "relic").Length, 0)
            : RunComparisonInventory.Align(a.Json, b.Json, "relic");
        Relics(a, 0, Gold, relics, relicSlots, atEntry ? first?.Relics ?? [] : null);
        var decks = Section("Deck", deckCount);
        RunComparisonInventory.Copy[] Cards(SavedRun run, CheckpointInventory? entry) => atEntry
            ? RunComparisonInventory.EntryDeck(run.Json, entry) : RunComparisonInventory.Inventory(run.Json, "card");
        var cardsA = Cards(a, first);
        var cardsB = b == null ? [] : Cards(b, second);
        var cardSlots = atEntry ? RunComparisonInventory.EntryCardSlots(cardsA, cardsB) : RunComparisonInventory.AlignCards(a.Json, b?.Json);
        Deck(a, 0, decks, cardSlots, cardsA, atEntry ? floorA : null);
        if (b == null) return;
        relics.AddChild(InventoryHeading("Relics", relicCount, atEntry ? second?.Relics.Length : b.History.Players[0].Relics.Count(), progress));
        Relics(b, 1, Blue, relics, relicSlots, atEntry ? second?.Relics ?? [] : null);
        decks.AddChild(InventoryHeading("Deck", deckCount, atEntry ? second?.Deck.Length : b.History.Players[0].Deck.Count()));
        Deck(b, 1, decks, cardSlots, cardsB, atEntry ? floorB : null);
    }

    private static RunComparisonInventory.Slot[] Positions(int left, int right) =>
        Enumerable.Range(0, Math.Max(left, right)).Select(i => new RunComparisonInventory.Slot(i < left ? i : null, i < right ? i : null)).ToArray();

    private static IEnumerable<(string Icon, string Value, string Hint)> SelectorMetrics(SavedRun run, SavedRun? other, bool showAscension)
    {
        if (!run.History.Win) yield return ("top_bar_floor", Floors(run.History).ToString(), "Floor");
        var record = run.Json["seedline_comparison"];
        var ms = (long?)record?["elapsed_ms"] ?? (long?)record?["run_time_ds"] * 100;
        var duration = ms.HasValue ? TimeSpan.FromMilliseconds(ms.Value) : TimeSpan.FromSeconds(run.History.RunTime);
        yield return ("timer_icon", duration.ToString(ms.HasValue ? @"h\:mm\:ss\.f" : @"h\:mm\:ss"), "Duration");
        if ((int?)run.Json["seedline_comparison"]?["reloads"] is { } count)
            yield return ("", count == 0 ? "NoSL" : $"SL {count}", "");
        if (showAscension)
            yield return ("top_bar_ascension", run.History.Ascension.ToString(), "Ascension");
        if (other != null && run.History.GameMode != other.History.GameMode) yield return ("", run.History.GameMode.ToString(), "");
    }

    private void RefreshPicker(RunPicker picker)
    {
        var history = runs.ElementAtOrDefault(picker.Selected)?.History;
        picker.Text = history == null ? SingleRunLabel : Date(history);
        picker.Icon = history == null ? null : CharacterIcon(history);
    }

    private static void Summary(SavedRun run, SavedRun? other, Color color, HBoxContainer metrics, bool menuRow = false)
    {
        metrics.Visible = true;
        var outcome = metrics;
        if (menuRow)
        {
            outcome = Row(metrics.GetThemeConstant("separation"));
            outcome.Name = "Outcome";
            metrics.AddChild(outcome);
        }
        outcome.AddChild(ResultLabel(run.History));
        foreach (var (icon, value, hint) in SelectorMetrics(run, other, !menuRow && other != null && run.History.Ascension != other.History.Ascension))
        {
            Control cell = icon switch
            {
                "" => Text(value, 22, color),
                "top_bar_ascension" => AscensionBadge(value),
                _ => Metric(icon, value, hint, color, menuRow && icon == "timer_icon")
            };
            if (icon == "timer_icon") cell.Name = "Duration";
            (icon == "top_bar_floor" ? outcome : metrics).AddChild(cell);
        }
        void IgnoreMouse(Control control)
        {
            control.MouseFilter = Control.MouseFilterEnum.Ignore;
            foreach (var child in control.GetChildren().OfType<Control>()) IgnoreMouse(child);
        }
        IgnoreMouse(metrics);
    }

    private void Route(SavedRun a, SavedRun? b, int act, string title, int slots, RunComparisonData.RouteColumn[] columns,
        ILookup<(int Act, int Point), string>?[] matches)
    {
        var singleRow = b == null || columns.All(c => c.Shared);
        var row = Row(12);
        routes.AddChild(row);
        var label = Text(title, 22, Muted);
        label.CustomMinimumSize = new(170, 0);
        row.AddChild(label);
        var canvas = new Control
        {
            Name = $"RouteAct{act}",
            CustomMinimumSize = new(0, singleRow ? 58 : 104),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        row.AddChild(canvas);
        canvas.SetMeta("single_row", singleRow);
        var edges = new Node2D();
        canvas.AddChild(edges);
        var positions = new List<(int Side, int Slot, Control Hover, NMapPointHistoryEntry Node)>();
        void Add(int slot, params (SavedRun Run, int Side, int Index)[] entries)
        {
            var (run, side, index) = entries[0];
            int Floor(SavedRun r, int i) => r.History.MapPointHistory.Take(act).Sum(p => p.Count) + i + 1;
            var point = run.History.MapPointHistory[act][index];
            var node = NMapPointHistoryEntry.Create(run.History, point, Floor(run, index));
            node.Name = $"Map{side}_{act}_{index}";
            node.MouseFilter = Control.MouseFilterEnum.Ignore;
            node.FocusMode = Control.FocusModeEnum.None;
            canvas.AddChild(node);
            node.SetPlayer(run.History.Players[0]);
            node.PivotOffset = Vector2.Zero;
            node.Scale = Vector2.One * .9f;
            if (point.MapPointType == MapPointType.Unknown && point.Rooms[0].RoomType == RoomType.Monster)
            {
                var outline = node.GetNode<TextureRect>("%Outline");
                var center = outline.GetTransform() * (outline.Size / 2);
                outline.PivotOffset = outline.Size / 2;
                outline.Position = center - outline.PivotOffset;
                outline.Scale *= 1.19f;
            }
            foreach (var entry in entries)
                maps.Add(new(entry.Side, Floor(entry.Run, entry.Index), node, matches[entry.Side]![(act, entry.Index)]));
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
                selectedRoom = selectedRoom == (act, slot) ? null : (act, slot);
                PlaceFrame();
                var col = columns[slot];
                RenderInventory(a, b, col.A is int x ? Floor(a, x) : null, col.B is int y ? Floor(b!, y) : null);
                body.GetParent<ScrollContainer>().ScrollVertical = 0;
            }
            hover.GuiInput += input =>
            {
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } ||
                    input is InputEventKey { Pressed: true, Echo: false } && input.IsActionPressed("ui_accept"))
                {
                    hover.AcceptEvent();
                    SelectEntry();
                }
            };
            positions.Add((side, slot, hover, node));
            void Focus()
            {
                if (roomDetails?.IsGrabbed == true) return;
                HighlightMap(node);
                if (roomOwner == hover) return;
                ClearRoomDetails();
                roomOwner = hover;
                pendingRoom = () => ShowRoomDetails(hover, act, entries);
                hoverDelay.Start();
            }
            void Unfocus() { LeaveRoomDetails(hover); ResetHighlights(); }
            hover.MouseEntered += Focus;
            hover.FocusEntered += Focus;
            hover.MouseExited += Unfocus;
            hover.FocusExited += Unfocus;
        }
        foreach (var column in columns)
        {
            if (column.Shared)
                Add(column.Index, (a, 0, column.A!.Value), (b!, 1, column.B!.Value));
            else
            {
                if (column.A is { } ai) Add(column.Index, (a, 0, ai));
                if (column.B is { } bi) Add(column.Index, (b!, 1, bi));
            }
        }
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
        void Arrange()
        {
            foreach (var child in edges.GetChildren()) { edges.RemoveChild(child); child.QueueFree(); }
            var gap = Math.Min(68, (canvas.Size.X - 54) / Math.Max(1, slots - 1));
            var middleY = singleRow ? 29 : 52;
            bool SharedPath(int i) => columns[i].Shared || columns[i].DifferentResolution;
            Vector2 Center(int side, int i, bool path = false) => new(27 + i * gap,
                middleY + (singleRow || columns[i].Shared || path && SharedPath(i) ? 0 :
                    (side == 0 ? -1 : 1) * (columns[i].DifferentResolution ? 18 : 23)));
            foreach (var (side, slot, hover, node) in positions)
            {
                hover.Position = Center(side, slot) - new Vector2(27, 29);
                node.Position = hover.Position;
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
                    AddBootsMarker(line, run.Json["seedline_comparison"], floor, side, new Vector2((start.X + end.X) / 2, i == previous + 1 ? (start.Y + end.Y) / 2 : start.Y), common && columns[previous].Shared && columns[i].Shared);
                }
            }
        }
        canvas.Resized += Arrange;
        Callable.From(Arrange).CallDeferred();
    }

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

    private NinePatchRect BeltBackground => parent.GetNode<Control>("%PotionHolders").GetNode<NinePatchRect>("../../PotionBg");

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

    private void ShowRoomDetails(Control owner, int act, (SavedRun Run, int Side, int Index)[] entries)
    {
        NHoverTipSet.Clear();
        var tip = new RoomDetailsBox { Name = "RoomDetails" };
        tip.AddThemeConstantOverride("separation", 12);
        tip.MouseFilter = Control.MouseFilterEnum.Pass;
        roomDetails = tip;
        roomOwner = owner;
        NGame.Instance!.HoverTipsContainer!.AddChild(tip);
        foreach (var (run, side, index) in entries)
            tip.AddPanel(RoomPanel(run, side, act, index, root.GetViewportRect().Size.Y * .70f, BeltBackground));
        void Place() => tip.Place(new(owner.GlobalPosition.X, owner.GetGlobalRect().End.Y + 4));
        tip.Resized += Place;
        Place();
    }

    private async void LeaveRoomDetails(Control owner)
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
            if (owner.GetGlobalRect().HasPoint(mouse)) return;
            if (!tip.GetGlobalRect().HasPoint(mouse)) ClearRoomDetails();
        }
    }

    private static Player Owner(SavedRun run) => Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(run.History.Players[0].Character), UnlockState.all, run.History.Players[0].Id);

    private void Relics(SavedRun run, int side, Color color, HBoxContainer row, RunComparisonInventory.Slot[] slots, JsonObject[]? checkpoint)
    {
        var column = InventoryColumn(row);
        var saved = checkpoint?.Select(v => new RunComparisonInventory.Copy(v)).ToArray() ?? RunComparisonInventory.Inventory(run.Json, "relic");
        var flow = new GridContainer { Name = $"RelicSlots{side}", Columns = 11 };
        if (right.Selected == SingleRun) flow.CustomMinimumSize = new(flow.Columns * 72 + flow.Columns - 1, 0);
        flow.AddThemeConstantOverride("h_separation", 1);
        flow.AddThemeConstantOverride("v_separation", 0);
        column.AddChild(flow);
        var owner = Owner(run);
        var models = saved.Select(c => RelicModel.FromSerializable(c.Value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!)).ToList();
        var ancientChoices = run.History.MapPointHistory.SelectMany((points, act) => points
            .Where(point => act > 0 && point.MapPointType == MegaCrit.Sts2.Core.Map.MapPointType.Ancient)
            .SelectMany(point => point.GetEntry(run.History.Players[0].Id).AncientChoices.Where(c => c.WasChosen)
                .Select(c => (c.TextKey, Act: act, Floor: run.History.MapPointHistory.Take(act).Sum(a => a.Count) + points.IndexOf(point) + 1))))
            .ToArray();
        foreach (var (slot, slotIndex) in slots.Select((s, i) => (s, i)))
        {
            var frame = new PanelContainer { Name = $"RelicSlot{side}_{slotIndex}", CustomMinimumSize = new(72, 68) };
            frame.AddThemeStyleboxOverride("panel", ItemStyle());
            flow.AddChild(frame);
            if ((side == 0 ? slot.A : slot.B) is not { } index) { EmptySlot(frame, false); continue; }
            var model = models[index];
            model.Owner = owner;
            var holder = NRelicBasicHolder.Create(model)!;
            if (saved[index].Lost != null) holder.Modulate = new Color(1, 1, 1, .2f);
            holder.AddToGroup(NoComparisonHoverTip);
            frame.AddChild(holder);
            if (saved[index].Lost == null && (model.ShowCounter || model is WingedBoots))
            {
                var native = NRelicInventoryHolder.Create(model)!;
                var count = native.GetNode<MegaLabel>("%AmountLabel");
                count.GetParent().RemoveChild(count);
                native.Free();
                count.Name = "RelicCounter";
                count.Text = model.DisplayAmount.ToString();
                count.MouseFilter = Control.MouseFilterEnum.Ignore;
                holder.AddChild(count);
            }
            holder.Name = $"Relic{side}_{model.Id.Entry}";
            var ancientAct = ancientChoices.Where(c => c.TextKey == model.Id.Entry && c.Floor == model.FloorAddedToDeck)
                .Select(c => (int?)c.Act).FirstOrDefault();
            var acquired = model.FloorAddedToDeck;
            if (acquired == 0 && owner.Character.StartingRelics.Any(r => r.Id == model.Id)) acquired = 1;
            var item = new ItemNode(side, model.Id.ToString(), frame, saved[index].Lost is int loss ? [acquired, loss] : [acquired], ancientAct);
            items.Add(item);
            holder.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => HighlightItem(item)));
            holder.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => ResetHighlights()));
            holder.Connect(NClickableControl.SignalName.Released, Callable.From<NClickableControl>(_ =>
                NGame.Instance!.GetInspectRelicScreen().Open(models, model)));
        }
    }

    private void Deck(SavedRun run, int side, HBoxContainer row, RunComparisonInventory.CardSlot[] slots, RunComparisonInventory.Copy[] saved, int? floor)
    {
        var column = InventoryColumn(row);
        var cardHistory = RunComparisonInventory.DeckHistory(run.Json, saved, floor ?? int.MaxValue);
        var grid = new GridContainer { Name = $"CardSlots{side}", Columns = 3 };
        var gap = right.Selected == SingleRun ? 24 : 6;
        if (right.Selected == SingleRun) grid.CustomMinimumSize = new(grid.Columns * 270 + (grid.Columns - 1) * gap, 0);
        grid.AddThemeConstantOverride("h_separation", gap);
        grid.AddThemeConstantOverride("v_separation", 0);
        column.AddChild(grid);
        var owner = Owner(run);
        var models = new List<CardModel>();
        foreach (var (slot, slotIndex) in slots.Select((s, i) => (s, i)))
        {
            var frame = new PanelContainer { Name = $"CardSlot{side}_{slotIndex}", CustomMinimumSize = new(270, 40),
                SizeFlagsHorizontal = right.Selected == SingleRun ? Control.SizeFlags.ShrinkBegin : Control.SizeFlags.ExpandFill };
            frame.AddThemeStyleboxOverride("panel", ItemStyle());
            grid.AddChild(frame);
            var indices = side == 0 ? slot.A : slot.B;
            if (indices.Length == 0) { EmptySlot(frame, true); continue; }
            var group = indices.Select(i => saved[i]).ToArray();
            var card = group[0].Value.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableCard>())!;
            var model = CardModel.FromSerializable(card);
            model.Owner = owner;
            models.Add(model);
            var histories = indices.Select(i => cardHistory[i]).ToArray();
            var floors = histories.Select(h => h.AcquisitionFloor).OfType<int>().Distinct().ToArray();
            var remaining = group.Count(c => c.Lost == null);
            var entry = NDeckHistoryEntry.Create(model, remaining == 0 ? group.Length : remaining, floors);
            entry.Name = $"Card{side}_{models.Count}_{model.Id.Entry}";
            frame.AddChild(entry);
            if (remaining < group.Length) MarkCardLoss(entry, remaining, group.Length - remaining);
            var tracedFloors = floors.Concat(group.Select(c => c.Lost).OfType<int>()).Distinct().ToArray();
            var item = new ItemNode(side, model.Id.ToString(), frame, tracedFloors, UpgradeFloors: histories.SelectMany(h => h.UpgradeFloors).Distinct().ToArray());
            items.Add(item);
            entry.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => HighlightItem(item)));
            entry.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => ResetHighlights()));
            entry.Connect(NDeckHistoryEntry.SignalName.Clicked, Callable.From<NDeckHistoryEntry>(_ =>
                NGame.Instance!.GetInspectCardScreen().Open(models, models.IndexOf(model))));
        }
    }

    private static void MarkCardLoss(NDeckHistoryEntry entry, int remaining, int lost)
    {
        var gray = new Color("78828d");
        var title = entry.GetNode<MegaLabel>("%Label");
        if (remaining == 0)
        {
            title.AddThemeColorOverride("font_color", gray);
            entry.GetNode<Control>("%Card").Modulate = gray;
            entry.GetNode<Control>("%Enchantment").Modulate = gray;
            return;
        }
        var count = Text($"(-{lost})", title.GetThemeFontSize("font_size"), gray);
        count.Name = "LostCount";
        title.AddChild(count);
        count.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        count.VerticalAlignment = title.VerticalAlignment;
        void Place()
        {
            var font = title.GetThemeFont("font");
            var size = title.GetThemeFontSize("font_size");
            count.AddThemeFontOverride("font", font);
            count.AddThemeFontSizeOverride("font_size", size);
            count.OffsetLeft = Mathf.Ceil(font.GetStringSize(title.Text + " ", fontSize: size).X);
            count.OffsetRight = count.OffsetLeft + count.GetCombinedMinimumSize().X;
            count.OffsetTop = count.OffsetBottom = 0;
        }
        title.ThemeChanged += Place;
        title.Resized += Place;
        Place();
    }

    private void HighlightMap(NMapPointHistoryEntry selected)
    {
        ResetHighlights();
        var entries = maps.Where(m => m.Node == selected).ToArray();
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
        var matching = items.Where(i => i.Id == selected.Id || selected.AncientAct != null && i.Side != selected.Side && i.AncientAct == selected.AncientAct).ToArray();
        foreach (var item in matching) Highlight(item);
        var acquisitions = maps.Where(m => matching.Any(i => i.Side == m.Side && i.Floors.Contains(m.Floor)));
        HighlightNodes(acquisitions);
    }

    private readonly HashSet<NMapPointHistoryEntry> litNodes = [];
    private readonly List<ItemNode> litItems = [];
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
        item.Frame.AddThemeStyleboxOverride("panel", ItemStyle(item.Side == 0 ? LeftOutline : RightOutline));
        litItems.Add(item);
    }

    private void ResetHighlights()
    {
        foreach (var node in litNodes)
        {
            node.Unhighlight();
        }
        foreach (var item in litItems) item.Frame.AddThemeStyleboxOverride("panel", ItemStyle());
        litNodes.Clear();
        litItems.Clear();
    }

    private static string Result(RunHistory h) => h.Win ? "Victory" : h.WasAbandoned ? "Abandoned" : "Defeat";
    private static int Floors(RunHistory h) => h.MapPointHistory.Sum(a => a.Count);
    private static string Date(RunHistory h) => DateTimeOffset.FromUnixTimeSeconds(h.StartTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    private static VBoxContainer Column(int gap) { var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
    private static HBoxContainer Row(int gap) { var box = new HBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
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
        gutter.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (progress != null)
        {
            var center = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
            center.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color("0b111b") });
            gutter.AddChild(center);
            center.AddChild(progress);
        }
        var section = new Control { CustomMinimumSize = new(81, 63), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        gutter.AddChild(section);
        var heading = new PanelContainer { Size = new(81, 34), MouseFilter = Control.MouseFilterEnum.Ignore };
        heading.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color("0b111b") });
        var label = Text(title, 26, Muted);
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

    private static TextureRect Icon(Texture2D texture, string accessibleName) => new()
    {
        Texture = texture,
        AccessibilityName = accessibleName,
        CustomMinimumSize = new(28, 28),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Pass
    };

    private static TextureRect AscensionBadge(string level)
    {
        var flame = Icon(GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_ascension.tres"), "");
        flame.Name = "AscensionBadge";
        flame.CustomMinimumSize = new(34, 34);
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

    private static HBoxContainer MenuTime(string value, int size, Color color)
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
        }
        return time;
    }

    private static HBoxContainer Metric(string icon, string value, string accessibleName, Color color, bool alignTime = false)
    {
        var row = Row(5);
        row.AddChild(Icon(GD.Load<Texture2D>($"res://images/atlases/ui_atlas.sprites/top_bar/{icon}.tres"), accessibleName));
        row.AddChild(alignTime ? MenuTime(value, 23, color) : Text(value, 23, color));
        return row;
    }

    private static Texture2D SvgIcon(string paths)
    {
        var image = new Image();
        image.LoadSvgFromString($"<svg xmlns='http://www.w3.org/2000/svg' width='32' height='32' viewBox='0 0 32 32'><g fill='none' stroke='#dfbb72' stroke-width='2.5' stroke-linecap='round' stroke-linejoin='round'>{paths}</g></svg>");
        return ImageTexture.CreateFromImage(image);
    }

    private static StyleBoxFlat ItemStyle(Color? edge = null) => new()
    {
        BgColor = Colors.Transparent,
        BorderColor = edge ?? Colors.Transparent,
        BorderWidthLeft = edge.HasValue ? 2 : 0,
        BorderWidthRight = edge.HasValue ? 2 : 0,
        BorderWidthTop = edge.HasValue ? 2 : 0,
        BorderWidthBottom = edge.HasValue ? 2 : 0,
        CornerRadiusTopLeft = 6,
        CornerRadiusTopRight = 6,
        CornerRadiusBottomLeft = 6,
        CornerRadiusBottomRight = 6,
        ContentMarginLeft = 2,
        ContentMarginRight = 2,
        ContentMarginTop = 0,
        ContentMarginBottom = 0
    };

    private static Label Text(string value, int size, Color color)
    {
        var label = new Label { Text = value, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static StyleBoxFlat Panel(Color fill, Color edge, int width = 1) => new()
    {
        BgColor = fill,
        BorderColor = edge,
        BorderWidthBottom = width,
        BorderWidthTop = width,
        BorderWidthLeft = width,
        BorderWidthRight = width,
        CornerRadiusTopLeft = 8,
        CornerRadiusTopRight = 8,
        CornerRadiusBottomLeft = 8,
        CornerRadiusBottomRight = 8,
        ContentMarginLeft = 12,
        ContentMarginRight = 12,
        ContentMarginTop = 5,
        ContentMarginBottom = 5
    };

    private static void StyleButton(Godot.Button button, Color? accent = null)
    {
        button.AddThemeFontOverride("font", GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
        button.AddThemeFontSizeOverride("font_size", 22);
        button.AddThemeColorOverride("font_color", new Color("ede7d9"));
        button.AddThemeStyleboxOverride("normal", button is RunPicker ? Panel(Ink, new Color("526170")) : ItemStyle());
        button.AddThemeStyleboxOverride("hover", Panel(new Color("29394a"), accent ?? Gold, 2));
        button.AddThemeStyleboxOverride("pressed", Panel(new Color("344c5d"), accent ?? Gold));
        button.AddThemeStyleboxOverride("focus", Panel(new Color(0, 0, 0, 0), accent ?? Gold, 2));
        if (button is not RunPicker)
            foreach (var state in new[] { "normal", "hover", "pressed", "focus" })
            {
                var style = button.GetThemeStylebox(state);
                style.ContentMarginLeft = style.ContentMarginRight = 4;
                style.ContentMarginTop = style.ContentMarginBottom = 4;
            }
    }

    internal static Godot.Button Button(string text, string name)
    {
        var button = new Godot.Button { Text = text, Name = name, CustomMinimumSize = new(150, 38), MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        StyleButton(button);
        return button;
    }

    // Native relic and potion holders create their own tips in OnFocus. Keep their focus behavior and clicks.
    private static readonly StringName NoComparisonHoverTip = new("SeedlineNoComparisonHoverTip");

    [HarmonyPatch(typeof(NHoverTipSet), nameof(NHoverTipSet.CreateAndShow), [typeof(Control), typeof(IEnumerable<IHoverTip>), typeof(HoverTipAlignment)])]
    private static class NativeComparisonHoverTip
    {
        private static bool Prefix(Control owner) => !owner.IsInGroup(NoComparisonHoverTip);
    }

    [HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory._Ready))]
    private static class Entry
    {
        private static void Postfix(NRunHistory __instance)
        {
            var button = __instance.FindChildren("*", "", true, false).OfType<NShareButton>().Single();
            button.Name = "CompareSeedlineRuns";
            button.OffsetLeft -= 70;
            button.OffsetTop -= 16;
            button.PivotOffset = button.Size;
            button.Scale *= 1.2f;
            button.GetNode<Control>("LabelContainer/HBoxContainer/Icon").Hide();
            button.GetNode<MegaLabel>("%Label").AddThemeFontSizeOverride("font_size", 26);
            button.GetNode<Control>("TextureRect").Hide(); // Native not-implemented slash.
            var image = button.GetNode<Control>("ButtonImage");
            var restingTint = new Color("285b3b");
            image.Modulate = restingTint;
            button.GetNode<Control>("LabelContainer").Modulate = Colors.White;
            button.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => image.Modulate = new Color("387b51")));
            button.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => image.Modulate = restingTint));
            button.Hide();
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ =>
            {
                var entry = catalogs.GetValue(__instance, _ => new());
                if (entry.Initial >= 0 && !__instance.HasNode("SeedlineComparison"))
                    new RunComparisonScreen(__instance, entry.Runs).Build(entry.Initial, entry.Match);
            }));
        }
    }

    private sealed class Catalog
    {
        internal readonly List<SavedRun> Runs = LoadRuns();
        internal int Initial = -1;
        internal int Match = -1;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NRunHistory, Catalog> catalogs = new();

    [HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.OnSubmenuOpened))]
    private static class ResetCatalog
    {
        private static void Prefix(NRunHistory __instance) => catalogs.Remove(__instance);
    }

    [HarmonyPatch(typeof(NRunHistory), "DisplayRun")]
    private static class SelectedHistory
    {
        private static void Postfix(NRunHistory __instance, RunHistory history)
        {
            var button = __instance.FindChild("CompareSeedlineRuns", true, false) as NShareButton;
            if (button == null) return;
            var catalog = catalogs.GetValue(__instance, _ => new());
            catalog.Initial = catalog.Runs.FindIndex(r => r.History.StartTime == history.StartTime);
            button.Visible = catalog.Initial >= 0;
            if (!button.Visible) return;
            var current = catalog.Runs[catalog.Initial];
            catalog.Match = catalog.Runs.FindIndex(r => r != current && RunComparisonData.Problems(current.Json, r.Json).Length == 0);
            button.GetNode<MegaLabel>("%Label").SetTextAutoSize(catalog.Match >= 0 ? "Compare runs" : "Inspect run");
            button.Enable();
        }
    }
}
