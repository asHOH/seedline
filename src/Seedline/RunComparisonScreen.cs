using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline;

// A read-only prototype built from the same interactive controls as vanilla history.
internal sealed class RunComparisonScreen
{
    private sealed record SavedRun(RunHistory History, JsonObject Json);
    private sealed record MapNode(int Side, int Act, int Floor, (int, int)? Coordinate, NMapPointHistoryEntry Node);
    private sealed record ItemNode(int Side, string Id, PanelContainer Frame, int[] Floors);
    private static readonly Color Gold = new("dfbb72");
    private static readonly Color Blue = new("82cbd8");
    private static readonly Color Ink = new("121b26");
    private static readonly Color Muted = new("aeb7c4");
    private readonly Control root = new() { Name = "SeedlineComparison", MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly List<SavedRun> runs = [];
    private readonly List<MapNode> maps = [];
    private readonly List<ItemNode> items = [];
    private readonly VBoxContainer body = new();
    private readonly Label shared = Text("", 24, Muted);
    private readonly OptionButton left = new() { Name = "LeftRun" };
    private readonly OptionButton right = new() { Name = "RightRun" };
    private readonly Control parent;

    private RunComparisonScreen(Control parent) => this.parent = parent;

    internal static Control Open(Control parent, RunHistory? selected = null)
    {
        var existing = parent.GetNodeOrNull<Control>("SeedlineComparison");
        if (existing != null) return existing;
        var screen = new RunComparisonScreen(parent);
        screen.Build(selected);
        return screen.root;
    }

    private void Build(RunHistory? selected)
    {
        foreach (var file in SaveManager.Instance.GetAllRunHistoryNames().OrderDescending())
        {
            var result = SaveManager.Instance.LoadRunHistory(file);
            if (!result.Success || result.SaveData is not { } history || !RunHistoryLabels.IsSeedline(history)) continue;
            runs.Add(new(history, JsonNode.Parse(JsonSerializationUtility.ToJson(history))!.AsObject()));
        }
        parent.AddChild(root);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var background = new ColorRect { Color = new Color("0b111b"), MouseFilter = Control.MouseFilterEnum.Stop };
        root.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var margin = new MarginContainer();
        root.AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var edge in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + edge, edge is "top" or "bottom" ? 34 : 60);
        var page = Column(16);
        margin.AddChild(page);
        var heading = Row(20);
        page.AddChild(heading);
        var title = Text("Run comparison", 42, Gold);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(title);
        var close = Button("Back", "CloseComparison");
        close.Pressed += Close;
        heading.AddChild(close);
        heading.AddChild(new Control { CustomMinimumSize = new(110, 0) });
        page.AddChild(shared);
        var pickers = Row(32);
        page.AddChild(pickers);
        ConfigurePicker(left, "Run A", Gold, pickers);
        ConfigurePicker(right, "Run B", Blue, pickers);
        var scroll = new ScrollContainer
        {
            Name = "ComparisonScroll",
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        page.AddChild(scroll);
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        body.AddThemeConstantOverride("separation", 18);
        scroll.AddChild(body);
        page.AddChild(Text("Hover for room and item details. Matching items and their acquisition floors highlight across runs.", 19, Muted));
        var hotkeys = NHotkeyManager.Instance!;
        hotkeys.AddBlockingScreen(root);
        hotkeys.PushHotkeyPressedBinding(MegaInput.cancel, root, Close);
        hotkeys.PushHotkeyPressedBinding(MegaInput.pauseAndBack, root, Close);
        root.TreeExiting += () =>
        {
            hotkeys.RemoveHotkeyPressedBinding(MegaInput.cancel, root, Close);
            hotkeys.RemoveHotkeyPressedBinding(MegaInput.pauseAndBack, root, Close);
            hotkeys.RemoveBlockingScreen(root);
        };
        root.FocusMode = Control.FocusModeEnum.All;
        root.GrabFocus();
        if (runs.Count < 2)
        {
            shared.Text = "Choose two completed Seedline runs with the same seed and character.";
            body.AddChild(Text("At least two local Seedline histories are needed.", 30, Gold));
            return;
        }
        var initial = selected == null ? 0 : Math.Max(0, runs.FindIndex(r => r.History.StartTime == selected.StartTime));
        left.Select(initial);
        var match = runs.FindIndex(r => r != runs[initial] && RunComparisonData.Problems(runs[initial].Json, r.Json).Length == 0);
        right.Select(match >= 0 ? match : initial == 0 ? 1 : 0);
        left.ItemSelected += _ => Refresh();
        right.ItemSelected += _ => Refresh();
        Refresh();
    }

    private void Close()
    {
        NHoverTipSet.Clear();
        root.QueueFree();
        parent.GrabFocus();
    }

    private void ConfigurePicker(OptionButton picker, string label, Color color, HBoxContainer row)
    {
        var column = Column(5);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        column.SizeFlagsStretchRatio = 1;
        row.AddChild(column);
        column.AddChild(Text(label, 23, color));
        StyleButton(picker);
        picker.CustomMinimumSize = new(0, 52);
        picker.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        picker.FitToLongestItem = false;
        column.AddChild(picker);
        foreach (var run in runs)
        {
            var character = run.History.Players.Count == 1 ? SaveUtil.CharacterOrDeprecated(run.History.Players[0].Character).Title.GetFormattedText() : "Multiplayer";
            picker.AddItem($"{Date(run.History)}  ·  {character}  ·  {Result(run.History)}  ·  Floor {Floors(run.History)}");
        }
    }

    private void Refresh()
    {
        NHoverTipSet.Clear();
        foreach (var child in body.GetChildren()) { body.RemoveChild(child); child.QueueFree(); }
        maps.Clear();
        items.Clear();
        var a = runs[left.Selected];
        var b = runs[right.Selected];
        var problems = left.Selected == right.Selected ? new[] { "Choose two different runs." } : RunComparisonData.Problems(a.Json, b.Json);
        if (problems.Length > 0)
        {
            shared.Text = "These runs cannot be compared";
            foreach (var problem in problems) body.AddChild(Text(problem, 26, Gold));
            return;
        }
        var character = SaveUtil.CharacterOrDeprecated(a.History.Players[0].Character).Title.GetFormattedText();
        var common = new List<string> { character, "Seed " + a.History.Seed, RunComparisonData.PlayedBuild(a.Json)! };
        if (a.History.Ascension == b.History.Ascension) common.Add("Ascension " + a.History.Ascension);
        if (a.History.GameMode == b.History.GameMode) common.Add(a.History.GameMode.ToString());
        if (RunComparisonData.Versions(a.Json) == RunComparisonData.Versions(b.Json)) common.Add("Seedline " + RunComparisonData.Versions(a.Json));
        if (a.History.Modifiers.Count > 0) common.Add(string.Join(", ", a.History.Modifiers.Select(m => m.Id is { } id ? SaveUtil.ModifierOrDeprecated(id).Title.GetFormattedText() : "Unknown modifier")));
        shared.Text = string.Join("  ·  ", common);
        shared.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var summaries = Pair();
        body.AddChild(summaries);
        Summary(a, b, Gold, summaries);
        Summary(b, a, Blue, summaries);
        body.AddChild(Text("Routes", 29, Gold));
        for (var act = 0; act < Math.Max(a.History.MapPointHistory.Count, b.History.MapPointHistory.Count); act++)
        {
            var title = act < a.History.Acts.Count ? SaveUtil.ActOrDeprecated(a.History.Acts[act]).Title.GetFormattedText() :
                SaveUtil.ActOrDeprecated(b.History.Acts[act]).Title.GetFormattedText();
            body.AddChild(Text($"Act {act + 1}  ·  {title}", 22, Muted));
            var routes = Pair();
            body.AddChild(routes);
            var slots = Math.Max(act < a.History.MapPointHistory.Count ? a.History.MapPointHistory[act].Count : 0,
                act < b.History.MapPointHistory.Count ? b.History.MapPointHistory[act].Count : 0);
            Route(a, act, 0, Gold, routes, slots);
            Route(b, act, 1, Blue, routes, slots);
        }
        var relics = Pair();
        body.AddChild(relics);
        Relics(a, 0, Gold, relics);
        Relics(b, 1, Blue, relics);
        var decks = Pair();
        body.AddChild(decks);
        Deck(a, 0, Gold, decks);
        Deck(b, 1, Blue, decks);
    }

    private static void Summary(SavedRun run, SavedRun other, Color color, HBoxContainer row)
    {
        var box = Column(5);
        box.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(box);
        box.AddChild(Text($"{Result(run.History)}  ·  Floor {Floors(run.History)}  ·  {TimeSpan.FromSeconds(run.History.RunTime):h\\:mm\\:ss}", 28, color));
        var details = new List<string>();
        if (run.History.Ascension != other.History.Ascension) details.Add("Ascension " + run.History.Ascension);
        if (run.History.GameMode != other.History.GameMode) details.Add(run.History.GameMode.ToString());
        if (RunComparisonData.Versions(run.Json) != RunComparisonData.Versions(other.Json)) details.Add("Seedline " + RunComparisonData.Versions(run.Json));
        if (run.History.KilledByEncounter != ModelId.none) details.Add(SaveUtil.EncounterOrDeprecated(run.History.KilledByEncounter).GetLossMessageFor(SaveUtil.CharacterOrDeprecated(run.History.Players[0].Character)).GetFormattedText());
        else if (run.History.KilledByEvent != ModelId.none) details.Add("Died in " + SaveUtil.EventOrDeprecated(run.History.KilledByEvent).Title.GetFormattedText());
        if (details.Count > 0)
        {
            var detail = Text(string.Join("  ·  ", details), 21, Muted);
            detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(detail);
        }
    }

    private void Route(SavedRun run, int act, int side, Color color, HBoxContainer row, int slots)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(0, 132) };
        panel.AddThemeStyleboxOverride("panel", Panel(Ink, new Color(color, .2f)));
        row.AddChild(panel);
        var canvas = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddChild(canvas);
        if (act >= run.History.MapPointHistory.Count)
        {
            canvas.AddChild(Text("Not reached", 23, Muted));
            return;
        }
        var points = run.History.MapPointHistory[act];
        var line = new Line2D { Width = 2, DefaultColor = new Color(color, .38f), Antialiased = true };
        canvas.AddChild(line);
        var offset = run.History.MapPointHistory.Take(act).Sum(p => p.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i].Rooms.Count == 0) continue;
            var node = NMapPointHistoryEntry.Create(run.History, points[i], offset + i + 1);
            node.Name = $"Map{side}_{act}_{i}";
            canvas.AddChild(node);
            node.SetPlayer(run.History.Players[0]);
            node.Scale = Vector2.One * .7f;
            node.MouseDefaultCursorShape = Control.CursorShape.Help;
            var coordinate = RunComparisonData.Coordinate(run.Json, act, i);
            var map = new MapNode(side, act, offset + i + 1, coordinate, node);
            maps.Add(map);
            node.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => HighlightMap(map)));
            node.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => ResetHighlights()));
            var floor = Text((offset + i + 1).ToString(), 16, Muted);
            floor.Name = "FloorLabel";
            floor.MouseFilter = Control.MouseFilterEnum.Ignore;
            node.AddChild(floor);
            floor.Position = new(20, 74);
        }
        void Arrange()
        {
            var route = maps.Where(m => m.Side == side && m.Act == act).ToArray();
            var gap = Math.Min(62, (canvas.Size.X - 60) / Math.Max(1, slots - 1));
            line.ClearPoints();
            for (var i = 0; i < route.Length; i++)
            {
                var y = 24 + ((route[i].Coordinate?.Item1 ?? 3) - 3) * 5;
                route[i].Node.Position = new(8 + i * gap, y);
                line.AddPoint(route[i].Node.Position + new Vector2(25, 29));
            }
        }
        canvas.Resized += Arrange;
        Callable.From(Arrange).CallDeferred();
    }

    private static Player Owner(SavedRun run) => Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(run.History.Players[0].Character), UnlockState.all, run.History.Players[0].Id);

    private void Relics(SavedRun run, int side, Color color, HBoxContainer row)
    {
        var column = Column(8);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(column);
        var saved = run.History.Players[0].Relics.ToArray();
        column.AddChild(Text($"Relics  ·  {saved.Length}", 28, color));
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 7);
        column.AddChild(flow);
        var owner = Owner(run);
        var models = saved.Select(RelicModel.FromSerializable).ToList();
        foreach (var model in models)
        {
            model.Owner = owner;
            var holder = NRelicBasicHolder.Create(model)!;
            var frame = new PanelContainer { CustomMinimumSize = new(64, 64) };
            frame.AddThemeStyleboxOverride("panel", Panel(Ink, new Color(color, .15f)));
            flow.AddChild(frame);
            frame.AddChild(holder);
            holder.Name = $"Relic{side}_{model.Id.Entry}";
            var item = new ItemNode(side, model.Id.ToString(), frame, [model.FloorAddedToDeck]);
            items.Add(item);
            holder.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ => HighlightItem(item)));
            holder.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ => ResetHighlights()));
            holder.Connect(NClickableControl.SignalName.Released, Callable.From<NClickableControl>(_ =>
                NGame.Instance!.GetInspectRelicScreen().Open(models, model)));
        }
    }

    private void Deck(SavedRun run, int side, Color color, HBoxContainer row)
    {
        var column = Column(10);
        column.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(column);
        var saved = run.History.Players[0].Deck.ToArray();
        column.AddChild(Text($"Deck  ·  {saved.Length} cards", 28, color));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 8);
        column.AddChild(grid);
        var owner = Owner(run);
        var models = new List<CardModel>();
        foreach (var group in saved.GroupBy(c => c))
        {
            var model = CardModel.FromSerializable(group.Key);
            model.Owner = owner;
            models.Add(model);
            var floors = group.Where(c => c.FloorAddedToDeck.HasValue).Select(c => c.FloorAddedToDeck!.Value).Distinct().ToArray();
            var entry = NDeckHistoryEntry.Create(model, group.Count(), floors);
            entry.Name = $"Card{side}_{models.Count}_{model.Id.Entry}";
            var frame = new PanelContainer { CustomMinimumSize = new(440, 58), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            frame.AddThemeStyleboxOverride("panel", Panel(Ink, new Color(color, .15f)));
            grid.AddChild(frame);
            frame.AddChild(entry);
            var item = new ItemNode(side, model.Id.ToString(), frame, floors);
            items.Add(item);
            entry.Connect(NClickableControl.SignalName.Focused, Callable.From<NClickableControl>(_ =>
            {
                HighlightItem(item);
                NHoverTipSet.CreateAndShow(entry, new CardHoverTip(model), side == 0 ? HoverTipAlignment.Left : HoverTipAlignment.Right);
            }));
            entry.Connect(NClickableControl.SignalName.Unfocused, Callable.From<NClickableControl>(_ =>
            {
                NHoverTipSet.Remove(entry);
                ResetHighlights();
            }));
            entry.Connect(NDeckHistoryEntry.SignalName.Clicked, Callable.From<NDeckHistoryEntry>(_ =>
                NGame.Instance!.GetInspectCardScreen().Open(models, models.IndexOf(model))));
        }
    }

    private void HighlightMap(MapNode selected)
    {
        ResetHighlights();
        selected.Node.Highlight();
        foreach (var map in maps.Where(m => m.Side != selected.Side && m.Act == selected.Act &&
            selected.Coordinate != null && m.Coordinate == selected.Coordinate)) map.Node.Highlight();
        foreach (var item in items.Where(i => i.Side == selected.Side && i.Floors.Contains(selected.Floor))) Highlight(item);
    }

    private void HighlightItem(ItemNode selected)
    {
        ResetHighlights();
        foreach (var item in items.Where(i => i.Id == selected.Id))
        {
            Highlight(item);
            foreach (var map in maps.Where(m => m.Side == item.Side && item.Floors.Contains(m.Floor))) map.Node.Highlight();
        }
    }

    private static void Highlight(ItemNode item) => item.Frame.AddThemeStyleboxOverride("panel",
        Panel(new Color("283849"), item.Side == 0 ? Gold : Blue, 2));

    private void ResetHighlights()
    {
        foreach (var map in maps) map.Node.Unhighlight();
        foreach (var item in items) item.Frame.AddThemeStyleboxOverride("panel", Panel(Ink, new Color(item.Side == 0 ? Gold : Blue, .15f)));
    }

    private static string Result(RunHistory h) => h.Win ? "Victory" : h.WasAbandoned ? "Abandoned" : "Defeat";
    private static int Floors(RunHistory h) => h.MapPointHistory.Sum(a => a.Count);
    private static string Date(RunHistory h) => DateTimeOffset.FromUnixTimeSeconds(h.StartTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    private static VBoxContainer Column(int gap) { var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
    private static HBoxContainer Row(int gap) { var box = new HBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
    private static HBoxContainer Pair() => Row(32);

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

    private static void StyleButton(Godot.Button button)
    {
        button.AddThemeFontOverride("font", GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
        button.AddThemeFontSizeOverride("font_size", 25);
        button.AddThemeColorOverride("font_color", new Color("ede7d9"));
        button.AddThemeStyleboxOverride("normal", Panel(Ink, new Color("526170")));
        button.AddThemeStyleboxOverride("hover", Panel(new Color("29394a"), Gold, 2));
        button.AddThemeStyleboxOverride("pressed", Panel(new Color("344c5d"), Gold));
        button.AddThemeStyleboxOverride("focus", Panel(new Color(0, 0, 0, 0), Gold, 2));
    }

    internal static Godot.Button Button(string text, string name)
    {
        var button = new Godot.Button { Text = text, Name = name, CustomMinimumSize = new(190, 52), MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        StyleButton(button);
        return button;
    }

    [HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory._Ready))]
    private static class Entry
    {
        private static void Postfix(NRunHistory __instance)
        {
            var button = Button("Compare runs", "CompareSeedlineRuns");
            __instance.AddChild(button);
            button.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
            button.OffsetLeft = -330;
            button.OffsetRight = -70;
            button.OffsetTop = 30;
            button.OffsetBottom = 82;
            button.Pressed += () => Open(__instance, (RunHistory?)AccessTools.Field(typeof(NRunHistory), "_history").GetValue(__instance));
        }
    }
}
