using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private const string CompassRoute = "1797661074.run", NormalRoute = "1797661169.run";

    private static async Task CheckRouteColors(bool manual)
    {
        var history = SaveManager.Instance.LoadRunHistory("1797362837.run").SaveData!;
        await HistoryReplay.Start(new(history));
        var run = RunManager.Instance.DebugOnlyGetState()!;
        var map = NMapScreen.Instance!;
        var (_, ahead) = await OpenRouteSettings();
        ahead.ForceToggleTick();
        var scrolls = new HashSet<Type>();
        async Task ShowScroll()
        {
            map.Open(true);
            map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 6).AsSingle()));
            await Delay(3.5);
            var ink = Descendants(map).OfType<MapRouteInk>().Single(n => !n.IsQueuedForDeletion());
            bool OnScreen(MapRouteInk.Mark m) => map.GetViewportRect().HasPoint(m.Art.GetGlobalTransformWithCanvas() * (m.Art.Size / 2));
            Check(ink.IsVisibleInTree() && ink.Marks.Zip(ink.Marks.Skip(1))
                .Any(pair => pair.Second.Connect && OnScreen(pair.First) && OnScreen(pair.Second)),
                $"connected previous route in view on {run.Act.Id}");
            if (!manual) await Screenshot("route-" + run.Act.Id.Entry.ToLowerInvariant());
            scrolls.Add(run.Act.GetType());
        }
        await ShowScroll();
        map.Close(false);
        // Reuse the fixture's Act 1 route on the other scroll without editing the history file.
        var docks = ModelDb.Act<Underdocks>().ToMutable();
        docks.GenerateRooms(run);
        run.SetActDebug(docks);
        history.Acts[0] = docks.Id;
        for (var act = 0; act < run.Acts.Count; act++)
        {
            await RunManager.Instance.SetActInternal(act);
            await ShowScroll();
            if (act + 1 < run.Acts.Count) map.Close(false);
        }
        Check(scrolls.SetEquals([typeof(Overgrowth), typeof(Underdocks), typeof(Hive), typeof(Glory)]),
            "previous route shown on Overgrowth, Underdocks, Hive and Glory");
        if (manual) File.WriteAllText(Path.Combine(root, "inspection.ready"), "Act 3 previous route on the Glory scroll.");
    }

    private static async Task<(RunPicker Picker, NTickbox Ahead)> OpenRouteSettings()
    {
        var map = NMapScreen.Instance!;
        if (!map.IsOpen) map.Open(true);
        var legend = map.GetNode<Control>("%MapLegend");
        for (int i = 0; i < 90 && !legend.HasNode("RouteSettings/PartnerPicker"); i++)
            await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        if (!legend.HasNode("RouteSettings/PartnerPicker"))
            throw new InvalidOperationException($"No live partner settings appeared. Check the selected histories against {ModEntry.GameBuild} and the live run setup.");
        return (legend.GetNode<RunPicker>("RouteSettings/PartnerPicker"), legend.GetNode<NTickbox>("RouteSettings/PartnerRow/ShowAhead"));
    }

    private static NTickbox CompareToggle(RunPicker picker) => picker.GetNode<NTickbox>("../PartnerRow/Compare");

    private static async Task CheckPartnerModes(bool manual)
    {
        var source = new SavedRun(SaveManager.Instance.LoadRunHistory("1797362837.run").SaveData!);
        if (!manual) source.Records!["environments"]![0]!["seedline_version"] = ModEntry.Version;
        await HistoryReplay.Start(source);
        var (picker, ahead) = await OpenRouteSettings();
        var dreadLabel = RunFormat.ModeLabel(GameMode.Dread)!;
        var compare = CompareToggle(picker);
        var box = ahead.GetNode<Control>("%TickboxVisuals");
        var caption = ahead.GetNode<Label>("Caption");
        if (NMapScreen.Instance!.Get("_tween").AsGodotObject() is Tween entrance && entrance.IsRunning())
            await Tree.ToSignal(entrance, Tween.SignalName.Finished);
        var replay = picker.GetNode<Button>("../ReplayRooms");
        var replayRect = replay.GetGlobalRect();
        Vector2 CompareCaption() => compare.GetNode<Label>("Caption").GetGlobalRect().GetCenter();
        var togglePoint = CompareCaption();
        Click(togglePoint); await Delay(.2);
        Check(!compare.IsTicked && !picker.Visible && !ahead.Visible, "clicking Compare collapses both settings");
        if (!manual) await Screenshot("live-compare-off", 5); // Let the act banner fade.
        Check(replay.IsVisibleInTree() && replay.GetGlobalRect().IsEqualApprox(replayRect),
            "turning Compare off keeps room replay in place");
        Click(togglePoint); await Delay(.2);
        Check(compare.IsTicked && picker.Visible && ahead.Visible, "clicking Compare again expands both settings");
        Click(caption.GlobalPosition + new Vector2(15, caption.Size.Y / 2));
        Check(ahead.IsTicked && box.GetNode<Control>("Ticked").Visible, "clicking the caption checks Show ahead");
        if (!manual) await Screenshot("live-show-ahead");
        Check(picker.GetGlobalRect().End.Y <= NMapScreen.Instance.GetNode<Control>("%ShareButton").GlobalPosition.Y,
            "the expanded controls stay above Share");
        if (manual)
        {
            picker.EmitSignal(Button.SignalName.Pressed);
            await Delay(.2);
            Check(picker.GetViewportRect().Encloses(picker.Menu.GetGlobalRect()), "partner menu fits inside the inspection window");
            picker.Rows.GetChildren().Cast<Button>().First(row => ShowsLabel(row, dreadLabel))
                .EmitSignal(Button.SignalName.Pressed);
            picker.EmitSignal(Button.SignalName.Pressed);
            compare.ForceToggleTick();
            Check(!picker.Menu.Visible && !picker.Visible && !ahead.Visible, "unticking Compare collapses the open picker");
            compare.ForceToggleTick();
            await Delay(.2);
            Check(picker.Visible && ahead.Visible && ahead.IsTicked && ShowsLabel(picker, dreadLabel) &&
                compare.GetGlobalRect().End.X <= ahead.GetGlobalRect().Position.X &&
                ahead.GetGlobalRect().End.Y <= picker.GetGlobalRect().Position.Y,
                "selected Dread partner and full-route setting restored in two rows");
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Map legend with a Dread victory selected and Full route checked.");
            return;
        }
        Click(box.GetGlobalRect().GetCenter());
        Check(!ahead.IsTicked && box.GetNode<Control>("NotTicked").Visible, "clicking the box unchecks Show ahead");
        async Task Pad(JoyButton button)
        {
            foreach (var down in new[] { true, false })
            {
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
                await Delay(.12);
            }
        }
        Tree.Root.GrabFocus();
        await Pad(JoyButton.DpadRight);
        var lastItem = NMapScreen.Instance!.GetNode("MapLegend/LegendItems").GetChildren().OfType<NMapLegendItem>().Last();
        lastItem.GrabFocus();
        await Pad(JoyButton.DpadDown);
        Check(replay.HasFocus(), "D-pad Down reaches room replay first");
        await Pad(JoyButton.DpadDown);
        Check(compare.HasFocus(), "D-pad Down reaches Compare from room replay");
        await Pad(JoyButton.DpadRight);
        Check(ahead.HasFocus(), "D-pad Right reaches the full-route toggle");
        await Pad(JoyButton.DpadUp);
        Check(replay.HasFocus(), "Up from Full route returns to room replay");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadRight);
        await Pad(JoyButton.A);
        Check(ahead.HasFocus() && ahead.IsTicked, "controller confirm toggles Show full route once");
        await Pad(JoyButton.DpadDown);
        Check(picker.HasFocus(), "Down reaches the partner picker");
        await Pad(JoyButton.A);
        Check(picker.Menu.Visible, "controller Select opens the map partner list");
        await Pad(JoyButton.DpadDown);
        Check(picker.Menu.Visible && picker.Rows.GetChildren().Cast<Button>().Any(row => row.HasFocus()),
            "Down from the open picker focuses a candidate instead of the full-route setting");
        await Screenshot("live-partner-modes");
        Check(picker.GetViewportRect().Encloses(picker.Menu.GetGlobalRect()), "partner menu fits below the replay and comparison controls");
        var rows = picker.Rows.GetChildren().Cast<Button>().ToArray();
        Check(rows.Length == 2 && !ShowsLabel(rows[0], NoticeText.Comparison("Standard")) &&
            !ShowsLabel(rows[0], dreadLabel) && ShowsLabel(rows[1], dreadLabel),
            "only the Dread candidate shows a compact mode label");
        Check(ShowsLabel(picker, NoticeText.Comparison("Defeat")), "closed Standard partner shows defeat");
        var warning = NoticeText.Comparison("Seedline version mismatch ({0})", $"{ModEntry.Version}, 0.2.10");
        TextureRect? PartnerWarning() => picker.FindChild("PartnerWarning", true, false) as TextureRect;
        Check(ShowsLabel(rows[1], warning) && PartnerWarning() == null && !picker.AccessibilityName.Contains(warning),
            "the older Dread candidate has a version warning while the selected Standard replay does not");
        rows[1].GrabFocus();
        await Pad(JoyButton.A);
        await Screenshot("selected-partner");
        var badge = picker.FindChild("AscensionBadge", true, false) as Control;
        Check(!picker.Menu.Visible && badge != null && ShowsLabel(badge, "10") &&
            ShowsLabel(picker, dreadLabel) && ShowsLabel(picker, NoticeText.Comparison("Victory")),
            "closed Dread partner shows ascension, victory and compact mode");
        Check(picker.AccessibilityName.Contains(warning) && PartnerWarning() is { } icon &&
            icon.IsVisibleInTree() && icon.AccessibilityName == warning,
            "the closed picker flags the selected partner and names its warning");
        compare.GrabFocus();
        await Pad(JoyButton.A);
        Check(!compare.IsTicked && !picker.Visible && !ahead.Visible, "unticking Compare leaves only its checkbox");
        await Pad(JoyButton.DpadDown);
        Check(compare.HasFocus(), "Down stays on Compare when its second row is hidden");
        await Pad(JoyButton.DpadLeft);
        Check(lastItem.HasFocus(), "Left returns to the legend from collapsed Compare");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.A);
        Check(compare.IsTicked && picker.Visible && ahead.Visible && ahead.IsTicked && ShowsLabel(picker, dreadLabel),
            "reenabling Compare restores the Dread partner and route setting");
        var map = NMapScreen.Instance!;
        map.Size = new(1680, 1260);
        picker.EmitSignal(Button.SignalName.Pressed);
        map.Close(false);
        Check(!picker.Menu.Visible, "closing the map dismisses the partner list");
        map.Open(true);
        var date = picker.FindChild("SelectedDate", true, false) as Label ?? throw new Exception("missing selected date");
        date.Text = RunFormat.FormatDate(SaveManager.Instance.LoadRunHistory("1797361345.run").SaveData!, showYear: true);
        await Delay(.5);
        var summary = picker.FindChild("AscensionBadge", true, false)!.GetParent<Control>();
        var legend = map.GetNode<Control>("%MapLegend").GetGlobalRect();
        Check(date.GetGlobalRect().End.Y <= summary.GlobalPosition.Y &&
            date.GetGlobalRect().End.X <= picker.GetNode<Control>("SelectorDisclosure").GetGlobalRect().Position.X &&
            picker.GetGlobalRect().Encloses(summary.GetGlobalRect()) && legend.End.Y <= replay.GlobalPosition.Y &&
            replay.GetGlobalRect().End.Y <= compare.GlobalPosition.Y &&
            Mathf.IsEqualApprox(replay.GlobalPosition.X, picker.GlobalPosition.X) && Mathf.IsEqualApprox(replay.Size.X, picker.Size.X) &&
            Mathf.IsEqualApprox(compare.GlobalPosition.X, picker.GlobalPosition.X) &&
            Mathf.IsEqualApprox(picker.GlobalPosition.X, legend.Position.X + 32) &&
            Mathf.IsEqualApprox(picker.GetGlobalRect().End.X, legend.End.X - 32) &&
            map.GetGlobalRect().Encloses(picker.GetGlobalRect()),
            "year-bearing date and Dread victory fit on two lines below the 4:3 map legend");
        picker.Choose(0);
        Check(PartnerWarning() == null && !picker.AccessibilityName.Contains(warning),
            "switching back to the compatible partner clears the warning");
    }

    private static bool ShowsLabel(Control control, string text) =>
        Descendants(control).OfType<Label>().Any(label => label.IsVisibleInTree() && label.Text == text);

    private static async Task CheckReplayEntry(MegaCrit.Sts2.Core.Nodes.CommonUi.NConfirmButton button, Dictionary<string, string> originals)
    {
        var source = originals.Keys.Max()!;
        var name = Path.GetFileName(source);
        var history = SaveManager.Instance.LoadRunHistory(name).SaveData!;
        // Put the already-displayed source just outside the live lookup window.
        var vanilla = JsonNode.Parse(originals[source])!.AsObject();
        vanilla.Remove("seedline");
        vanilla.Remove("seedline_comparison");
        for (int i = 1; i <= LiveMapComparison.RecentHistoryLimit; i++)
        {
            var stamp = history.StartTime + i;
            vanilla["start_time"] = stamp;
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(source)!, $"{stamp}.run"), vanilla.ToJsonString());
        }
        var art = button.GetNode<TextureRect>("Image/RebootArt");
        var render = art.GetNode<SubViewport>("CardRender");
        var portrait = render.GetNode<Control>("Reboot/%Portrait").GetGlobalRect();
        var artPoint = art.GlobalPosition + portrait.GetCenter() / (Vector2)render.Size * art.Size;
        // The native portrait and the painted banner both use masks. A broken nested mask
        // leaves the title intact but renders a white rectangle instead of Reboot's cyan glyph.
        using (var pixels = Tree.Root.GetTexture().GetImage())
        {
            var center = (Vector2I)(artPoint * (Vector2)pixels.GetSize() / Tree.Root.GetVisibleRect().Size);
            var cyan = Enumerable.Range(-12, 25).SelectMany(dx => Enumerable.Range(-12, 25)
                .Select(dy => pixels.GetPixel(center.X + dx, center.Y + dy))).Count(c => c.R < .55f && c.G > .6f && c.B > .8f);
            Check(cyan > 8, "Reboot's cyan power glyph is visible in the final banner");
        }
        using (var audio = new ReplayAudioProbe(ModelDb.GetById<CharacterModel>(history.Players[0].Character)))
        {
            // A missing destination hides the default, but it could come back if the player restores it.
            var storage = ModStorage.For(ModEntry.Id);
            var preference = $"{UserDataPathProvider.GetProfileDir(1)}/replay-profile.json";
            var stale = new ReplayProfiles.Preference(SaveManager.Instance.Progress.UniqueId, 2, "MISSING");
            storage.WriteText(preference, System.Text.Json.JsonSerializer.Serialize(stale));
            Click(artPoint);
            await Delay(.4);
            Check(storage.Exists(preference) && !ReplayChooser().GetNode<LabeledTickbox>("RememberProfile").IsTicked,
                "a missing destination prompts without remembering by default");
            ReplayChooser().YesButton.ForceClick();
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (NMapScreen.Instance?.HasNode("LiveMapComparison") != true && deadline.Elapsed.TotalSeconds < 45)
                await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
            audio.CheckStarted();
            Check(!storage.Exists(preference), "an unchecked replay forgets even a temporarily unavailable default");
        }
        var run = RunManager.Instance.DebugOnlyGetState()!;
        Check(RunCheckpoints.Require(run).ExplicitSeed && run.Rng.StringSeed == history.Seed &&
            run.GameMode == history.GameMode && run.AscensionLevel == history.Ascension &&
            run.Players.Single().Character.Id == history.Players[0].Character && run.Acts.Select(a => a.Id).SequenceEqual(history.Acts) &&
            run.Modifiers.Select(m => m.Id).SequenceEqual(history.Modifiers.Select(m => m.Id)), "replay starts the selected seed and setup");
        Check(!history.IsCustomGame && run.IsCustomGame && NRun.Instance!.GlobalUi.TopBar.GetNode<Control>("%AchievementLock").IsVisibleInTree(),
            "Play again from a non-custom history displays the vanilla progression lock");
        var map = NMapScreen.Instance!;
        map.Open(true);
        Check(Descendants(map).OfType<MapRouteInk>().Any(), "partner route is active before first pause");
        var (picker, ahead) = await OpenRouteSettings();
        Check(picker.AccessibilityName.StartsWith(RunFormat.FormatDate(history), StringComparison.Ordinal) && ahead.Visible && !ahead.IsTicked,
            "selected history outside the recent ten remains the partner, with looking ahead still opt-in");
        picker.EmitSignal(Button.SignalName.Pressed);
        Check(picker.Rows.GetChildCount() == 1, "only the replay source is listed when no recent runs match");
        picker.Menu.Hide();
        var saves = SaveManager.Instance;
        var replayStart = saves.LoadRunSave().SaveData!.StartTime;
        await NGame.Instance!.ReturnToMainMenu();
        var stats = saves.Progress.GetOrCreateCharacterStats(history.Players[0].Character).GetStatsForMode(history.GameMode, true);
        stats.CurrentWinStreak = 3;
        var losses = stats.TotalLosses;
        NGame.Instance.MainMenu!.RefreshButtons();
        NGame.Instance.MainMenu.AbandonRun();
        Check(stats.CurrentWinStreak == 3 && stats.TotalLosses == losses, "abandoning the replay preserves the streak and loss count");
        var replay = HistoryLibrary.Current.LoadInspectable(HistoryFile.Personal($"{replayStart}.run"));
        var original = HistoryLibrary.Current.LoadInspectable(HistoryFile.Personal(name))!;
        Check(replay?.History.IsCustomGame == true && RunComparisonData.Problems(replay.Setup, original.Setup).Length == 0,
            "the saved custom replay compares with its non-custom source in run history");
        Check(originals.All(p => File.ReadAllText(p.Key) == p.Value), "replay leaves source histories unchanged");
    }

    private static async Task CheckHiddenEntry(bool unseeded)
    {
        var h = SaveManager.Instance.LoadRunHistory("1796503236.run").SaveData!;
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(h.Players[0].Character), UnlockState.all, 1);
        if (!unseeded) HistoryReplay.MarkSeeded(player);
        SaveManager.Instance.SetFtuesEnabled(false);
        var run = await NGame.Instance!.StartNewSingleplayerRun(player, unseeded, h.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], h.Seed, h.GameMode, false, h.Ascension);
        var before = HistoryReads();
        for (int i = 0; i < 2; i++)
        {
            var map = NMapScreen.Instance!;
            map.Open(true);
            for (int j = 0; j < LiveMapComparison.RecentHistoryLimit + 5; j++)
                await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
            Check(!map.HasNode("MapLegend/RouteSettings/PartnerRow"), "no partner panel under the map legend");
            var reads = HistoryReads() - before;
            Check(unseeded ? reads == 0 : reads == 1 && HistoryReads("1796503238.run") == 1,
                (unseeded ? "unseeded run skips discovery" : "only the tenth, legacy history loads, not the matching eleventh") +
                ", map opening " + (i + 1));
            map.Close(false);
        }
        if (unseeded) await CheckLiveReplay(run);
    }

    private static async Task CheckLiveReplay(RunState run)
    {
        var manager = RunManager.Instance;
        if (run.TotalFloor == 0) await manager.EnterMapCoord(run.Map.StartingMapPoint.coord);
        Check(!RunCheckpoints.Require(run).ExplicitSeed && FloorReplay.CanLeave(run),
            "ordinary run has a verified opening checkpoint without comparison");
        var ancient = (EventRoom)run.CurrentRoom!;
        ancient.MarkPreFinished();
        await SaveManager.Instance.SaveRun(ancient);
        Check(FloorReplay.CanLeave(run) && RunCheckpoints.CurrentEntry(run) == null,
            "a completed Ancient checkpoint also protects the original run");
        await manager.EnterAct(1, false);
        await manager.EnterMapCoord(run.Map.StartingMapPoint.coord);
        var map = NMapScreen.Instance!;
        map.Open(true);
        await Delay(3.5);
        var legend = map.GetNode<Control>("%MapLegend");
        var button = legend.GetNode<Button>("RouteSettings/ReplayRooms");
        Check(button.IsVisibleInTree() && button.GlobalPosition.Y >= legend.GetGlobalRect().End.Y &&
            !legend.HasNode("RouteSettings/PartnerRow"), "room replay appears below the legend without Compare");
        await Screenshot("live-replay-map");
        var point = new Vector2(310, 440);
        foreach (var down in new[] { true, false })
        {
            PointerViewport.PushInput(new InputEventMouseButton
            {
                Position = point,
                GlobalPosition = point,
                ButtonIndex = MouseButton.Right,
                Pressed = down
            }, true);
            if (down) Check(HarmonyLib.AccessTools.Field(typeof(NMapScreen), "_drawingInput").GetValue(map) != null &&
                NModalContainer.Instance!.OpenModal == null, "right-click on the live map still starts drawing");
        }
        await Delay(.3);
        Click(button.GetGlobalRect().GetCenter());
        await Delay(.6);
        Button Room(int number) => (Button)ReplayChooser().FindChild($"Floor{number}", true, false)!;
        Check(!Room(1).Disabled && !Room(2).Disabled, "opening and current visits span both acts");
        await Screenshot("live-replay-rooms");
        var row = Room(2).GetChild<HBoxContainer>(0);
        var floor = row.GetChild<HBoxContainer>(0);
        var stairs = floor.GetChild<TextureRect>(0);
        var number = floor.GetChild<Label>(1);
        var icon = row.GetChild<TextureRect>(1);
        var title = row.GetChild<Label>(2);
        Check(stairs.Texture.ResourcePath.Contains("top_bar_floor") && number.Text == "2" &&
            icon.Texture.ResourcePath == RoomSource.From(run.MapPointHistory[1][0], 0)!.Path &&
            stairs.GetGlobalRect().End.X <= number.GlobalPosition.X && number.GetGlobalRect().End.X <= icon.GlobalPosition.X &&
            icon.GetGlobalRect().End.X <= title.GlobalPosition.X &&
            title.Text == RoomSource.VisitName(run.MapPointHistory[1][0]) && Room(2).AccessibilityName.Contains(title.Text) &&
            title.Size.X >= title.GetThemeFont("font").GetStringSize(title.Text, fontSize: title.GetThemeFontSize("font_size")).X,
            "the floor icon, number, map node and room name appear in order");
        var positions = (floor.GlobalPosition, icon.GlobalPosition, title.GlobalPosition);
        Move(icon.GetGlobalRect().GetCenter());
        await Screenshot("live-replay-hover");
        Check(PointerViewport.GuiGetHoveredControl() == Room(2) &&
            positions == (floor.GlobalPosition, icon.GlobalPosition, title.GlobalPosition), "hovering the icon keeps the row in place");
        static Vector4 Padding(StyleBox style) =>
            new(style.ContentMarginLeft, style.ContentMarginTop, style.ContentMarginRight, style.ContentMarginBottom);
        foreach (var control in new[] { button, Room(2) })
        {
            var normal = Padding(control.GetThemeStylebox("normal"));
            Check(new[] { "hover", "pressed", "focus" }.All(state => Padding(control.GetThemeStylebox(state)) == normal),
                $"{control.Name} keeps its padding on hover, press and focus");
        }
        Click(icon.GetGlobalRect().GetCenter());
        await Delay(.55);
        Check(ReplayChooser().GetNode<Button>("Profile1").Disabled && ReplayChooser().HasNode("Disposable"),
            "the active Continue cannot be selected as the replay destination");
        Check(ReplayChooser().GetNode<PanelContainer>("ReplaySource0").AccessibilityName.Contains(NoticeText.Comparison("Current")) &&
            !ReplayChooser().HasNode("ReplayEntry"), "the current run has a static source and no unrecorded victory option");
        await Screenshot("live-replay-confirm");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.55);
        Check(map.IsOpen && manager.DebugOnlyGetState() == run && Room(1).IsVisibleInTree(),
            "Cancel returns to the active map's visit list");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.4);
        await Pad(JoyButton.DpadRight);
        legend.GetNode("LegendItems").GetChildren().OfType<NMapLegendItem>().Last().GrabFocus();
        await Pad(JoyButton.DpadDown);
        Check(button.HasFocus(), "Down from the legend reaches Replay from room");
        await Pad(JoyButton.A);
        await Delay(.4);
        Check(Room(2).HasFocus(), "the chooser focuses the latest available room");
        await Pad(JoyButton.DpadUp);
        Check(Room(1).HasFocus(), "controller navigation crosses act headings");
        await Pad(JoyButton.A);
        await Delay(.55);
        Check(ReplayChooser().GetNode<Button>("Disposable").HasFocus(), "confirmation focuses the selected destination");
        await Screenshot("live-replay-focus");
        await ConfirmFloorReplay(run.Players[0].Character, "live-replay-transition");
        var replay = manager.DebugOnlyGetState()!;
        Check(DisposableReplay.Active && replay.TotalFloor == 1 && replay.CurrentActIndex == 0 &&
            SaveManager.Instance.HasRunSave && LiveMapComparison.ActivePartner == null,
            "a live disposable replay enters the previous act without a synthetic comparison");
        NMapScreen.Instance!.Open(true);
        Check(!NMapScreen.Instance.HasNode("MapLegend/RouteSettings/ReplayRooms"), "disposable runs cannot start nested replays");
        await NGame.Instance!.ReturnToMainMenu();
    }

    private static void InstallLiveMapPrefix(RunState run, SavedRun source, int floors = 9)
    {
        for (var i = 0; i < floors; i++)
        {
            var entry = source.History.MapPointHistory[0][i];
            if (i >= (run.MapPointHistory.FirstOrDefault()?.Count ?? 0))
            {
                var (x, y) = RunComparisonData.RecordedCoordinate(source.Records, 0, i)!.Value;
                run.AddVisitedMapCoord(new(x, y));
                run.ActFloor = y + 1;
                run.AppendToMapPointHistory(entry.MapPointType, entry.Rooms[0].RoomType, entry.Rooms[0].ModelId);
            }
            // Include Neow's completed stats even when starting the game already created its entry.
            ((List<MapPointHistoryEntry>)run.MapPointHistory[0])[i] = entry;
        }

        var saved = source.Records!;
        var live = RunCheckpoints.Require(run).Comparison.Records;
        static JsonArray CopyRows(IEnumerable<JsonNode?> rows) => new(rows.Select(r => r?.DeepClone()).ToArray());
        foreach (var key in new[] { "offers", "event_menus", "combat_hp_loss" })
            live[key] = CopyRows(saved[key]!.AsArray().Where(r => (int)r!["at"]![0]! == 0 && (int)r["at"]![1]! < floors));
        live["potion_belts"] = CopyRows(saved["potion_belts"]!.AsArray().Where(r => (int)r![0]! <= floors));
        live["potion_drops"] = CopyRows(saved["potion_drops"]!.AsArray().Where(r => (int)r![0]![0]! == 0 && (int)r[0]![1]! < floors));
        foreach (var key in new[] { "floor_times", "floor_times_ms" })
            live[key] = CopyRows(saved[key]!.AsArray().Take(floors));
    }

    private static async Task CheckLiveShop(bool manual)
    {
        SaveManager.Instance.SetFtuesEnabled(false);
        var partner = HistoryLibrary.Current.LoadInspectable(HistoryFile.Personal(CompassRoute))!;
        await HistoryReplay.Start(partner);
        var manager = RunManager.Instance;
        var run = manager.DebugOnlyGetState()!;
        InstallLiveMapPrefix(run, partner, floors: 3);
        // Resolve the preceding ? as a shop so floor 5 has fresh stock at a different ordinal.
        run.ActFloor = 4;
        await manager.EnterMapCoordDebug(new(0, 3), RoomType.Shop, MapPointType.Unknown, showTransition: false);
        await manager.EnterMapCoord(new(0, 4));
        await manager.EnterMapCoord(new(1, 5));
        var map = NMapScreen.Instance!;
        map.Open(true);
        var mark = Descendants(map).OfType<MapRouteInk>().Single(n => !n.IsQueuedForDeletion()).Marks.Single(m => m.Index == 4);
        static string? ShopAddress(JsonObject records) => (string?)records["offers"]!.AsArray()
            .Single(o => (string?)o!["source"] == "MerchantInventory.Setup" && (int)o["at"]![1]! == 4 && (int)o["at"]![0]! == 0)!["address"];
        Check(ShopAddress(RunCheckpoints.Require(run).Comparison.Records) == """["shop",1]""" &&
            ShopAddress(partner.Records!) == """["shop",0]""" && !mark.Match, "shared floor-5 shop with different visit numbers stays blue");
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 4).AsSingle()));
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Hover the blue floor-5 shop below the current rest site.");
            return;
        }
        AttachCaptureViewport(map);
        await Delay(.8);
        Move(mark.Target.GetGlobalRect().GetCenter());
        await Delay(.6);
        var box = NGame.Instance!.HoverTipsContainer!.GetNode<RoomDetailsBox>("LiveMapRoomDetails");
        foreach (var side in new[] { 0, 1 })
        {
            var panel = box.GetNode<Control>($"RoomPanel{side}");
            var cards = Descendants(panel).OfType<NCard>().ToArray();
            Check(cards.Length >= 5 && cards.All(c => Mathf.IsEqualApprox(c.Scale.X * NCard.defaultSize.X, 100) &&
                panel.GetGlobalRect().Encloses(c.GetParent<Control>().GetGlobalRect())), $"100-unit shop cards fit inside panel {side}");
            var shelves = Descendants(panel).OfType<GridContainer>().Single(g => g.Name == "ShopShelves");
            float CenterX(Control item) => item.GetGlobalRect().GetCenter().X;
            var pair = shelves.GetChild<Control>(1).GetChildren().OfType<Control>().ToArray();
            var middle = (CenterX(pair[0]) + CenterX(pair[1])) / 2;
            foreach (var row in shelves.GetChild(4).GetChildren().OfType<Control>())
            {
                var centers = row.GetChildren().Select(slot => CenterX(slot.GetChild<Control>(0))).ToArray();
                Check(centers.Length == 3 && Math.Abs(centers[1] - middle) <= 1 &&
                    Math.Abs((centers[0] + centers[2]) / 2 - middle) <= 1, "shop accessories center under cards three and four");
            }
            Check(Math.Abs(CenterX(shelves.GetChild(2).GetChild<Control>(0)) - CenterX(shelves.GetChild(5).GetChild<Control>(0))) <= 1,
                "removal centers under card five");
        }
        await Screenshot("live-shared-shop");
    }

    private static async Task InspectLiveCards(int side, string name, (int?, int?) floors, bool optionsDiffer = false)
    {
        var tips = NGame.Instance!.HoverTipsContainer!;
        var room = tips.GetNode<Control>($"LiveMapRoomDetails/RoomPanel{side}");
        var grid = Descendants(room).OfType<GridContainer>().Single(g => g.HasMeta("offer_items") &&
            Descendants(g).OfType<NCard>().Any());
        await InspectLiveReward(grid.GetChild<Control>(1), name, floors, optionsDiffer: optionsDiffer);
    }

    private static async Task InspectLiveReward(Control owner, string name, (int?, int?)? floors, int detailLines = 2,
        bool optionsDiffer = false)
    {
        var tips = NGame.Instance!.HoverTipsContainer!;
        Move(owner.GetGlobalRect().GetCenter());
        await Screenshot(name);
        var set = Descendants(tips).OfType<NHoverTipSet>().Single(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
        CheckRewardFloors(set.GetNode("textHoverTipContainer").GetChild(0).GetNode<RichTextLabel>("%Description"),
            floors, detailLines, optionsDiffer);
    }

    private static async Task CheckLiveMap(Dictionary<string, string> originals, bool manual, string scenario)
    {
        var landmarks = scenario == "live-landmarks";
        var sample = SaveManager.Instance.LoadRunHistory(NormalRoute).SaveData!;
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(sample.Players[0].Character), UnlockState.all, 1);
        HistoryReplay.MarkSeeded(player);
        var run = await NGame.Instance!.StartNewSingleplayerRun(player, false, sample.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], sample.Seed, sample.GameMode, false, sample.Ascension);
        var source = new SavedRun(sample);
        InstallLiveMapPrefix(run, source);
        var shifted = !manual && scenario == "live-map";
        if (shifted)
        {
            // Live 8 matches partner 11. Partner 8 matches the current, unfinished live 9.
            var live = RunCheckpoints.Require(run).Comparison.Records;
            static JsonObject CardsAt(JsonObject records, int point) =>
                RunComparisonOffer.AtPoint(records, 0, point).Single(o => (string?)o["source"] == "CardReward.OnSelect");
            CardsAt(live, 7)["at"]![1] = 8;
            var later = CardsAt(source.Records!, 10).DeepClone();
            later["at"]![1] = 7;
            later["items"]![0]!["value"]!["current_upgrade_level"] = 1;
            live["offers"]!.AsArray().Add(later);
        }
        var map = NMapScreen.Instance!;
        map.SetMap(run.Map, run.Rng.Seed, true);
        if (landmarks)
        {
            await Delay(.3);
            var version = Descendants(Tree.Root).OfType<Label>().Single(l => l.Name == "SeedlineVersion" && l.IsVisibleInTree());
            var warning = version.GetParent().GetNode<Label>("ModdedWarning");
            Check(version.GetThemeFont("font") == warning.GetThemeFont("font"), "Seedline uses the native HUD font");
            if (!manual) await Screenshot("run-version");
            var seed = warning.GetParent().GetNode<Label>("DebugSeed");
            Check(version.Text == $"Seedline v{ModEntry.Version}" && version.GlobalPosition.Y > warning.GlobalPosition.Y &&
                Math.Abs((version.GlobalPosition.Y - warning.GlobalPosition.Y) - (warning.GlobalPosition.Y - seed.GlobalPosition.Y)) <= 1 &&
                Math.Abs(version.GetGlobalRect().End.X - warning.GetGlobalRect().End.X) <= 1,
                $"installed version {version.Text} appears below MODDED ({version.GetGlobalRect()} vs {warning.GetGlobalRect()} in {warning.GetParent().GetType().Name})");
        }
        var (picker, ahead) = await OpenRouteSettings();
        await Delay(.4);
        var compare = CompareToggle(picker);
        Check(!compare.IsTicked && !picker.Visible && !ahead.Visible, "comparison starts off for a manually entered seed");
        compare.ForceToggleTick();
        await Delay(.2);
        Check(picker.Visible && ahead.Visible && picker.Selected == 0, "enabling comparison selects the first eligible run");
        picker.EmitSignal(Button.SignalName.Pressed);
        var rows = picker.Rows.GetChildren().Cast<Button>().ToArray();
        Check(manual ? rows.Length >= 2 : rows.Length == 2, "only eligible fixture histories are listed");
        if (!manual)
        {
            await Screenshot("live-partner-menu");
            Check(picker.GetViewportRect().Encloses(picker.Menu.GetGlobalRect()), "shifted Partner menu stays on screen");
            Check(!picker.Scroll.GetVScrollBar().Visible && rows.All(row => picker.Menu.GetGlobalRect().Encloses(row.GetGlobalRect())),
                "both fixture histories fit inside the Partner popup with their version notes");
            var outside = map.GetGlobalRect().GetCenter();
            var scrollTarget = map.Get("_targetDragPos").AsVector2();
            Click(outside, MouseButton.WheelDown);
            Check(picker.Menu.Visible && map.Get("_targetDragPos").AsVector2() == scrollTarget,
                "scrolling on the popup backdrop does not scroll the map");
            Click(outside, MouseButton.Right); await Delay(.2);
            Check(!picker.Menu.Visible, "right-clicking outside dismisses the Partner popup");
            Click(picker.GetGlobalRect().GetCenter()); await Delay(.2);
            rows = picker.Rows.GetChildren().Cast<Button>().ToArray();
        }
        var boots = SaveManager.Instance.LoadRunHistory(CompassRoute).SaveData!;
        var stamp = DateTimeOffset.FromUnixTimeSeconds(boots.StartTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var item = rows.First(row => row.AccessibilityName.StartsWith(stamp, StringComparison.Ordinal) &&
            Descendants(row).OfType<Label>().Any(l => l.Text == boots.Ascension.ToString()));
        Check(item.FindChild("RunDate", true, false) != null && item.FindChild("Outcome", true, false) != null &&
            item.FindChild("AscensionBadge", true, false) != null, "Partner uses history date, Ascension and outcome columns");
        if (manual) item.EmitSignal(Button.SignalName.Pressed);
        else { Click(item.GetGlobalRect().GetCenter()); await Delay(.2); }
        Check(!picker.Menu.Visible && ahead.Visible, "choosing a Partner row closes the popup and enables look-ahead settings");
        if (!manual) await Screenshot("live-map-settings");
        var hiddenAhead = !ahead.IsTicked;
        if (landmarks) ahead.ForceToggleTick();
        await Delay(.6);
        if (landmarks)
        {
            var overlay = Descendants(map).OfType<MapRouteInk>().Single(n => !n.IsQueuedForDeletion());
            foreach (var mark in overlay.Marks.Where(m => m.Target is NAncientMapPoint or NBossMapPoint))
            {
                var node = (NMapPoint)mark.Target;
                map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", node.Point.coord.row).AsSingle()));
                await Delay(.8);
                if (!manual) await Screenshot(node is NAncientMapPoint ? "live-ancient" : "live-boss");
                GD.Print($"Landmark {node.Name} size={node.Size} art={mark.Art.Size} scale={node.Scale} radius={mark.Radius}");
            }
            Check(overlay.Marks.Any(m => m.Target is NBossMapPoint && m.Radius > 100) &&
                overlay.Marks.Any(m => m.Target is NAncientMapPoint && m.Radius > 85), "boss and Ancient have distinct enlarged discs");
            if (manual) File.WriteAllText(Path.Combine(root, "inspection.ready"), "Live map at the Act 1 boss.");
            return;
        }
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 6).AsSingle() - 80));
        if (!manual) AttachCaptureViewport(map);
        await Delay(.4);
        MapRouteInk Ink() => Descendants(map).OfType<MapRouteInk>().Single(n => !n.IsQueuedForDeletion());
        var ink = Ink();
        Check(map.GetNode("MapLegend/RouteSettings").IsAncestorOf(picker), "picker is attached to the fixed map legend");
        Check(hiddenAhead && ink.Marks.Count == 8 && ink.Marks.All(m => m.Index < 8), "no route or edge to current or future rows");
        Check(ink.Marks.Single(m => m.Index == 1).Match, "shared Shrinker Beetle fight with identical recorded choices is green");
        Check(!ink.Marks.Single(m => m.Index == 6).Match && !ink.Marks.Single(m => m.Index == 7).Match,
            "partner-only elite and shared node with different encounters stay blue");
        Check(ink.Marks.Single(m => m.Index == 6).Jump, "recorded Boots jump is dashed");
        var from = ink.Center(ink.Marks[5].Art);
        var to = ink.Center(ink.Marks[6].Art);
        using (var curve = MapRouteInk.JumpCurve(from, to))
        {
            var length = curve.GetBakedLength();
            var depart = (curve.SampleBaked(12) - from).Normalized();
            var arrive = (to - curve.SampleBaked(length - 12)).Normalized();
            Check(depart.X > .95f && arrive.Y < -.95f, "Boots jump leaves toward the elite horizontally and arrives vertically");
        }
        if (manual)
        {
            if (scenario == "live-grant") map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 1).AsSingle()));
            File.WriteAllText(Path.Combine(root, "inspection.ready"), scenario == "live-grant"
                ? "Green floor-2 fight with a matching Alchemize potion grant." : "Live map at the floor-7 split.");
            return;
        }
        await Screenshot("live-route-split");
        var tips = NGame.Instance.HoverTipsContainer!;
        RoomDetailsBox? LiveRoom() => tips.GetNodeOrNull<RoomDetailsBox>("LiveMapRoomDetails");
        async Task Inspect(int x, int row, int panels, string? shot = null)
        {
            Move(new(25, 75));
            await WaitForDraw($"previous room to close before ({x},{row})", () => LiveRoom() == null);
            var node = Descendants(map).OfType<NMapPoint>().Single(n => n.Point.coord == new MapCoord(x, row));
            var center = node.GetGlobalRect().GetCenter();
            Move(center);
            if (panels == 0)
            {
                // Give a stray delayed comparison tip time to appear when Compare is off.
                await Delay(.6);
            }
            else
            {
                await WaitForDraw($"room at ({x},{row})", () =>
                    LiveRoom() is { } room && room.GetChildCount() == panels && RoomReady(room));
                // The room must survive the next pointer check, including after a portrait resizes it.
                var pointerCheck = map.GetNode<LiveMapComparison>("LiveMapComparison").GetChildren()
                    .OfType<Godot.Timer>().Single(t => !t.OneShot);
                var checkedPointer = false;
                void Checked() => checkedPointer = true;
                pointerCheck.Timeout += Checked;
                try { await WaitForDraw($"pointer check at ({x},{row})", () => checkedPointer); }
                finally { pointerCheck.Timeout -= Checked; }
            }
            var box = LiveRoom();
            Check((box?.GetChildCount() ?? 0) == panels, $"map hover ({x},{row}) shows {panels} comparison panels at {center}; pointer {PointerViewport.GuiGetHoveredControl()?.Name}");
            var native = Descendants(tips).Any(n => n is MegaCrit.Sts2.Core.Nodes.HoverTips.NMapPointHistoryHoverTip);
            if (panels == 0) Check(native, "Compare off restores the native room history tip");
            else
            {
                Check(!native, "comparison room details replace the native tip");
                if (panels == 2) Check(Descendants(box!).OfType<Label>().Any(l => l.Text == NoticeText.Comparison("Current")), "current side uses the short heading");
                SaveScreenshot(shot ?? (panels == 1 ? "live-partner-only" : "live-shared"));
            }
        }
        await Inspect(3, 6, 1);
        Check(tips.HasNode("LiveMapRoomDetails/RoomPanel1"), "partner-only node shows the partner's room");
        if (shifted)
        {
            var rewards = tips.GetNode("LiveMapRoomDetails/RoomPanel1").FindChild("RoomRewards", true, false);
            await InspectLiveReward(rewards.GetChild<Control>(0), "live-relic", (null, 7));
            await InspectLiveReward(rewards.GetChild<Control>(1), "live-potion", (7, 7), 3);
            await InspectLiveCards(1, "live-ordinary", (7, 7));
            var records = RunCheckpoints.Require(run).Comparison.Records;
            records["complete"] = false;
            await Inspect(3, 6, 1, "live-incomplete-room");
            rewards = tips.GetNode("LiveMapRoomDetails/RoomPanel1").FindChild("RoomRewards", true, false);
            await InspectLiveReward(rewards.GetChild<Control>(0), "live-incomplete-relic", null);
            await InspectLiveReward(rewards.GetChild<Control>(1), "live-known-potion", (7, 7), 3);
            records["complete"] = true;
        }
        await Inspect(1, 6, 1, "live-current-only");
        Check(tips.HasNode("LiveMapRoomDetails/RoomPanel0"), "current-only node shows the current run's room");
        await Inspect(2, 7, 2);
        CheckRoomPanelGap(tips.GetNode<Control>("LiveMapRoomDetails/RoomPanel0"), tips.GetNode<Control>("LiveMapRoomDetails/RoomPanel1"));
        for (var side = 0; side < 2; side++)
        {
            var room = tips.GetNode<PanelContainer>($"LiveMapRoomDetails/RoomPanel{side}");
            var belt = Descendants(room).OfType<NPotionHolder>().Select(h => h.Potion?.Model.Id.Entry);
            Check(belt.SequenceEqual(["STRENGTH_POTION", side == 0 ? "ENERGY_POTION" : null]),
                $"floor 8 side {side} uses its own run's potion belt");
        }
        if (shifted) await InspectLiveCards(0, "live-hidden", (8, null));
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 3).AsSingle()));
        await Delay(.8);
        await Inspect(0, 3, 2, "live-tablet");
        var tablet = tips.GetNode<PanelContainer>("LiveMapRoomDetails/RoomPanel1");
        var slots = Descendants(tablet).OfType<NPotionHolder>().ToArray();
        Check(slots.Select(h => h.Potion?.Model.Id.Entry).SequenceEqual(["LIQUID_BRONZE", "ENERGY_POTION"]) &&
            slots[0].GetParent<NinePatchRect>().Texture != null && slots[0].GetParent() == slots[1].GetParent(),
            "the partner's two recorded potions share a textured belt on the Tablet of Truth");
        CheckRoomFrame(tablet, 1, .85f);
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 1).AsSingle()));
        await Delay(.8);
        await Inspect(2, 1, 2, "live-floor-two");
        for (var side = 0; side < 2; side++)
        {
            var room = tips.GetNode<PanelContainer>($"LiveMapRoomDetails/RoomPanel{side}");
            var vitals = Descendants(room).OfType<GridContainer>().Single(g => g.Name == "RoomVitals");
            string Cell(int column) => string.Concat(Descendants(vitals.GetChild(column)).OfType<Label>().Select(l => l.Text));
            Check(Cell(0) == "64/80" && Cell(1) == "99", $"floor 2 side {side} enters with Neow's final HP and gold");
            var belt = Descendants(vitals).OfType<NPotionHolder>().ToArray();
            var times = Descendants(vitals).OfType<Label>().Select(l => l.Text);
            string?[] expectedBelt = scenario == "live-grant" ? [null, null, "LIQUID_BRONZE", null] : [null, null];
            Check(belt.Select(h => h.Potion?.Model.Id.Entry).SequenceEqual(expectedBelt) && times.Contains("0:02.6") && times.Contains("0:00.7"),
                $"floor 2 side {side} shows the recorded potion belt and both split times");
            var offer = Descendants(room).OfType<GridContainer>().Single(g => g.HasMeta("offer_items"));
            Check(offer.Columns == 3 && Descendants(offer).OfType<NCard>().Select(c => c.Model!.Id.Entry)
                .SequenceEqual(["TREMBLE", "ARMAMENTS", "IRON_WAVE"]) && Descendants(room).OfType<NCard>().Count() == 3,
                $"floor 2 side {side} shows all three reward candidates once in one row");
        }
        var oldTip = tips.GetNode<RoomDetailsBox>("LiveMapRoomDetails");
        map.SetMap(run.Map, run.Rng.Seed, false);
        oldTip.GlobalPosition = Vector2.Zero;
        oldTip.EmitSignal(Control.SignalName.Resized);
        Check(oldTip.IsQueuedForDeletion() && oldTip.GlobalPosition == Vector2.Zero,
            "a pending layout of the replaced map tip does not place it again");
        Move(new(25, 75)); await Delay(.2);
        (picker, ahead) = await OpenRouteSettings();
        Check(picker.AccessibilityName.StartsWith(RunFormat.FormatDate(boots), StringComparison.Ordinal), "map retains the chosen partner");
        if (shifted)
        {
            var belts = RunCheckpoints.Require(run).Comparison.Records["potion_belts"]!.AsArray();
            belts.Remove(belts.Single(row => (int)row![0]! == 2 && (string)row[1]! == "entry"));
        }
        ahead.ForceToggleTick(); await Delay(.2);
        Check(Ink().Marks.Any(m => m.Index > 8), "look-ahead reveals remaining recorded route");
        Check(!Ink().Marks.Any(m => m.Index >= 8 && m.Match), "current and future discs stay blue");
        if (shifted)
        {
            Check(!Ink().Marks.Single(m => m.Index == 1).Match, "refresh drops the floor 2 match after its entry belt goes missing");
            map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 6).AsSingle() - 80));
            await Delay(.8);
            await Inspect(2, 7, 2, "live-revealed-room");
            await InspectLiveCards(0, "live-revealed", (8, 11), optionsDiffer: true);
            await InspectLiveCards(1, "live-unfinished", (null, 8));
            Move(new(25, 75)); await Delay(.2);
        }
        map.Close(false); map.Open(true); await Delay(.4);
        Check(Ink().Marks.Count > 8, "same selection and look-ahead after reopening");
        (picker, ahead) = await OpenRouteSettings();
        Check(ahead.IsTicked, "look-ahead retained on the map");
        CompareToggle(picker).ForceToggleTick(); await Delay(.2);
        Check(!picker.Visible && !ahead.Visible, "disabling comparison hides both dependent controls");
        await Delay(.2);
        Check(!Descendants(map).OfType<MapRouteInk>().Any(), "Off removes overlay");
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 6).AsSingle() - 80));
        await Delay(.8);
        await Inspect(1, 6, 0);
        CompareToggle(picker).ForceToggleTick();
        bool routeRebuilt = false;
        Ink().GetParent().ChildEnteredTree += node => routeRebuilt |= node is MapRouteInk;
        map.EmitSignal(Control.SignalName.Resized);
        map.GetNode<LiveMapComparison>("LiveMapComparison").QueueFree();
        await Delay(.2);
        Check(!routeRebuilt, "a deferred resize does not rebuild the route during comparison teardown");
        Check(originals.All(p => File.ReadAllText(p.Key) == p.Value), "inspection leaves histories unchanged");
    }
}
