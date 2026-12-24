using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Combat;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

[ModInitializer(nameof(Initialize))]
public static partial class Probe
{
    private static string root = "";
    private static readonly List<string> checks = [];
    private sealed record Completion(string scenario, int start, int end);
    private static readonly List<Completion> completed = [];
    private static void Complete(string scenario, int start = 0) => completed.Add(new(scenario, start, checks.Count));
    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    private static Viewport PointerViewport => captureViewport ?? (Viewport)Tree.Root;
    private static SubViewport? captureViewport;

    private static void AttachCaptureViewport(Control history)
    {
        // A standalone viewport uses the last pushed mouse event for position queries.
        // A Window (or SubViewportContainer) instead reads the Windows cursor.
        captureViewport = new SubViewport
        {
            Size = (Vector2I)Tree.Root.GetTexture().GetSize(),
            Size2DOverride = (Vector2I)Tree.Root.GetVisibleRect().Size,
            Size2DOverrideStretch = true,
            GuiEmbedSubwindows = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        var surface = new TextureRect { MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        history.GetParent().AddChild(surface);
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        surface.AddChild(captureViewport);
        surface.Texture = captureViewport.GetTexture();
        history.Reparent(captureViewport, false);
        NGame.Instance!.HoverTipsContainer!.Reparent(captureViewport, false);
        captureViewport.NotifyMouseEntered();
    }
    public static void Initialize()
    {
        root = System.Environment.GetEnvironmentVariable("COMPAT_ROOT")!;
        if (!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar))
            throw new Exception("Profile not isolated");
        if (ManualInspection)
        {
            // StS2 applies its saved window mode during startup, which would restore the minimized fixture.
            new Harmony("Seedline.Checks.ManualWindow").Patch(AccessTools.Method(typeof(NGame), nameof(NGame.ApplyDisplaySettings)),
                prefix: new HarmonyMethod(typeof(Probe), nameof(CanApplyDisplaySettings)));
        }
        _ = Run();
    }
    private static bool ManualInspection => System.Environment.GetEnvironmentVariable("COMPARISON_INSPECT") == "1";
    private static bool CanApplyDisplaySettings() => DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Minimized;
    private static async Task Delay(double seconds) => await Tree.ToSignal(Tree.CreateTimer(seconds, true, false, true), SceneTreeTimer.SignalName.Timeout);
    private static IEnumerable<Node> Descendants(Node n)
    {
        foreach (var child in n.GetChildren()) { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        checks.Add(label);
    }
    private static async Task WaitForDraw(string state, Func<bool> ready)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (clock.Elapsed.TotalSeconds > 4) throw new TimeoutException("Waiting for " + state);
        } while (!ready());
    }

    private static async Task WaitForHistory(NRunHistory history, NConfirmButton inspect, NConfirmButton replay)
    {
        static bool Sliding(NConfirmButton button) => button.Visible &&
            button.Get("_moveTween").AsGodotObject() is Tween slide && slide.IsRunning();
        var contents = history.GetNode<Control>("ScreenContents");
        await WaitForDraw("history fade and banner slides", () =>
            contents.IsVisibleInTree() && contents.Modulate.A == 1 && contents.Position.IsEqualApprox(Vector2.Zero) &&
            !Sliding(inspect) && !Sliding(replay));

        // A banner can slide under the desktop pointer. Move away after it stops.
        Move(new(20, 20));
        static bool AtRest(NConfirmButton button) => !button.Visible ||
            button.Scale.IsEqualApprox(Vector2.One) && button.GetNode<Control>("Outline").Modulate.A == 0;
        await WaitForDraw("resting history banners", () => AtRest(inspect) && AtRest(replay));
    }

    private static async Task Screenshot(string name, double delay = .6)
    {
        await Delay(delay);
        await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        SaveScreenshot(name);
    }
    private static void SaveScreenshot(string name)
    {
        using var image = Tree.Root.GetTexture().GetImage();
        Check(image.SavePng(Path.Combine(root, name + ".png")) == Error.Ok, name + " screenshot");
    }
    private static async Task Pad(JoyButton button)
    {
        foreach (var down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
            await Delay(.15);
        }
    }
    private static void Move(Vector2 point)
    {
        PointerViewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
    }
    private static void Click(Vector2 position, MouseButton button = MouseButton.Left)
    {
        Move(position);
        foreach (var pressed in new[] { true, false })
            PointerViewport.PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position, ButtonIndex = button, Pressed = pressed }, true);
    }

    private static readonly List<string> copiedSeeds = [];
    private static bool CaptureClipboard(string __0)
    {
        copiedSeeds.Add(__0);
        return false;
    }

    private static float BrightnessAt(Vector2 point)
    {
        using var image = PointerViewport.GetTexture().GetImage();
        var sample = (Vector2I)(point * (image.GetSize() / PointerViewport.GetVisibleRect().Size));
        var color = image.GetPixelv(sample);
        return (color.R + color.G + color.B) / 3;
    }

    private static async Task CheckDisclosureHover(Button toggle, string shot)
    {
        var bounds = toggle.GetGlobalRect();
        var corner = bounds.Position + new Vector2(10, 10);
        var rest = BrightnessAt(corner);
        Move(bounds.GetCenter());
        await Screenshot(shot, .2);
        Check(PointerViewport.GuiGetHoveredControl() == toggle && toggle.GetCursorShape() == Control.CursorShape.Arrow &&
            toggle.GetGlobalRect() == bounds && toggle.GetThemeStylebox("hover") is StyleBoxFlat { BgColor.A: < 1 } &&
            BrightnessAt(corner) - rest is > .04f and < .2f,
            $"{toggle.Name} gets a subtle hover highlight without changing its bounds or the game pointer");
    }

    private static async Task CheckSeedClick(Control label, string expected, string shot)
    {
        Vector2 ScreenPoint(float fromEnd, float y) => label.GetGlobalTransform() * new Vector2(label.Size.X - fromEnd, y);
        float Underline() => BrightnessAt(ScreenPoint(10, label.Size.Y - 3));
        var bounds = label.GetRect();
        var seedWidth = label.Size.X;
        if (label is RichTextLabel rich)
        {
            seedWidth = rich.GetThemeFont("normal_font").GetStringSize(expected,
                fontSize: rich.GetThemeFontSize("normal_font_size")).X;
            var timer = label.GetNode<Control>("%RunTimeLabel").GetGlobalRect();
            var start = ScreenPoint(rich.GetContentWidth(), 0).X;
            Check(timer.End.X + 8 <= start, $"history timer {timer} clears the complete seed line starting at {start}");
        }
        Move(ScreenPoint(seedWidth - 4, label.Size.Y / 2));
        await Screenshot(shot, .2);
        var hover = Underline();
        Check(PointerViewport.GuiGetHoveredControl() == label && label.GetCursorShape() == Control.CursorShape.Arrow &&
            label.GetRect() == bounds, $"hovering {shot} keeps its layout and the game pointer " +
            $"({PointerViewport.GuiGetHoveredControl()?.Name}, {label.GetCursorShape()}, {bounds} to {label.GetRect()})");
        // Exercise real pointer routing without replacing the user's clipboard.
        var patch = new Harmony("Seedline.Checks.SeedCopy");
        var clipboard = AccessTools.Method(typeof(DisplayServer), nameof(DisplayServer.ClipboardSet));
        patch.Patch(clipboard, prefix: new HarmonyMethod(typeof(Probe), nameof(CaptureClipboard)));
        try
        {
            foreach (var offset in new[] { seedWidth - 4, seedWidth / 2, 4 })
            {
                var point = ScreenPoint(offset, label.Size.Y / 2);
                copiedSeeds.Clear();
                Click(point);
                Check(copiedSeeds.SequenceEqual([expected]), $"clicking {label.GetPath()} at {point} copies only {expected} once");
            }
        }
        finally { patch.Unpatch(clipboard, HarmonyPatchType.Prefix, patch.Id); }
        Move(new(20, 20));
        await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Check(hover - Underline() > .15f, $"{shot} underlines the seed only while hovered");
    }

    private static async Task DismissRoom(string name)
    {
        var tips = NGame.Instance!.HoverTipsContainer!;
        Move(new(20, 20));
        // Room dismissal is delayed and can take extra frames on a busy renderer.
        var deadline = Stopwatch.StartNew();
        while (tips.HasNode("RoomDetails"))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(4)) throw new Exception("Previous room did not dismiss before " + name);
            await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
        }
    }
    // Monster portraits are captured asynchronously after the panel opens.
    private static bool RoomReady(Control room) =>
        !room.IsQueuedForDeletion() && room.IsVisibleInTree() && room.GetGlobalRect().HasArea() &&
        !Descendants(room).OfType<TextureRect>().Any(t => t.Name == "MonsterPortrait" && t.Texture == null);

    private static async Task Hover(Control control, string name)
    {
        await DismissRoom(name);
        var tips = NGame.Instance!.HoverTipsContainer!;
        var target = control.Name.ToString();
        if (target.StartsWith("MapHover") || target.StartsWith("SharedMap_"))
        {
            // A preview beside a pin stays visible until the next room replaces it.
            var pins = control.FindParent("SeedlineComparison").GetNodeOrNull<Control>("PinnedRooms");
            Control? Room() => pins == null ? tips.GetNodeOrNull<Control>("RoomDetails") : pins.GetNodeOrNull<Control>("RoomPreview");
            var previous = Room();
            Move(control.GetGlobalRect().GetCenter());
            var deadline = Stopwatch.StartNew();
            while (Room() is not { } room || room == previous || !RoomReady(room))
            {
                if (deadline.Elapsed > TimeSpan.FromSeconds(4)) throw new TimeoutException("Room did not finish rendering for " + name);
                await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
            }
            await Screenshot(name, 0);
        }
        else if (target.StartsWith("ActTitle"))
        {
            var screen = control.FindParent("SeedlineComparison");
            Move(control.GetGlobalRect().GetCenter());
            await WaitForDraw(name, () => screen.GetNodeOrNull<Control>("ActMapPreview") is { } preview &&
                preview.IsVisibleInTree() && preview.GetGlobalRect().HasArea());
            SaveScreenshot(name);
        }
        else
        {
            Move(control.GetGlobalRect().GetCenter());
            await Screenshot(name);
        }
        if (control is NClickableControl clickable) Check(clickable.Get("IsFocused").AsBool(), name + " receives pointer hover at " + control.GetGlobalRect());
    }
    private static void PlaceInspectionWindow(Window window)
    {
        var mode = window.Mode;
        if (mode == Window.ModeEnum.Minimized)
        {
            // Focus can arrive before restore. Recheck the actual mode after the signal.
            window.Connect(Window.SignalName.FocusEntered, Callable.From(() => PlaceInspectionWindow(window)),
                (uint)(GodotObject.ConnectFlags.OneShot | GodotObject.ConnectFlags.Deferred));
            return;
        }
        if (mode != Window.ModeEnum.Windowed) return;

        var work = DisplayServer.ScreenGetUsableRect(DisplayServer.GetPrimaryScreen());
        var frame = window.GetSizeWithDecorations() - window.Size;
        var available = work.Size - frame - new Vector2I(32, 32);
        var scale = Math.Min(1f, Math.Min((float)available.X / window.Size.X, (float)available.Y / window.Size.Y));
        if (scale < 1f) window.Size = (Vector2I)((Vector2)window.Size * scale);

        var clientOffset = window.Position - window.GetPositionWithDecorations();
        window.Position = work.Position + (work.Size - window.GetSizeWithDecorations()).Max(Vector2I.Zero) / 2 + clientOffset;
    }

    // Counts successful native history loads, not metadata reads or failed attempts.
    private static int HistoryReads(string? file = null)
    {
        using var stream = File.Open(Path.Combine(root, "game.log"), FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var marker = "Successfully loaded run history:" + (file == null ? "" : " " + file);
        return reader.ReadToEnd().Split(marker, StringSplitOptions.None).Length - 1;
    }

    private static async Task Run()
    {
        bool manual = ManualInspection;
        string[] cases = (System.Environment.GetEnvironmentVariable("COMPARISON_SCENARIO") ?? "").Split(',');
        // Keep the potion-effects history-entry path independent of the order of room hovers.
        string scenario = cases.Contains("potion-effects") ? "potion-effects" : cases[0];
        string? active = null;
        string? failure = null;
        string? actualLanguage = null;
        try
        {
            if (cases.Length > 1 && (manual || System.Environment.GetEnvironmentVariable("COMPARISON_KEEP_OPEN") == "1" ||
                cases.Distinct().Count() != cases.Length || !cases.All(IsRoomProbe)))
                throw new ArgumentException("Only distinct read-only room probes can share a renderer.");
            await NGame.Instance!.GameStartupComplete;
            if (manual)
            {
                PlaceInspectionWindow(Tree.Root);
                await OpenManualInspection(scenario);
                return;
            }
            actualLanguage = MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language;
            // The main menu fades in over two seconds of game time, not wall time.
            await Tree.ToSignal(Tree.CreateTimer(2.1), SceneTreeTimer.SignalName.Timeout);
            Check(DisplayServer.GetName() != "headless", "rendered game");
            var files = Directory.GetFiles(root, "*.run", SearchOption.AllDirectories);
            if (scenario == "cross-profile") { await CheckCrossProfile(false); Complete("cross-profile"); return; }
            if (scenario is "timing-standard" or "timing-entry")
            {
                await CheckComparisonTiming(files, scenario == "timing-entry");
                Complete(scenario);
                return;
            }
            if (scenario == "inventory-overflow")
            {
                await CheckInventoryOverflow();
                Complete("inventory-overflow");
                return;
            }
            if (scenario is "discovery-small" or "discovery-early" or "discovery-late" or "discovery-none" or
                "discovery-sparse" or "discovery-dense" or "discovery-interrupt" or "discovery-same-start" or
                "discovery-backup" or "discovery-legacy" or "discovery-picker-fallback")
            {
                await CheckDiscovery(scenario, files.Length);
                Complete(scenario);
                return;
            }
            var before = files.ToDictionary(f => f, File.ReadAllText);
            var fixtureCount = scenario is "large-profile" or "live-no-match" or "live-unseeded" ? 100 : scenario == "solo-only" ? 1 : scenario == "history-picker-modes" ? 5 : scenario is "boots-compass" or "back-layout" or "run-years" ? 3 : 2;
            Check(files.Length == fixtureCount, "loaded the real histories for this scenario");
            if (scenario == "portrait-retry")
            {
                await CheckPortraitRetry(RunComparisonScreen.LoadInspectable(HistoryFile.Personal(Path.GetFileName(files[0])))!);
                Complete("portrait-retry");
                return;
            }
            if (scenario == "content-notice") { await CheckContentNotice(); Complete("content-notice"); return; }
            if (scenario == "reset-prompts") { await CheckResetPrompts(false); Complete("reset-prompts"); return; }
            if (scenario == "vanilla-seed") { await CheckSeededOptOut(false, vanillaSeed: true); Complete("vanilla-seed"); return; }
            if (scenario == "seeded-opt-out") { await CheckSeededOptOut(false); Complete("seeded-opt-out"); return; }
            if (scenario == "blocked-replay") { await CheckBlockedReplay(false); Complete("blocked-replay"); return; }
            if (scenario == "replay-profiles") { await CheckReplayProfiles(false); Complete("replay-profiles"); return; }
            if (scenario == "extended-profiles") { await CheckExtendedProfiles(false); Complete("extended-profiles"); return; }
            if (scenario == "active-replay") { await CheckActiveReplay(false); Complete("active-replay"); return; }
            if (scenario is "run-end-victory" or "run-end-defeat" or "run-end-disabled" or "run-end-floor-one") { await CheckRunEnd(scenario, false); Complete(scenario); return; }
            if (scenario == "live-partner-resume") { await CheckPartnerResume(false); return; }
            if (scenario is "live-map" or "live-landmarks" or "live-grant") { await CheckLiveMap(before, false, scenario); Complete(scenario); return; }
            if (scenario == "live-map-act2") { await CheckActTwoMap(false); Complete("live-map-act2"); return; }
            if (scenario == "live-shop") { await CheckLiveShop(false); Complete("live-shop"); return; }
            if (scenario == "live-route-colors") { await CheckRouteColors(false); Complete("live-route-colors"); return; }
            if (scenario == "live-partner-modes") { await CheckPartnerModes(false); Complete("live-partner-modes"); return; }
            if (scenario is "live-no-match" or "live-unseeded") { await CheckHiddenEntry(scenario == "live-unseeded"); Complete(scenario); return; }
            var historyReads = scenario == "large-profile" ? HistoryReads() : 0;
            var opened = Stopwatch.GetTimestamp();
            var history = NGame.Instance.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
            var openTime = Stopwatch.GetElapsedTime(opened);
            var button = history.GetNode<NConfirmButton>("CompareSeedlineRuns");
            var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
            await WaitForHistory(history, button, replay);
            if (scenario == "large-profile")
            {
                Check(!button.IsVisibleInTree() && HistoryReads() == historyReads + 1, $"opening a 100-history profile on a vanilla run loads just that run ({openTime.TotalMilliseconds:F0} ms)");
                history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
                await WaitForHistory(history, button, replay);
                Check(HistoryReads() == historyReads + 2, "browsing to a Seedline history loads just the selected run");
            }
            Check(button.IsVisibleInTree() && button.GetGlobalRect().Intersects(Tree.Root.GetVisibleRect()), "history entry button visible");
            bool soloEntry = scenario is "solo-only" or "solo-unmatched";
            var language = actualLanguage;
            var chinese = language is "zhs" or "zht";
            string Local(string english, string simplified, string traditional) =>
                language switch { "zhs" => simplified, "zht" => traditional, _ => english };
            var inspectWord = button.GetNode<Label>("Inspect");
            var slash = button.GetNode<Label>("Slash");
            var compare = button.GetNode<Label>("Compare");
            Check(button.AccessibilityName == Local("Inspect / compare", "细看 / 对比", "細看 / 對比") &&
                $"{inspectWord.Text} {slash.Text} {compare.Text}" == button.AccessibilityName,
                "history entry names its action in the selected language");
            {
                var tipLayer = NGame.Instance.HoverTipsContainer!;
                var visibleTips = tipLayer.GetChildren().OfType<CanvasItem>().Where(t => t.Visible).ToList();
                foreach (var tip in visibleTips) tip.Hide();
                try { await Screenshot("history-entry", 0); }
                finally { foreach (var tip in visibleTips) if (GodotObject.IsInstanceValid(tip)) tip.Show(); }
            }
            var entryRect = button.GetGlobalRect();
            var viewport = history.GetViewportRect();
            var fixtureBuild = System.Environment.GetEnvironmentVariable("COMPARISON_FIXTURE_BUILD");
            if (fixtureBuild != ModEntry.GameBuild)
            {
                Check(!replay.Visible, "older histories remain inspectable without enabling cross-build replay");
            }
            else
            {
                var replayRect = replay.GetGlobalRect();
                // Pixel-snapped labels with different width parity can differ by half a pixel.
                var centerOffset = slash.GetGlobalRect().GetCenter().X - replay.GetNode<Label>("Caption").GetGlobalRect().GetCenter().X;
                Check(Math.Abs(centerOffset) <= .5f &&
                    slash.GetThemeFontSize("font_size") < inspectWord.GetThemeFontSize("font_size") &&
                    slash.GetThemeColor("font_color").S < .01f, $"subdued separator shares its centerline with the replay caption (offset {centerOffset})");
                Check(replay.IsVisibleInTree() && replay.AccessibilityName == Local("Play again", "复盘", "復盤") &&
                    replayRect.Position.Y - entryRect.End.Y is >= 0 and <= 12 &&
                    Mathf.IsEqualApprox(replayRect.Size.X, chinese ? 286 : 300) && Mathf.IsEqualApprox(entryRect.Size.X, 390) &&
                    replayRect.Size.X < entryRect.Size.X &&
                    Mathf.IsEqualApprox(entryRect.End.X, replayRect.End.X), $"replay is narrower and below Inspect / compare ({entryRect}, {replayRect})");
                var reboot = replay.GetNode<NCard>("Image/RebootArt/CardRender/Reboot");
                var cardTitle = reboot.GetNode<MegaCrit.Sts2.addons.mega_text.MegaLabel>("%TitleLabel");
                Check(replay.GetNode<Label>("Caption").GetGlobalRect().End.X <= replay.GetNode<TextureRect>("Image/RebootArt").GlobalPosition.X,
                    "Reboot sits to the right of the replay caption");
                Check(reboot.Model is MegaCrit.Sts2.Core.Models.Cards.Reboot && cardTitle.Text == reboot.Model.Title &&
                    cardTitle.IsVisibleInTree() && !reboot.GetNode<Control>("%DescriptionLabel").Visible &&
                    replay.GetNode<TextureRect>("Image").ClipChildren == CanvasItem.ClipChildrenMode.AndDraw,
                    $"native Reboot face and localized title '{cardTitle.Text}' inside the replay banner");
                var backRect = history.GetNode<NBackButton>("BackButton").GetGlobalRect();
                Check(Mathf.IsEqualApprox(entryRect.Size.Y, backRect.Size.Y) &&
                    entryRect.HasPoint(new(viewport.End.X - 1, entryRect.GetCenter().Y)), $"history entry meets the right edge (entry {entryRect}, Back {backRect}, viewport {viewport})");
                var banner = button.GetNode<TextureRect>("Image");
                var door = banner.GetNode<TextureRect>("door-maker");
                var fighters = banner.GetNode<TextureRect>("punch-off");
                var art = replay.GetNode<TextureRect>("Image/RebootArt");
                var render = art.GetNode<SubViewport>("CardRender");
                var cardLeft = art.GlobalPosition.X + reboot.GetNode<Control>("%TitleBanner").GetGlobalRect().Position.X * art.Size.X / render.Size.X;
                Check(cardLeft < fighters.GlobalPosition.X && cardLeft > viewport.End.X - 96, "Reboot remains at the right edge");
                Check(banner.ClipChildren == CanvasItem.ClipChildrenMode.AndDraw && door.IsVisibleInTree() && fighters.IsVisibleInTree() &&
                    !banner.GetNode<Control>("Icon").Visible, "both illustrations are masked to the painted banner without the tick");
                Check(door.Size.Y >= entryRect.Size.Y && fighters.Size.Y > entryRect.Size.Y / 2 &&
                    Math.Abs(viewport.End.X - fighters.GlobalPosition.X - fighters.Size.X * 160 / 190) <= 2 && inspectWord.VerticalAlignment == VerticalAlignment.Center &&
                    door.GetGlobalRect().End.X <= inspectWord.GlobalPosition.X && fighters.GetGlobalRect().GetCenter().X > compare.GetGlobalRect().End.X &&
                    fighters.GetGlobalRect().GetCenter().Y > compare.GetGlobalRect().GetCenter().Y, "portrait at the tip and fighters low on the right");
            }
            if (scenario == "replay-entry")
            {
                var older = files.Min()!;
                File.Move(older, older + ".hidden");
                try
                {
                    history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
                    Check(!replay.Visible && !button.Visible, "an unreadable history cannot replay the previously displayed run");
                }
                finally { File.Move(older + ".hidden", older); }
                history.GetNode<NRunHistoryArrowButton>("RightArrow").ForceClick();
                await Delay(.6);
                await CheckReplayEntry(replay, before);
                Complete("replay-entry");
                return;
            }
            {
                AttachCaptureViewport(history);
                await Delay(.2);
                if (scenario is "localized" or "solo-unmatched" or "potion-effects")
                {
                    string Seed(string file) => (string)JsonNode.Parse(before[file])!["seed"]!;
                    var label = history.GetNode<Control>("%SeedLabel");
                    if (scenario == "solo-unmatched")
                    {
                        history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
                        await Delay(.6);
                        await CheckSeedClick(label, Seed(files.Min()!), "previous-seed-hover");
                        history.GetNode<NRunHistoryArrowButton>("RightArrow").ForceClick();
                        await Delay(.6);
                    }
                    await CheckSeedClick(label, Seed(files.Max()!), "history-seed-hover");
                }
                var edge = new Vector2(viewport.End.X - 1, entryRect.GetCenter().Y);
                Move(edge);
                await Delay(.2);
                Check(button.GetNode<Control>("Outline").Modulate.A > .9f, "hovering at the screen edge lights the native outline");
                Click(edge);
            }
            var screen = history.GetNode<Control>("SeedlineComparison");
            await WaitForComparison(screen);
            if (scenario is "localized" or "solo-unmatched")
            {
                var seed = (string)JsonNode.Parse(before[files.Max()!])!["seed"]!;
                var label = screen.FindChild("ComparisonMetadata", true, false)!.GetChildren().OfType<Label>().Single(l => l.Text == seed);
                await CheckSeedClick(label, seed, "comparison-seed-hover");
            }
            Move(new(20, 20));
            var picks = Descendants(screen).OfType<RunPicker>().ToArray();
            if (scenario is "decisions" or "decisions-wing")
            {
                var swapButton = Descendants(screen).OfType<Button>().Single(c => c.Name == "SwapRuns");
                Check(swapButton.AccessibilityName == Local("Swap runs", "交换左右对局", "交換左右對局"),
                    "the swap icon has a localized accessible name");
            }
            if (scenario == "decisions")
            {
                bool IdentifiesBoth(Button[] buttons) => buttons.Length == 2 &&
                    buttons.Any(b => b.AccessibilityName.Contains(":38 ·") && b.AccessibilityName.Contains("0:03:30.6")) &&
                    buttons.Any(b => b.AccessibilityName.Contains(":40 ·") && b.AccessibilityName.Contains("0:02:49.7"));
                Check(picks[0].Text == picks[1].Text && IdentifiesBoth(picks),
                    "same-minute runs have distinct accessible names in the selectors");
                var primary = picks.Single(p => p.Name == "LeftRun");
                primary.EmitSignal(Button.SignalName.Pressed);
                await WaitForComparison(screen);
                var choices = primary.Rows.GetChildren().Cast<Button>().ToArray();
                Check(IdentifiesBoth(choices),
                    "same-minute runs have distinct accessible names in the menu");
                primary.Menu.Hide();
            }
            if (scenario == "ancient-cards")
            {
                var primary = picks.Single(p => p.Name == "LeftRun");
                foreach (var (index, act, name) in new[] { (0, 1, "relax"), (1, 2, "maul") })
                {
                    primary.EmitSignal(Button.SignalName.Pressed);
                    await WaitForComparison(screen);
                    primary.Rows.GetChild<Button>(index).EmitSignal(Button.SignalName.Pressed);
                    await WaitForComparison(screen);
                    await Hover((Control)screen.FindChild($"MapHover0_{act}_0", true, false), name);
                    var panel = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails/RoomPanel0");
                    var cards = Descendants(panel).OfType<NCard>().ToArray();
                    Check(cards.Length == (name == "relax" ? 2 : 6) && cards.All(c => c.Model!.Id.Entry == name.ToUpperInvariant()),
                        $"{name} shows each recorded copy");
                    if (name == "relax") Check(RowSizes(cards) is [2], "both Relax cards share one row");
                    else CheckTransformRows(panel, 3, 3);
                    NHoverTipSet? previousTip = null;
                    foreach (var face in cards)
                    {
                        Move(face.GlobalPosition);
                        await Delay(.15);
                        var tip = Descendants(NGame.Instance.HoverTipsContainer!).OfType<NHoverTipSet>()
                            .Single(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
                        var text = tip.GetNode("textHoverTipContainer").GetChild(0);
                        var detail = name == "relax" ? NoticeText.Comparison("success") :
                            NoticeText.Comparison("Transformed from {0}", SaveUtil.CardOrDeprecated(new("CARD",
                                face == cards[^1] ? "DEFEND_IRONCLAD" : "STRIKE_IRONCLAD")).Title);
                        Check(tip != previousTip && text.GetNode<Label>("%Title").Text == face.Model!.Title &&
                            text.GetNode<RichTextLabel>("%Description").GetParsedText().EndsWith(detail),
                            $"{name} has an independent tip with the recorded outcome ({detail})");
                        previousTip = tip;
                    }
                    Move(new(20, 20));
                    await Delay(.3);
                }
                // A different source interrupts the row even when every result is Maul.
                var sample = new RunComparisonScreen.SavedRun(SaveManager.Instance.LoadRunHistory("1797358573.run").SaveData!);
                var changes = RunComparisonOffer.AtPoint(sample.Records, 2, 0).Where(o => (string?)o["kind"] == "transform").ToArray();
                changes[2]["source"] = "RELIC.ASTROLABE";
                var mixed = RunComparisonScreen.RoomPanel(sample, 0, 2, 0, 960);
                screen.AddChild(mixed);
                await Delay(.3);
                Check(RowSizes(Descendants(mixed).OfType<NCard>()) is [2, 1, 3], "only consecutive cards from the same source share rows");
                mixed.QueueFree();
                changes[2]["source"] = "RELIC.CLAWS";
                foreach (var count in new[] { 5, 4 })
                {
                    sample.Records!["offers"]!.AsArray().Remove(changes[count]);
                    sample.History.MapPointHistory[2][0].GetEntry(sample.History.Players[0].Id).CardsTransformed.RemoveAt(count);
                    var reduced = RunComparisonScreen.RoomPanel(sample, 0, 2, 0, 960);
                    screen.AddChild(reduced);
                    await Delay(.3);
                    CheckTransformRows(reduced, count == 4 ? [4] : [3, 2]);
                    reduced.QueueFree();
                }
                await Finish(history, "ancient-cards"); return;
            }
            if (scenario is "decisions" or "decisions-branch" or "decisions-long" or "decisions-bridge" or "decisions-wing" or "decisions-shop")
            {
                if (scenario == "decisions-wing") await CheckWing(screen, Local("Sacrifice", "献祭", "獻祭"));
                else if (scenario == "decisions-bridge") await CheckBridgeFilter(screen);
                else if (scenario == "decisions-shop") await CheckShopDecisions(screen);
                else await CheckDecisions(screen, picks, scenario);
                Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "decision comparison leaves both histories unchanged");
                await Finish(history, scenario); return;
            }
            if (scenario == "hp-trend")
            {
                await CheckHpTrend(screen, picks);
                Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "HP trends leave both histories unchanged");
                await Finish(history, "hp-trend"); return;
            }
            if (scenario == "back-layout")
            {
                var primary = picks.Single(p => p.Name == "LeftRun");
                var secondary = picks.Single(p => p.Name == "RightRun");
                var first = primary.Selected;
                var second = secondary.Selected;
                Check(second >= 0 && second != first, "starts with a compatible pair");
                void SelectWithController(Button control)
                {
                    control.GrabFocus();
                    foreach (var down in new[] { true, false })
                        PointerViewport.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
                }
                SelectWithController(secondary);
                await WaitForComparison(screen);
                Check(secondary.Menu.Visible, "remapped Select opens the focused history picker");
                SelectWithController(secondary.Rows.GetChild<Button>(0));
                await WaitForComparison(screen);
                Check(!secondary.Menu.Visible && secondary.Selected == -1, "remapped Select activates a history picker row");
                secondary.Choose(second); await WaitForComparison(screen);
                var back = screen.GetNode<NBackButton>("CloseComparison");
                var bounds = back.GetGlobalRect();
                var actTwoBounds = ((Control)screen.FindChild("RouteAct1", true, false)).GetGlobalRect();
                Check(bounds.GetCenter().Y >= actTwoBounds.Position.Y && bounds.GetCenter().Y <= actTwoBounds.End.Y,
                    "Back is level with the second act in the paired layout");
                var pixelScale = PointerViewport.GetTexture().GetSize() / PointerViewport.GetVisibleRect().Size;
                var arrow = new Rect2I((Vector2I)((bounds.GetCenter() - new Vector2(20, 16)) * pixelScale), (Vector2I)(new Vector2(40, 32) * pixelScale));
                byte[] ArrowPixels()
                {
                    using var image = PointerViewport.GetTexture().GetImage();
                    using var crop = image.GetRegion(arrow);
                    return crop.GetData();
                }
                var restingArrow = ArrowPixels();
                var primaryBounds = primary.GetGlobalRect();
                var secondaryBounds = secondary.GetGlobalRect();
                async Task CheckTransition(string label, Action change)
                {
                    var stable = true;
                    var selectorsStable = true;
                    change();
                    await WaitForComparison(screen, () =>
                    {
                        stable &= back.IsVisibleInTree() && back.GetGlobalRect().IsEqualApprox(bounds) &&
                            restingArrow.AsSpan().SequenceEqual(ArrowPixels());
                        selectorsStable &= primary.GetGlobalRect().IsEqualApprox(primaryBounds) &&
                            secondary.GetGlobalRect().IsEqualApprox(secondaryBounds);
                    });
                    Check(stable, $"{label}: Back stayed fixed on every rendered frame");
                    Check(selectorsStable, $"{label}: both run selectors stayed fixed on every rendered frame");
                }
                async Task Pick(RunPicker picker, int row, int expected)
                {
                    Click(picker.GetGlobalRect().GetCenter());
                    await WaitForComparison(screen);
                    var choice = picker.Rows.GetChild<Button>(row);
                    await CheckTransition(choice.AccessibilityName, () => Click(choice.GetGlobalRect().GetCenter()));
                    Check(!picker.Menu.Visible && picker.Selected == expected, "menu selection persisted");
                }
                await Pick(secondary, 2, 2);
                await Pick(primary, 1, second);
                Check(secondary.Selected == 2, "changing the left run keeps a compatible right-hand choice");
                await Pick(secondary, 0, -1);
                await Pick(secondary, 1, first);
                await CheckTransition("swap", () => Click(((Control)screen.FindChild("SwapRuns", true, false)).GetGlobalRect().GetCenter()));
                Check(primary.Selected == first && secondary.Selected == second, "swap exchanged the runs");
                await CheckTransition("floor", () => Click(((Control)screen.FindChild("SharedMap_0_0", true, false)).GetGlobalRect().GetCenter()));
                Check(screen.FindChild("InventoryFloor", true, false) != null, "floor selection reached the inventory");
                var trade = Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover0_1_13");
                await Hover(trade, "potion-trade");
                var tradeRoom = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel0");
                var tradeTypes = Descendants(tradeRoom).OfType<HBoxContainer>()
                    .Where(row => row.GetChildCount() > 1 && row.GetChild(0) is Label { Text: "✓" or "×" })
                    .Select(row => row.GetChild<Label>(-1).Text).ToArray();
                Check(tradeTypes.Length == 2 && tradeTypes.All(t => t == Local("Attack", "攻击", "攻擊")),
                    $"both potion trade options show the localized card type ({string.Join(", ", tradeTypes)})");
                await Finish(history, "back-layout"); return;
            }
            if (scenario == "act-map-legacy")
            {
                var title = (Control)screen.FindChild("ActTitle0", true, false);
                await Hover(title, "act-map-legacy");
                Check(title.GetCursorShape() == Control.CursorShape.Arrow, "the hover-only act map keeps the game pointer");
                var preview = screen.GetNode<Control>("ActMapPreview");
                Check(preview.IsVisibleInTree() && preview.Size.X == 2 * 308,
                    "legacy routes stay on separate sheets without a verified layout");
                await Finish(history, "act-map-legacy"); return;
            }
            if (scenario is "act-map" or "act-map-overlap" or "act-map-underdocks" or "act-map-extra-boss" or "act-map-modifiers" or "act-map-fur-coat" or "act-map-shared-coat")
            {
                int[] acts = scenario switch
                {
                    "act-map-extra-boss" => [2, 2],
                    "act-map-modifiers" => [0, 1],
                    "act-map" => [0, 2, 1, 1],
                    "act-map-fur-coat" => [2, 2],
                    "act-map-shared-coat" => [2],
                    "act-map-underdocks" => [0],
                    _ => [0, 1, 2]
                };
                for (var pass = 0; pass < acts.Length; pass++)
                {
                    var act = acts[pass];
                    var swapped = (scenario is "act-map-extra-boss" or "act-map" or "act-map-fur-coat") && pass == acts.Length - 1;
                    if (swapped)
                    {
                        Descendants(screen).OfType<Button>().Single(b => b.Name == "SwapRuns").EmitSignal(Button.SignalName.Pressed);
                        await WaitForComparison(screen);
                    }
                    var actName = act switch { 0 when scenario == "act-map-underdocks" => "underdocks", 0 => "overgrowth", 1 => "hive", _ => "glory" };
                    var title = (Control)screen.FindChild($"ActTitle{act}", true, false);
                    await Hover(title, $"act-map-{actName}{(swapped ? "-swapped" : "")}");
                    var map = screen.GetNode<Control>("ActMapPreview");
                    Check(map.IsVisibleInTree() && screen.GetGlobalRect().Encloses(map.GetGlobalRect()),
                        $"act {act + 1} map fits inside comparison");
                    Check(Mathf.IsEqualApprox(map.Scale.X, 1.25f), "full-size preview enlarged by 25%");
                    var split = scenario == "act-map" && act == 1;
                    float[] widths = !split ? [308] : swapped ? [92.4f, 308] : [308, 92.4f];
                    Check(Mathf.IsEqualApprox(map.Size.X, widths.Sum()), $"{actName} preview width matches its layouts");
                    using var rendered = PointerViewport.GetTexture().GetImage();
                    var pixels = rendered.GetSize() / PointerViewport.GetVisibleRect().Size;
                    var rect = map.GetGlobalRect();
                    // A fixed backdrop distinguishes clipped pixels from moving UI behind the preview.
                    var backdrop = new ColorRect { Color = Colors.Magenta, MouseFilter = Control.MouseFilterEnum.Ignore };
                    map.AddSibling(backdrop);
                    map.MoveToFront();
                    backdrop.GlobalPosition = rect.Position;
                    backdrop.Size = rect.Size;
                    await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var backed = PointerViewport.GetTexture().GetImage();
                    backdrop.QueueFree();
                    float startX = 0;
                    foreach (var width in widths)
                    {
                        var origin = map.GetGlobalTransform() * new Vector2(startX, 0);
                        var sheetSize = new Vector2(rect.Size.X * width / map.Size.X, rect.Size.Y);
                        startX += width;
                        foreach (var corner in new[] { Vector2.Zero, Vector2.Right, Vector2.Down, Vector2.One })
                        {
                            var xy = (Vector2I)((origin + corner * sheetSize + (Vector2.One - 2 * corner) * 2) * pixels);
                            Check(backed.GetPixelv(xy) == Colors.Magenta, "rounded map corner reveals the comparison underneath");
                        }
                    }
                    // Unobstructed edge midpoints in the fixture maps, measured up from the bottom.
                    const string gold = "dfbb72", blue = "82cbd8", green = "94ce90";
                    var betweenBosses = map.Size.Y - 45;
                    (int X, float AboveBottom, string Ink)[] samples = (scenario, act) switch
                    {
                        ("act-map-modifiers", _) => [(172, 23, green)], // Outer edge of the shared Ancient disc.
                        ("act-map-extra-boss", _) => [(111, 42, green), (154, betweenBosses, swapped ? blue : gold)],
                        ("act-map", 0) => [(132, 41, green)],
                        ("act-map", 1) => swapped ? [(46, 39, gold), (224, 42, blue)] : [(132, 42, gold), (354, 39, blue)],
                        ("act-map" or "act-map-fur-coat" or "act-map-shared-coat", 2) =>
                            [(219, 42, swapped ? blue : gold), (111, 42, swapped ? gold : blue), (154, betweenBosses, green)],
                        (_, 0) => [(197, 41, green), (241, 139, gold), (284, 139, blue)],
                        (_, 1) => [(89, 42, gold), (176, 42, blue), (67, 386, green)],
                        _ => [(132, 42, green), (284, 283, gold), (89, 249, blue)]
                    };
                    foreach (var (x, aboveBottom, ink) in samples)
                    {
                        var local = new Vector2(x, map.Size.Y - aboveBottom);
                        var pixel = (Vector2I)((map.GetGlobalTransform() * local) * pixels);
                        var actual = rendered.GetPixelv(pixel);
                        Check(actual.IsEqualApprox(new Color(ink)), $"{actName} route ink at {local} uses {ink}, got {actual.ToHtml(false)}");
                    }
                    bool HasMarker(int col, int row, string ink, bool border = false)
                    {
                        var center = new Vector2(24 + col * 260f / 6, map.Size.Y - 23 - (row + .1f) * 514 / 15);
                        // Upper-right stroke outside the disc, or the native border beside the dashed tail.
                        var offset = border ? new Vector2(7, -2) : new Vector2(10, -11);
                        var pixel = (Vector2I)((map.GetGlobalTransform() * (center + offset)) * pixels);
                        var difference = rendered.GetPixelv(pixel) - new Color(ink);
                        // Downsampling the narrow border blends a little ink into this pixel.
                        return border ? new Vector3(difference.R, difference.G, difference.B).Length() <= 4f / 255 :
                            difference.IsEqualApprox(new Color(0, 0, 0, 0));
                    }
                    const string red = "b02b1c";
                    if (scenario is "act-map-fur-coat" or "act-map-shared-coat")
                    {
                        var ink = scenario == "act-map-shared-coat" ? red : swapped ? gold : blue;
                        Check(new (int C, int R)[] { (3, 8), (1, 9), (0, 6), (4, 12), (1, 8), (5, 12), (4, 10), (2, 11) }
                            .All(p => HasMarker(p.C, p.R, ink)) && !HasMarker(3, 10, ink), $"all eight Fur Coat Xs use {ink}, not an ordinary fight");
                        var border = scenario == "act-map-shared-coat" ? "a48e74" : swapped ? "574b1e" : "233c4d";
                        Check(HasMarker(3, 8, border, border: true), $"the Fur Coat marker retains its two-tone artwork on the route disc ({border})");
                    }
                    if (scenario == "act-map-modifiers" && act == 1)
                        Check(HasMarker(3, 8, red), "the unvisited Spoils treasure has the red quest marker");
                    Move(new(20, 20));
                    await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Check(!map.IsVisibleInTree(), "leaving the act title hides its map");
                }
                await Finish(history, scenario); return;
            }
            if (scenario == "history-picker-modes")
            {
                var dread = Local("Dread", "恐惧", "恐懼");
                var standard = NoticeText.Comparison("Standard");
                Check(picks.Count(p => ShowsLabel(p, dread)) == 1 && picks.All(p => !ShowsLabel(p, standard)),
                    "only the closed Dread history selector shows a mode");
                var secondary = picks.Single(p => p.Name == "RightRun");
                secondary.EmitSignal(Button.SignalName.Pressed);
                await Delay(.5);
                var modeRows = secondary.Rows.GetChildren().Cast<Button>().ToArray();
                Check(modeRows.Length == 2 && modeRows[0].AccessibilityName == NoticeText.Comparison("Single run") &&
                    ShowsLabel(modeRows[1], dread) && modeRows[1].AccessibilityName.Contains(dread) &&
                    modeRows.All(p => !ShowsLabel(p, standard)), "the second selector offers only Single run and the compatible Dread run");
                await Screenshot("history-picker-modes");
                secondary.Menu.Hide();
                var primary = picks.Single(p => p.Name == "LeftRun");
                async Task ChooseRow(RunPicker picker, int row)
                {
                    picker.EmitSignal(Button.SignalName.Pressed);
                    await WaitForComparison(screen);
                    var choice = picker.Rows.GetChild<Button>(row);
                    Check(!choice.Disabled, "the requested run is selectable");
                    choice.EmitSignal(Button.SignalName.Pressed);
                    await WaitForComparison(screen);
                }
                await ChooseRow(primary, 2);
                Check(primary.Selected == 2 && secondary.Selected == 3 && ShowsLabel(screen, "ANOTHERPAIR") &&
                    screen.FindChild("CardSlots1", true, false) != null, "a different seed replaces the incompatible partner");
                await Screenshot("auto-paired");
                await ChooseRow(secondary, 0);
                Check(secondary.Selected == -1, "explicit single-run inspection stays single");
                await ChooseRow(primary, 0);
                Check(secondary.Selected == 1 && ShowsLabel(secondary, dread) && secondary.AccessibilityName.Contains(dread),
                    "changing the left run from single inspection restores the eligible Dread partner");
                await ChooseRow(primary, -1);
                Check(secondary.Selected == -1 && screen.FindChild("CardSlots1", true, false) == null &&
                    !ShowsLabel(secondary, dread), "no eligible partner clears the previous run and its mode");
                secondary.EmitSignal(Button.SignalName.Pressed);
                await Delay(.5);
                Check(secondary.Rows.GetChildCount() == 1 && secondary.Rows.GetChild<Button>(0).AccessibilityName == NoticeText.Comparison("Single run"),
                    "switching the primary to an unmatched seed leaves only Single run in the second selector");
                Complete("history-picker-modes");
                return;
            }
            if (scenario == "run-years")
            {
                var today = new DateTime(2026, 11, 30);
                Check(!RunComparisonScreen.NeedsYear(new(2025, 12, 31), today) &&
                    RunComparisonScreen.NeedsYear(new(2025, 12, 30), today) &&
                    !RunComparisonScreen.NeedsYear(new(2026, 1, 1), new(2026, 12, 31)),
                    "years require both a prior year and eleven full calendar months");
                var yearPicker = picks.Single(p => p.Name == "RightRun");
                yearPicker.EmitSignal(Button.SignalName.Pressed); await Delay(.5);
                CheckPickerRows(yearPicker, 1);
                Check(picks.All(p => p.Text.Length == 11), "an old dropdown row does not expand the recent selected pair");
                await Screenshot("mixed-year-selector");
                yearPicker.Rows.GetChild<Button>(-1).EmitSignal(Button.SignalName.Pressed);
                Check(picks.All(p => p.Text.Length == 16), "selecting the old row restores years on both closed selectors");
                await Finish(history, "run-years"); return;
            }
            if (scenario == "long-duration")
            {
                var durations = picks.Select(p => p.FindChild("Duration", true, false)!.GetChild<Label>(1).Text).ToArray();
                Check(durations.Contains("25:00:00.0") && durations.Contains("25:00:00"),
                    "25-hour runs retain total hours and their recorded precision");
                await Screenshot("long-duration");
                await Finish(history, "long-duration"); return;
            }
            if (scenario == "build-warning")
            {
                var labels = screen.FindChild("ComparisonMetadata", true, false)!.GetChildren().OfType<Label>().ToArray();
                var version = labels.Single(l => l.Text.StartsWith(Local("Seedline version mismatch", "不歪种神器版本不同", "不歪種神器版本不同"), StringComparison.Ordinal));
                var build = labels.Single(l => l.Text == Local("Game build unverified", "无法确认游戏版本一致", "無法確認遊戲版本一致"));
                Check(build.GetIndex() == version.GetIndex() + 1 && build.GetThemeColor("font_color") == version.GetThemeColor("font_color"),
                    "unverified game build appears beside the Seedline version in the same warning style");
                Check(picks.Single(p => p.Name == "RightRun").Selected == 1 && screen.FindChild("SharedMap_0_0", true, false) != null &&
                    !labels.Any(l => l.Text == "v0.114.0"), "incomplete provenance opens a comparison without claiming a shared build");
                await Screenshot("build-warning");
                await CheckDecisionNotices(screen, scenario);
                await Finish(history, "build-warning"); return;
            }
            if (scenario == "large-profile")
            {
                var afterOpen = HistoryReads();
                // Browsing loads two histories. Discovery skips the newer vanilla run.
                Check(afterOpen == historyReads + 3 && picks.Single(p => p.Name == "RightRun").Selected == 1,
                    $"discovery stops at the newest eligible partner without reading the 97 older files ({afterOpen - historyReads} native loads)");
                await CheckAppendedSelection(screen);
                screen.GetNode<NBackButton>("CloseComparison").ForceClick(); await Delay(.3);
                button.ForceClick(); await Delay(.3);
                Check(history.HasNode("SeedlineComparison") && HistoryReads() == afterOpen, "reopening comparison in the same visit reuses its catalog");
                await Finish(history, "large-profile"); return;
            }
            if (scenario == "localized")
            {
                Check(chinese, "Chinese selected in game settings");
                Check(Has("NoSL") && Has("SL 1"), "Chinese selectors preserve SL notation");
                var partner = picks.Single(p => p.Name == "RightRun");
                bool Has(string value) => Descendants(screen).OfType<Label>().Any(l => l.Text == value && l.IsVisibleInTree());
                Check(Has(Local("", "对比", "對比")) && Has(Local("", "遗物", "遺物")) &&
                    Has(Local("", "牌组", "牌組")) && Has(Local("", "胜利", "勝利")), "Chinese comparison and inventory headings");
                var relicLabel = Descendants(screen).OfType<Label>().First(l => l.Text == Local("", "遗物", "遺物"));
                var chineseFont = relicLabel.GetThemeFont("font");
                Check(chineseFont.HasChar(relicLabel.Text[0]), "comparison font contains Chinese glyphs");
                partner.EmitSignal(Button.SignalName.Pressed); await Delay(.3);
                CheckPickerRows(partner, 1);
                var single = partner.Rows.GetChild<Button>(0);
                Check(single.AccessibilityName == Local("", "单局查看", "單局查看"), "localized single-run entry");
                await Screenshot("chinese-selector");
                single.EmitSignal(Button.SignalName.Pressed); await WaitForComparison(screen);
                Check(partner.Selected == -1 && Has(Local("", "细看", "細看")), "Chinese single-run inspection");
                var combat = Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover0_1_1");
                Move(combat.GetGlobalRect().GetCenter()); await Delay(.5);
                Check(Descendants(Tree.Root).OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text.EndsWith(" 回合")), "Chinese combat turn count");
                var room = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.IsVisibleInTree() && c.Name == "RoomPanel0");
                void CheckCombatReloads(Control panel, string expected)
                {
                    var sl = Descendants(panel).OfType<Label>().Single(l => l.Text.StartsWith("SL "));
                    var turns = Descendants(Descendants(panel).Single(n => n.Name == "RoomHeader")).OfType<Label>().Single(l => l.Text.EndsWith(" 回合"));
                    Check(sl.Text == expected && sl.GetParent() == turns.GetParent() && sl.GetIndex() == turns.GetIndex() + 1,
                        "one combined SL count follows the turn count in the combat header");
                }
                CheckCombatReloads(room, "SL 1");
                var englishFont = GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres");
                var boots = Descendants(screen).Single(n => n.Name == "Relic0_WINGED_BOOTS");
                Check(boots.GetNode<Label>("RelicCounter").GetThemeFont("font") == englishFont,
                    "Winged Boots counter keeps bold digits in Chinese");
                var skips = Descendants(room).OfType<Label>().Where(l => l.Name == "SkippedReward").ToArray();
                Check(skips.Length > 0 && skips.All(l => l.Text == "×" && l.GetThemeFont("font") == englishFont),
                    "skipped cards use the English cross in Chinese");
                await Screenshot("chinese-room");
                var soloGrid = Descendants(screen).Single(c => c.Name == "InventoryBody").GetChildren().OfType<GridContainer>().Single();
                Check(!room.GetGlobalRect().Intersects(soloGrid.GetGlobalRect()) && !room.GetGlobalRect().Intersects(combat.GetGlobalRect()),
                    "the solo preview leaves the route trigger and centered inventory clear");
                CheckRoomFrame(room, 0, .75f);
                var nearEdge = new Vector2(room.GetGlobalRect().End.X - 8, room.GlobalPosition.Y + combat.Size.Y / 2);
                foreach (var fraction in new[] { .25f, .35f, .5f, .65f, .85f })
                {
                    Move(combat.GetGlobalRect().GetCenter().Lerp(nearEdge, fraction));
                    await Delay(.2);
                    Check(GodotObject.IsInstanceValid(room) && room.IsVisibleInTree(),
                        $"the solo preview stays open at {fraction} of the crossing over {PointerViewport.GuiGetHoveredControl()?.Name}");
                }
                Move(nearEdge);
                await Delay(.2);
                Check(GodotObject.IsInstanceValid(room) && room.IsVisibleInTree(), "the pointer can cross slowly into the solo preview");
                var saved = files.Select(f => JsonNode.Parse(before[f])!.AsObject())
                    .Single(r => (int?)r["seedline_comparison"]?["reloads"] == 1);
                saved["seedline_comparison"]!["reload_locations"]!.AsArray().Add(new JsonArray(19, "victory", 2));
                var run = new RunComparisonScreen.SavedRun(JsonSerializationUtility.FromJson<MegaCrit.Sts2.Core.Runs.RunHistory>(saved.ToJsonString()).SaveData!);
                var combined = RunComparisonScreen.RoomPanel(run, 0, 1, 1, 800);
                screen.AddChild(combined);
                CheckCombatReloads(combined, "SL 3");
                combined.QueueFree();

                async Task<Control> InspectEvent(string node, string shot)
                {
                    await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == node), shot);
                    return Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.IsVisibleInTree() && c.Name == "RoomPanel0");
                }
                var flower = await InspectEvent("MapHover0_1_3", "chinese-flower");
                var choices = Descendants(flower).OfType<Label>().Where(l => l.Text is "✓" or "×" or "•").ToArray();
                var taken = choices.Select(l => l.GetParent().GetChild<Label>(1).Text).ToArray();
                Check(choices.Length > 0 && choices.All(l => l.GetThemeFont("font") == englishFont &&
                    l.GetParent().GetChild<Label>(1).GetThemeFont("font") == chineseFont &&
                    englishFont != chineseFont), "event ticks use the English font beside Chinese option text");
                Check(choices.Length == 3 && choices.All(l => l.Text == "✓") && taken[0] == taken[1] && taken[1] != taken[2] &&
                    !Descendants(flower).Any(n => n.Name == "ChoiceDivider"), "flower shows only the three chosen steps in order without dividers");
                var grave = await InspectEvent("MapHover0_2_2", "chinese-grave");
                var soul = MegaCrit.Sts2.Core.Models.ModelDb.Relic<MegaCrit.Sts2.Core.Models.Relics.ForgottenSoul>().Title.GetFormattedText();
                Check(soul != "Forgotten Soul" && Descendants(grave).OfType<Label>().Any(l => l.Text.Contains(soul)) &&
                    !Descendants(grave).OfType<Label>().Any(l => l.Text.Contains("Forgotten Soul")), "grave renders the relic name in the display language");
                await Finish(history, "localized"); return;
            }
            if (scenario is "solo-only" or "solo-unmatched" or "solo-switch")
            {
                var primary = picks.Single(p => p.Name == "LeftRun");
                var partner = picks.Single(p => p.Name == "RightRun");
                var initialPartner = partner.Selected;
                if (scenario == "solo-switch")
                {
                    Check(primary.Selected == 0 && initialPartner == 1, "eligible histories start in comparison with the latest partner");
                    partner.EmitSignal(Button.SignalName.Pressed); await Delay(.2);
                    var single = partner.Rows.GetChild<Button>(0);
                    Check(single.AccessibilityName == "Single run", "single-run inspection is the first right selector option");
                    single.EmitSignal(Button.SignalName.Pressed); await WaitForComparison(screen);
                }
                Check(partner.Selected == -1 && partner.Text == NoticeText.Comparison("Single run") && primary.Selected == 0 &&
                    !Descendants(screen).OfType<Button>().Single(b => b.Name == "SwapRuns").Visible, "inspection keeps the current run and hides swap");
                if (soloEntry)
                {
                    Check(Descendants(screen).OfType<ComparisonCardRow>().Any() && screen.FindChild("CardSlots1", true, false) == null,
                        "direct inspection renders one deck");
                    if (scenario == "solo-unmatched")
                    {
                        var beforeMenu = HistoryReads();
                        Click(partner.GetGlobalRect().GetCenter());
                        await WaitForComparison(screen);
                        Check(partner.Menu.Visible && partner.Rows.GetChildCount() == 1 && HistoryReads() == beforeMenu,
                            "right picker reuses the seed mismatch without loading the other run");
                        partner.Menu.Hide();
                        Check(!primary.Disabled, "a different seed remains selectable on the left");
                        Click(primary.GetGlobalRect().GetCenter());
                        await WaitForComparison(screen);
                        primary.Rows.GetChild<Button>(1).EmitSignal(Button.SignalName.Pressed);
                        await WaitForComparison(screen);
                        Check(primary.Selected != 0 && partner.Selected == -1, "switch to the previously skipped seed");
                    }
                    await Finish(history, scenario); return;
                }
                void CheckSoloLayout(Control progress)
                {
                    var controls = Descendants(screen).OfType<Control>().ToArray();
                    var relics = controls.OfType<GridContainer>().Single(g => g.Name == "RelicSlots0");
                    var cards = controls.OfType<GridContainer>().Single(g => g.Name == "CardSlots0");
                    var titles = controls.OfType<Label>().ToArray();
                    var relicTitle = titles.Single(l => l.Text == "Relics").GetGlobalRect();
                    var deckTitle = titles.Single(l => l.Text == "Deck").GetGlobalRect();
                    Check(progress.GetGlobalRect().End.X < relics.GlobalPosition.X && relicTitle.End.X < relics.GlobalPosition.X &&
                        deckTitle.End.X < cards.GlobalPosition.X && Math.Abs(deckTitle.Position.Y - cards.GlobalPosition.Y) < 2 &&
                        Math.Abs(progress.GlobalPosition.Y - relics.GlobalPosition.Y) < 2, "the titles sit beside their inventories, starting on the first row");
                    Check(relics.Columns == 11 && cards.Columns == 3 && cards.GetThemeConstant("h_separation") == 24 &&
                        Math.Abs(relics.GlobalPosition.X - cards.GlobalPosition.X) < 2 &&
                        Math.Abs((deckTitle.Position.X + cards.GetGlobalRect().End.X) / 2 - screen.GetGlobalRect().GetCenter().X) < 12,
                        "the centered single-run layout aligns both grids and spaces the three card columns apart");
                }
                CheckSoloLayout(Descendants(screen).OfType<Label>().Single(l => l.Text == "Final"));
                Vector2 InventoryX()
                {
                    var grids = Descendants(screen).OfType<GridContainer>().ToArray();
                    return new(grids.Single(g => g.Name == "RelicSlots0").GlobalPosition.X,
                        grids.Single(g => g.Name == "CardSlots0").GlobalPosition.X);
                }
                var finalX = InventoryX();
                await Screenshot("single-run");
                var point = Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover0_0_6");
                var at = point.GetGlobalRect().GetCenter();
                Click(at); await WaitForComparison(screen);
                Check(Descendants(screen).OfType<Button>().Single(b => b.Name == "InventoryFloor").Text == "7" &&
                    Descendants(screen).OfType<ComparisonCardRow>().Any(), "a single node opens its recorded entry deck");
                CheckSoloLayout(Descendants(screen).OfType<Button>().Single(b => b.Name == "InventoryFloor"));
                Check(Descendants(Tree.Root).OfType<Control>().Count(c => c.Name.ToString().StartsWith("RoomPanel") && c.IsVisibleInTree()) == 1,
                    "hover shows only the inspected room");
                Check(InventoryX().IsEqualApprox(finalX), "floor 7 keeps the Final inventory positions");
                var floorInventory = SoloInventoryBounds(screen);
                Move(((Control)screen.FindChild("HpTrend", true, false)!).GetGlobalRect().GetCenter());
                await Delay(.3);
                Check(screen.FindChild("HpChart0", true, false) is Control { Visible: true } &&
                    SoloInventoryBounds(screen) == floorInventory, "HP hover keeps the recorded floor 7 relics and cards in place");
                foreach (var (index, floor) in new[] { (3, 21), (5, 23) })
                {
                    Move(new(20, 20)); await Delay(.2);
                    var node = Descendants(screen).OfType<Control>().Single(c => c.Name == $"MapHover0_1_{index}");
                    Click(node.GetGlobalRect().GetCenter()); await WaitForComparison(screen);
                    var heading = Descendants(screen).OfType<Button>().Single(b => b.Name == "InventoryFloor");
                    var x = InventoryX();
                    Check(heading.Text == floor.ToString() && x.IsEqualApprox(finalX),
                        $"floor {floor} keeps the Final relic and card grid x positions ({finalX} vs {x})");
                }
                var culture = System.Globalization.CultureInfo.CurrentCulture;
                try
                {
                    System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fi-FI");
                    partner.EmitSignal(Button.SignalName.Pressed);
                }
                finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
                await Delay(.2);
                CheckPickerRows(partner, 0);
                partner.Rows.GetChild<Button>(1).EmitSignal(Button.SignalName.Pressed); await WaitForComparison(screen);
                Check(partner.Selected == initialPartner && Descendants(screen).OfType<GridContainer>().Any(c => c.Name == "CardSlots1"),
                    "choosing a partner restores the two inventories");
                await Finish(history, "solo-switch"); return;
            }
            int leftIndex = scenario == "observations" ? 0 : 1;
            if (scenario is "double-boss" or "defeat-floor" or "room-spacing")
            {
                var order = files.Select(f => JsonNode.Parse(before[f])!.AsObject())
                    .OrderByDescending(h => (long)h["start_time"]!).ToArray();
                leftIndex = Array.FindIndex(order, h => (int)h["ascension"]! == 9);
            }
            int rightIndex = 1 - leftIndex;
            if (scenario == "boots-compass")
            {
                // Newest first: Cocoa A10, Compass A10, Compass A9.
                var fixturePicker = picks.Single(c => c.Name == "LeftRun");
                fixturePicker.EmitSignal(Button.SignalName.Pressed);
                while (fixturePicker.Rows.GetChildCount() < 3) await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
                fixturePicker.Menu.Hide();
                leftIndex = 2;
                rightIndex = 1;
            }
            picks.Single(c => c.Name == "LeftRun").Select(leftIndex);
            picks.Single(c => c.Name == "RightRun").Select(rightIndex);
            picks[0].Choose(leftIndex); await WaitForComparison(screen);
            if (IsRoomProbe(scenario))
            {
                var pair = files.Order(StringComparer.Ordinal).Select(f => JsonNode.Parse(before[f])!.AsObject()).ToArray();
                foreach (var member in cases)
                {
                    active = member;
                    int start = checks.Count;
                    var handler = await CheckRewardOrdinals(screen, member, pair);
                    await DismissRoom(member);
                    Check(before.All(p => File.ReadAllText(p.Key) == p.Value), $"{member} leaves both histories unchanged");
                    await Finish(history);
                    Complete(handler, start);
                    active = null;
                }
                return;
            }
            if (scenario is "potion-cards" or "potion-grants" or "dish-ordinals" or "potion-discard" or "compass-ordinals" or "reward-ordinals" or "permanent-ordinals" or "transform-ordinals" or "decisions-unclaimed")
            {
                int start = checks.Count;
                var handler = await CheckRewardOrdinals(screen, scenario, files.Order(StringComparer.Ordinal).Select(f => JsonNode.Parse(before[f])!.AsObject()).ToArray());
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
                }
                if (scenario is "potion-grants" or "transform-ordinals") await CheckDecisionNotices(screen, scenario);
                if (scenario == "decisions-unclaimed") await CheckUnclaimedCards(screen);
                await Finish(history);
                Complete(handler, start);
                return;
            }
            if (scenario is "reward-inspection" or "candy-gem")
            {
                var pair = files.Order(StringComparer.Ordinal).Select(f => JsonNode.Parse(before[f])!.AsObject()).ToArray();
                Control VisitNode(int side, int act, int index)
                {
                    var col = RunComparisonData.RouteColumns(pair[0], pair[1], act).Single(c => (side == 0 ? c.A : c.B) == index);
                    var name = col.Shared ? $"SharedMap_{act}_{col.Index}" : $"MapHover{side}_{act}_{index}";
                    return Descendants(screen).OfType<Control>().Single(c => c.Name == name);
                }
                var route = Descendants(screen).ToArray();
                async Task HoverRoomButtons(Node parent, string state)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        var control = (Button)parent.FindChild($"PinRoom{side}", true, false);
                        Move(control.GetGlobalRect().GetCenter());
                        await Delay(.9);
                        Check(PointerViewport.GuiGetHoveredControl() == control && control.TooltipText == "" &&
                            !string.IsNullOrWhiteSpace(control.AccessibilityName),
                            $"{state} on side {side} has an accessible name and no text tooltip on hover");
                        var hover = (StyleBoxFlat)control.GetThemeStylebox("hover");
                        Check(hover.BorderWidthLeft == 0 && hover.BorderWidthRight == 0 &&
                            hover.BorderWidthTop == 0 && hover.BorderWidthBottom == 0 &&
                            hover.BgColor.R == 1 && hover.BgColor.G == 1 && hover.BgColor.B == 1 &&
                            hover.BgColor.A is > 0 and < .2f, $"{state} on side {side} only brightens the panel");
                        await Screenshot($"{state}-hover-{side}");
                    }
                }
                IEnumerable<NHoverTipSet> CardTips() => Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
                    .Where(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
                static bool HasCardColor(Label label, bool acquired) =>
                    label.GetThemeColor("font_color").ToHtml(false) == (acquired ? "99df9e" : "ffffff");
                Label[] CardHeading(Node panel, string[] names)
                {
                    var title = panel.GetNode<Label>("%Title");
                    var labels = Descendants(title.GetParent()).OfType<Label>().Where(l => l.IsVisibleInTree()).ToArray();
                    const string separator = " / ";
                    Check(title.Text == string.Join(separator, names) && labels.Length == 2 * names.Length - 1 &&
                        labels.Where((_, i) => i % 2 == 0).Select(l => l.Text).SequenceEqual(names) &&
                        labels.Where((_, i) => i % 2 != 0).All(l => l.Text == separator &&
                            l.GetThemeFontSize("font_size") < labels[0].GetThemeFontSize("font_size") &&
                            l.GetThemeColor("font_color").ToHtml(false) == "aeb7c4"),
                        $"card names appear in order with small muted separators ({title.Text})");
                    return labels.Where((_, i) => i % 2 == 0).ToArray();
                }
                async Task CheckSharedTip(Control[] row, string description)
                {
                    var tip = CardTips().Single();
                    for (var i = 0; i < row.Length; i++)
                    {
                        var card = row[i].GetGlobalRect();
                        if (i > 0)
                        {
                            Move(new((row[i - 1].GetGlobalRect().End.X + card.Position.X) / 2, card.GetCenter().Y));
                            await Delay(.1);
                            Check(CardTips().SingleOrDefault() == tip, $"{description} keeps its tip in gap {i}");
                        }
                        Move(card.GetCenter());
                        await Delay(.1);
                        Check(CardTips().SingleOrDefault() == tip, $"{description} keeps its tip on card {i + 1}");
                    }
                }
                if (scenario == "candy-gem")
                {
                    async Task<GridContainer> OfferAt(int side, int act, int point, string name)
                    {
                        await Hover(VisitNode(side, act, point), name);
                        var panel = NGame.Instance!.HoverTipsContainer!.GetNode($"RoomDetails/RoomPanel{side}");
                        return Descendants(panel).OfType<GridContainer>().First(g => g.HasMeta("offer_items") &&
                            Descendants(g).OfType<NCard>().Any());
                    }
                    async Task<string> Inspect(GridContainer grid, int slot, string name, bool group = false, int? picked = null,
                        (int? Left, int? Right)? floors = null)
                    {
                        Move(grid.GetChild<Control>(slot).GetGlobalRect().GetCenter());
                        await Screenshot(name);
                        var tip = CardTips().Single();
                        var panel = tip.GetNode("textHoverTipContainer").GetChild(0);
                        var names = Descendants(grid).OfType<NCard>().Select(c => c.Model!.Title).ToArray();
                        var labels = CardHeading(panel, group ? names.Take(3).ToArray() : [names[slot]]);
                        Check(labels.Select((label, i) => HasCardColor(label, i == picked)).All(matches => matches),
                            $"{name} shows acquired cards in green and all other names in white");
                        var bodyText = Descendants(tip).OfType<RichTextLabel>()
                            .Single(l => l.IsVisibleInTree() && l.GetParsedText().Length > 0);
                        if (group || floors != null)
                        {
                            CheckRewardFloors(bodyText, floors);
                            Check(labels.All(l => l.GetLineCount() == 1) && bodyText.GetLineCount() == (floors == null ? 2 : 3) &&
                                !bodyText.GetGlobalRect().Intersects(grid.GetAncestorOfType<RoomDetailsBox>()!.GetGlobalRect()),
                                $"{name} keeps the title and each body row on one line outside the panels");
                        }
                        return bodyText.GetParsedText();
                    }
                    await Hover(VisitNode(0, 2, 0), "maul-pair");
                    foreach (var side in new[] { 0, 1 })
                        CheckTransformRows(NGame.Instance!.HoverTipsContainer!.GetNode<Control>($"RoomDetails/RoomPanel{side}"), 3, 3);
                    await Hover(VisitNode(0, 1, 0), "orobas-choices");
                    foreach (var side in new[] { 0, 1 })
                    {
                        var name = side == 0 ? "gem" : "no-gem";
                        var grid = await OfferAt(side, 1, 2, name + "-room");
                        int? picked = side == 0 ? null : 2;
                        (int?, int?) floors = side == 0 ? (20, null) : (null, 20);
                        var group = await Inspect(grid, 0, name + "-group", group: true, picked: picked, floors: floors);
                        var owner = CardTips().Single();
                        var third = await Inspect(grid, 2, name + "-third", group: true, picked: picked, floors: floors);
                        Check(group == third && CardTips().Single() == owner &&
                            group.Contains(Local(side == 0 ? "Group 2" : "Group 6", side == 0 ? "第2组" : "第6组", side == 0 ? "第2組" : "第6組")),
                            $"{name} keeps one group tip across the first three cards ({group})");
                        var baseCard = grid.GetChild<Control>(2).GetGlobalRect();
                        var candyCard = grid.GetChild<Control>(3).GetGlobalRect();
                        Move(new((baseCard.End.X + candyCard.Position.X) / 2, baseCard.GetCenter().Y));
                        await Delay(.1);
                        Check(CardTips().Count() == 1, "no empty gap between the shared group and the Candy draw");
                        var extra = await Inspect(grid, 3, name + "-candy", floors: floors);
                        var pool = Local("(all characters)", "（全角色池）", "（全角色池）");
                        var groupText = NoticeText.Comparison("Source: {0}", Local("Card Reward", "卡牌奖励", "卡牌獎勵"));
                        Check(group.Split('\n') is [var from, var sequence, _] && from == groupText &&
                            sequence.Contains(pool) == (side == 0) &&
                            extra.Split('\n') is [var candySource, var power, _] && power.Contains(pool) == (side == 0) &&
                            candySource == NoticeText.Comparison("Source: {0}", Local("Lasting Candy", "吃不完的糖", "吃不完的糖")),
                            $"the group and Candy draw keep separate sources and sequences ({group}, {extra})");
                        Check(CardTips().Single() != owner &&
                            extra.Contains(Local(side == 0 ? "Card 1" : "Card 3", side == 0 ? "第1张" : "第3张", side == 0 ? "第1張" : "第3張")),
                            $"{name} distinguishes the extra Power and its pool ({extra})");
                        var reopened = await Inspect(grid, 0, name + "-reopened", group: true, picked: picked, floors: floors);
                        Check(reopened == group, $"{name} restores the group tip after leaving the extra Power");
                    }
                    var boss = await OfferAt(0, 0, 16, "boss-room");
                    await Inspect(boss, 1, "boss-group", group: true, picked: 2, floors: (17, 17));
                    await Inspect(boss, 3, "boss-candy", floors: (17, 17));
                    var rare = await OfferAt(0, 1, 7, "one-rare-room");
                    await Inspect(rare, 1, "one-rare-group", group: true, picked: 1, floors: (25, null));
                    var change = await OfferAt(0, 0, 2, "transform-room");
                    await Inspect(change, 0, "transform-tip", picked: 0);
                    var eventCards = await OfferAt(1, 1, 13, "philosophers-room");
                    var first = await Inspect(eventCards, 0, "philosophers-first", picked: 0, floors: (null, 31));
                    var second = await Inspect(eventCards, 1, "philosophers-second", floors: (null, 31));
                    Check(first != second, "individually drawn event cards keep their own positions");
                    await Hover(VisitNode(0, 2, 2), "third-shop");
                    var shelf = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel0").FindChild("ShopShelves", true, false);
                    var stock = Descendants(shelf).OfType<NCard>().Take(5).ToArray();
                    Move(stock[0].GlobalPosition);
                    await Screenshot("third-shop-tip");
                    var shopTip = CardTips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
                    var headers = CardHeading(shopTip, stock.Select(c => c.Model!.Title).ToArray());
                    Check(headers.All(l => l.GetLineCount() == 1) && shopTip.GetNode<RichTextLabel>("%Description").GetParsedText() ==
                        NoticeText.Comparison("Source: {0}", NoticeText.Comparison("Shop {0}", 3)), "long names stay on one line at the third shop");
                    await CheckCofferDraws(screen);
                    await Finish(history, "candy-gem"); return;
                }
                async Task CheckPanelCard(string name, string expected)
                {
                    var panel = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel0");
                    var holder = Descendants(panel).OfType<PanelContainer>().First(c => c.HasMeta("outcome") && Descendants(c).OfType<NCard>().Any());
                    if (holder.GetMeta("outcome").AsString() == "trashed")
                    {
                        CheckRemovedCardPose(holder);
                        CheckTrashCorner(holder);
                    }
                    Move(holder.GetGlobalTransform() * (holder.Size / 2));
                    await Screenshot(name);
                    Check(Descendants(CardTips().Single()).OfType<RichTextLabel>()
                        .Any(l => l.GetParsedText().StartsWith(expected, StringComparison.Ordinal)), name + " shows card details");
                }
                await Hover(VisitNode(0, 0, 3), "shop-cards");
                var shopPanel = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel0");
                var shelves = shopPanel.FindChild("ShopShelves", true, false);
                var stockCards = Descendants(shelves).OfType<PanelContainer>()
                    .Where(c => c.HasMeta("outcome") && Descendants(c).OfType<NCard>().Any()).ToArray();
                Check(stockCards.Length == 7, "five character cards and two colorless cards on display");
                NHoverTipSet? previousRow = null;
                foreach (var (start, count) in new[] { (0, 5), (5, 2) })
                {
                    var row = stockCards.Skip(start).Take(count).ToArray();
                    Move(row[0].GetGlobalRect().GetCenter());
                    await Screenshot(start == 0 ? "shop-card-tip" : "shop-colorless-tip");
                    var sharedTip = CardTips().Single();
                    var tipPanel = sharedTip.GetNode("textHoverTipContainer").GetChild<Control>(0);
                    var names = CardHeading(tipPanel, row.Select(c => Descendants(c).OfType<NCard>().Single().Model!.Title).ToArray());
                    var source = tipPanel.GetNode<RichTextLabel>("%Description");
                    Check(previousRow != sharedTip && source.GetParent().GetChildren().OfType<Control>().Count(c => c.Visible) == 2 &&
                        source.GetParsedText() == NoticeText.Comparison("Source: {0}", NoticeText.Comparison("Shop {0}", 1)),
                        $"shop row starting at {start + 1} shows only names and the shop source");
                    previousRow = sharedTip;
                    Check(names.Select((label, i) => HasCardColor(label, start + i == 1)).All(matches => matches),
                        "only the bought card is green");
                    await CheckSharedTip(row, $"shop row starting at {start + 1}");
                }
                var shopRelic = ShopStock(shopPanel, 0, 0);
                Move(shopRelic.GetGlobalRect().GetCenter());
                await Delay(.2);
                var accessoryTip = CardTips().Single();
                Check(accessoryTip != previousRow && Descendants(accessoryTip).OfType<RichTextLabel>()
                    .Any(l => l.GetParsedText().Contains(NoticeText.Comparison("Shop pool"))),
                    "the colorless card tip gives way to the shop relic tip");
                CheckRelicHighlight(screen, null);
                await Hover(VisitNode(0, 0, 7), "upgrade-only");
                CheckMapHighlights(route, "Map0_0_7", "ffffff");
                CheckRoundedHighlight(route.OfType<ComparisonCardRow>().Single(c =>
                    c.Name.ToString().StartsWith("Card1_") && c.Name.ToString().EndsWith("_POMMEL_STRIKE")));
                await HoverRoomButtons(NGame.Instance!.HoverTipsContainer!, "pin");
                // Losing a Defend at Slippery Bridge matches the other event, never the starting deck.
                await Hover(VisitNode(0, 1, 4), "removal");
                CheckMapHighlights(route, "Map0_1_4", "dfb35c", ("Map1_1_4", "67c7d8"));
                await CheckPanelCard("removed-card-tip", NoticeText.Comparison("Removed from deck"));
                await Hover(VisitNode(0, 0, 15), "rest-reward");
                CheckMapHighlights(route, "Map0_0_15", "ffffff", ("Map1_0_14", "67c7d8"));
                await Hover(VisitNode(0, 1, 1), "reroll");
                var origin = VisitNode(0, 1, 1);
                var other = VisitNode(1, 1, 5);
                Control Pinned(int side) => screen.GetNode<Control>($"PinnedRooms/RoomPanel{side}");
                string PanelFloor(Control panel) => RoomFloorLabel(panel).Text;
                string PinnedFloor(int side) => PanelFloor(Pinned(side));
                Control Preview() => screen.GetNode<Control>("PinnedRooms/RoomPreview");
                var pin = Descendants(Tree.Root).OfType<Button>().Single(b => b.Name == "PinRoom0");
                Click(pin.GetGlobalRect().GetCenter());
                Move(new(20, 20)); await Delay(.4);
                Check(Pinned(0).IsVisibleInTree(), "visible pin keeps the room open after leaving");
                var reference = Pinned(0);
                CheckRoomFrame(reference, 0, .96f);
                var rewards = Descendants(reference).OfType<GridContainer>().Where(g => g.HasMeta("offer_items")).ToArray();
                var original = Descendants(rewards[0]).OfType<NCard>().ToArray();
                Check(original.Length == 3 && original.All(card => card.Modulate.A == 1 &&
                    Mathf.IsEqualApprox((rewards[0].GetGlobalTransform().AffineInverse() * card.GetGlobalTransform()).X.Length() * NCard.defaultSize.X, 90)) &&
                    !Descendants(rewards[0]).Any(c => c.Name == "SkippedReward"),
                    "the three rerolled cards shrink to 90 units without fading or skip crosses");
                var rewardScroll = rewards[0].GetAncestorOfType<ScrollContainer>()!;
                rewardScroll.ScrollVertical = (int)rewardScroll.GetVScrollBar().MaxValue;
                await Delay(.2);
                for (int i = 0; i < 2; i++)
                {
                    var rewardCard = rewards[i].GetChild<Control>(1);
                    Move(rewardCard.GetGlobalRect().GetCenter());
                    await Screenshot($"card-reward-{i}");
                    var expected = NoticeText.Comparison("Source: {0}", Local("Card Reward", "卡牌奖励", "卡牌獎勵")) + "\n"
                        + Local($"No Rares · Group {7 + i}", $"无稀有牌 第{7 + i}组", $"無稀有牌 第{7 + i}組");
                    var detail = CardTips().Single().GetNode("textHoverTipContainer").GetChild(0).GetNode<RichTextLabel>("%Description");
                    Check(rewardCard.TooltipText == "" && CardTips().Count() == 1 &&
                        detail.GetParsedText().StartsWith(expected + "\n", StringComparison.Ordinal),
                        $"native card reward tip shows group {7 + i} on floor 19");
                    CheckRewardFloors(detail, (19, i == 0 ? 19 : 23));
                    await CheckSharedTip(rewards[i].GetChildren().Cast<Control>().ToArray(), $"group {7 + i}");
                }
                Move(new(20, 20)); await Delay(.3);
                Check(!CardTips().Any(), "leaving the reward removes its native tip");
                await Hover(other, "compare-hover");
                Check(Pinned(0) == reference && PanelFloor(Preview()) == "23" && Preview().FindChild("PinRoom1", true, false) != null,
                    "hovering the other route previews floor 23 beside the pinned floor 19");
                CheckRoomPanelGap(reference, Preview());
                CheckRoomFrame(Preview(), 1, .96f);
                Click(VisitNode(0, 0, 7).GetGlobalRect().GetCenter()); await WaitForComparison(screen);
                Move(new(20, 20)); await Delay(.3);
                await Screenshot("compare-click");
                Check(Pinned(0) == reference && PanelFloor(Preview()) == "8" && Preview().FindChild("PinRoom1", true, false) != null,
                    "clicking a shared node keeps the other run available for inspection");
                var inventoryFloor = (Button)screen.FindChild("InventoryFloor", true, false);
                Check(inventoryFloor.Text == "8", "left click selects inventory alongside a pin");
                Move(other.GetGlobalRect().GetCenter()); await Delay(.4);
                Click(((Button)Preview().FindChild("PinRoom1", true, false)).GetGlobalRect().GetCenter());
                Move(new(20, 20)); await Delay(.4);
                Check(PinnedFloor(0) == "19" && PinnedFloor(1) == "23" && inventoryFloor.IsVisibleInTree(),
                    "separate rooms stay pinned across floors without changing inventory");
                CheckRoomPanelGap(Pinned(0), Pinned(1));
                await Screenshot("pinned");
                await CheckComparisonExport(screen, pair);
                await CheckRoomDrag(pinned: true);
                Move(VisitNode(0, 0, 1).GetGlobalRect().GetCenter()); await Delay(.3);
                Check(!NGame.Instance!.HoverTipsContainer!.HasNode("RoomDetails") && !screen.HasNode("PinnedRooms/RoomPreview") &&
                    PinnedFloor(0) == "19" && PinnedFloor(1) == "23", "two pins stay fixed on hover");
                Click(VisitNode(1, 1, 1).GetGlobalRect().GetCenter(), MouseButton.Right); await Delay(.3);
                Check(PinnedFloor(0) == "19" && PinnedFloor(1) == "19", "replacing the right pin preserves the left");
                Click(origin.GetGlobalRect().GetCenter(), MouseButton.Right); await Delay(.3);
                Check(!screen.HasNode("PinnedRooms/RoomPanel0") && PinnedFloor(1) == "19", "right click unpins one side");
                await Hover(origin, "compare-right-pin");
                Check(PanelFloor(Preview()) == "19" && Preview().FindChild("PinRoom0", true, false) != null,
                    "the left preview works with the right side pinned");
                CheckRoomPanelGap(Preview(), Pinned(1));
                CheckRoomFrame(Preview(), 0, .96f);
                await Hover(other, "compare-same-run");
                Check(PanelFloor(Preview()) == "23" && Preview().FindChild("PinRoom1", true, false) != null && PinnedFloor(1) == "19",
                    "another room from the pinned run can be inspected alongside it");
                screen.GetNode<NBackButton>("CloseComparison").ForceClick(); await Delay(.3);
                Check(!screen.HasNode("PinnedRooms") && inventoryFloor.IsVisibleInTree(), "Back dismisses pins before comparison");
                var sharedRoom = VisitNode(0, 0, 7);
                Click(sharedRoom.GetGlobalRect().GetCenter(), MouseButton.Right); await Delay(.3);
                Check(PinnedFloor(0) == "8" && PinnedFloor(1) == "8", "right-clicking a shared node pins both sides");
                await HoverRoomButtons(Pinned(0).GetParent(), "close");
                Click(((Button)Pinned(0).FindChild("PinRoom0", true, false)).GetGlobalRect().GetCenter());
                await Delay(.3);
                Check(!screen.HasNode("PinnedRooms/RoomPanel0") && PinnedFloor(1) == "8", "the panel button clears only its own pin");
                Click(VisitNode(0, 0, 1).GetGlobalRect().GetCenter(), MouseButton.Right); await Delay(.3);
                Check(PinnedFloor(0) == "2" && PinnedFloor(1) == "8", "a different shared node fills only the open side");
                Move(new(20, 20)); await Screenshot("shared-pins");
                screen.GetNode<NBackButton>("CloseComparison").ForceClick(); await Delay(.3);

                // Exercise the separate restock strip using an in-memory copy of the same shop.
                var copy = JsonSerializationUtility.FromJson<MegaCrit.Sts2.Core.Runs.RunHistory>(pair[0].ToJsonString()).SaveData!;
                var restocked = new RunComparisonScreen.SavedRun(copy);
                var restocks = restocked.Records!["offers"]!.AsArray();
                AddCourierCards(restocks);
                restocks[^1]!["actions"]!.AsArray().Add(new JsonObject
                { ["order"] = 200, ["items"] = new JsonArray(0), ["result"] = "bought", ["paid"] = 37 });
                var box = new RoomDetailsBox { Position = new(30, 30) };
                screen.AddChild(box);
                box.AddPanel(RunComparisonScreen.RoomPanel(restocked, 0, 0, 3, 960));
                await Delay(.4);
                var replacements = Descendants(box.FindChild("CourierStock", true, false)).OfType<NCard>().ToArray();
                Check(replacements.Length == 2, "two synthetic Courier draws appear on a separate strip");
                NHoverTipSet? lastRestock = null;
                for (var i = 0; i < replacements.Length; i++)
                {
                    Move(replacements[i].GlobalPosition);
                    await Screenshot($"courier-card-{i}");
                    var tip = CardTips().Single();
                    var display = tip.GetNode("textHoverTipContainer").GetChild(0);
                    var description = display.GetNode<RichTextLabel>("%Description").GetParsedText().Split('\n');
                    var courier = new MegaCrit.Sts2.Core.Localization.LocString("relics", "THE_COURIER.title").GetFormattedText();
                    var title = display.GetNode<Label>("%Title");
                    Check(lastRestock != tip && title.Text == replacements[i].Model!.Title &&
                        HasCardColor(title, i == 1) && description.Length == 3 &&
                        description[0] == NoticeText.Comparison("Source: {0}", courier) &&
                        description[1] == NoticeText.Comparison("Restock · Card {0}", i + 1),
                        $"Courier card {i + 1} has its own title color, source and position without purchase details");
                    lastRestock = tip;
                }
                box.QueueFree();
                async Task CheckGroup(Control node, int side, string name, int number, (int?, int?)? floors)
                {
                    await Hover(node, name + "-room");
                    var room = NGame.Instance!.HoverTipsContainer!.GetNode($"RoomDetails/RoomPanel{side}");
                    var group = Descendants(room).OfType<GridContainer>().Single(g => g.HasMeta("offer_items") &&
                        Descendants(g).OfType<NCard>().Any());
                    Move(group.GetChild<Control>(1).GetGlobalRect().GetCenter());
                    await Screenshot(name);
                    var panel = CardTips().Single().GetNode("textHoverTipContainer").GetChild(0);
                    var body = panel.GetNode<RichTextLabel>("%Description");
                    Check(body.Text.Split('\n')[1].Contains($"[color=#ffffff]{number}[/color]"), $"{name} keeps the group white");
                    CheckRewardFloors(body, floors);
                }
                await CheckGroup(VisitNode(0, 0, 6), 0, "ordinary-left", 2, (7, 5));
                await CheckGroup(VisitNode(1, 0, 4), 1, "ordinary-right", 2, (7, 5));
                await CheckGroup(VisitNode(1, 1, 9), 1, "same-floor-reroll", 10, (27, 27));
                await CheckGroup(VisitNode(1, 1, 13), 1, "earlier-reroll-1", 12, (29, 31));
                await DismissRoom("swap runs");
                Click(((Control)screen.FindChild("SwapRuns", true, false)).GetGlobalRect().GetCenter());
                await WaitForComparison(screen);
                await CheckGroup(VisitNode(0, 1, 13), 0, "earlier-reroll-0", 12, (31, 29));
                await DismissRoom("single run");
                picks.Single(p => p.Name == "RightRun").Choose(-1);
                await WaitForComparison(screen);
                await CheckGroup((Control)screen.FindChild("MapHover0_1_13", true, false), 0, "solo-group", 12, null);
                await Finish(history, "reward-inspection"); return;
            }
            if (scenario == "natural-drift")
            {
                var runs = files.Order(StringComparer.Ordinal).Select(f => JsonNode.Parse(before[f])!.AsObject()).ToArray();
                var records = runs.Select(r => r["seedline_comparison"]!.AsObject()).ToArray();
                Check(runs.All(r => (int)r["ascension"]! == 10 && (string?)r["seed"] == (string?)runs[0]["seed"]),
                    "both histories are A10 runs on the same seed");
                int Floor(int side, int act, int index) => runs[side]["map_point_history"]!.AsArray().Take(act).Sum(a => a!.AsArray().Count) + index + 1;
                async Task<Control> Visit(int side, int act, int index, string shot)
                {
                    var column = RunComparisonData.RouteColumns(runs[0], runs[1], act).Single(c => (side == 0 ? c.A : c.B) == index);
                    var name = column.Shared ? $"SharedMap_{act}_{column.Index}" : $"MapHover{side}_{act}_{index}";
                    await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == name), shot);
                    return Descendants(Tree.Root).OfType<Control>().Single(c => c.Name == $"RoomPanel{side}" && c.IsVisibleInTree());
                }
                await Screenshot("overview");
                var route = Descendants(screen).ToArray();
                async Task CheckPanelAccess(int point)
                {
                    var upperNode = route.OfType<Control>().Single(c => c.Name == $"MapHover0_0_{point}");
                    var lowerNode = route.OfType<Control>().Single(c => c.Name == $"MapHover1_0_{point}");
                    var box = Descendants(Tree.Root).OfType<RoomDetailsBox>().Single();
                    var bounds = box.GetGlobalRect();
                    Check(!bounds.HasPoint(lowerNode.GetGlobalRect().GetCenter()), "upper room leaves its paired lower node accessible");
                    var from = upperNode.GetGlobalRect().GetCenter();
                    var to = from.Clamp(bounds.Position + Vector2.One * 8, bounds.End - Vector2.One * 8);
                    for (int step = 1; step <= 8; step++)
                    {
                        Move(from.Lerp(to, step / 8f)); await Delay(.12);
                    }
                    Check(GodotObject.IsInstanceValid(box) && box.IsAncestorOf(PointerViewport.GuiGetHoveredControl()),
                        "a slow pointer crossing reaches the original upper panel without switching rooms");
                    Move(lowerNode.GetGlobalRect().GetCenter()); await Delay(.5);
                    Check(Descendants(Tree.Root).OfType<PanelContainer>().Any(c => c.IsVisibleInTree() && c.Name == "RoomPanel1"),
                        "moving directly to the lower node still opens its own room");
                }
                await Visit(0, 0, 3, "upper-shop");
                await CheckPanelAccess(3);
                var chestPanel = await Visit(0, 0, 13, "independent-unknown-chest");
                CheckMapHighlights(route, "Map0_0_13", "dfb35c", ("Map1_1_8", "67c7d8"));
                var chest = route.OfType<NMapPointHistoryEntry>().Single(n => n.Name == "Map0_0_13");
                CheckUnknownOutline(chest);
                var iconBounds = chest.GetNode<TextureRect>("%Icon").GetGlobalRect();
                Check(!chestPanel.GetGlobalRect().Intersects(iconBounds),
                    $"the upper chest panel {chestPanel.GetGlobalRect()} clears the enlarged icon {iconBounds}");
                await CheckPanelAccess(13);
                await Visit(0, 1, 0, "orobas");
                var reroll = records[0]["offers"]!.AsArray().First(o => (string?)o!["state"] == "rerolled")!;
                var at = reroll["at"]!;
                var reward = await Visit(0, (int)at[0]!, (int)at[1]!, "rerolled-reward");
                Check(Descendants(reward).OfType<Control>().Any(c => c.AccessibilityName == "Rerolled"),
                    "the Driftwood reward shows the reroll arrow");
                var oldOffer = Descendants(reward).OfType<GridContainer>().Single(g => g.HasMeta("offer_items") &&
                    g.GetChild(0).GetMeta("outcome").AsString() == "rerolled");
                var line = oldOffer.GetChildren(true).OfType<Line2D>().Single();
                var cards = oldOffer.GetChildren().Cast<PanelContainer>().ToArray();
                var y = cards[0].Position.Y + cards[0].Size.Y * .4f;
                Check(line.Width == 3 && line.Points.SequenceEqual(new Vector2[] { new(cards[0].Position.X, y), new(cards[^1].GetRect().End.X, y) }) &&
                    line.DefaultColor.R == line.DefaultColor.G && line.DefaultColor.G == line.DefaultColor.B && line.DefaultColor.A == .6f &&
                    cards.All(c => ((StyleBoxFlat)c.GetThemeStylebox("panel")).BorderColor.A == 0),
                    "one translucent gray line crosses the original cards without colored outlines");
                var reload = records[1]["reload_locations"]!.AsArray().Single()!;
                int floor = (int)reload[0]!;
                var acts = runs[1]["map_point_history"]!.AsArray();
                int act = Enumerable.Range(0, acts.Count).Single(i => floor >= Floor(1, i, 0) && floor < Floor(1, i + 1, 0));
                var room = await Visit(1, act, floor - Floor(1, act, 0), "checkpoint-reload");
                Check((int?)records[0]["reloads"] == 0 && (int?)records[1]["reloads"] == 1 &&
                    Descendants(room).OfType<Label>().Any(l => l.Text == "SL 1"), "one real Continue is labeled SL 1 at its saved checkpoint");
                var flower = await Visit(1, 1, 3, "flower-options");
                var tick = Descendants(flower).OfType<Label>().First(l => l.Text == "✓");
                Check(tick.GetThemeFont("font") == tick.GetParent().GetChild<Label>(1).GetThemeFont("font"),
                    "event ticks retain the English option font in English");
                // Both runs took War Paint, but one found it in the chest and the other after Soul Nexus.
                string[] HighlightedCards(int side)
                {
                    var deck = Descendants(screen).OfType<GridContainer>().Single(g => g.Name == $"CardSlots{side}");
                    return Descendants(deck).OfType<ComparisonCardRow>()
                        .Where(c => ((StyleBoxFlat)c.GetParent<PanelContainer>().GetThemeStylebox("panel")).BorderColor.A > 0)
                        .Select(c => $"{c.CardId.Entry}+{c.Upgrade}").Order(StringComparer.Ordinal).ToArray();
                }
                await Visit(0, 2, 11, "war-paint-chest");
                CheckMapHighlights(route, "Map0_2_11", "ffffff", ("Map0_2_7", "dfb35c"));
                CheckUnknownOutline(route.OfType<NMapPointHistoryEntry>().Single(n => n.Name == "Map0_2_11"));
                Check(HighlightedCards(0).SequenceEqual(["DEFEND_IRONCLAD+1", "PANIC_BUTTON+1"]) && HighlightedCards(1).Length == 0,
                    "floor 45 highlights only the two skills upgraded by the left run's War Paint");
                await Visit(1, 2, 12, "war-paint-elite");
                Check(HighlightedCards(0).Length == 0 && HighlightedCards(1).SequenceEqual(["DEFEND_IRONCLAD+1", "FLAME_BARRIER+1", "STONE_ARMOR+1"]),
                    "floor 46 clears the left upgrades and highlights the right run's two upgrades and acquired Stone Armor+");
                await Finish(history, "natural-drift"); return;
            }
            if (scenario == "wide-hp")
            {
                var node = WideHpRoom(screen);
                await Hover(node, "hp-beside-node");
                var box = Descendants(Tree.Root).OfType<RoomDetailsBox>().Single();
                var width = box.Size.X;
                var rightSpace = node.GetViewportRect().End.X - node.GetGlobalRect().End.X;
                Check(box.GlobalPosition.X >= node.GetGlobalRect().End.X - 1, "collapsed room opens to the right");
                var toggle = (Button)box.FindChild("HpHistoryToggle", true, false)!;
                await CheckDisclosureHover(toggle, "wide-hp-hover");
                var click = toggle.GetGlobalRect().GetCenter();
                Click(click); await Delay(.5);
                Check(GodotObject.IsInstanceValid(box), "the room stays open when expanding HP history");
                Check(width < rightSpace && box.Size.X > rightSpace && box.GetGlobalRect().HasPoint(click),
                    $"expanding a wide HP row keeps the same tooltip under the pointer ({width} to {box.Size.X} with {rightSpace} available)");
                CheckRouteOrigins(screen);
                await DismissRoom("legacy checkpoint");
                Click(node.GetGlobalRect().GetCenter()); await WaitForComparison(screen);
                Check(Descendants(screen).OfType<Label>().Count(l => l.Text == NoticeText.Comparison("Entry not recorded")) == 2 &&
                    !Descendants(screen).OfType<ComparisonCardRow>().Any(), "legacy histories never show a final deck as a checkpoint deck");
                await DismissRoom("missing entry");
                await Screenshot("missing-entry");
                Click(node.GetGlobalRect().GetCenter()); await WaitForComparison(screen);
                Check(Descendants(screen).OfType<ComparisonCardRow>().Any(), "clicking the selected floor again restores the final deck");
                await Finish(history, "wide-hp"); return;
            }
            if (scenario == "boots-branch")
            {
                await Screenshot("boots-routes");
                CheckRouteOrigins(screen);
                var map = Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover0_0_6");
                var route = Descendants(screen).Single(n => n.Name == "RouteAct0");
                Check(route.FindChild("BootsUse0", true, false) != null && route.FindChild("MapHover1_0_6", true, false) != null,
                    "the selected runs branched in Act 1");
                await Hover(map, "boots-branch");
                await CheckRoomDrag();
                Click(map.GetGlobalRect().GetCenter()); await WaitForComparison(screen);
                Check(screen.FindChild("InventoryFloor", true, false) is Button { Text: "7" },
                    "the first click after dragging the preview selects its floor");
                Click(map.GetGlobalRect().GetCenter()); await WaitForComparison(screen);
                var trade = Descendants(screen).OfType<Control>().Single(c => c.Name == "SharedMap_1_7");
                await Hover(trade, "potion-trade");
                var tradeRoom = NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel1");
                var tradeRows = Descendants(tradeRoom).OfType<HBoxContainer>()
                    .Where(row => row.GetChildCount() > 1 && row.GetChild(0) is Label { Text: "✓" or "×" })
                    .ToArray();
                var insert = Local("Insert Common Potion", "放入普通药水", "放入普通藥水");
                var attack = Local("Attack", "攻击", "攻擊");
                string[] payments = [Local("Attack Potion", "攻击药水", "攻擊藥水"), Local("Energy Potion", "能量药水", "能量藥水")];
                Check(tradeRows.Length == 2 && tradeRows.Select((r, i) => r.GetChildren().OfType<Label>()
                    .Skip(1).Select(l => l.Text).SequenceEqual([insert, "·", payments[i], "·", attack])).All(ok => ok),
                    "the room shows both native potion trade titles, payments and offered card types");
                await DismissRoom("Potion trade");
                Click(((Control)screen.FindChild("DecisionTabRooms", true, false)!).GetGlobalRect().GetCenter());
                Move(new(20, 20));
                await Delay(.5);
                var page = (ScrollContainer)screen.FindChild("DecisionScrollRooms", true, false)!;
                var eventRow = EventSteps(screen, RunComparisonScreen.DecisionName("EVENT.THE_FUTURE_OF_POTIONS")).Single();
                page.ScrollVertical += Mathf.RoundToInt(eventRow.GetGlobalRect().GetCenter().Y - page.GetGlobalRect().GetCenter().Y);
                await Screenshot("potion-choices");
                var trades = Choices(eventRow);
                Check(trades.Select(c => Descendants(c).OfType<TextureRect>().Single().AccessibilityName).SequenceEqual(payments) &&
                    trades.All(c => Descendants(c).OfType<Label>().Select(l => l.Text).SequenceEqual([insert, "·", attack])),
                    "the comparison keeps both potion icons beside their native titles and card types");
                var lane = page.GetChild(0).GetChild(1);
                var doll = RunComparisonScreen.DecisionName("RELIC.DAUGHTER_OF_THE_WIND");
                var dollRow = EventSteps(screen, RunComparisonScreen.DecisionName("EVENT.DOLL_ROOM")).Single();
                var dollIcon = Descendants(lane).OfType<TextureRect>().Single(c => c.AccessibilityName == doll);
                Check(dollRow.IsAncestorOf(dollIcon), "the chosen doll appears once, in the event and not again under relic rewards");
                var relics = lane.GetChildren().OfType<HBoxContainer>().Single(h => h.GetChild<Label>(0).Text == NoticeText.Comparison("Relic rewards"));
                page.ScrollVertical += Mathf.RoundToInt(relics.GlobalPosition.Y - page.GlobalPosition.Y - 8);
                await Screenshot("doll-rewards");
                await Finish(history, "boots-branch"); return;
            }
            if (scenario is "entry-inventory" or "entry-offset" or "counter-pair")
            {
                var histories = files.Order(StringComparer.Ordinal).Select(f => JsonNode.Parse(before[f])!.AsObject()).ToArray();
                void ClickControl(Control control)
                {
                    var at = control.GetGlobalRect().GetCenter();
                    Move(at);
                    foreach (var down in new[] { true, false }) PointerViewport.PushInput(new InputEventMouseButton
                    {
                        Position = at,
                        GlobalPosition = at,
                        ButtonIndex = MouseButton.Left,
                        Pressed = down
                    }, true);
                }
                Control Named(string name) => Descendants(screen).OfType<Control>().Single(n => n.Name == name);
                var finalText = Local("Final", "最终", "最終");
                Rect2 RelicTitle() => Descendants(Named("RelicsHeading")).OfType<Label>()
                    .Single(l => l.Text == Local("Relics", "遗物", "遺物")).GetGlobalRect();
                var finalTitle = RelicTitle();
                (float X, float Width)[] InventoryBounds() => new[] { "RelicSlots0", "RelicSlots1", "CardSlots0", "CardSlots1" }
                    .Select(Named).Select(grid => (grid.GlobalPosition.X, grid.Size.X)).ToArray();
                var finalBounds = InventoryBounds();
                var finalLabel = Descendants(Named("RelicsHeading")).OfType<Label>().Single(l => l.Text == finalText);
                Check(Named("RelicSlots0").GlobalPosition.Y == Named("InventoryBody").GlobalPosition.Y &&
                    finalLabel.GetGlobalRect().End.Y <= finalTitle.Position.Y,
                    "Final occupies the center gutter without pushing either relic inventory down");
                await Screenshot("entry-final");
                async Task SelectFloor(string name)
                {
                    ClickControl(Named(name)); await WaitForComparison(screen);
                    Check(RelicTitle() == finalTitle, $"{name} keeps the Final relic title in place");
                    Check(InventoryBounds().SequenceEqual(finalBounds), $"{name} keeps both card and relic grids in place at their Final widths");
                    Check(!Descendants(Named("InventoryBody")).Any(n => n.HasMeta("vacant")),
                        $"{name} leaves no placeholders in either entry inventory");
                }
                if (scenario == "entry-offset")
                {
                    Tree.Root.GrabFocus();
                    await Delay(.4);
                    await StepFloor(screen, Key.Right, null);
                    await StepFloor(screen, Key.Left, "51/49");
                    await StepFloor(screen, Key.Right, null);
                    await SelectFloor("SharedMap_2_0");
                    Move(new(20, 20));
                    await StepFloor(screen, Key.Left, "35/33");
                    await Delay(.45);
                    Check(Named("RouteSelection").Visible && Named("RouteSelection").GetGlobalRect()
                        .HasPoint(Named("SharedMap_1_17").GetGlobalRect().GetCenter()),
                        "Left moves the outline to the Act 2 boss");
                    await StepFloor(screen, Key.Left, "34/32");
                    await StepFloor(screen, Key.Left, "33");
                    await StepFloor(screen, Key.Right, "34/32");
                    await StepFloor(screen, Key.Right, "35/33");
                    await StepFloor(screen, Key.Right, "36/34");
                    await Delay(.45);
                    Check(Named("RouteSelection").GetGlobalRect().HasPoint(Named("SharedMap_2_0").GetGlobalRect().GetCenter()),
                        "stepping across acts moves the outline to the selected room");
                    await Screenshot("entry-offset");
                    await CheckNavigationHistory(screen);
                    await Finish(history, "entry-offset"); return;
                }
                async Task Visit(string name, int floor)
                {
                    await SelectFloor(name);
                    var heading = (Button)Named("InventoryFloor");
                    Check(((StyleBoxFlat)heading.GetThemeStylebox("hover")).BorderColor == new Color("d4d7db"), "floor heading has a neutral hover outline");
                    Check(heading.Text == floor.ToString() && heading.Icon != null && heading.GetGlobalRect().End.Y <= finalTitle.Position.Y &&
                        Math.Abs(heading.GetGlobalRect().GetCenter().X - finalTitle.GetCenter().X) < 1, $"floor {floor} heading centered above relics");
                    foreach (var side in new[] { 0, 1 })
                    {
                        var saved = CheckpointInventories.ReadHistory(histories[side]["seedline_comparison"]!.AsObject())
                            .Last(s => s.Floor == floor && s.Kind == "entry");
                        var deck = Descendants(Named($"CardSlots{side}")).OfType<ComparisonCardRow>().ToArray();
                        var expected = saved.Deck.GroupBy(c => ((string)c["id"]!, (int?)c["current_upgrade_level"] ?? 0));
                        Check(deck.Select(c => ((c.CardId.ToString(), c.Upgrade), c.Amount))
                            .SequenceEqual(expected.Select(g => (g.Key, g.Count()))), $"floor {floor} run {side} folds equal cards in saved order");
                        var relics = Descendants(Named($"RelicSlots{side}")).OfType<ComparisonRelicSlot>().ToArray();
                        Check(relics.Select(r => r.RelicId.ToString()).SequenceEqual(saved.Relics.Select(r => (string)r["id"]!)) &&
                            ((Label)Named($"DeckCount{side}")).Text == saved.Deck.Length.ToString() && ((Label)Named($"RelicsCount{side}")).Text == relics.Length.ToString(),
                            $"floor {floor} run {side} shows entry relics and counts");
                        if (saved.Relics.FirstOrDefault(r => (string)r["id"]! == "RELIC.WINGED_BOOTS") is { } boots)
                        {
                            int used = (int?)boots["props"]?["ints"]?.AsArray().FirstOrDefault(x => (string?)x?["name"] == "TimesUsed")?["value"] ?? 0;
                            Check(Named($"Relic{side}_WINGED_BOOTS").GetNode<Label>("RelicCounter").Text == (3 - used).ToString(),
                                $"floor {floor} run {side} displays the recorded Boots charges");
                        }
                    }
                }
                var marker = Named("RouteSelection");
                var scrollbar = ((ScrollContainer)Named("ComparisonScroll")).GetVScrollBar();
                var finalScrolls = scrollbar.Visible;
                await Visit("SharedMap_0_0", 1);
                if (scenario == "entry-inventory")
                    Check(finalScrolls && !scrollbar.Visible, "switching from Final to floor 1 hides the inventory scrollbar");
                Check(marker.Visible && marker.Size.X == marker.Size.Y && marker.GetGlobalRect().HasPoint(Named("SharedMap_0_0").GetGlobalRect().GetCenter()),
                    "one square marks the shared entry");
                await Visit("MapHover0_0_6", 7);
                bool SpansBranches() => marker.Size.Y > marker.Size.X && new[] { "MapHover0_0_6", "MapHover1_0_6" }.All(n =>
                    marker.GetGlobalRect().HasPoint(Named(n).GetGlobalRect().GetCenter()));
                var animation = Stopwatch.StartNew();
                while (!SpansBranches() && animation.Elapsed.TotalSeconds < 2)
                    await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Check(SpansBranches(), "one rectangle spans both branches at the selected floor");
                Move(new(20, 20)); await Delay(.5);
                await Screenshot("entry-floor-seven");
                using var pixels = Tree.Root.GetTexture().GetImage();
                var scale = pixels.GetWidth() / Tree.Root.GetVisibleRect().Size.X;
                var rect = marker.GetGlobalRect();
                bool Edge(float y, string color) => Enumerable.Range(-2, 5).Any(dy =>
                    pixels.GetPixel((int)(rect.GetCenter().X * scale), (int)(y * scale) + dy).IsEqualApprox(new Color(color)));
                Check(Edge(rect.Position.Y, "dfb35c") && Edge(rect.End.Y, "67c7d8"), "the rendered frame has a gold upper edge and a blue lower edge");
                if (scenario == "counter-pair")
                {
                    var boss = RunComparisonData.RouteColumns(histories[0], histories[1], 0).Last();
                    await SelectFloor($"SharedMap_0_{boss.Index}");
                    foreach (int side in new[] { 0, 1 })
                    {
                        var floor = histories[side]["map_point_history"]![0]!.AsArray().Count;
                        var saved = CheckpointInventories.ReadHistory(histories[side]["seedline_comparison"]!.AsObject())
                            .Last(s => s.Floor == floor && s.Kind == "entry");
                        foreach (var (id, prop, modulus) in new[] { ("NUNCHAKU", "AttacksPlayed", 10), ("LASTING_CANDY", "CombatRewardsSeen", 2) })
                        {
                            var savedRelic = saved.Relics.Single(r => (string?)r["id"] == "RELIC." + id);
                            var progress = (int?)savedRelic["props"]?["ints"]?.AsArray().FirstOrDefault(x => (string?)x?["name"] == prop)?["value"] ?? 0;
                            var count = Named($"Relic{side}_{id}").GetNode<Label>("RelicCounter");
                            Check(count.Text == (progress % modulus).ToString() && count.GetThemeConstant("outline_size") == 10,
                                $"run {side} displays the saved {id} counter with the in-game outline");
                        }
                        Check(!Named($"Relic{side}_SHURIKEN").HasNode("RelicCounter"), $"run {side} hides the combat-only Shuriken counter");
                    }
                    Move(new(20, 20)); await Screenshot("entry-counters");
                    await Hover(Named($"SharedMap_0_{boss.Index}"), "candy-reward");
                    var candyOffer = Descendants(NGame.Instance!.HoverTipsContainer!.GetNode("RoomDetails/RoomPanel0"))
                        .OfType<GridContainer>().Single(g => g.HasMeta("offer_items") && g.GetChildCount() == 4);
                    for (int slot = 0; slot < 4; slot++)
                    {
                        Move(candyOffer.GetChild<Control>(slot).GetGlobalRect().GetCenter());
                        if (slot != 1) await Screenshot($"mixed-card-reward-{slot}");
                        else await Delay(.2);
                        var tip = Descendants(NGame.Instance.HoverTipsContainer!).OfType<NHoverTipSet>()
                            .Single(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
                        var detail = Descendants(tip).OfType<RichTextLabel>().Single(l => l.IsVisibleInTree() && l.GetParsedText().Length > 0);
                        var expected = slot == 3 ? "Source: Lasting Candy\nRare Power · Card 1" :
                            "Source: Card Reward\nRare only · Group 1";
                        CheckRewardFloors(detail, (17, slot == 3 ? 33 : null));
                        var text = detail.GetParsedText();
                        Check(text.StartsWith(expected + "\n", StringComparison.Ordinal) &&
                            !detail.GetGlobalRect().Intersects(candyOffer.GetAncestorOfType<RoomDetailsBox>()!.GetGlobalRect()),
                            $"slot {slot} has its own draw position outside both panels ({detail.GetParsedText()}, {detail.GetGlobalRect()}, {candyOffer.GetAncestorOfType<RoomDetailsBox>()!.GetGlobalRect()})");
                    }
                    Move(new(20, 20)); await Delay(.4);
                    foreach (var floor in new[] { 21, 22, 23 })
                    {
                        int index = floor - histories[0]["map_point_history"]![0]!.AsArray().Count - 1;
                        var col = RunComparisonData.RouteColumns(histories[0], histories[1], 1).Single(c => c.A == index);
                        await SelectFloor(col.Shared ? $"SharedMap_1_{col.Index}" : $"MapHover0_1_{index}");
                        for (int side = 0; side < 2; side++)
                        {
                            var cards = Descendants(Named($"CardSlots{side}")).OfType<ComparisonCardRow>().ToArray();
                            var strike = cards.Single(c => c.CardId.Entry == "STRIKE_IRONCLAD");
                            int lost = floor == 21 ? 0 : floor == 23 && side == 1 ? 2 : 1;
                            Check(strike.Title.GetNodeOrNull<Label>("LostCount")?.Text == (lost == 0 ? null : $"(-{lost})") &&
                                strike.GetChild<TextureRect>(0).Modulate == Colors.White,
                                $"run {side} keeps the surviving Strikes opaque and counts only losses before floor {floor}");
                            var hopperCard = cards.Single(c => c.CardId.Entry == (side == 0 ? "INFLAME" : "STAMPEDE"));
                            Check((hopperCard.Title.GetThemeColor("font_color") == new Color("78828d")) == (side == 1) &&
                                hopperCard.GetChild<TextureRect>(0).Modulate == (side == 1 ? RemovedIcon : Colors.White),
                                "only the card permanently lost to Thieving Hopper has a gray name and a 45% icon");
                        }
                    }
                    Move(new(20, 20)); await Screenshot("entry-card-removals");
                }
                ClickControl(Named("InventoryFloor")); await WaitForComparison(screen);
                Check(!marker.Visible && Descendants(screen).OfType<Label>().Count(l => l.Text == finalText) == 1 &&
                    ((Label)Named("DeckCount0")).Text == histories[0]["players"]![0]!["deck"]!.AsArray().Count.ToString(), "final inventory resets the checkpoint view");
                if (scenario == "entry-inventory")
                {
                    foreach (var (floor, node) in new[] { (31, "MapHover0_1_13"), (32, "SharedMap_1_14") })
                    {
                        await SelectFloor(node);
                        Check(((Button)Named("InventoryFloor")).Text == floor.ToString(), $"selected trade checkpoint {floor}");
                        foreach (var side in new[] { 0, 1 })
                        {
                            var clay = Named($"Relic{side}_SELF_FORMING_CLAY");
                            var held = Descendants(Named($"RelicSlots{side}")).OfType<ComparisonRelicSlot>().Count(r => r.Modulate.A == 1);
                            var lost = side == 0 && floor == 32;
                            Check(Mathf.IsEqualApprox(clay.Modulate.A, lost ? .45f : 1f) &&
                                ((Label)Named($"RelicsCount{side}")).Text == held.ToString(),
                                $"floor {floor} run {side} dims and excludes Self-Forming Clay only after trading it");
                        }
                        Move(new(20, 20)); await Delay(.3);
                    }
                    await Screenshot("entry-lost-relic");
                    var seenRelics = SaveManager.Instance.Progress.DiscoveredRelics.ToHashSet();
                    var seenCards = SaveManager.Instance.Progress.DiscoveredCards.ToHashSet();
                    var lostClay = (ComparisonRelicSlot)Named("Relic0_SELF_FORMING_CLAY");
                    await Hover(lostClay, "entry-relic-hover");
                    CheckInventoryTip(lostClay);
                    var upgraded = Descendants(Named("CardSlots1")).OfType<ComparisonCardRow>().First(c => c.Upgrade > 0);
                    await Hover(upgraded, "entry-card-hover");
                    CheckInventoryTip(upgraded);
                    Move(new(20, 20)); await Delay(.2);
                    Check(!InventoryTips().Any() && seenRelics.SetEquals(SaveManager.Instance.Progress.DiscoveredRelics) &&
                        seenCards.SetEquals(SaveManager.Instance.Progress.DiscoveredCards),
                        "leaving the entry inventory clears previews without discovering items");
                    // Both decks fit at the trade. Scroll the larger inventory at the final boss.
                    await SelectFloor("SharedMap_2_15");
                    Move(new(20, 20)); await Delay(.3);
                    ((ScrollContainer)Named("ComparisonScroll")).ScrollVertical = (int)scrollbar.MaxValue;
                    await Screenshot("entry-deck-end");
                    Check(((Button)Named("InventoryFloor")).Text == "49" && scrollbar.Value > 0,
                        "the final boss entry deck scrolls beyond its first page");
                }
                await Finish(history, scenario); return;
            }
            if (scenario == "sweep")
            {
                var route = Descendants(screen).OfType<Control>().Single(c => c.Name == "RouteAct0");
                var points = route.GetChildren().OfType<Control>().Where(c => c.Name.ToString().StartsWith("SharedMap_"))
                    .Select(c => c.GetGlobalRect().GetCenter()).ToArray();
                var samples = new List<double>();
                for (int pass = 0; pass < 3; pass++)
                    foreach (var position in points)
                    {
                        var stamp = Stopwatch.GetTimestamp();
                        Move(position);
                        samples.Add(Stopwatch.GetElapsedTime(stamp).TotalMilliseconds);
                        await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
                    }
                samples.Sort();
                Check(points.Length >= 12, $"Pointer sweep: {samples.Count} moves, median {samples[samples.Count / 2]:F2} ms, p95 {samples[(int)(samples.Count * .95)]:F2} ms");
                await Delay(.4);
                Check(Descendants(Tree.Root).OfType<Control>().Count(c => c.Name.ToString().StartsWith("RoomPanel") && c.IsVisibleInTree()) == 2, "last shared node settles to two room panels");
                await Finish(history, "sweep"); return;
            }
            if (scenario == "millisecond-replay")
            {
                var records = files.Select(f => JsonNode.Parse(before[f])!.AsObject()).ToArray();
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
                var columns = RunComparisonData.RouteColumns(ordered[0], ordered[1], 2);
                async Task<PanelContainer> Visit(int index, string shot)
                {
                    var col = columns.Single(c => c.B == index);
                    var id = col.Shared ? $"SharedMap_2_{col.Index}" : $"MapHover1_2_{index}";
                    await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == id), shot);
                    return Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel1" && c.IsVisibleInTree());
                }
                var mapNodes = Descendants(screen).ToArray();
                await Visit(7, "third-chest");
                CheckMapHighlights(mapNodes, "Map1_2_7", "67c7d8", ("Map0_1_10", "dfb35c"));
                await Visit(13, "smith-pyre");
                CheckMapHighlights(mapNodes, "Map0_2_13", "ffffff", ("Map0_2_9", "dfb35c"));
                Check(mapNodes.OfType<ComparisonCardRow>().Where(c => c.Name.ToString().StartsWith("Card1_") && c.Name.ToString().EndsWith("_PYRE"))
                    .Any(c => ((StyleBoxFlat)c.GetParent<PanelContainer>().GetThemeStylebox("panel")).BorderWidthLeft > 0),
                    "hovering Smith highlights Pyre in the deck");
                var hopperRecords = ordered[1]["seedline_comparison"]!.AsObject();
                var linked = new RewardCorrespondence(ordered[0]["seedline_comparison"]!.AsObject(), hopperRecords);
                var hopperKeys = RunComparisonData.HoverMatches(ordered[1], hopperRecords, linked)[(1, 1)].ToArray();
                var hopperOffers = ordered[1]["seedline_comparison"]!["offers"]!.AsArray().OfType<JsonObject>()
                    .Where(o => o["at"] is JsonArray at && (int)at[0]! == 1 && (int)at[1]! == 1).ToArray();
                Check(!hopperKeys.Contains((string)hopperOffers.Single(RunComparisonOffer.IsReturnedCard)["address"]!) &&
                    hopperKeys.Contains((string)hopperOffers.Single(o => (string?)o["source"] == "CardReward.OnSelect")["address"]!),
                    "Hopper matches the ordinary card offer, not the recovered Stampede's original offer");
                var inventory = RunComparisonInventory.Final(ordered[1], null).Left;
                var stampedes = inventory.Traces.Where((_, i) => (string?)inventory.Cards[i].Value["id"] == "CARD.STAMPEDE").ToArray();
                Check(stampedes.Length == 2 && stampedes.Any(c => c.AcquisitionFloor == 14 && c.UpgradeFloors.SequenceEqual(new[] { 16 })) &&
                    stampedes.Any(c => c.AcquisitionFloor == 46 && c.UpgradeFloors.Length == 0),
                    "returned Stampede keeps its original acquisition and Smith floors, separate from the later shop copy");
                var trader = await Visit(11, "relic-trader");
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
                int finalIndex = ordered[1]["map_point_history"]![2]!.AsArray().Count - 1;
                var firstBoss = await Visit(finalIndex - 1, "first-boss-timers");
                string[] TimerHints(Control panel) => Descendants(panel).OfType<TextureRect>().Select(t => t.AccessibilityName)
                    .Where(h => h is "Combat duration" or "Time from victory to leaving the floor").ToArray();
                Check(TimerHints(firstBoss).SequenceEqual(new[] { "Combat duration", "Time from victory to leaving the floor" }),
                    "the first A10 boss keeps its post-victory timer");
                var lastBoss = await Visit(finalIndex, "final-boss-potions");
                Check(TimerHints(lastBoss).SequenceEqual(new[] { "Combat duration" }), "the final boss shows only combat duration");
                CheckCompactHp(lastBoss, maxOnly: false);
                var boss = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
                Check(!Descendants(boss).OfType<TextureRect>().Any(t => t.AccessibilityName == "Blood Potion") &&
                    Descendants(boss).OfType<NPotionHolder>().Any(h => h.Potion?.Model.Title.GetFormattedText() == "Blood Potion"),
                    "Aeonglass retains the victory belt without listing the later Architect potion use");
                Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "comparison preserves the millisecond replay histories");
                await Finish(history, "millisecond-replay"); return;
            }
            if (scenario == "boots-compass")
            {
                await BootsCompass(screen, files);
                Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "comparison preserves all three SpireAdvisor histories");
                await Finish(history, "boots-compass"); return;
            }
            if (scenario == "observations")
            {
                var header = screen.FindChild("ComparisonMetadata", true, false)!.GetChildren().OfType<Label>().ToList();
                var mode = header.Single(l => l.Text == "Standard");
                var warning = header.Single(l => l.Text == "Seedline version mismatch (0.1.12, 0.1.10)");
                Check(warning.GetIndex() == mode.GetIndex() + 1 && warning.GlobalPosition.X >= mode.GetGlobalRect().End.X,
                    "the played Seedline version mismatch appears just right of Standard");
                var inspect = await Observations(screen, files);
                Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "comparison does not modify either generation of history");
                await Finish(history, "observations", inspect); return;
            }
            if (scenario == "double-boss")
            {
                await DoubleBoss(screen, files);
                Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "comparison does not modify histories");
                await Finish(history, "double-boss"); return;
            }
            if (scenario == "defeat-floor")
            {
                await CheckDefeatFloor(screen);
                await Finish(history, "defeat-floor"); return;
            }
            if (scenario == "room-spacing")
            {
                await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == "MapHover1_1_7"), "room-spacing");
                var grid = Descendants(Tree.Root).OfType<GridContainer>().Single(g => g.Name == "RoomVitals" && g.IsVisibleInTree());
                var metric = grid.GetChild(0);
                var heart = metric.GetNode<Control>("Heart");
                var hp = Descendants(metric).OfType<Label>().First();
                var changes = Descendants(grid.GetChild(grid.Columns)).OfType<Label>().Where(l => l.Text != "").ToArray();
                var changeStart = changes[0].GetGlobalRect().Position.X;
                var changeEnd = changes[^1].GetGlobalRect().End.X;
                Check(changes.Select(l => l.Text).SequenceEqual(["−16", "+22"]) && hp.Text == "74" &&
                    Math.Abs((changeStart + changeEnd) / 2 - hp.GetGlobalRect().GetCenter().X) <= 1 &&
                    hp.GetGlobalRect().Position.X - heart.GetGlobalRect().End.X < changeEnd - hp.GetGlobalRect().GetCenter().X,
                    "floor 25 centers damage and healing under 74 HP without a full change-group indent after the heart");
                await Finish(history, "room-spacing"); return;
            }
            if (scenario != "standard") throw new InvalidOperationException($"Unknown comparison scenario '{scenario}'.");
            {
                var roomsTab = (Button)screen.FindChild("DecisionTabRooms", true, false)!;
                var inventoryView = (Button)screen.FindChild("InventoryTab", true, false)!;
                Click(roomsTab.GetGlobalRect().GetCenter());
                await Delay(.4);
                var rooms = (ScrollContainer)screen.FindChild("DecisionScrollRooms", true, false)!;
                var lane = rooms.GetChild(0).GetChild<Control>(1);
                var headings = lane.GetChildren().OfType<HBoxContainer>().ToArray();
                Check(rooms.Visible && headings[^2].GetChild<Label>(0).Text == "Relic rewards" &&
                    headings[^1].GetChild<Label>(0).Text == "Other rewards" &&
                    lane.GetChild(-1).FindChild("DecisionCardName", true, false) != null,
                    "independent card changes stay in Other rewards after Relic rewards");
                rooms.ScrollVertical = Mathf.CeilToInt(lane.Size.Y);
                await Screenshot("decisions-other-rewards");
                Click(roomsTab.GetGlobalRect().GetCenter());
                await Delay(.2);
                Check(roomsTab.ButtonPressed && rooms.IsVisibleInTree(), "reselecting Rooms keeps the current tab open");
                Click(inventoryView.GetGlobalRect().GetCenter());
                await Delay(.3);
                Check(inventoryView.ButtonPressed && !rooms.IsVisibleInTree(), "Inventory restores the two decks");
            }
            var swap = Descendants(screen).OfType<Button>().Single(c => c.Name == "SwapRuns");
            Check(swap.Text == "" && swap.Icon != null, "swap button is icon only");
            Check(swap.TooltipText == "" && swap.IconAlignment == HorizontalAlignment.Center, "swap arrows centered without a tooltip");
            var swapBounds = swap.GetGlobalRect();
            await Hover(swap, "swap-hover");
            Check(new[] { "hover", "pressed", "focus" }.All(state =>
                swap.GetThemeStylebox(state) is StyleBoxFlat style && style.BorderColor == new Color("d4d7db")),
                "swap uses a neutral outline for hover, press and focus");
            Check(swap.GetGlobalRect() == swapBounds && !swap.ExpandIcon && new[] { "normal", "hover", "pressed", "focus" }.All(s =>
                swap.GetThemeStylebox(s).ContentMarginLeft == 4 && swap.GetThemeStylebox(s).ContentMarginTop == 4), "swap icon keeps its size and padding on hover");
            foreach (var pressed in new[] { true, false })
                PointerViewport.PushInput(new InputEventMouseButton { Position = swapBounds.GetCenter(), ButtonIndex = MouseButton.Left, Pressed = pressed }, true);
            Move(new(20, 20)); await WaitForComparison(screen);
            Check(swap.GetDrawMode() == BaseButton.DrawMode.Normal && !swap.HasFocus(), "swap returns to rest after a mouse click and pointer exit");
            Check(picks.Single(c => c.Name == "LeftRun").Selected == 0 && picks.Single(c => c.Name == "RightRun").Selected == 1,
                "swap exchanges both run selections");
            Check(Descendants(screen).OfType<Label>().Single(c => c.Name == "DeckCount0").Text == "45", "swap rebuilds the displayed decks");
            swap.EmitSignal(BaseButton.SignalName.Pressed);
            var routeWait = Stopwatch.StartNew();
            while (screen.FindChild("Map0_0_9", true, false) == null && routeWait.Elapsed.TotalSeconds < 5)
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var sourceRoom = (Control)screen.FindChild("Map0_0_9", true, false)!;
            var sourceFocus = sourceRoom.GetParent().GetChild<Control>(sourceRoom.GetIndex() + 1);
            sourceFocus.GrabFocus();
            Check(sourceFocus.HasFocus(), "the first route accepts focus as soon as it is available");
            await WaitForComparison(screen);
            CheckRoundedHighlight((Control)screen.FindChild("Relic0_BOOK_OF_FIVE_RINGS", true, false)!);
            sourceFocus.ReleaseFocus();
            Move(new(20, 20)); await Delay(.2);
            var all = Descendants(screen).ToArray();
            Check(!all.OfType<Label>().Any(c => c.Text.Contains("a7b9a9c0")), "build commit omitted from comparison labels");
            Check(!all.OfType<Label>().Any(c => c.Text.Contains("Seedline ")), "Seedline version omitted from display");
            var metadata = all.OfType<Control>().Single(c => c.Name == "ComparisonMetadata");
            Check(metadata.GetParent() == all.OfType<Label>().Single(c => c.Text == "Run comparison").GetParent(), "metadata shares the title row");
            var summaries = all.OfType<Control>().Where(c => c.Name == "RunSummary").ToArray();
            Check(summaries.Length == 2 && summaries.All(c => c.GetParent() is RunPicker && Descendants(c).OfType<Label>().Any(l => l.Text == "Victory")), "result floor and duration are inside each selector");
            Check(summaries.All(c => c.GetGlobalRect().Position.X > ((Control)c.GetParent()).GetGlobalRect().Position.X + 260), "selector details leave the date unobscured");
            Check(!all.Any(c => c.Name == "FloorLabel"), "route nodes have no floor labels");
            var frames = all.OfType<PanelContainer>().Where(c => c.GetChildren().Any(n => n is ComparisonCardRow or ComparisonRelicSlot)).ToArray();
            Check(frames.All(c => c.GetThemeStylebox("panel") is StyleBoxFlat s && s.BgColor.A == 0 && s.BorderWidthLeft == 0), "cards and relics are borderless at rest");
            Check(all.OfType<GridContainer>().Where(c => c.Name.ToString().StartsWith("CardSlots")).All(c => c.Columns == 3), "each deck has three columns");
            var recorded = files.Order().Select(f => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
            CheckInventorySlots(screen, recorded);
            CheckSavedInventoryVisuals(Path.GetFileName(files[0]));
            var routeColumns = Enumerable.Range(0, 3).Select(act => RunComparisonData.RouteColumns(recorded[0], recorded[1], act)).ToArray();
            var expectedNodes = routeColumns.Sum(cols => cols.Sum(c => (c.HasA ? 1 : 0) + (c.HasB ? 1 : 0) - (c.Shared ? 1 : 0)));
            Check(all.OfType<NMapPointHistoryEntry>().Count() == expectedNodes, "shared nodes render once");
            Check(all.OfType<Control>().Where(c => c.Name.ToString().StartsWith("RouteAct")).All(c => !c.GetMeta("single_row").AsBool()), "different routes use two rows per act");
            Check(all.OfType<Control>().Where(c => c.Name.ToString().StartsWith("RouteAct")).All(c => !Descendants(c).OfType<Label>().Any(l => l.Text is "A" or "B" or "A/B")), "act-level A/B markers omitted");
            var actOne = all.OfType<Control>().Single(c => c.Name == "RouteAct0");
            var sharedCamp = all.OfType<Control>().Single(c => c.Name == "SharedMap_0_15");
            Check(Math.Abs(sharedCamp.GetGlobalRect().GetCenter().Y - actOne.GetGlobalRect().GetCenter().Y) < 3, "shared nodes are vertically centered within their act");
            var upper = all.OfType<NMapPointHistoryEntry>().Single(c => c.Name == "Map0_1_5");
            var lower = all.OfType<NMapPointHistoryEntry>().Single(c => c.Name == "Map1_1_5");
            var branchUpper = all.OfType<NMapPointHistoryEntry>().Single(c => c.Name == "Map0_1_4");
            var branchLower = all.OfType<NMapPointHistoryEntry>().Single(c => c.Name == "Map1_1_4");
            Check(lower.Position.Y - upper.Position.Y < branchLower.Position.Y - branchUpper.Position.Y, "same unknown node outcomes sit closer than different map nodes");
            Check(branchLower.Position.Y - branchUpper.Position.Y < 52, "run rows are closer together");
            Check(all.OfType<NMapPointHistoryEntry>().All(c => c.Scale.X > .75f), "map icons enlarged");
            Check(upper.Position.X - branchUpper.Position.X <= 68, "map columns use compact spacing");
            var actTwo = all.OfType<Control>().Single(c => c.Name == "RouteAct1");
            var straight = Descendants(actTwo).OfType<Line2D>().Single(c => c.Name == "RouteEdge0_12");
            Check(straight.Points.All(p => Math.Abs(p.Y - straight.Points[0].Y) < .01f), "different resolutions of the same unknown node keep the route straight");
            File.WriteAllText(Path.Combine(root, "layout.json"), JsonSerializer.Serialize(all.OfType<Control>().Select(c => new { name = c.Name.ToString(), type = c.GetType().Name, rect = c.GetGlobalRect().ToString(), visible = c.IsVisibleInTree() })));
            Check(all.OfType<NMapPointHistoryEntry>().Count() > 20, "routes populated");
            await Screenshot("overview");
            var pickerArrow = ((RunPicker)summaries[0].GetParent()).GetNode<TextureRect>("SelectorDisclosure");
            var closedArrow = pickerArrow.Texture;
            var selectorCenter = summaries[0].GetGlobalRect().GetCenter();
            Click(selectorCenter);
            await Delay(.3);
            var selector = (RunPicker)summaries[0].GetParent();
            Check(selector.Menu.Visible && selector.GetGlobalRect().Encloses(pickerArrow.GetGlobalRect()) && pickerArrow.Texture != closedArrow, "opening the selector switches to the down triangle");
            int transitions = 0;
            selector.Menu.VisibilityChanged += () => transitions++;
            Click(selectorCenter); await Delay(.2);
            Check(!selector.Menu.Visible && transitions == 1, "clicking the open selector closes it exactly once");
            Click(selectorCenter); await Delay(.2);
            Check(selector.Menu.Visible && transitions == 2, "the third click reopens the selector");
            Click(new(20, 20), MouseButton.WheelDown);
            Check(selector.Menu.Visible && transitions == 2, "scrolling outside keeps the run selector open");
            Click(new Vector2(20, 20)); await Delay(.2);
            Check(!selector.Menu.Visible && transitions == 3, $"an outside click dismisses the selector (visible={selector.Menu.Visible}, transitions={transitions})");
            Click(selectorCenter); await Delay(.2);
            var otherSelector = (RunPicker)summaries[1].GetParent();
            Click(otherSelector.GetGlobalRect().GetCenter()); await Delay(.2);
            Check(!selector.Menu.Visible && otherSelector.Menu.Visible,
                $"one click switches to the opposite selector (original={selector.Menu.Visible}, opposite={otherSelector.Menu.Visible})");
            Click(selectorCenter); await Delay(.2);
            var options = selector.Rows.GetChildren().Cast<Button>().ToArray();
            var activeResult = Descendants(summaries[0]).OfType<Label>().Single(l => l.Text == "Victory");
            Check(options.Length == 2 && options.All(o => Descendants(o).OfType<Label>().Any(l => l.Text == "Victory" &&
                l.GetThemeFont("font") == activeResult.GetThemeFont("font") && l.GetThemeFontSize("font_size") == activeResult.GetThemeFontSize("font_size") &&
                l.GetThemeColor("font_color") == activeResult.GetThemeColor("font_color"))) && selector.Menu.Size.Y < 150,
                "dropdown draws Victory with the active selector's native font, size and color");
            Check(options.All(o => Descendants(o).Any(c => c.Name == "AscensionBadge") &&
                Descendants(o).OfType<Label>().Any(l => l.Text == "NoSL")) && options.Count(o => o.Disabled) == 1,
                "dropdown rows show ascension and reload count and disable the opposite run");
            CheckPickerRows(selector, selector.Selected);
            await Screenshot("selector-menu");
            Click(options.Single(o => !o.Disabled).GetGlobalRect().GetCenter());
            await Delay(.2);
            Check(!selector.Menu.Visible && pickerArrow.Texture == closedArrow, "choosing a row closes the menu and restores the right triangle");
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover0_1_5"), "different-resolution-hover");
            CheckUnknownOutline(upper);
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover0_0_6"), "map-hover");
            CheckRoomDetails((recorded[0], 0, 0, 6));
            CheckMapHighlights(all, "Map0_0_6", "dfb35c", ("Map1_0_4", "67c7d8"));
            var offerCards = Descendants(Tree.Root).OfType<GridContainer>().Single(c => c.HasMeta("offer_items") && c.IsVisibleInTree() && c.GetChildCount() == 3);
            Check(offerCards.GetChildren().Count(c => c.GetMeta("outcome").AsString() == "success") == 1,
                "fight shows the three offered cards with the picked one outlined");
            await Hover(all.OfType<Control>().Single(c => c.Name == "SharedMap_1_7"), "shared-card-rewards");
            var sharedBox = Descendants(Tree.Root).OfType<RoomDetailsBox>().Single().GetGlobalRect();
            var linkedRelics = all.OfType<PanelContainer>().Where(c => c.Name.ToString().StartsWith("RelicSlot") &&
                c.GetThemeStylebox("panel") is StyleBoxFlat { BorderWidthLeft: > 0 }).ToArray();
            Check(linkedRelics.Any(c => c.Name.ToString().StartsWith("RelicSlot0_")) &&
                linkedRelics.Any(c => c.Name.ToString().StartsWith("RelicSlot1_")) &&
                linkedRelics.All(c => !c.GetGlobalRect().Intersects(sharedBox)),
                "both inventories keep their highlighted relics clear of the paired preview");
            CheckMapHighlights(all, "Map0_1_7", "ffffff", ("Map0_1_11", "dfb35c"), ("Map1_1_2", "67c7d8"));
            await Hover(all.OfType<Control>().Single(c => c.Name == "SharedMap_0_16"), "shared-same-reward");
            CheckMapHighlights(all, "Map0_0_16", "ffffff");
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover1_1_3"), "obscura-room-hover");
            CheckRoomDetails((recorded[1], 1, 1, 3));
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover0_0_14"), "offset-hp");
            CheckRoomDetails((recorded[0], 0, 0, 14));
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover0_0_13"), "elite-room-hover");
            CheckRoomDetails((recorded[0], 0, 0, 13));
            var elite = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
            var rewardCells = Descendants(elite).OfType<GridContainer>().Single(c => c.Name == "RoomRewards").GetChildren().Cast<PanelContainer>().ToArray();
            Check(rewardCells.Length == 2 && rewardCells[0].AccessibilityName.Contains("Self-Forming Clay") &&
                rewardCells[1].AccessibilityName.Contains("Block Potion") && rewardCells[0].Size == rewardCells[1].Size &&
                rewardCells[0].Position.Y == rewardCells[1].Position.Y,
                "real elite relic and potion share one row with equal frames and relic first");
            var portrait = Descendants(elite).OfType<TextureRect>().Single(t => t.Name == "MonsterPortrait");
            using (var still = portrait.Texture?.GetImage())
                Check(portrait.CustomMinimumSize == new Vector2(97.5f, 80) && portrait.Texture is ImageTexture && still?.IsInvisible() == false &&
                    !Descendants(elite).OfType<NCreatureVisuals>().Any(), "Phrog is a visible still; its summoned Wriggler is not displayed");
            Check(((StyleBoxFlat)rewardCells[0].GetThemeStylebox("panel")).BorderColor == new Color("99df9e"), "ordinary taken relic has the green reward outline");
            var bashEvent = RunComparisonData.RouteColumns(recorded[0], recorded[1], 0).Single(c => c.A == 2);
            await Hover(all.OfType<Control>().Single(c => c.Name == (bashEvent.Shared ? $"SharedMap_0_{bashEvent.Index}" : "MapHover0_0_2")), "event-upgrade-hover");
            Check(all.OfType<ComparisonCardRow>().Where(c => c.Name.ToString().StartsWith("Card0_") && c.Name.ToString().EndsWith("_BASH"))
                .Any(c => ((StyleBoxFlat)c.GetParent<PanelContainer>().GetThemeStylebox("panel")).BorderWidthLeft > 0),
                "hovering the upgrade event highlights Bash in the acquiring run's deck");
            await Hover(all.OfType<Control>().Single(c => c.Name == "SharedMap_0_0"), "neow-room-hover");
            CheckRoomDetails((recorded[0], 0, 0, 0), (recorded[1], 1, 0, 0));
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover0_2_2"), "event-room-hover");
            CheckMapHighlights(all, "Map0_2_2", "dfb35c", ("Map1_2_3", "67c7d8"));
            var shrine = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
            var choice = Descendants(shrine).OfType<Label>().Single(c => c.Text == "Take the Wings");
            var relicReward = Descendants(shrine).OfType<GridContainer>().Single(c => c.Name == "RoomRewards");
            var cardReward = Descendants(shrine).OfType<GridContainer>().Single(c => c.HasMeta("offer_items"));
            Check(choice.GetParent().GetChild<Label>(0).Text == "✓" && relicReward.GetChildCount() == 1 &&
                choice.GetGlobalRect().End.Y <= Math.Min(relicReward.GlobalPosition.Y, cardReward.GlobalPosition.Y),
                "Shrine of the Warlord shows the selected option above both the relic and card it granted");
            await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover0_0_3"), "shop-hover");
            CheckMapHighlights(all, "Map0_0_3", "dfb35c", ("Map1_0_14", "67c7d8"));
            var shop = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
            Check(Descendants(shop).Count(c => c.HasMeta("outcome") && c.GetMeta("outcome").AsString() == "bought") == 2,
                "shop marks both purchases from the saved stock");
            Move(shop.GetGlobalRect().GetCenter()); await Delay(.4);
            Check(GodotObject.IsInstanceValid(shop) && shop.IsVisibleInTree(), "pointer can enter the room box to inspect a card or scroll");
            Move(new(20, 20)); await Delay(.4);
            Check(!GodotObject.IsInstanceValid(shop), "room closes after moving out of its contents");
            await CheckRareRoomContents(screen, recorded[0]);
            await Hover(all.OfType<Control>().Single(c => c.Name == "SharedMap_0_15"), "shared-room-hover");
            CheckRoomDetails((recorded[0], 0, 0, 15), (recorded[1], 1, 0, 15));
            Move(new(20, 20));
            var scroll = all.OfType<ScrollContainer>().Single(c => c.Name == "ComparisonScroll");
            var relic = all.OfType<ComparisonRelicSlot>().Single(c => c.Name == "Relic0_BOOK_OF_FIVE_RINGS");
            scroll.EnsureControlVisible(relic); await Delay(.5);
            await Hover(relic, "relic-hover");
            Check(PointerViewport.GuiGetHoveredControl() == relic && relic.MouseDefaultCursorShape == Control.CursorShape.Help,
                "inventory relic uses the native inspect cursor");
            CheckInventoryTip(relic);
            CheckRoundedHighlight(relic);
            CheckRunOutlines(all, "Map0_0_9", "Map1_0_6", "Book of Five Rings");
            Check(relic.GetChild<TextureRect>(0).Size == new Vector2(60, 60), "relic uses a 60 px icon inside its slot");
            relic.GrabFocus();
            foreach (var down in new[] { true, false })
                PointerViewport.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
            await Delay(.5);
            Check(NGame.Instance!.GetInspectRelicScreen().IsVisibleInTree() && !InventoryTips().Any(), "the relic inspector replaces the preview");
            var relicInspector = NGame.Instance.GetInspectRelicScreen();
            var relicOrder = all.OfType<ComparisonRelicSlot>().Where(r => r.Name.ToString().StartsWith("Relic0_")).ToArray();
            var relicList = Traverse.Create(relicInspector).Field("_relics").GetValue<IReadOnlyList<RelicModel>>();
            Check(relicList.Select(r => r.Id).SequenceEqual(relicOrder.Select(r => r.RelicId)) &&
                relicInspector.Get("_index").AsInt32() == Array.IndexOf(relicOrder, relic), "focused relic opens at its position in the side's ordered inventory");
            relicInspector.Close(); await Delay(.5);
            Move(new(20, 20));
            var card = all.OfType<ComparisonCardRow>().Single(c => c.Name.ToString().StartsWith("Card0_") && c.Name.ToString().EndsWith("UNRELENTING"));
            scroll.EnsureControlVisible(card); await Delay(.5);
            await Hover(card, "card-hover");
            Check(PointerViewport.GuiGetHoveredControl() == card && card.MouseDefaultCursorShape == Control.CursorShape.Help,
                "deck card uses the native inspect cursor");
            CheckInventoryTip(card);
            CheckRoundedHighlight(card);
            CheckRunOutlines(all, "Map0_1_11", "Map0_1_7", "Unrelenting on two shared nodes");
            Check(card.GetChild<TextureRect>(0).Size == new Vector2(32, 32) &&
                all.OfType<ComparisonCardRow>().SelectMany(c => c.GetChild(0).GetChildren().OfType<TextureRect>()).All(t => t.Size == new Vector2(24, 24)),
                "card and enchantment icons fit their row");
            Click(card.GetGlobalRect().GetCenter()); await Delay(.5);
            Check(NGame.Instance.GetInspectCardScreen().IsVisibleInTree() && !InventoryTips().Any(), "the card inspector replaces the preview");
            var cardInspector = NGame.Instance.GetInspectCardScreen();
            var cardOrder = all.OfType<ComparisonCardRow>().Where(c => c.Name.ToString().StartsWith("Card0_")).ToArray();
            int inspectedIndex = Array.IndexOf(cardOrder, card);
            int pageStep = inspectedIndex == cardOrder.Length - 1 ? -1 : 1;
            Check(cardInspector.Get("_index").AsInt32() == inspectedIndex, "card inspector opens at the displayed group");
            cardInspector.GetNode<NButton>(pageStep == 1 ? "RightArrow" : "LeftArrow").ForceClick();
            var adjacent = Descendants(cardInspector).OfType<NCard>().First(c => c.IsVisibleInTree()).Model;
            Check(cardInspector.Get("_index").AsInt32() == inspectedIndex + pageStep && adjacent?.Id == cardOrder[inspectedIndex + pageStep].CardId,
                "inspector arrow opens the adjacent displayed card");
            cardInspector.Close(); await Delay(.5);
            Check(picks.All(p => p.TooltipText == "") && summaries.All(s => !s.HasNode("WingedBootsUses")),
                "selectors omit tooltips and Boots totals");
            Move(new(20, 20));
            var left = all.OfType<RunPicker>().Single(c => c.Name == "LeftRun");
            var right = all.OfType<RunPicker>().Single(c => c.Name == "RightRun");
            right.EmitSignal(Button.SignalName.Pressed);
            await Delay(.2);
            Check(right.Rows.GetChildCount() == 2 && !right.Rows.GetChild<Button>(1).Disabled,
                "right selector offers Single run and the partner, not the primary run");
            CheckPickerRows(right, 1);
            Check(right.GetThemeStylebox("hover") is StyleBoxFlat rightHover && rightHover.BorderColor == new Color("82cbd8") &&
                right.Rows.GetChild<Button>(0).GetThemeStylebox("hover") is StyleBoxFlat rightMenu &&
                rightMenu.BgColor == new Color(rightHover.BorderColor, .16f), "right selector has a blue outline and its rows a blue hover fill");
            right.Menu.Hide();
            var close = all.OfType<NBackButton>().Single(c => c.Name == "CloseComparison");
            await Hover(close, "back-hover");
            Check(close.Scale.X > 1 && close.GetNode<Control>("Outline").Modulate.A > .5f, "native Back animates its outline and scale");
            Check(close.GetGlobalRect().End.Y <= Tree.Root.GetVisibleRect().End.Y, "Back banner remains inside the viewport");
            Click(close.GetGlobalRect().GetCenter());
            await Delay(.5);
            Check(!GodotObject.IsInstanceValid(screen), "Back closes comparison");
            Check(!button.Get("IsFocused").AsBool(), "clicking Back leaves Inspect / compare unhighlighted");
            button.ForceClick(); await Delay(.5);
            Check(history.GetNodeOrNull<Control>("SeedlineComparison") != null, "native entry reopens comparison before testing Back hotkey");
            var focusedFloor = history.GetNode<Control>("SeedlineComparison").FindChild("SharedMap_0_15", true, false) as Control;
            focusedFloor!.GrabFocus();
            foreach (var selected in new[] { true, false })
            {
                foreach (var down in new[] { true, false })
                    PointerViewport.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
                await Delay(.1);
                Check((history.GetNode<Control>("SeedlineComparison").FindChild("InventoryFloor", true, false) != null) == selected,
                    selected ? "controller confirm selects the focused floor" : "a second confirm returns to Final");
            }
            focusedFloor.ReleaseFocus();
            Tree.Root.GrabFocus(); await Delay(.4);
            Check(NGame.IsGameFocusedWindow(), "game window focused for Back hotkey");
            foreach (var down in new[] { true, false })
                Tree.Root.PushInput(new InputEventAction { Action = Controller.dPadDown, Pressed = down }, true);
            Tree.Root.PushInput(new InputEventAction { Action = MegaInput.pauseAndBack, Pressed = true }, true);
            await Delay(.5);
            Tree.Root.PushInput(new InputEventAction { Action = MegaInput.pauseAndBack, Pressed = false }, true);
            await Delay(.3);
            Check(history.GetNodeOrNull<Control>("SeedlineComparison") == null && history.IsVisibleInTree(),
                $"Back hotkey closes only comparison (comparison exists={history.GetNodeOrNull<Control>("SeedlineComparison") != null}, history visible={history.IsVisibleInTree()})");
            Check(button.HasFocus(), "controller Back restores focus to Inspect / compare");
            Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "comparison does not modify histories");
            await Finish(history, "standard");
        }
        catch (Exception e)
        {
            failure = e.ToString();
            if (manual)
            {
                GD.PushError(failure);
                Tree.Quit(1);
            }
        }
        finally
        {
            if (!manual) ExitRenderer(failure, actualLanguage, active);
        }
    }

    // Only the disposable renderer ends here, after scenario cleanup. SceneTree.Quit
    // can tear down Godot while .NET is still finalizing GodotObject wrappers.
    private static void ExitRenderer(string? error, string? language, string? failedCase)
    {
        if (completed.Count == 0) error ??= "No comparison handler completed.";
        var status = error == null ? "passed" : "failed";
        try
        {
            File.WriteAllText(Path.Combine(root, "result.json"),
                JsonSerializer.Serialize(new { status, error, language, failedCase, completed, checks }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushError(e.ToString());
            System.Environment.Exit(1);
        }
        System.Environment.Exit(error == null ? 0 : 1);
    }

    private static async Task Finish(NRunHistory history, string? scenario = null, Control? inspect = null)
    {
        if (System.Environment.GetEnvironmentVariable("COMPARISON_KEEP_OPEN") == "1")
        {
            if (history.GetNodeOrNull<Control>("SeedlineComparison") == null)
            {
                history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
                await Delay(.5);
                var picks = Descendants(history.GetNode("SeedlineComparison")).OfType<RunPicker>().ToArray();
                picks.Single(c => c.Name == "LeftRun").Select(1);
                picks.Single(c => c.Name == "RightRun").Select(0);
                picks[0].Choose(picks[0].Selected);
            }
            Move(inspect?.GetGlobalRect().GetCenter() ?? new Vector2(20, 20));
            await Delay(.5);
            Check(history.GetNode<Control>("SeedlineComparison").IsVisibleInTree(), "comparison left open for manual inspection");
            await Screenshot("interactive");
        }
        if (scenario != null) Complete(scenario);
    }
    private static async Task CheckRoomDrag(bool pinned = false)
    {
        var box = Descendants(Tree.Root).OfType<RoomDetailsBox>().Single();
        var header = Descendants(box).OfType<Control>().First(c => c.Name == "RoomHeader");
        var start = header.GetGlobalRect().GetCenter();
        var origin = box.GlobalPosition;
        void Button(Vector2 point, bool down) => PointerViewport.PushInput(new InputEventMouseButton
        {
            Position = point,
            GlobalPosition = point,
            ButtonIndex = MouseButton.Left,
            Pressed = down
        }, true);
        Move(start); await Delay(.2);
        var target = PointerViewport.GuiGetHoveredControl();
        Button(start, true);
        var delta = new Vector2(64, pinned ? -48 : 48);
        Move(start + delta); await Delay(.3);
        Check(box.IsGrabbed && box.GlobalPosition.DistanceTo(origin + delta) < 1,
            $"room details follow the drag without closing (target {target?.GetPath()}, grabbed {box.IsGrabbed}, start {start}, origin {origin}, now {box.GlobalPosition}, size {box.Size}, view {box.GetViewportRect().Size})");
        var expected = origin + delta;
        if (pinned && box.GetParent().FindChild("ComparisonBar", true, false) is Control bar &&
            bar.IsVisibleInTree() && bar.GetGlobalRect().Intersects(box.GetGlobalRect()))
            expected.Y = bar.GetGlobalRect().End.Y + 4;
        Button(start + delta, false);
        Check(!box.IsGrabbed, "release ends the room drag");
        Check(box.GlobalPosition.DistanceTo(expected) < 1, "dropping a pin clears the tab row and preserves other drops");
        var next = header.GetGlobalRect().GetCenter();
        Move(next); await Delay(.2);
        Button(next, true);
        Check(box.IsGrabbed, "room details can be grabbed again");
        box.Notification((int)Node.NotificationApplicationFocusOut);
        Check(!box.IsGrabbed, "losing focus ends the room drag without a button release");
        Button(next, false);
        Move(next + new Vector2(2, 2)); await Delay(.2);
        Check(box.GlobalPosition.DistanceTo(expected) < 1, "the box stays at its dropped position");
        Move(new(20, 20)); await Delay(.4);
        Check(GodotObject.IsInstanceValid(box) == pinned, "only pinned rooms stay open after dragging and leaving");
    }

    private static void CheckPickerRows(RunPicker picker, int selectedRow)
    {
        var rows = picker.Rows.GetChildren().Cast<Button>().ToArray();
        Check(rows.All(row => row.Modulate.A == (row.Disabled ? .45f : 1f)), "only disabled run choices fade to 45%");
        var dots = rows.Select(row => Descendants(row).OfType<TextureRect>().Single(t => t.Name == "SelectionDot")).ToArray();
        var today = DateTime.Today;
        var showYears = rows.Where(r => r.FindChild("RunDate", true, false) != null).Any(r =>
        {
            var start = DateTime.ParseExact(r.AccessibilityName[..10], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            return start.Year < today.Year && start <= today.AddMonths(-11);
        });
        string? previousDate = null;
        var columns = new Dictionary<string, float>();
        foreach (var row in rows)
        {
            var cells = row.GetChild<HBoxContainer>(0);
            if (!cells.HasNode("RunDate")) continue;
            var year = row.AccessibilityName[..5];
            var prefix = cells.GetNode<Label>("RunDate/Year");
            var date = row.AccessibilityName[..10];
            var day = cells.GetNode<Label>("RunDate/MonthDay");
            var time = cells.GetNode<HBoxContainer>("RunDate/Time");
            Check(prefix.Visible == showYears && prefix.Text == (previousDate?[..5] == year ? "" : year) && day.Text == (previousDate == date ? "" : date[5..]) &&
                string.Concat(time.GetChildren().Cast<Label>().Select(l => l.Text)) == row.AccessibilityName[10..16] &&
                (showYears ? prefix : day).GlobalPosition.X - cells.GetNode<Control>("Character").GetGlobalRect().End.X <= 10,
                "the date follows the character and omits repeated years and month-day pairs");
            previousDate = date;
            void Aligned(string column, Control cell)
            {
                columns.TryAdd(column, cell.GlobalPosition.X);
                Check(Math.Abs(cell.GlobalPosition.X - columns[column]) <= 1, $"dropdown {column} column aligns across runs");
            }
            Aligned("month and day", day);
            Aligned("completion time colon", time.GetChild<Label>(1));
            var duration = cells.GetNode<HBoxContainer>("Duration/Time");
            Aligned("duration hours colon", duration.GetChild<Label>(1));
            Aligned("duration minutes colon", duration.GetChild<Label>(3));
            Aligned("ascension", cells.GetNode<Control>("AscensionBadge"));
            Aligned("clock", cells.GetNode<Control>("Duration").GetChild<Control>(0));
            if (cells.GetChildren().OfType<Label>().FirstOrDefault(l => l.Text == "NoSL" || l.Text.StartsWith("SL ")) is { } reloads)
                Aligned("SL status", reloads);
        }
        Check(dots.Count(t => t.Texture != null) == 1 && dots[selectedRow].Texture == picker.GetThemeIcon("radio_checked", "PopupMenu") &&
            dots.All(t => t.Size == dots[0].Size), "only the selected run shows the radio dot in a fixed-width column");
        Check(rows.All(row => new[] { "normal", "disabled", "hover", "pressed", "focus" }.All(state =>
            row.GetThemeStylebox(state) is StyleBoxEmpty or StyleBoxFlat { BorderWidthTop: 0, BorderWidthBottom: 0, BorderWidthLeft: 0, BorderWidthRight: 0 })),
            "dropdown rows have no nested borders, including on hover and keyboard focus");
    }

    private static void CheckUnknownOutline(NMapPointHistoryEntry node)
    {
        var icon = node.GetNode<TextureRect>("%Icon").GetGlobalRect();
        var border = node.GetNode<TextureRect>("%Outline");
        var outline = border.GetGlobalRect();
        Check(border.IsVisibleInTree() && border.Texture != null &&
            outline.Size.X > icon.Size.X * 1.15f && outline.GetCenter().DistanceTo(icon.GetCenter()) < 2,
            $"{node.Name} has a larger centered outline on hover (icon {icon}, outline {outline})");
    }

    private static void CheckMapHighlights(Node[] all, string hovered, string hoveredColor, params (string Name, string Color)[] matches)
    {
        var active = all.OfType<NMapPointHistoryEntry>().Where(n => n.GetNode<TextureRect>("%Outline").Modulate.R > .9f)
            .ToDictionary(n => n.Name.ToString(), n => n.GetNode<TextureRect>("%Outline").SelfModulate);
        Check(active.Count == matches.Length + 1 && active.GetValueOrDefault(hovered) == new Color(hoveredColor) &&
            matches.All(m => active.GetValueOrDefault(m.Name) == new Color(m.Color)),
            $"{hovered} highlights exactly {matches.Length} counterpart nodes in their run colors");
    }

    private static void CheckRunOutlines(Node[] all, string leftNode, string rightNode, string item)
    {
        foreach (var (name, color) in new[] { (leftNode, "dfb35c"), (rightNode, "67c7d8") })
        {
            var node = all.OfType<NMapPointHistoryEntry>().Single(n => n.Name == name);
            var outline = node.GetNode<TextureRect>("%Outline");
            Check(outline.IsVisibleInTree() && outline.SelfModulate == new Color(color) && outline.Modulate.R > .9f &&
                node.GetNode<TextureRect>("%Icon").Scale.X > 1, $"{item} highlights {name} in its acquiring run's color");
        }
    }
    private static IEnumerable<NHoverTipSet> InventoryTips() =>
        Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>().Where(t => t.IsVisibleInTree() &&
            !t.IsQueuedForDeletion() && t.Get(NHoverTipSet.PropertyName._owner).AsGodotObject() is ComparisonInventorySlot);

    private static void CheckInventoryTip(ComparisonInventorySlot slot)
    {
        var tip = InventoryTips().Single();
        Check(tip.Get(NHoverTipSet.PropertyName._owner).AsGodotObject() == slot, $"the hovered {slot.Name} owns the preview");
        Control preview;
        if (slot is ComparisonCardRow card)
        {
            var face = Descendants(tip).OfType<NCard>().Single();
            preview = face.GetParent<Control>();
            Check(face.IsVisibleInTree() && face.Model!.Id == card.CardId && face.Model.CurrentUpgradeLevel == card.Upgrade,
                "the card preview shows the displayed card and its recorded upgrade level");
        }
        else
        {
            preview = tip.GetNode("textHoverTipContainer").GetChild<Control>(0);
            Check(preview.GetNode<Label>("%Title").Text == slot.AccessibilityName &&
                preview.GetNode<TextureRect>("%Icon").Texture == slot.GetChild<TextureRect>(0).Texture &&
                preview.GetNode<RichTextLabel>("%Description").GetParsedText().Length > 0,
                "the relic preview shows its name, icon and description");
        }
        Check(preview.IsVisibleInTree() && slot.GetViewportRect().Encloses(preview.GetGlobalRect()) &&
            !preview.GetGlobalRect().Intersects(slot.GetGlobalRect()),
            $"the preview stays on screen and clear of {slot.Name}");
    }

    private static void CheckRoundedHighlight(Control item)
    {
        var style = (StyleBoxFlat)((PanelContainer)item.GetParent()).GetThemeStylebox("panel");
        Check(style.BorderWidthLeft == 2 && style.BorderWidthTop == 2 && style.CornerRadiusTopLeft == 6 && style.CornerRadiusBottomRight == 6,
            item is ComparisonCardRow ? "card highlight has rounded thicker edges" : "relic highlight has rounded thicker edges");
    }
    private static void CheckRouteOrigins(Control screen)
    {
        var firstNodes = Descendants(screen).OfType<NMapPointHistoryEntry>().Where(c => c.Name.ToString().EndsWith("_0")).ToArray();
        Check(firstNodes.Select(c => c.GlobalPosition.X).Distinct().Count() == 1, "leftmost route columns align across acts");
    }
    private static async Task CheckFrozen(Control screen)
    {
        var all = Descendants(screen).ToArray();
        var routes = all.OfType<Control>().Single(c => c.Name == "FrozenRoutes");
        var routeBounds = routes.GetGlobalRect();
        CheckRouteOrigins(screen);
        var content = routes.GetChildren().OfType<Control>().Single();
        Check(Math.Abs(content.GetGlobalRect().GetCenter().X - screen.GetViewportRect().GetCenter().X) < 2, "act titles and routes centered together");
        var back = all.OfType<NBackButton>().Single(c => c.Name == "CloseComparison").GetGlobalRect();
        Check(back.End.X <= content.GlobalPosition.X && back.End.Y <= routeBounds.End.Y + 1 &&
            Math.Abs(back.GetCenter().Y - screen.Size.Y * .24f) <= 2,
            "native Back stays beside the full route at its usual viewport height");
        var picker = all.OfType<RunPicker>().First();
        var pickerPosition = picker.GlobalPosition;
        var scroll = all.OfType<ScrollContainer>().Single(c => c.Name == "ComparisonScroll");
        var card = all.OfType<ComparisonCardRow>().First();
        var cardPosition = card.GlobalPosition;
        scroll.ScrollVertical = 200;
        await Delay(.3);
        Check(scroll.ScrollVertical > 0 && routes.GetGlobalRect() == routeBounds && picker.GlobalPosition == pickerPosition && card.GlobalPosition.Y < cardPosition.Y,
            "scroll moves inventories while routes and header stay fixed");
        await Screenshot("frozen-scrolled");
        scroll.ScrollVertical = 0;
        await Delay(.3);
    }

    private static async Task<Control> Observations(Control screen, string[] files)
    {
        var nodes = Descendants(screen).OfType<Control>().ToArray();
        Control Floor(int i) => nodes.Single(c => c.Name == $"MapHover0_0_{i}" || c.Name == $"SharedMap_0_{i}");
        PanelContainer Room() => Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        Check(nodes.OfType<RunPicker>().All(c => c.TooltipText == ""), "selectors omit tooltips even when reloads are recorded");
        var selector = nodes.OfType<RunPicker>().First();
        selector.EmitSignal(Button.SignalName.Pressed);
        await Delay(.2);
        Check(Descendants(selector.Rows).OfType<Label>().Any(l => l.Text == "SL 1"), "victory dropdown includes the recorded SL count");
        selector.Menu.Hide();
        Move(Floor(1).GetGlobalRect().GetCenter()); await Delay(.5);
        Check(Descendants(Room()).OfType<Button>().Any(c => c.Name == "HpHistoryToggle"), "a healing-only room has an HP history disclosure");
        await Hover(Floor(8), "reload-checkpoint");
        Check(Descendants(Room()).OfType<Label>().Any(l => l.Text == "SL 1"), "floor nine shows the entry reload");
        await Hover(Floor(7), "checkpoint-belts");
        var room = Room();
        var labels = Descendants(room).OfType<Label>().Select(l => l.Text).ToArray();
        Check(!labels.Contains("Entry") && !labels.Contains("Victory"), "checkpoint belts have no Entry or Victory captions");
        var vitals = Descendants(room).OfType<GridContainer>().Single(c => c.Name == "RoomVitals");
        var belts = Descendants(vitals).OfType<NPotionHolder>().Select(h => h.GetParent<NinePatchRect>()).Distinct().ToArray();
        Check(belts.Length == 2 && belts.All(b => b.Modulate.A == 1) && Math.Abs(belts[0].GlobalPosition.X - belts[1].GlobalPosition.X) <= 1,
            "the two recorded belts start in the same column at full opacity");
        for (int i = 0; i < belts.Length; i++)
        {
            var totals = vitals.GetChildren().OfType<Control>().Skip(i * 2 * vitals.Columns).Take(2).ToArray();
            var values = totals.SelectMany(Descendants).OfType<Label>().ToArray();
            var centers = belts[i].GetChildren().OfType<NPotionHolder>().Select(h => h.GetGlobalRect().GetCenter().Y).ToArray();
            Check(values.Length > 0 && totals.All(t => t.GetGlobalRect().End.X <= belts[i].GlobalPosition.X) &&
                values.All(v => centers.All(y => Math.Abs(v.GetGlobalRect().GetCenter().Y - y) <= 1)),
                $"belt {i} slot centers ({string.Join(", ", centers)}) align with totals ({string.Join(", ", values.Select(v => v.GetGlobalRect().GetCenter().Y))})");
        }
        Check(labels.Contains("0:04") && labels.Contains("0:00"), "floor eight splits fight and post-victory time without inventing tenths");
        var slots = Descendants(room).OfType<NPotionHolder>().Select(c => c.Potion?.Model.Title.GetFormattedText() ?? "Empty potion slot").ToArray();
        Check(slots.SequenceEqual(new[] { "Radiant Tincture", "Empty potion slot", "Empty potion slot", "Empty potion slot" }), "entry and victory preserve both belt slots and their order");
        Check(Descendants(room).OfType<NPotionHolder>().All(h => h.GetParent<NinePatchRect>().GetGlobalRect().Encloses(h.GetGlobalRect())),
            "native potion slots fit inside their scaled belt backgrounds");
        var toggle = Descendants(room).OfType<Button>().Single(c => c.Name == "HpHistoryToggle");
        Check(Descendants(room).Single(n => n.Name == "RoomVitals").IsAncestorOf(toggle),
            "turn disclosure is in the vitals grid");
        var hearts = Descendants(vitals).OfType<TextureProgressBar>().Where(t => t.AccessibilityName == "HP").ToArray();
        Check(hearts.Length == 2 && hearts.All(h => h.Modulate.A == 1) && toggle.Size.X >= 40 && toggle.GetGlobalRect().GetCenter().DistanceTo(
            (hearts[0].GetGlobalRect().GetCenter() + hearts[1].GetGlobalRect().GetCenter()) / 2) < 1,
            "the enlarged HP disclosure is centered between two fully opaque hearts");
        await CheckDisclosureHover(toggle, "hp-history-hover");
        foreach (var pressed in new[] { true, false })
            PointerViewport.PushInput(new InputEventMouseButton { Position = toggle.GetGlobalRect().GetCenter(), ButtonIndex = MouseButton.Left, Pressed = pressed }, true);
        await Delay(.4);
        Check(Descendants(room).OfType<Label>().Any(c => c.Text.Contains("−2") && c.IsVisibleInTree()) &&
            !Descendants(room).OfType<Label>().Any(c => c.Text == "Not started" && c.IsVisibleInTree()), "expanded losses omit the final turn without damage");
        await Screenshot("turn-losses");
        Check(Descendants(room).OfType<Label>().Where(l => l.Text.StartsWith("Turn ")).Select(l => l.Text)
            .SequenceEqual(new[] { "Turn 1", "Turn 3" }), "older recordings show only numbered turn totals, without invented hit order");
        var roomHeal = Descendants(room).OfType<Label>().Single(l => l.Text == "Room healing");
        Check(roomHeal.GetParent().GetChild<Label>(1).Text == "+6", "older room healing remains visible without inventing a turn");
        Move(new(20, 20)); await Delay(.4);
        var record = JsonNode.Parse(File.ReadAllText(files.Single(f => Path.GetFileName(f) == "1796546499.run")))!.AsObject();
        await ObservationEdges(screen, record);
        return Floor(7);
    }

    // Synthetic cases absent from the real capture. Work only on the parsed test copy.
    private static async Task ObservationEdges(Control screen, JsonObject record)
    {
        var obs = record["seedline_comparison"]!;
        obs["elapsed_ms"] = 78767L;
        obs["floor_times_ms"] = JsonNode.Parse("[null,null,[13413,16744],19051]");
        var point = record["map_point_history"]![0]![2]!;
        point["rooms"]![0]!["model_id"] = "EVENT.COLORFUL_PHILOSOPHERS";
        const string prefix = "COLORFUL_PHILOSOPHERS.pages.INITIAL.options.";
        point["player_stats"]![0]!["event_choices"] = new JsonArray(new JsonObject
        {
            ["title"] = new JsonObject { ["key"] = prefix + "RED.title", ["table"] = "events" }
        });
        obs["event_menus"] = new JsonArray(new JsonObject
        {
            ["at"] = new JsonArray(0, 2, 0),
            ["options"] = new JsonArray(prefix + "GREEN", prefix + "RED", prefix + "GREEN"),
            ["chosen"] = 1
        });
        RunComparisonScreen.SavedRun Read() => new(JsonSerializationUtility.FromJson<MegaCrit.Sts2.Core.Runs.RunHistory>(record.ToJsonString()).SaveData!);
        var panel = RunComparisonScreen.RoomPanel(Read(), 0, 0, 2, 800);
        screen.AddChild(panel); await Delay(.2);
        var labels = Descendants(panel).OfType<Label>().Select(l => l.Text).ToArray();
        Check(labels.Contains("0:03.3") && labels.Contains("0:02.3"), "new records show tenths for both elapsed intervals");
        Check(labels.Count(l => l.Equals("✓")) == 1 && labels.Count(l => l.Equals("×")) == 2,
            "randomized page marks its chosen option once and keeps duplicate unchosen offers");
        panel.QueueFree();
        obs["event_menus"]![0]!["options"] = new JsonArray(prefix + "RED");
        obs["event_menus"]![0]!["chosen"] = 0;
        panel = RunComparisonScreen.RoomPanel(Read(), 0, 0, 2, 800);
        screen.AddChild(panel);
        Check(!Descendants(panel).OfType<Label>().Any(l => l.Text.Equals("✓") || l.Text.Equals("×")),
            "forced event page omits the entire choice including the native history duplicate");
        panel.QueueFree();
        point["rooms"]![0]!["model_id"] = "EVENT.ENDLESS_CONVEYOR";
        point["player_stats"]![0]!["event_choices"] = new JsonArray();
        const string dish = "ENDLESS_CONVEYOR.pages.ALL.options.";
        const string leave = "ENDLESS_CONVEYOR.pages.GRAB_SOMETHING_OFF_THE_BELT.options.LEAVE";
        obs["event_menus"] = new JsonArray(new[] { "CLAM_ROLL", "CAVIAR", "CLAM_ROLL" }.Select((id, i) => (JsonNode)new JsonObject
        {
            ["at"] = new JsonArray(0, 2, 0),
            ["options"] = new JsonArray(dish + id, i == 0 ?
                "ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF" : leave),
            ["chosen"] = i == 2 ? 1 : 0
        }).ToArray());
        panel = RunComparisonScreen.RoomPanel(Read(), 0, 0, 2, 800);
        screen.AddChild(panel);
        var beltChoices = Descendants(panel).OfType<Label>().Select(l => l.Text).ToArray();
        Check(beltChoices.Count(l => l == "✓") == 2 && beltChoices.Count(l => l == "×") == 1 && !beltChoices.Contains("Leave") &&
            !Descendants(panel).Any(c => c.Name == "ChoiceDivider"), "Endless Conveyor keeps the declined dish but hides unchosen Observe Chef, Leave and dividers");
        panel.QueueFree();
        var fight = obs["combat_hp_loss"]!.AsArray().Single(f => (int)f!["at"]![0]! == 0 && (int)f["at"]![1]! == 7)!;
        record["map_point_history"]![0]![7]!["player_stats"]![0]!["hp_healed"] = 8;
        fight["hp_changes"] = JsonNode.Parse("[[-1,2,-1],[4],[-2],[],[],[]]");
        fight["potion_uses"] = new JsonArray("POTION.RADIANT_TINCTURE");
        obs["potion_belts"] = JsonNode.Parse("""[[8,"entry",["POTION.RADIANT_TINCTURE",null]],[8,"victory",["POTION.RADIANT_TINCTURE",null]]]""");
        var generated = obs["offers"]!.AsArray().OfType<JsonObject>().First(o => o["items"]!.AsArray().Any(i => (string?)i?["type"] == "potion")).DeepClone().AsObject();
        generated["at"] = new JsonArray(0, 7, 0);
        generated["kind"] = "grant";
        var potionItem = generated["items"]!.AsArray().First(i => (string?)i?["type"] == "potion")!.DeepClone();
        potionItem["in_combat"] = true;
        potionItem["value"]!["id"] = "POTION.RADIANT_TINCTURE";
        generated["items"] = new JsonArray(potionItem);
        generated["actions"] = new JsonArray(new JsonObject { ["order"] = 1000, ["result"] = "success", ["items"] = new JsonArray(0) });
        obs["offers"]!.AsArray().Add(generated);
        panel = RunComparisonScreen.RoomPanel(Read(), 0, 0, 7, 800);
        screen.AddChild(panel);
        Descendants(panel).OfType<Button>().Single(b => b.Name == "HpHistoryToggle").EmitSignal(BaseButton.SignalName.Pressed);
        var potionDelta = Descendants(panel).Single(c => c.Name == "PotionChanges");
        Check(Descendants(panel).OfType<NPotionHolder>().Count() == 4 &&
            Descendants(potionDelta).OfType<Label>().Select(l => l.Text).SequenceEqual(new[] { "−", "+" }),
            "using and replacing the same potion retains both belts and both changes");
        Check(Descendants(potionDelta).OfType<Label>().Any(l => l.Text == "+") &&
            !Descendants(Descendants(panel).Single(c => c.Name == "RoomRewards")).OfType<TextureRect>()
                .Any(t => t.AccessibilityName == Descendants(potionDelta).OfType<Label>().Single(l => l.Text == "+").GetParent().GetChild<TextureRect>(1).AccessibilityName),
            "a successful in-combat potion grant appears with the belt changes, not as a reward");
        var hpRows = Descendants(panel).OfType<Label>().Where(l => l.Text.StartsWith("Turn ")).ToDictionary(l => l.Text,
            l => l.GetParent().GetChildren().OfType<Label>().Skip(1).ToArray());
        Check(hpRows["Turn 1"].Select(l => l.Text).SequenceEqual(new[] { "−1", "+2", "−1" }) &&
            hpRows["Turn 2"].Single().Text == "+4" && hpRows["Turn 1"].All(l => l.GetThemeColor("font_color") ==
                new Color(l.Text.StartsWith("+") ? "99df9e" : "ff8a84")), "HP history shows healing-only turns and signed colors in hit order");
        var roomHeal = Descendants(panel).OfType<Label>().Single(l => l.Text == "Room healing");
        Check(roomHeal.GetParent().GetChild<Label>(1).Text == "+2", "room healing excludes the six HP already shown on turns");
        panel.QueueFree();
        var location = generated["at"]!.DeepClone();
        generated["at"] = new JsonArray(0);
        var fallback = Read();
        panel = RunComparisonScreen.RoomPanel(fallback, 0, 0, 7, 800);
        screen.AddChild(panel);
        Check(fallback.Records == null && !fallback.Json.ContainsKey(RunHistoryLabels.ComparisonName) &&
            RunHistoryLabels.IsSeedline(fallback.History) && Descendants(panel).Any(c => c.Name == "RoomHeader"),
            "an invalid offer location drops only comparison records and the vanilla floor remains inspectable");
        panel.QueueFree();
        generated["at"] = location;
        record["map_point_history"] = new JsonArray();
        obs["potion_belts"] = JsonNode.Parse("""[[1,"entry",[null,"POTION.BLOCK_POTION"]]]""");
        obs["winged_boots_floors"] = new JsonArray(2);
        var row = new HBoxContainer();
        screen.AddChild(row);
        RunComparisonScreen.UnvisitedStart(row, Read(), 0);
        Check(Descendants(row).OfType<Label>().Any(l => l.Text == "Last checkpoint · Floor 1 (not visited)") &&
            Descendants(row).OfType<NPotionHolder>().Any(p => p.Potion?.Model.Title.GetFormattedText() == "Block Potion") &&
            !Descendants(row).OfType<NMapPointHistoryEntry>().Any(), "first unvisited checkpoint exposes its belt without a route node");
        var marker = new Line2D();
        row.AddChild(marker);
        RunComparisonScreen.AddBootsMarker(marker, obs, 1, 0, new(50, 10));
        RunComparisonScreen.AddBootsMarker(marker, obs, 2, 1, new(50, 10));
        Check(marker.GetChildCount() == 1 && marker.GetChild<Control>(0).Name == "BootsUse1" &&
            marker.GetChild<Control>(0).GetRect().GetCenter().IsEqualApprox(new(50, 10)), "only the used edge carries a Boots marker at its midpoint");
        row.QueueFree();
    }

    private static int[] RowSizes(IEnumerable<Control> cells) => cells.GroupBy(c => c.GlobalPosition.Y)
        .OrderBy(row => row.Key).Select(row => row.Select(c => c.GlobalPosition.X).Distinct().Count()).ToArray();

    private static void CheckTransformRows(Control panel, params int[] expected)
    {
        var labels = Descendants(panel).OfType<Label>().Where(l => l.Text.Contains(" → ")).ToArray();
        Check(RowSizes(Descendants(panel).OfType<NCard>()).SequenceEqual(expected) && RowSizes(labels).SequenceEqual(expected),
            $"Maul cards and descriptions use matching rows ({string.Join(", ", expected)})");
        Check(labels.All(l => panel.GetGlobalRect().Encloses(l.GetGlobalRect())) &&
            labels.GroupBy(l => l.GlobalPosition.Y).All(row => row.Zip(row.Skip(1)).All(pair =>
                pair.Second.GlobalPosition.X - pair.First.GetGlobalRect().End.X >= 16)),
            "transformation labels fit the panel with clear gaps between them");
    }

    private static (Rect2 Scroll, Rect2 Relics, Rect2 Cards) SoloInventoryBounds(Control screen)
    {
        Rect2 Bounds(string name) => ((Control)screen.FindChild(name, true, false)!).GetGlobalRect();
        return (Bounds("ComparisonScroll"), Bounds("RelicSlots0"), Bounds("CardSlots0"));
    }

    private static void CheckHpLabel(Control screen, string valueName, string roomName, bool above)
    {
        var label = (Label)screen.FindChild(valueName, true, false)!;
        var center = label.GetGlobalRect().GetCenter();
        var room = ((Control)screen.FindChild(roomName, true, false)!).GetGlobalRect();
        var row = label.GetParent().GetParent<Control>().GetGlobalRect();
        var clearance = label.GetThemeFontSize("font_size") / 2;
        var gap = above ? room.Position.Y - center.Y : center.Y - room.End.Y;
        Check(label.HorizontalAlignment == HorizontalAlignment.Center && Math.Abs(center.X - room.GetCenter().X) < 1 &&
            gap >= clearance && center.Y >= row.Position.Y + clearance && center.Y <= row.End.Y - clearance,
            $"{valueName} is centered {(above ? "above" : "below")} {roomName} within its act");
    }

    private static async Task CheckCofferDraws(Control screen)
    {
        async Task Press(string name)
        {
            Click(((Control)screen.FindChild(name, true, false)!).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await Delay(.35);
        }
        await DismissRoom("Potions tab");
        await Press("DecisionTabPotions");
        foreach (var swapped in new[] { false, true })
        {
            if (swapped)
            {
                await Press("DecisionFilter");
                await Press("SwapRuns");
                await WaitForComparison(screen);
            }
            var page = (ScrollContainer)screen.FindChild("DecisionScrollPotions", true, false)!;
            var rows = Descendants(page).OfType<PanelContainer>().Where(r => Is(r, "Offer") &&
                Descendants(r).OfType<Label>().Any(l => l.Name == "PotionVerb")).ToArray();
            string[] verbs = [NoticeText.Comparison("Gained"), NoticeText.Comparison("Auto")];
            Check(rows.Length == 4 && rows.All(r => Descendants(r).OfType<Label>().Where(l => l.Name == "PotionVerb")
                .Select(l => l.Text).SequenceEqual(swapped ? verbs.Reverse() : verbs)),
                "each Coffer draw distinguishes the pickup from the automatic grant");
            var row = rows.Single(r => Descendants(r).OfType<Label>().Any(l => l.Text == (swapped ? "20" : "19")));
            page.ScrollVertical += Mathf.RoundToInt(row.GetGlobalRect().GetCenter().Y - page.GetGlobalRect().GetCenter().Y);
            await Screenshot(swapped ? "coffer-swapped-filtered" : "coffer-pickups");
            await CheckOfferTip(row, swapped ? "offer-auto-swapped" : "offer-auto", "Offers differ. Choices can’t be compared.");
            string Description() => Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
                .Single(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion()).GetNode("textHoverTipContainer")
                .GetChild<Control>(0).GetNode<RichTextLabel>("%Description").GetParsedText();
            var icon = Descendants(row).OfType<TextureRect>().First(t => t.Name == "DecisionPotionIcon");
            Move(icon.GetGlobalRect().GetCenter());
            await Screenshot(swapped ? "coffer-dexterity" : "coffer-cure");
            Check(Description().Contains($"{(swapped ? 18 : 19)} {NoticeText.Comparison("Gained")} – {(swapped ? 19 : 20)} {NoticeText.Comparison("Used")}"),
                "the first potion links to its later use on the same run");
        }
    }

    private static async Task CheckDecisionNotices(Control screen, string scenario)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        async Task Press(string name)
        {
            Click(At(name).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await Delay(.3);
        }
        string[] Labels(string name) => Descendants(At(name)).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToArray();
        await DismissRoom("Cards tab");
        if (scenario == "build-warning")
        {
            // A tall room pinned from Inventory must still leave the history notice visible on every tab.
            Click(At("SharedMap_0_0").GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.3);
            foreach (var panel in At("PinnedRooms").GetChildren())
                RoomScroll(panel).GetChild<Control>(0).CustomMinimumSize = new(0, screen.Size.Y);
            await Delay(.2);
        }
        await Press("DecisionTabCards");
        var notices = Labels("DecisionNotices");
        await Press("DecisionTabPotions");
        if (scenario == "transform-ordinals")
        {
            await Screenshot("decisions-empty");
            CheckHeartPlacement(screen);
            var back = At("CloseComparison").GetGlobalRect();
            Check(Math.Abs(back.GetCenter().Y - screen.Size.Y * .24f) <= 2 && back.End.Y <= At("DecisionTabCards").GlobalPosition.Y,
                "Back keeps its usual height and clears the tabs on a one-act route");
            Check(Labels("DecisionScrollPotions") is [var empty] && empty == NoticeText.Comparison("Nothing to compare"),
                "a pair without potion activity does not claim agreement");
            await Press("DecisionTabRooms");
            var shop = At("SharedMap_0_3");
            Move(shop.GetGlobalRect().GetCenter());
            await Screenshot("decisions-shared-shop");
            var box = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
            var shops = box.GetChildren().Cast<Control>().ToArray();
            Check(shops.Length == 2 && shops.All(panel => RoomFloorLabel(panel).Text == "4" &&
                !panel.GetGlobalRect().Intersects(shop.GetGlobalRect()) && screen.GetGlobalRect().Encloses(panel.GetGlobalRect())) &&
                Mathf.IsEqualApprox(box.GlobalPosition.Y, RoomDetailsBox.ViewportMargin) &&
                box.GetGlobalRect().End.Y > At("ComparisonBar").GlobalPosition.Y && shop.GetViewport().GuiGetHoveredControl() == shop,
                "both shop previews start at the top on a short route and leave their shared node clickable");
            var stock = RoomScroll(shops[0]);
            Check(shops.All(RoomFitsWithoutScrolling),
                "stock that fits on screen needs no scrolling to clear the tabs");
            // Simulate a receipt taller than the normal room preview limit.
            stock.GetChild<Control>(0).CustomMinimumSize = new(0, screen.Size.Y);
            await Delay(.2);
            var inside = stock.GetGlobalRect().GetCenter();
            Move(inside);
            await Delay(.2);
            Click(inside, MouseButton.WheelDown);
            await Delay(.2);
            Check(stock.ScrollVertical > 0 && screen.GetGlobalRect().Encloses(box.GetGlobalRect()),
                "oversized shop stock can still scroll within the screen");
            await DismissRoom("Cards tab");
            await Press("DecisionTabCards");
            await Press("DecisionFilter");
            Check(Labels("DecisionScrollCards") is [var filtered] && filtered == NoticeText.Comparison("No recorded differences"),
                "filtering an identical offer explains why Cards is empty");
            return;
        }
        if (scenario == "potion-grants")
        {
            Check(notices.Length == 0 && !At("DecisionNotices").Visible,
                "different end floors leave no notice or reserved space on Cards and Potions");
            Check(Descendants(At("DecisionScrollPotions")).OfType<Label>().Single(l =>
                l.Text == NoticeText.Comparison("Acquisition")).GlobalPosition.X > screen.Size.X / 2,
                "acquisition stays on the right when there are no uses");
        }
        else Check(notices is [var warning] && warning == NoticeText.Comparison("Incomplete history"),
            "only the incomplete run has a history notice");
        await Press("DecisionFilter");
        await Screenshot("decision-notices");
        Check(Labels("DecisionNotices").SequenceEqual(notices), "the same notices remain visible after switching tabs and filtering");
        var bar = At("ComparisonBar").GetGlobalRect();
        Check(Math.Abs(bar.GetCenter().X - screen.GetGlobalRect().GetCenter().X) <= 1,
            "comparison icons stay centered with or without a notice");
        if (scenario == "potion-grants")
        {
            await Press("DecisionTabRooms");
            Check(!At("DecisionNotices").Visible, "unequal ends leave no notice on filtered Rooms");
            return;
        }
        var coverage = At("DecisionNotices").GetGlobalRect();
        Check(screen.GetGlobalRect().Encloses(coverage) && coverage.Position.Y >= At("DecisionScrollPotions").GetGlobalRect().End.Y,
            "the incomplete history notice stays below the list");
        var pins = At("PinnedRooms").GetGlobalRect();
        Check(pins.End.Y <= coverage.Position.Y && pins.Position.Y >= bar.End.Y,
            $"tall pins stay between the icons and the notice (pins {pins}, notice {coverage})");
        At("PinnedRooms").GlobalPosition = new(bar.End.X + 10, bar.Position.Y);
        Move(At("DecisionFilter").GetGlobalRect().GetCenter());
        await Screenshot("decisions-filter-blocked");
        Check(PointerViewport.GuiGetHoveredControl() == At("DecisionFilter") &&
            !Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>().Any(t => t.IsVisibleInTree()),
            "the filter tip stays hidden when two pins fill the gap to its right");
    }

    private static readonly Color LeftPick = new("dfb35c");
    private static readonly Color RightPick = new("67c7d8");
    private static readonly Color SharedPickOutline = new("9ca6b2");
    private static readonly Color RemovedIcon = new(1, 1, 1, .45f);

    private static float OpacityWithin(Control item, Control container)
    {
        var opacity = item.SelfModulate.A * container.Modulate.A;
        for (var node = item; node != container; node = node.GetParent<Control>()) opacity *= node.Modulate.A;
        return opacity;
    }

    private static TextureRect? Mark(Control row) => row.FindChild("DecisionMark", true, false) as TextureRect;
    private static bool Is(Control row, string kind) => Mark(row)?.AccessibilityName == NoticeText.Comparison(kind);
    private static async Task CheckOfferTip(Control row, string name, string meaning)
    {
        Move(Mark(row)!.GetGlobalRect().GetCenter());
        await Screenshot(name);
        var panel = Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
            .Single(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion()).GetNode("textHoverTipContainer").GetChild<Control>(0);
        Check(Is(row, "Offer") && panel.GetNode<RichTextLabel>("%Description").GetParsedText() == NoticeText.Comparison(meaning) &&
            !panel.GetGlobalRect().Intersects(row.GetGlobalRect()), $"{name} explains the choice without covering the offer");
        Move(new(20, 20));
    }

    private static bool Outlined(PanelContainer frame, Color? color) => frame.GetThemeStylebox("panel") is StyleBoxFlat style &&
        (color == null ? style.BorderWidthLeft == 0 :
            style.BorderColor == color && style.BorderWidthLeft >= 2 && style.CornerRadiusTopLeft > 0);
    private static float[] CardPositions(Control row) => Descendants(row).OfType<Control>()
        .Where(c => c.Name == "DecisionCardIcon").Select(c => c.GlobalPosition.X).ToArray();

    private static bool NeutralItemDot(Label label) => label.Text == "·" &&
        label.GetThemeColor("font_color") == new Color("89929c") && label.GetThemeFontSize("font_size") == 17;

    private static async Task CheckUnclaimedCards(Control screen)
    {
        await DismissRoom("Cards tab");
        foreach (var swapped in new[] { false, true })
        {
            var button = (Control)screen.FindChild(swapped ? "SwapRuns" : "DecisionTabCards", true, false)!;
            Click(button.GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await WaitForComparison(screen);
            var page = (ScrollContainer)screen.FindChild("DecisionScrollCards", true, false)!;
            var floor = Descendants(page).OfType<Label>().Single(l => l.Text == "19" &&
                l.Name == (swapped ? "DecisionFloorLeft" : "DecisionFloorRight"));
            var row = (Control)floor.FindParent("DecisionRow*");
            page.ScrollVertical = Mathf.RoundToInt(floor.GlobalPosition.Y - page.GlobalPosition.Y - 150);
            await Screenshot(swapped ? "unclaimed-cards-swapped" : "unclaimed-cards");
            var labels = Descendants(row).OfType<Label>().ToArray();
            var unopened = labels.Single(l => l.Text == NoticeText.Comparison("Unopened"));
            var skip = labels.Single(l => l.Text == NoticeText.Comparison("Skip"));
            var uppercut = labels.Single(l => l.Text == SaveUtil.CardOrDeprecated(new("CARD", "UPPERCUT")).Title);
            var ordinary = (Control)Descendants(page).OfType<Label>().Single(l => l.Name == "DecisionFloorLeft" && l.Text == "17")
                .FindParent("DecisionRow*");
            Check(Descendants(page).OfType<Label>().Count(l => l.Text == unopened.Text) == 1 &&
                CardPositions(ordinary).SequenceEqual(CardPositions(row)) &&
                Descendants(ordinary).OfType<Label>().Single(l => l.Text == skip.Text).GlobalPosition.X == skip.GlobalPosition.X,
                "only the unopened reward shows the label, without shifting neighboring cards or Skip");
            Check(Is(row, "Choice") && row.Size.Y == 40 && labels.Count(l => l.Text == "19") == 2 &&
                labels.All(l => l.Text != NoticeText.Comparison("Unclaimed") && l.GetLineCount() == 1 &&
                    Math.Abs(l.GetGlobalRect().GetCenter().Y - row.GetGlobalRect().GetCenter().Y) <= 1) &&
                uppercut.GlobalPosition.X < unopened.GlobalPosition.X && unopened.GetGlobalRect().End.X < skip.GlobalPosition.X,
                "Uppercut versus Unopened shows a cross on one row with both visits and Skip");
            var color = swapped ? LeftPick : RightPick;
            Check(Outlined(uppercut.GetParent().GetParent<PanelContainer>(), swapped ? RightPick : LeftPick) &&
                Outlined(unopened.GetParent<PanelContainer>(), color) && unopened.GetThemeColor("font_color") == color &&
                unopened.Modulate.A == 1 && skip.Modulate.A == .6f && Outlined(skip.GetParent<PanelContainer>(), null),
                "Uppercut and Unopened follow their runs while Skip stays unselected");
            if (swapped)
            {
                Click(((Control)screen.FindChild("DecisionFilter", true, false)!).GetGlobalRect().GetCenter());
                Move(new(20, 20));
                await Delay(.3);
            }
            var variant = (Control)Descendants(page).OfType<Label>().Single(l => l.IsVisibleInTree() && l.Text == "28" &&
                l.Name == (swapped ? "DecisionFloorRight" : "DecisionFloorLeft")).FindParent("DecisionRow*");
            page.ScrollVertical += Mathf.RoundToInt(variant.GlobalPosition.Y - page.GlobalPosition.Y - 70);
            await Delay(.3);
            await CheckOfferTip(variant, swapped ? "offer-match-swapped" : "offer-match", "Offers differ. Choices match.");
        }
        var card = new DecisionComparison.CardOption("card", "card", "Card", false);
        var skipOption = new DecisionComparison.CardOption("alternative/Skip", "skip", "Skip", false);
        var left = new DecisionComparison.Detail(0, Cards: [card, skipOption]) { Unopened = true };
        var right = new DecisionComparison.Detail(0, Cards: [card, skipOption with { Picked = true }]);
        foreach (var other in new[] { right, left })
        {
            var row = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Cards, DecisionComparison.Difference.Match,
                19, "", 19, "", left, other), 0, [], []);
            Check(Is(row, "Match") && Descendants(row).OfType<Label>().Count(l => l.Name.ToString().StartsWith("DecisionFloor")) == 2 &&
                Outlined((PanelContainer)row.FindChild("DecisionSkipFrame", true, false)!, other.Unopened ? null : RightPick) &&
                Outlined((PanelContainer)row.FindChild("DecisionUnopenedFrame", true, false)!,
                    other.Unopened ? SharedPickOutline : LeftPick),
                "the tick keeps Unopened and explicit Skip on one row with their own outlines");
            row.Free();
        }
        var unresolved = NoticeText.Comparison("Unresolved");
        var pending = RunComparisonScreen.DecisionRow(new(DecisionComparison.Section.Cards, DecisionComparison.Difference.Unknown,
            19, "", 21, "", left, new(0, Cards: [card], Status: unresolved)), 0, [], []);
        var status = Descendants(pending).OfType<Label>().Single(l => l.Text == unresolved);
        Check(Descendants(status.GetParent()).OfType<Label>().Any(l => l.Name == "DecisionFloorRight" && l.Text == "21") &&
            Descendants(pending).OfType<Label>().Single(l => l.Text == NoticeText.Comparison("Skip")).Modulate.A == .6f,
            "an unfinished reward keeps its status beside its own floor and does not select Skip");
        pending.Free();
    }

    private static async Task CheckWing(Control screen, string sacrifice)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        Click(At("DecisionTabCards").GetGlobalRect().GetCenter());
        await Delay(.4);
        foreach (var swapped in new[] { false, true })
        {
            if (swapped)
            {
                Click(At("SwapRuns").GetGlobalRect().GetCenter());
                await WaitForComparison(screen);
            }
            Move(new(20, 20));
            var page = (ScrollContainer)At("DecisionScrollCards");
            var rows = Descendants(page).OfType<PanelContainer>().Where(r => r.Name.ToString().StartsWith("DecisionRow")).ToArray();
            var side = swapped ? "DecisionFloorRight" : "DecisionFloorLeft";
            PanelContainer Floor(string floor) => rows.Single(r => (r.FindChild(side, true, false) as Label)?.Text == floor);
            var chosen = Floor("23");
            page.ScrollVertical = Mathf.RoundToInt(chosen.GlobalPosition.Y - page.GlobalPosition.Y - 150);
            await Screenshot(swapped ? "wing-right" : "wing-left");
            var actions = Descendants(page).OfType<Label>().Where(l => l.Name == "DecisionSacrifice").ToArray();
            var action = (Label)chosen.FindChild("DecisionSacrifice", true, false)!;
            Label Skip(Control row) => Descendants(row).OfType<Label>().Single(l => l.Text == NoticeText.Comparison("Skip"));
            var skip = Skip(chosen);
            Check(action.GetThemeColor("font_color") == (swapped ? RightPick : LeftPick) && action.Modulate.A == 1 &&
                skip.GetThemeColor("font_color") == (swapped ? LeftPick : RightPick) && skip.Modulate.A == 1 &&
                actions.All(l => l.Text == sacrifice && l.GlobalPosition.X == action.GlobalPosition.X && l.GetGlobalRect().End.X < skip.GlobalPosition.X),
                $"chosen and unused {sacrifice} align before Skip with independent run colors ({action.Text})");
            var ordinary = Floor("7");
            var matched = Floor("25");
            var unused = (Label)matched.FindChild("DecisionSacrifice", true, false)!;
            Check(Is(chosen, "Match"), "a sacrifice matches the other run's plain skip while both actions remain visible");
            Check(unused.Modulate.A == .6f && Skip(matched).Modulate == unused.Modulate && Skip(ordinary).Modulate == unused.Modulate &&
                Is(matched, "Match"),
                "unused Sacrifice leaves a match and unselected Skip is equally dim with or without the relic");
            Check(CardPositions(chosen).Length == 3 && CardPositions(chosen).SequenceEqual(CardPositions(ordinary)) && chosen.Size.Y == ordinary.Size.Y &&
                page.FindChild("RerollArrow", true, false) == null, "a one-sided sacrifice keeps the ordinary card columns and row height");
        }
        Click(At("DecisionFilter").GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("wing-filtered");
        var remaining = Descendants(At("DecisionScrollCards")).OfType<Label>()
            .Where(l => l.Name == "DecisionFloorRight").Select(l => l.Text).ToArray();
        Check(!remaining.Contains("23") && !remaining.Contains("25") && !remaining.Contains("30") &&
            remaining.Contains("19") && remaining.Contains("35"),
            "filtering hides sacrifice versus plain skip on identical offers but keeps different offers and picks");

        Click(At("DecisionTabRooms").GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Delay(.4);
        var rewards = (ScrollContainer)At("DecisionScrollRooms");
        var note = NoticeText.Comparison(RunComparisonOffer.HopperEscape);
        var label = Descendants(rewards).OfType<Label>().Single(l => l.Text == note);
        var row = (Control)label.FindParent("DecisionRow*");
        rewards.ScrollVertical = Mathf.RoundToInt(row.GlobalPosition.Y - rewards.GlobalPosition.Y - 150);
        await Screenshot("hopper-escape-rewards");
        var number = (Label)row.FindChild("DecisionFloorRight", true, false)!;
        Check(number.Text == "19" && Is(row, "Result") && row.GetGlobalRect().Encloses(label.GetGlobalRect()),
            "the escape explains the missing combat gold on the differing Hopper result");
        Move(number.GetGlobalRect().GetCenter());
        await Screenshot("hopper-escape-room", .4);
        var room = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails/RoomPanel1");
        var explanation = Descendants(room).OfType<Label>().Single(l => l.Text == note);
        Check(room.GetGlobalRect().Encloses(explanation.GetGlobalRect()), "the escape note fits in the room detail");
    }

    private static PanelContainer[] Choices(Control row) => Descendants(row).OfType<PanelContainer>()
        .Where(p => p.Name.ToString().StartsWith("DecisionChoice")).ToArray();

    private static Control[] EventSteps(Control screen, string title) =>
        Descendants(screen.FindChild("DecisionScrollRooms", true, false)!).OfType<Label>()
            .Where(l => l.Name == "DecisionSubject" && l.Text == title).Select(l => l.GetParent().GetParent<Control>()).ToArray();

    private static async Task CheckBridgeFilter(Control screen)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        async Task Press(string name)
        {
            Click(At(name).GetGlobalRect().GetCenter());
            Move(new(20, 20));
            await Delay(.4);
        }
        Control[] Steps() => EventSteps(screen, RunComparisonScreen.DecisionName("EVENT.SLIPPERY_BRIDGE"));
        await Press("DecisionTabRooms");
        var steps = Steps();
        var list = (ScrollContainer)At("DecisionScrollRooms");
        list.ScrollVertical = Mathf.RoundToInt(steps[0].GlobalPosition.Y - list.GlobalPosition.Y - 140);
        await Screenshot("bridge-different-cards");
        var shared = Choices(steps[0]);
        var split = Choices(steps[1]);
        var hold = shared[1].GlobalPosition.X;
        Check(steps.Length == 2 && Is(steps[0], "Match") && Is(steps[1], "Offer") && split.Length == 3 &&
            split[0].GlobalPosition.X == split[1].GlobalPosition.X && split[0].GetGlobalRect().End.Y < split[1].GlobalPosition.Y &&
            shared[0].Size.X > Math.Max(split[0].Size.X, split[1].Size.X) && split[2].GlobalPosition.X == hold,
            "the wider matched card sets the Hold On column beside the two stacked removals");
        await Press("DecisionFilter");
        await Screenshot("bridge-filtered");
        Check(Steps() is [var remaining] && Is(remaining, "Offer") && Choices(remaining)[2].GlobalPosition.X == hold,
            "hiding the widest Bridge prompt leaves Hold On in its original column");
    }

    private static void CheckRepeatedChoices(Control screen, string id, int count)
    {
        var title = RunComparisonScreen.DecisionName("EVENT." + id);
        var rows = EventSteps(screen, title);
        var choices = rows.Select(Choices).ToArray();
        Check(rows.Length == count && rows.All(row => Mark(row) != null) && choices.All(pair => pair.Length == 2 &&
            Math.Abs(pair[0].GetGlobalRect().GetCenter().Y - pair[1].GetGlobalRect().GetCenter().Y) <= 1 &&
            pair[0].GetGlobalRect().End.X < pair[1].GlobalPosition.X) &&
            choices.All(pair => pair[0].GlobalPosition.X == choices[0][0].GlobalPosition.X &&
                pair[1].GlobalPosition.X == choices[0][1].GlobalPosition.X),
            $"{title} has {count} decision rows with both choices aligned independently of item widths " +
            $"({string.Join(", ", choices.Select(pair => string.Join("/", pair.Select(p => p.GlobalPosition.X))))})");
    }

    private static async Task CheckDecisions(Control screen, RunPicker[] picks, string scenario)
    {
        var longPair = scenario == "decisions-long";
        await WaitForComparison(screen);
        static async Task WaitForIconReset(params Control[] icons)
        {
            var deadline = Stopwatch.StartNew();
            while (icons.FirstOrDefault(icon => icon.Scale != Vector2.One) is { } pending)
            {
                if (deadline.Elapsed > TimeSpan.FromSeconds(2))
                    throw new TimeoutException($"{pending.AccessibilityName} did not return to normal size (scale {pending.Scale})");
                await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
            }
        }
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        void Hover(string name) => Move(At(name).GetGlobalRect().GetCenter());
        var state = (Button)At("InventoryTab");
        var filter = (Button)At("DecisionFilter");
        var feedback = (Label)At("DecisionFeedback");
        var heart = At("HpTrend");
        IEnumerable<NHoverTipSet> Tips() => Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
            .Where(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
        async Task HoverItem(TextureRect icon, TextureRect? linked = null)
        {
            Move(icon.GetGlobalRect().GetCenter());
            var deadline = Stopwatch.StartNew();
            // The hover tip appears before the icon tween finishes. Check its bounds at full size.
            while (true)
            {
                var scale = icon.Scale;
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var tips = Tips().ToArray();
                if (scale.X > 1 && icon.Scale == scale && (linked == null || linked.Scale.X > 1) &&
                    tips.Length == 1 && tips[0].GetNode("textHoverTipContainer").GetChildCount() > 0) return;
                if (deadline.Elapsed > TimeSpan.FromSeconds(2))
                    throw new TimeoutException($"Hovering {icon.AccessibilityName} at {icon.GetGlobalRect()}: " +
                        $"hovered {PointerViewport.GuiGetHoveredControl()?.GetPath()}, scale {icon.Scale}, " +
                        $"linked scale {linked?.Scale}, visible tip sets {tips.Length}");
            }
        }
        async Task HoverTab(Button tab, string label)
        {
            Move(tab.GetGlobalRect().GetCenter());
            await Delay(.25);
            Check(PointerViewport.GuiGetHoveredControl() == tab && !Tips().Any() &&
                tab.TooltipText == "" && tab.AccessibilityName == NoticeText.Comparison(label),
                $"{label} keeps its accessible name without showing a tip");
        }
        async Task CheckFilterTip(string shot, bool inventorySelected = false)
        {
            var bounds = filter.GetGlobalRect();
            var before = feedback.GetGlobalRect();
            Move(bounds.GetCenter());
            await Screenshot(shot);
            var panel = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            var description = panel.GetNode<RichTextLabel>("%Description");
            var tip = panel.GetGlobalRect();
            var expectedTip = NoticeText.Comparison(inventorySelected ? "Not yet supported" : "Differences only");
            Check(filter.TooltipText == "" && filter.AccessibilityName == NoticeText.Comparison("Differences only") &&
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
        string[] pages = ["Cards", "Potions", "Rooms"];
        Button Tab(string id) => (Button)At("DecisionTab" + id);
        Button[] tabs = [state, .. pages.Select(Tab)];
        void CheckTabArc(Button selected, bool filtered)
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
        Button[] controls = [.. tabs, filter];
        var bar = At("ComparisonBar").GetGlobalRect();
        var positions = controls.Select(b => b.GetGlobalRect()).ToArray();
        Check(Descendants(At("ComparisonBar")).OfType<Button>().SequenceEqual(controls) &&
            controls.All(b => b.IsVisibleInTree() && b.Icon != null && b.Text == "" && b.GetGlobalRect().GetCenter().Y == bar.GetCenter().Y) &&
            positions.Zip(positions.Skip(1)).All(p => p.First.End.X <= p.Second.Position.X) &&
            Math.Abs((positions[0].Position.X + positions[^1].End.X) / 2 - screen.GetGlobalRect().GetCenter().X) <= 1 &&
            heart.GetGlobalRect().End.Y < bar.Position.Y && At("FrozenRoutes").GetGlobalRect().End.Y <= bar.Position.Y,
            "five icons form one centered row below the route");
        Check(state.Icon == ((Button)At("LeftRun")).Icon && tabs.All(t => t.ButtonPressed == (t == state) && t.Size == state.Size) &&
            filter.Disabled && filter.GetThemeColor("icon_disabled_color").A == .45f && filter.Size.X == filter.Size.Y,
            "the shared character selects inventory and dims the disabled square funnel to 45%");
        Check(!feedback.Visible, "Inventory has no experimental notice");
        await CheckFilterTip("inventory-filter-tip", inventorySelected: true);
        Click(filter.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await Screenshot("inventory-final");
        Check(!filter.ButtonPressed && state.ButtonPressed, "the funnel cannot filter inventory");
        await HoverTab(state, "Inventory");
        CheckTabArc(state, false);
        string[] Inventory() => Descendants(At("InventoryBody")).Select(node => node switch
        {
            ComparisonCardRow c => $"{c.CardId}/{c.Upgrade}/{c.Amount}",
            ComparisonRelicSlot r => r.RelicId.ToString(),
            _ => null
        }).OfType<string>().ToArray();
        var final = Inventory();
        var boss = At("SharedMap_0_16").GetGlobalRect().GetCenter();
        Click(boss);
        await WaitForComparison(screen);
        var entry = Inventory();
        Check(!entry.SequenceEqual(final), "selected inventory differs from the final inventory");
        Click(boss, MouseButton.Right);
        await Delay(.4);
        var pin = screen.GetNode("PinnedRooms/RoomPanel0");
        Check(At("SharedMap_0_16").GetCursorShape() == Control.CursorShape.Help &&
            Descendants(screen).OfType<ComparisonButton>().All(b => b.GetCursorShape() == Control.CursorShape.Arrow),
            "route nodes use inspect while tabs, disabled filter, floor, pins and other actions keep the game pointer");
        var frame = At("RouteSelection").GetGlobalRect();
        var inventory = (ScrollContainer)At("ComparisonScroll");
        ScrollContainer Page(string id) => (ScrollContainer)At("DecisionScroll" + id);
        var list = Page("Cards");
        async Task SwitchTo(string id)
        {
            Click(Tab(id).GetGlobalRect().GetCenter());
            await Delay(.25);
            list = Page(id);
            Check(feedback.IsVisibleInTree() && pages.All(p => Tab(p).ButtonPressed == (p == id) && Page(p).Visible == (p == id)) &&
                !Tips().Any() && !NGame.Instance!.HoverTipsContainer!.HasNode("RoomDetails"),
                $"selecting {id} leaves just its page active with no stale preview");
        }
        var route = At("FrozenRoutes").GetGlobalRect();
        void ToggleCards() => Click((inventory.Visible ? Tab("Cards") : state).GetGlobalRect().GetCenter());
        bool On() => list.IsVisibleInTree() && !inventory.Visible && !filter.Disabled && !state.ButtonPressed &&
            pages.All(id => Tab(id).ButtonPressed == (Page(id) == list));
        var inventoryTop = inventory.GlobalPosition.Y;
        Hover("HpTrend");
        await Delay(.3);
        Check(At("HpChart0").Visible && heart.GetCursorShape() == Control.CursorShape.Arrow,
            "the hover-only HP chart appears before decisions and keeps the game pointer");
        await HoverTab(Tab("Cards"), "Cards");
        Check(!list.Visible && inventory.Visible && !At("HpChart0").Visible, "hover alone does not open the list");
        Tab("Cards").GrabFocus();
        Hover("DecisionFilter");
        await Delay(.2);
        Check(Tips().Any(), "the disabled filter tip is open before activating the focused tab");
        foreach (var down in new[] { true, false })
            PointerViewport.PushInput(new InputEventAction { Action = MegaInput.select, Pressed = down }, true);
        await Delay(.4);
        Check(On() && feedback.IsVisibleInTree() && !Tips().Any(), "activating Cards clears the Inventory tip under a stationary pointer");
        Check(filter.IsVisibleInTree() && !filter.ButtonPressed &&
            At("FrozenRoutes").GetGlobalRect() == route && screen.GetNode("PinnedRooms/RoomPanel0") == pin,
            "the list replaces inventories without moving the route or losing the pin");
        Check(At("ComparisonBar").GetGlobalRect() == bar && inventoryTop == list.GlobalPosition.Y &&
            controls.Select(b => b.GetGlobalRect()).SequenceEqual(positions) && bar.End.Y <= At("PinnedRooms").GlobalPosition.Y,
            "opening Cards keeps all five icons fixed above rooms pinned from inventory");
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
        await SwitchTo("Potions");
        await SwitchTo("Rooms");
        await SwitchTo("Cards");
        Check(screen.GetNode("PinnedRooms/RoomPanel0") == pin, "changing tabs retains the pinned room");
        await CheckFilterTip("decisions-filter-tip");
        float FilterEdge() => BrightnessAt(filter.GetGlobalTransform() * new Vector2(filter.Size.X / 2, 1));
        var hoverEdge = FilterEdge();
        if (scenario == "decisions")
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
            // A pin just below the bar can still catch the bottom of the native tip.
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
        else Click(boss, MouseButton.Right);
        await Delay(.3);
        Check(!screen.HasNode("PinnedRooms") && On(), "rooms can still be unpinned while decisions are open");
        await CheckFilterTip("decisions-filter-hover");
        Move(new(20, 20));
        var caption = feedback.GetGlobalRect();
        foreach (var control in controls)
        {
            control.GrabFocus();
            await Delay(.2);
            Check(control.HasFocus() && (control == filter
                ? Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetNode<RichTextLabel>("%Description").GetParsedText() == filter.AccessibilityName
                : !Tips().Any()), $"{control.Name} takes focus and only the funnel shows a tip");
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
        PanelContainer[] PageRows(string id) => Descendants(Page(id)).OfType<PanelContainer>()
            .Where(r => r.Name.ToString().StartsWith("DecisionRow")).ToArray();
        PanelContainer[] Rows() => pages.SelectMany(PageRows).ToArray();
        static bool RoomIcon(TextureRect t) => t.Name == "DecisionRoom" || t.GetParent().Name == "DecisionSources";
        static bool ItemIcon(Control c) => c.Name == "DecisionPotionIcon" || c.Name == "DecisionRelicIcon";
        string[] Values(Control row) => Descendants(row).OfType<Control>().Where(c => c is Label || ItemIcon(c) || c.Name == "TrashMark")
            .Select(c => c is Label label ? label.Text : c.AccessibilityName).ToArray();
        var headbutt = SaveUtil.CardOrDeprecated(new("CARD", "HEADBUTT")).Title;
        var eye = SaveUtil.CardOrDeprecated(new("CARD", "EVIL_EYE")).Title;
        var stampede = SaveUtil.CardOrDeprecated(new("CARD", "STAMPEDE")).Title;
        var impervious = SaveUtil.CardOrDeprecated(new("CARD", "IMPERVIOUS")).Title;
        var leftColor = new Color("dfbb72");
        var rightColor = new Color("82cbd8");
        bool Tinted(Control row, string value, Color color) => Descendants(row).OfType<Label>()
            .Any(l => l.Text == value && l.GetThemeColor("font_color") == color);
        bool Framed(Control row, string value, Color? color) => Descendants(row).OfType<Label>().Any(l =>
            l.Text == value && l.GetParent().GetParent() is PanelContainer frame && Outlined(frame, color) &&
            (color != null || ((Control)l.GetParent()).Modulate.A < 1));
        Control CardRow() => Rows().Single(row => Values(row).Contains(headbutt) && Values(row).Contains(eye));
        var bottom = list.GetGlobalRect().End.Y;
        var rows = Rows();
        void CheckDecisionLayout(PanelContainer[] laidOutRows)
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
        CheckDecisionLayout(rows);
        (float X, float Width)[] LaneBounds(string id) => Page(id).GetChild<HBoxContainer>(0).GetChildren()
            .OfType<VBoxContainer>().Select(lane => (lane.GlobalPosition.X, lane.Size.X)).ToArray();
        var originalLanes = pages.ToDictionary(id => id, LaneBounds);
        var cardCenter = Page("Cards").GetChild<Control>(0).GetGlobalRect().GetCenter().X;
        Check(PageRows("Cards").All(r => Math.Abs(r.GetGlobalRect().GetCenter().X - cardCenter) <= 1),
            "card offers are centered in the scrollable area");
        var roomList = Page("Rooms").GetChild<HBoxContainer>(0);
        var columnWidth = (roomList.Size.X - roomList.GetThemeConstant("separation")) / 2;
        Check(originalLanes["Rooms"].Length == 2 && originalLanes["Rooms"].All(l => Math.Abs(l.Width - columnWidth) <= 1),
            "Rooms keeps two equal full-width columns");
        (float Width, float Third, float Half) CheckPotionTables()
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
        CheckPotionTables();
        IEnumerable<float> VerbWidths() => Descendants(Page("Potions")).OfType<Control>()
            .Where(c => c.Name == "PotionVerb").Select(c => c.Size.X);
        var verbWidth = VerbWidths().Distinct().SingleOrDefault();
        var cardsScroll = list.GetVScrollBar().Visible;
        const int rowHeight = 40;
        Check(pages.All(id => PageRows(id).Min(r => r.Size.Y) == rowHeight),
            "all three tabs share the same single-line row height");
        var singleOffer = PageRows("Cards").First(r => r.Size.Y == rowHeight);
        Check(Descendants(singleOffer).OfType<PanelContainer>().Where(p => p.Name == "DecisionCardFrame" || p.Name == "DecisionSkipFrame" || p.Name == "DecisionUnopenedFrame")
            .All(p => Math.Abs(p.GetGlobalRect().GetCenter().Y - singleOffer.GetGlobalRect().GetCenter().Y) <= 1),
            "single-line card choices and Skip are vertically centered in the row");
        void CheckTotals(string tab, int total, int matches)
        {
            var items = PageRows(tab);
            Check(items.Length == total && items.Count(r => Is(r, "Match")) == matches,
                $"{tab} shows {total} rows with {matches} matches");
        }
        if (scenario == "decisions")
        {
            CheckTotals("Cards", 26, 14);
            CheckTotals("Potions", 23, 4);
            CheckTotals("Rooms", 36, 17);
            Check(PageRows("Cards").All(r => Math.Abs(r.Size.X - columnWidth) <= 1),
                "card offers keep the width of one Rooms column");
        }
        else if (scenario == "decisions-branch") CheckTotals("Cards", 23, 13);
        var ordinary = PageRows("Rooms").Concat(PageRows("Potions")).Where(row =>
            row.FindChild("DropShift", true, false) == null);
        Check(ordinary.All(row =>
        {
            var labels = Descendants(row).OfType<Label>().Where(l => l.Name.ToString().StartsWith("DecisionFloor")).ToArray();
            return labels.Length >= 2 && labels[0].Name == "DecisionFloorLeft" && labels[1].Name == "DecisionFloorRight" &&
                labels.All(l => l.GetGlobalRect().End.X < row.GlobalPosition.X + 125);
        }), "both floor slots lead ordinary potion and room rows");
        static bool HasVisitIcons(IEnumerable<PanelContainer> rows) => rows.SelectMany(Descendants).OfType<Label>()
            .Where(l => l.Name.ToString().StartsWith("DecisionFloor") && l.Text != "")
            .All(l => l.GetParent().GetChildCount() == 2 && l.GetParent().GetChild(1).Name == "DecisionRoom");
        Check(HasVisitIcons(PageRows("Potions")), "each potion visit keeps its source beside its own floor");
        Check(rows.All(r => Descendants(r).OfType<Control>().Where(ItemIcon).All(icon =>
                !string.IsNullOrEmpty(icon.AccessibilityName) && !Descendants(r).OfType<Label>().Any(l => l.Text == icon.AccessibilityName))),
            "relic and potion icons keep accessible names without repeating them in the row");
        async Task CheckRerolls(bool swapped)
        {
            var offers = PageRows("Cards");
            var labels = Descendants(Page("Cards")).OfType<Label>().Where(l => l.Name == "DecisionReroll").ToArray();
            var skip = NoticeText.Comparison("Skip");
            var side = swapped ? "DecisionFloorLeft" : "DecisionFloorRight";
            var other = swapped ? "DecisionFloorRight" : "DecisionFloorLeft";
            var replacements = offers.Where(r => r.FindChild("RerollArrow", true, false) != null).ToArray();
            Label? Floor(Control row, string name) => row.FindChild(name, true, false) as Label;
            Check(replacements.Length == 9 && labels.Length == 11 && labels.All(l =>
                Math.Abs(l.GlobalPosition.X - labels[0].GlobalPosition.X) < 1 && l.Text == NoticeText.Comparison("Reroll")) &&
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
        if (longPair) await CheckRerolls(false);
        void CheckExtraColors()
        {
            var extras = Rows().Where(r => Is(r, "Extra")).ToArray();
            Check(extras.Any(r => Values(r)[0] == "") && extras.Any(r => Values(r)[0] != "") &&
                extras.All(r => Mark(r)!.SelfModulate == (Values(r)[0] == "" ? rightColor : leftColor)),
                "each plus uses the run color of its sole floor");
        }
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
        async Task CheckRoutePreview(string node, string shot, params string[] floors)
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
        if (!longPair)
        {
            var card = CardRow();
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
            if (scenario == "decisions")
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
            if (scenario == "decisions")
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
            Check(Values(card) is ["7", "5", _, _, _, _] && Is(card, "Choice") && Values(card).Contains(stampede) &&
                Framed(card, eye, LeftPick) && Framed(card, headbutt, RightPick) && Framed(card, stampede, null),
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
            static TextureRect[] FloorIcons(Control row) => Descendants(row).OfType<TextureRect>()
                .Where(RoomIcon).ToArray();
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
                    Tinted(reward, wing, onLeft ? leftColor : rightColor), "the Wing source follows the shared relic in its run's color");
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
                    (a == null || Tinted(reward, a, a == b ? Colors.White : leftColor)) &&
                    (b == null || Tinted(reward, b, a == b ? Colors.White : rightColor)),
                    "a shared relic precedes different statuses in run order or a common status once");
                reward.Free();
            }
            var pact = SaveUtil.CardOrDeprecated(new("CARD", "BURNING_PACT")).Title;
            var changed = menus.Single(r => Values(r).Contains(pact));
            if (scenario == "decisions-branch")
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
            // Lasting Candy and a reroll can both be exclusive to the top offer.
            DecisionComparison.CardOption Option(string text, string id) =>
                new(id, id, text, false, [new JsonObject { ["id"] = "CARD." + id }]);
            var common = new[] { Option(wind, "SECOND_WIND"), Option(thunder, "THUNDERCLAP"), Option(pact, "BURNING_PACT") };
            var reroll = NoticeText.Comparison("Reroll");
            var power = SaveUtil.CardOrDeprecated(new("CARD", "DEMON_FORM")).Title;
            var histories = RunComparisonScreen.LocalHistories().Take(2).ToArray();
            common[0].Faces![0]["enchantment"] = new JsonObject { ["id"] = "ENCHANTMENT.NIMBLE", ["amount"] = 1 };
            var wideLine = new DecisionComparison.Line(DecisionComparison.Section.Cards, DecisionComparison.Difference.Offer,
                19, "", 11, "", new(0, Cards: [.. common, Option(power, "DEMON_FORM"), new("alternative/REROLL", "REROLL", reroll, false)]),
                new(0, Cards: common));
            var wideTargets = new RunComparisonScreen.DecisionTargets(histories[0], histories[1], wideLine) { ReserveRelicAction = true };
            var wide = RunComparisonScreen.DecisionRow(wideLine, 0, [], [], wideTargets);
            wide.Size = new(card.Size.X, 0);
            screen.AddChild(wide);
            await Delay(.2);
            var center = wide.GetGlobalRect().GetCenter().Y;
            float RelativeY(string text) => Descendants(wide).OfType<Label>().Single(l => l.Text == text).GetGlobalRect().GetCenter().Y - center;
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
            Check(Framed(bundled, wind, LeftPick) && Framed(bundled, thunder, LeftPick) && Framed(bundled, pact, null),
                "each card in the selected bundle has the picking run's outline");
            bundled.Free();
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
                Tinted(removal, "75", leftColor) && Outlined((PanelContainer)removal.FindChild("DecisionCardFrame", true, false)!, LeftPick),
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
                unchosenCard.Owner == histories[1].InventoryOwner &&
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
            Check(Values(missing).Count(t => t == "Bridge") == 1 && Tinted(missing, NoticeText.Comparison("Unknown"), rightColor),
                "a missing event menu shows Unknown for that run without repeating the event title");
            missing.Free();
            var potions = PageRows("Potions").Where(r => !Is(r, "Match") && r.FindChild("PotionVerb", true, false) != null).ToArray();
            var potion = potions.Single(r => Values(r) is ["12", "7", _, _, _]);
            var used = NoticeText.Comparison("Used");
            var discard = NoticeText.Comparison("Discarded");
            Check(potions.All(r => Descendants(r).OfType<TextureRect>().All(t =>
                    t.Name == "DecisionRoom" || t.Name == "DecisionPotionIcon" || t.Name == "DropChoiceMark" ||
                    t.Name == "TrashMark" || t == Mark(r))),
                "potion rows keep room, potion and comparison icons without a separate combat marker");
            var miss = NoticeText.Comparison("No drop");
            Check(Values(potion) is ["12", "7", "—", var verb, _] && verb == used &&
                potions.Any(r => Values(r) is [_, _, var a, _, "—"] && a == used) &&
                potions.All(r => !Values(r).Contains(NoticeText.Comparison("None"))),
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
            float[] PotionOpacities(Control r) => Descendants(r).OfType<TextureRect>().Where(ItemIcon)
                .Select(icon => OpacityWithin(icon, r)).ToArray();
            if (scenario == "decisions-branch")
                Check(potions.Any(r => Values(r).SequenceEqual(["37", "37", acquired, powerPotion,
                    acquired, powerPotion, cure, discard, PotionName("BLOCK_POTION")]) && Is(r, "Partial") &&
                    PotionOpacities(r) is [1, 1, 1, .45f]),
                    "a spare slot leaves the muted discard separate from the recorded purchases");
            else
            {
                var shop = potions.Single(r => Values(r) is ["37", ..] && Values(r).Contains("36"));
                Check(potions.Count(r => Values(r).SequenceEqual(["20", "21", "—", acquired, PotionName("DEXTERITY_POTION")]) &&
                        Is(r, "Choice")) == 1, "the second shop shows the Dexterity Potion purchase once without a replacement arrow");
                Check(potions.Where(r => Is(r, "Extra") && Values(r).Contains(used)).SelectMany(Values).SequenceEqual([
                        "", "11", "—", used, PotionName("BLOCK_POTION"),
                        "", "44", "—", used, PotionName("FIRE_POTION")]),
                    "uses in fights unique to the route keep the recorded potion and floor");
                Check(potions.Where(r => Is(r, "Extra") && Values(r).Contains(acquired)).SelectMany(Values).SequenceEqual([
                        "", "35", "—", acquired, PotionName("DUPLICATOR"),
                        "", "40", "—", acquired, PotionName("FIRE_POTION"),
                        "", "45", "—", acquired, PotionName("COLORLESS_POTION")]),
                    "the three extra pickups show their own floors and no invented miss in the other run");
                Check(Values(shop).SequenceEqual(["37", "36", acquired, powerPotion, "←", discard, cure,
                    acquired, cure, powerPotion, "←", discard, PotionName("DUPLICATOR"), cure]) && Is(shop, "Partial") &&
                    PotionOpacities(shop) is [1, .45f, 1, 1, .45f, .45f],
                    "the third shop groups replacements once per run and mutes every discarded potion");
            }
            var shifted = potions.Single(r => r.FindChild("DropShift", true, false) != null);
            var early = $"({NoticeText.Comparison("Early drop")})";
            var bands = (VBoxContainer)shifted.FindChild("DropShift", true, false)!;
            Check(bands.GetChildren().OfType<Control>().All(strip =>
                strip.GetGlobalRect().GetCenter().Y == shifted.GlobalPosition.Y + (strip.GetIndex() + .5f) * rowHeight),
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
                    !potions.Any(r => Values(r) is ["21", "14", _, _, _, _]),
                "the early pickup and subsequent skip share one band, with an early suffix and one choice symbol");
            var verbs = potions.SelectMany(r => Descendants(r).OfType<Label>()).Where(l => l.Name == "PotionVerb" || l.Text == miss);
            Check(verbs.All(l => l.VerticalAlignment == VerticalAlignment.Center) &&
                verbs.Select(l => l.GetThemeFontSize("font_size")).Distinct().Count() == 1,
                "missed drops and potion verbs center their text at the same font size");
            float[] Positions(Control r) => Descendants(r).OfType<Control>()
                // Compare the action columns, not the inline arrow of a potion exchange.
                .Where(c => c.Name == "PotionVerb" || c is Label && c.GetParent() is not HFlowContainer && c.GetParent().GetParent() is not HFlowContainer ||
                    ItemIcon(c) && c.GetParent().GetParent() is HFlowContainer && c.GetParent().GetIndex() == 0)
                .Select(c => c.GetGlobalRect().Position.X - r.GlobalPosition.X).Distinct().ToArray();
            var columns = Positions(potions.Single(r => Values(r) is ["14", "14", _, _, _, _]));
            Check(bands.GetChildren().OfType<Control>().All(strip =>
                Descendants(strip).OfType<Control>().Where(c => c.Name == "PotionVerb" || c is Label l && l.Text == miss)
                    .All(c => c.GlobalPosition.X - shifted.GlobalPosition.X == columns[c.GlobalPosition.X < shifted.GetGlobalRect().GetCenter().X ? 2 : 4])),
                "shifted checks use the same two action columns as ordinary potion rows");
            Check(potions.All(r => Values(r).Contains(used) == (r.GlobalPosition.X < screen.Size.X / 2)),
                "only uses sit on the left, with discards, drops and skips under acquisition");
            Check(PageRows("Potions").All(row => !Values(row).Contains("·")),
                "potion usage and acquisition show adjacent icons without separator dots");
            Check(PageRows("Potions").All(row => Descendants(row).OfType<Label>().Where(l => l.Name == "PotionVerb").All(l =>
                l.GetThemeColor("font_color") == (Is(row, "Match") ? Colors.White :
                    l.GlobalPosition.X < row.GetGlobalRect().GetCenter().X + 24 ? leftColor : rightColor))),
                "potion verbs use the run color or white for shared actions");
            Check(potions.Except([shifted]).All(r => Positions(r).SequenceEqual(Values(r) switch
            {
                [_, _, "—", ..] => columns.Where((_, i) => i != 3),
                [_, _, var label, ..] when label == miss => columns.Where((_, i) => i != 3),
                [.., "—"] => columns.Take(5),
                _ => columns
            })), "potion actions, icons and empty states line up across rooms");
            var elites = Descendants(potion).OfType<TextureRect>().Where(RoomIcon).ToArray();
            Check(elites.Length == 2 && elites.All(t => t.AccessibilityName == NoticeText.Comparison("Elite") &&
                t.Texture == At("Map0_0_11").GetNode<TextureRect>("%Icon").Texture),
                "both potion uses show the elite fight icon");
            Move(Mark(card)!.GetGlobalRect().GetCenter());
            await Delay(.3);
            var cardTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
            Check(!cardTip.GetGlobalRect().Intersects(card.GetGlobalRect()) && screen.GetGlobalRect().Encloses(cardTip.GetGlobalRect()),
                "a card symbol opens its tip on screen without covering the offer");
            Move(sources[0].GetGlobalRect().GetCenter());
            await Screenshot("decisions-highlight");
            Check(!Tips().Any(), "leaving the symbol hides the tip without leaving the row");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_6", "dfb35c", ("Map1_0_4", "67c7d8"));
            async Task InspectFloor(Control row, int side, int floor, Control? trigger = null)
            {
                trigger ??= Descendants(row).OfType<Label>().Single(l =>
                    l.Name == (side == 0 ? "DecisionFloorLeft" : "DecisionFloorRight") && l.Text == floor.ToString());
                Move(trigger.GetGlobalRect().GetCenter());
                await Delay(.35);
                var box = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
                var backgrounds = row == shifted ? row.GetChildren().OfType<Control>().Where(c => c.Name.ToString().StartsWith("DropBand")) : [row];
                var strip = row == shifted ? bands.GetChildren().OfType<Control>().Single(c => c.IsAncestorOf(trigger)) : row;
                var visible = strip.GetGlobalRect();
                var panel = box.GetGlobalRect();
                Check(box.GetChildCount() == 1 && RoomFloorLabel(box.GetNode($"RoomPanel{side}")).Text == floor.ToString() &&
                    screen.GetGlobalRect().Encloses(panel) && (panel.End.Y <= Math.Max(visible.Position.Y, list.GlobalPosition.Y) ||
                        panel.Position.Y >= Math.Min(visible.End.Y, list.GetGlobalRect().End.Y)) &&
                    backgrounds.Count(c => c.SelfModulate == new Color(2, 2, 2)) == 1 && !Tips().Any(),
                    $"{trigger.Name} inspects run {side} floor {floor} on screen and clear of both sides of the visible row");
            }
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
            if (scenario == "decisions")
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
            var discovered = SaveManager.Instance.Progress.DiscoveredCards.ToHashSet();
            NCard Preview() => Descendants(Tips().Single()).OfType<NCard>().Single();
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
            dance.Owner = histories[0].InventoryOwner;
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
            var icon = labels.Single(l => l.Text == headbutt).GetParent().GetNode<Control>("DecisionCardIcon");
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
            await SwitchTo("Potions");
            list.ScrollVertical = 0;
            await Delay(.2);
            await Screenshot("decisions-potions");
            if (scenario == "decisions")
            {
                var sharedPickup = PageRows("Potions").Single(r => Is(r, "Match") && Values(r) is ["7", "5", ..]);
                var flask = Descendants(sharedPickup).OfType<TextureRect>().Single(ItemIcon);
                var firstUse = potions.Single(r => Values(r) is ["14", "14", ..] && Values(r).Contains(used));
                var firstIcon = Descendants(firstUse).OfType<TextureRect>().First(ItemIcon);
                var secondIcon = Descendants(potion).OfType<TextureRect>().Single(ItemIcon);
                await HoverItem(flask);
                await Screenshot("decisions-shared-pickup");
                Check(Values(sharedPickup) is [_, _, var gain, _] && gain == acquired &&
                    HasTrace(7, 14, "Used") && HasTrace(5, 7, "Used") && firstIcon.Scale.X > 1 && secondIcon.Scale.X > 1 &&
                    firstUse.SelfModulate != Colors.White && potion.SelfModulate != Colors.White,
                    "one shared pickup shows both traces and highlights both uses");
                await HoverItem(firstIcon, flask);
                await WaitForIconReset(secondIcon);
                Check(flask.Scale.X > 1 && sharedPickup.SelfModulate != Colors.White && potion.SelfModulate == Colors.White &&
                    HasTrace(7, 14, "Used") && !HasTrace(5, 7, "Used"),
                    "a single use leads back to the shared pickup without highlighting the other run’s use");
                var curePickup = PageRows("Potions").Single(r => Is(r, "Match") && Values(r) is ["12", "7", ..]);
                await HoverItem(Descendants(curePickup).OfType<TextureRect>().Single(ItemIcon));
                Check(HasTrace(12, 37, "Discarded") &&
                    Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0)
                        .GetNode<RichTextLabel>("%Description").GetParsedText().Count(c => c == '–') == 1,
                    "a shared pickup with one uncertain history shows only the known trace");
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
            var nextDrop = scenario == "decisions" ? "Map0_1_12" : "Map0_1_11";
            CheckMapHighlights(Descendants(screen).ToArray(), nextDrop, "dfb35c", ("Map0_0_16", "67c7d8"));
            await InspectFloor(shifted, 1, 17);
            CheckMapHighlights(Descendants(screen).ToArray(), nextDrop, "dfb35c", ("Map0_0_16", "67c7d8"));
            await DismissRoom("later potion drop");
            await InspectFloor(potion, 1, 7, elites[1]);
            await DismissRoom("potion use");
            Move(potion.GetGlobalRect().GetCenter() - new Vector2(55, 0));
            await Delay(.4);
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_11", "dfb35c", ("Map1_0_6", "67c7d8"));
            // The native inspector conceals relics the active profile hasn't seen.
            SaveManager.Instance.Progress.MarkRelicAsSeen(new("RELIC", "LANTERN"));
            SaveManager.Instance.Progress.MarkRelicAsSeen(new("RELIC", "TOUCH_OF_OROBAS"));
            var seenPotions = SaveManager.Instance.Progress.DiscoveredPotions.ToHashSet();
            var seenRelics = SaveManager.Instance.Progress.DiscoveredRelics.ToHashSet();
            async Task CheckItem(TextureRect image, string kind, Texture2D texture)
            {
                Check(image.Texture == texture, $"{kind} uses its room icon");
                await HoverItem(image);
                await Screenshot($"decisions-{kind.ToLowerInvariant()}", 0);
                var set = Tips().Single();
                var panel = set.GetNode("textHoverTipContainer").GetChild<Control>(0);
                var hovered = PointerViewport.GuiGetHoveredControl();
                Check(image.Scale.X > 1 && hovered?.MouseDefaultCursorShape == Control.CursorShape.Help,
                    $"{kind} magnifies with the help cursor (scale {image.Scale}, hovered {hovered?.GetPath()}, cursor {hovered?.MouseDefaultCursorShape})");
                var title = panel.GetNode<Label>("%Title").Text;
                Check(title == image.AccessibilityName, $"{kind} preview names {image.AccessibilityName} (got {title})");
                Check(panel.GetNode<TextureRect>("%Icon").Texture == texture, $"{kind} preview uses its room icon");
                Check(panel.GetNode<RichTextLabel>("%Description").GetParsedText().Length > 0, $"{kind} preview describes the item");
                Check(!panel.GetGlobalRect().Intersects(image.GetGlobalRect()),
                    $"{kind} preview {panel.GetGlobalRect()} clears the item {image.GetGlobalRect()}");
            }
            var radiant = SaveUtil.PotionOrDeprecated(new("POTION", "RADIANT_TINCTURE"));
            var useVerb = (Label)potion.FindChild("PotionVerb", true, false)!;
            var useIcon = (TextureRect)potion.FindChild("DecisionPotionIcon", true, false)!;
            Check(Math.Abs(useVerb.GetGlobalRect().GetCenter().Y - useIcon.GetGlobalRect().GetCenter().Y) <= 1,
                "the action verb lines up with the potion icon");
            await CheckItem(useIcon, "Potion", radiant.Image);
            Click(useIcon.GetGlobalRect().GetCenter());
            await Screenshot("decisions-potion-inspect");
            var details = Tips().Single().GetNode("textHoverTipContainer").GetChildren().Cast<Control>().ToArray();
            var detail = details[0];
            Check(details.Length == 2 && detail.GetNode<TextureRect>("%Icon").Size.X > useIcon.Size.X * 2 &&
                detail.GetNode<RichTextLabel>("%Description").GetParsedText().Contains(radiant.Rarity.ToLocString().GetFormattedText()) &&
                details.All(t => !t.GetGlobalRect().Intersects(potion.GetGlobalRect()) && screen.GetGlobalRect().Encloses(t.GetGlobalRect())),
                "a potion click shows artwork, rarity and the energy tip outside the row");
            CheckMapHighlights(Descendants(screen).ToArray(), "Map0_0_11", "dfb35c", ("Map1_0_6", "67c7d8"));
            if (scenario == "decisions")
            {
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
                await CheckItem(icons[0], "Potion", blood.Image);
                Check(HasTrace(38, 49, "Used"), "the replacement Blood Potion leads to its final fight");
                await Screenshot("decisions-replacement-gained");
                await CheckItem(icons[1], "Potion", attack.Image);
                await WaitForIconReset(icons[0]);
                Check(HasTrace(17, 38, "Discarded"),
                    "moving to the discarded Attack Potion follows only its pickup");
                await Screenshot("decisions-replacement-discarded");
                // Exercise a taller Potion Lab preview at the same lower-row anchor.
                var euphoria = SaveUtil.PotionOrDeprecated(new("POTION", "CRYSTALLINE_EUPHORIA")).ToMutable();
                euphoria.Owner = histories[0].InventoryOwner;
                RunComparisonScreen.InspectDecisionPotion(icons[1].GetParent<Control>(), replacement.GetGlobalRect(), euphoria);
                await Delay(.3);
                var related = Tips().Single().GetNode<NHoverTipCardContainer>("cardHoverTipContainer");
                Check(related.GetChildCount() == 2 && related.GetGlobalRect().End.Y <= replacement.GlobalPosition.Y &&
                    screen.GetGlobalRect().Encloses(related.GetGlobalRect()) && discovered.SetEquals(SaveManager.Instance.Progress.DiscoveredCards),
                    "both potion cards fit above a low row without changing discoveries");
                await SwitchTo("Cards");
                var crossAct = menus.Single(r => Values(r) is ["35", "27", ..]);
                list.ScrollVertical += Mathf.RoundToInt(crossAct.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
                await Delay(.2);
                await InspectFloor(crossAct, 1, 27);
                await InspectFloor(crossAct, 0, 35);
                await Screenshot("decisions-routes");
                CheckMapHighlights(Descendants(screen).ToArray(), "Map0_2_1", "dfb35c", ("Map1_1_9", "67c7d8"));
                await DismissRoom("shop preview");
                await SwitchTo("Rooms");
                await Screenshot("decisions-rooms");
                var extras = PageRows("Rooms").Where(r => Is(r, "Extra")).ToArray();
                var mantle = SaveUtil.CardOrDeprecated(new("CARD", "CRIMSON_MANTLE")).Title;
                var holes = PageRows("Rooms").Single(r => Values(r) is ["22", "20", ..]);
                Check(Is(holes, "Match") && Values(holes).Count(v => v == mantle) == 1 && Outlined(Choices(holes)[^1], SharedPickOutline),
                    "the same enchanted target matches and shares one silver outline despite different acquisition orders");
                var reflections = extras.Single(r => Values(r)[0] == "39" && Values(r).Contains("↑"));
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
                    Values(reflections).Contains("↓") && Values(reflections).Any(v => v.StartsWith(mirrorName, StringComparison.Ordinal)),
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
                Check(Outlined(shopFrame, RightPick) && Tinted(price, "77", leftColor) && Tinted(price, "38", rightColor) &&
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
                await CheckItem(relicIcon, "Relic", popper.Icon);
                async Task CheckAdjacentItems(Control row, IEnumerable<TextureRect> icons)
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
                var trade = rows.Single(r => Is(r, "Extra") && Values(r).Contains("31") && Values(r).Contains("→"));
                var traderName = SaveUtil.EventOrDeprecated(new("EVENT", "RELIC_TRADER")).Title.GetFormattedText();
                Check(Values(trade) is ["", "31", var eventName, ..] &&
                    eventName == traderName && Tinted(trade, traderName, rightColor),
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
                orobas.Owner = histories[0].InventoryOwner;
                relicInspector.Open([orobas], orobas);
                await Delay(.3);
                Check(Tips().Single().GetNode("textHoverTipContainer").GetChildCount() == 2 &&
                    seenRelics.SetEquals(SaveManager.Instance.Progress.DiscoveredRelics),
                    "inspecting Touch of Orobas shows both starter relics without discovering them");
                relicInspector.Close();
                await Delay(.5);
                await SwitchTo("Potions");
                var grouped = potions.Single(r => Values(r) is ["37", ..] && Values(r).Contains("36"));
                await CheckAdjacentItems(grouped, Descendants(grouped).OfType<TextureRect>().Where(i => i.Name == "DecisionPotionIcon").TakeLast(2));
            }
            Check(seenPotions.SetEquals(SaveManager.Instance.Progress.DiscoveredPotions) &&
                seenRelics.SetEquals(SaveManager.Instance.Progress.DiscoveredRelics), "item previews leave both discovery lists unchanged");
            await SwitchTo("Rooms");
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
            Check(Framed(shared, Values(shared)[2], LeftPick) && Framed(shared, Values(shared)[3], RightPick) &&
                Tinted(potion, "—", new Color("aeb7c4")) && Tinted(potion, "7", rightColor),
                "campfire actions and potion floors use the run colors and leave an empty side quiet");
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
            await SwitchTo("Cards");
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
        await SwitchTo("Rooms");
        async Task CheckRewardSections(bool filtered)
        {
            var fixedTitles = new Dictionary<string, string?>
            {
                [NoticeText.Comparison("Rest sites")] = ImageHelper.GetRoomIconPath(MapPointType.RestSite, RoomType.RestSite, null),
                [NoticeText.Comparison("Shops")] = ImageHelper.GetRoomIconPath(MapPointType.Shop, RoomType.Shop, null),
                [NoticeText.Comparison("Events")] = ImageHelper.GetRoomIconPath(MapPointType.Unknown, RoomType.Event, null)
            };
            var titles = new[] { "Potions", "Rooms" }.SelectMany(id => Page(id).GetChild(0).GetChildren())
                .SelectMany(column => column.GetChildren().OfType<HBoxContainer>()).ToArray();
            Check(titles.All(h =>
            {
                var title = h.GetChild<Label>(0);
                var icons = h.GetChildren().OfType<TextureRect>().ToArray();
                return fixedTitles.TryGetValue(title.Text, out var path)
                    ? icons is [var icon] && icon.GetIndex() == 1 && icon.Texture == GD.Load<Texture2D>(path) &&
                        icon.GlobalPosition.X >= title.GetGlobalRect().End.X
                    : icons.Length == 0;
            }), "only rest sites, shops and events have a map icon after the section title");
            var lane = list.GetChild(0).GetChild<Control>(1);
            var headings = lane.GetChildren().OfType<HBoxContainer>().ToArray();
            HBoxContainer? Heading(string key) => headings.SingleOrDefault(h =>
                h.GetChild<Label>(0).Text == NoticeText.Comparison(key));
            var events = Heading("Events")!;
            var relics = Heading("Relic rewards");
            var other = Heading("Other rewards");
            var subjects = Descendants(lane).OfType<Label>().Where(l => l.Name == "DecisionSubject").ToArray();
            Check(subjects.All(s => s.GetParent().FindChild("DecisionRoom", true, false) == null),
                "event headings and names replace generic question marks");
            var frames = PageRows("Rooms").SelectMany(Choices)
                .Where(f => Descendants(f).OfType<TextureRect>().Count(ItemIcon) == 1 && !Descendants(f).OfType<Label>().Any()).ToArray();
            Check((filtered || frames.Length > 0) && frames.All(f => f.Size == frames[0].Size && f.Size.X == f.Size.Y &&
                f.Size.X > Descendants(f).OfType<TextureRect>().Single(ItemIcon).Size.X),
                "selected and muted single icons have the same square frame and size");
            var starts = subjects.Select(s => Choices(s.GetParent<Control>()).First().GlobalPosition.X).ToArray();
            Check(starts.Length > 0 && starts.Max() - starts.Min() <= 1 &&
                subjects.All(s => s.GetGlobalRect().End.X <= starts.Min()), "event options align after a separate name column");
            var count = scenario switch
            {
                "decisions" => filtered ? 2 : 10,
                "decisions-branch" => filtered ? 0 : 11,
                _ => filtered ? 1 : 16
            };
            if (scenario == "decisions-branch" && !filtered)
                foreach (var id in new[] { "MIGHTY_WINGS", "FORGOTTEN_SOUL" })
                {
                    var title = RunComparisonScreen.DecisionName("RELIC." + id);
                    Check(Descendants(lane).OfType<TextureRect>().Count(t => t.Name == "DecisionRelicIcon" &&
                        t.AccessibilityName == title) == 1, "matching event gains show " + title + " once");
                }
            Check((relics != null) == (count > 0) && other == null,
                "only nonempty reward sections have headings");
            if (relics != null)
            {
                var items = lane.GetChildren().OfType<PanelContainer>().Where(row => row.GetIndex() > relics.GetIndex()).ToArray();
                Check(events.GetIndex() < relics.GetIndex() && items.Length == count && HasVisitIcons(items) &&
                    items.All(row => row.FindChild("DecisionRelicIcon", true, false) != null && Choices(row).Length == 0 &&
                        !Values(row).Contains("—")),
                    $"{count} unframed standalone relics follow Events with a room icon beside each floor and no placeholder");
                Check(items.Select(row => ((Control)row.FindChild("DecisionRelicIcon", true, false)!).GlobalPosition.X)
                    .Distinct().Count() == 1, "standalone relic icons align after the two floor slots regardless of source");
                if (longPair && !filtered)
                {
                    Check(items.Count(r => Is(r, "Match") && Values(r).Contains(RunComparisonScreen.DecisionName("RELIC.POLLINOUS_CORE")) &&
                        Values(r).Contains(RunComparisonScreen.DecisionName("EVENT.COLOSSAL_FLOWER"))) == 1,
                        "matching grants without a known option retain the event source");
                    Texture2D[] Sources(string floor) => Descendants(items.Single(r => Values(r)[0] == floor))
                        .OfType<TextureRect>().Where(RoomIcon).Select(t => t.Texture).ToArray();
                    var chest = Sources("10").First();
                    var elite = Sources("11").First();
                    Check(chest != elite && Sources("10").SequenceEqual([chest, chest]) && Sources("11").SequenceEqual([elite, elite]) &&
                        Sources("41").SequenceEqual([chest, elite]) && Sources("42").SequenceEqual([elite, chest]),
                        "each relic source stays with its run even when both rooms have the same icon");
                }
            }
            if (longPair)
            {
                list.ScrollVertical = 0;
                await Screenshot(filtered ? "decisions-ancient-filtered" : "decisions-ancient-target");
                var pillow = SaveUtil.RelicOrDeprecated(new("RELIC", "REGAL_PILLOW")).Title.GetFormattedText();
                var left = list.GetChild(0).GetChild(0).GetChildren();
                var shops = left.OfType<HBoxContainer>()
                    .Single(h => h.GetChild<Label>(0).Text == NoticeText.Comparison("Shops")).GetIndex();
                var rests = left.OfType<PanelContainer>().Where(r => r.GetIndex() < shops).ToArray();
                Check(rests.All(r => r.FindChild("DecisionRoom", true, false) == null),
                    "rest sites do not repeat the fire icon");
                foreach (var key in new[] { "rest/HEAL", "rest/SMITH" })
                {
                    var label = RunComparisonScreen.DecisionName(key);
                    var buttons = rests.SelectMany(Choices).Where(c => Values(c) is [var text] && text == label).ToArray();
                    Check(buttons.Length > 0 && buttons.Select(c => c.GlobalPosition.X).Distinct().Count() == 1,
                        $"{key} keeps its column across shared, different and extra actions");
                }
                var heal = rests.Single(r => Values(r)[0] == "16");
                var pillowIcon = Descendants(heal).OfType<TextureRect>().Single(i => ItemIcon(i) && i.AccessibilityName == pillow);
                var healing = Values(pillowIcon.GetParent().GetParent<Control>());
                Check(Is(heal, "Result") && healing is [var hp, "(", var bonus, ")"] && bonus == pillow && hp.StartsWith("+34") &&
                    !Values(heal).Any(v => v is "→" or "·") &&
                    Framed(heal, RunComparisonScreen.DecisionName("rest/SMITH"), null) &&
                    rests.Any(r => Values(r)[0] == "43" && Is(r, "Match")) == !filtered,
                    "Rest groups the Pillow in parentheses without arrows or dots on floor 16 and matches on floor 43");
                if (!filtered)
                {
                    var shop = left.OfType<PanelContainer>().Single(r => r.GetIndex() > shops && Values(r) is ["14", "4", ..]);
                    Check(Is(shop, "Choice"), "the Frozen Egg shop on floors 14 and 4 shows a purchase difference");
                    Move(Mark(heal)!.GetGlobalRect().GetCenter());
                    await Screenshot("decisions-symbol-result");
                    var resultTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
                    Check(resultTip.GetNode<RichTextLabel>("%Description").GetParsedText() ==
                        NoticeText.Comparison("Decisions match, but results differ."),
                        "the Rest tip explains the matching decision before the different result");
                    Move(new(20, 20));
                }
                var eventRows = lane.GetChildren().OfType<PanelContainer>().Where(r => r.GetIndex() > events.GetIndex() &&
                    r.GetIndex() < relics!.GetIndex()).ToArray();
                var grafter = eventRows.Single(r => Values(r)[0] == "20");
                Check(Is(grafter, "Partial") && Values(grafter).Count(v => v == "↑") == 2 &&
                    (MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language != "zhs" || grafter.Size.Y < 50),
                    "Spirit Grafter shows both selected targets inline and marks a partial match");
                var flower = eventRows.SingleOrDefault(r => Values(r)[0] == "21");
                if (filtered) Check(flower == null, "the shared Colossal Flower path disappears under Differences only");
                else
                {
                    list.ScrollVertical += Mathf.RoundToInt(grafter.GetGlobalRect().GetCenter().Y - list.GetGlobalRect().GetCenter().Y);
                    await Screenshot("decisions-event-steps");
                    CheckRepeatedChoices(screen, "SLIPPERY_BRIDGE", 2);
                    Check(flower != null && Is(flower, "Match") && Values(flower).Count(v => v == "/") == 2 && Choices(flower).Length == 6 &&
                        Choices(flower).Count(f => Outlined(f, SharedPickOutline)) == 3 &&
                        Tinted(flower, "/", new Color("aeb7c4")) &&
                        Descendants(flower).OfType<Label>().Where(l => l.Text == "/").All(l =>
                            l.GetParent().GetChildCount() > 1 && l.GetParent().GetChild(1) is PanelContainer) &&
                        flower.Size.Y < (MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language == "zhs" ? 50 : 80),
                        "Colossal Flower shows all three shared menus with muted separators");
                    list.ScrollVertical = 0;
                    await Delay(.2);
                }
                var shrymp = SaveUtil.RelicOrDeprecated(new("RELIC", "ELECTRIC_SHRYMP")).Title.GetFormattedText();
                var row = lane.GetChildren().OfType<PanelContainer>().Single(r => Values(r).Contains(shrymp));
                var card = (Label)row.FindChild("DecisionCardName", true, false)!;
                Check(row.GetIndex() < events.GetIndex() && Values(row).Contains("18") &&
                    card.Text == SaveUtil.CardOrDeprecated(new("CARD", "FLAME_BARRIER")).Title,
                    "Orobas shows the selected Flame Barrier beside Electric Shrymp");
                var cardBack = card.GetParent().GetNode<Control>("DecisionCardIcon");
                var badge = cardBack.GetChildren().OfType<TextureRect>().Single();
                var selected = Choices(row).Single(c => c.IsAncestorOf(card)).GetGlobalRect();
                bool ClearBadge() => selected.Grow(-2).Encloses(badge.GetGlobalRect()) &&
                    badge.GetGlobalRect().End.X + 2 <= card.GetGlobalRect().Position.X;
                Check(ClearBadge(), "the enchantment badge clears the card name and selection border");
                Move(card.GetGlobalRect().GetCenter());
                await Delay(.3);
                if (!filtered) await Screenshot("decisions-enchanted-hover");
                Check(cardBack.Scale.X > 1 && ClearBadge() && Descendants(Tips().Single()).OfType<NCard>().Single().Model is
                { Id.Entry: "FLAME_BARRIER", Enchantment.Id.Entry: "IMBUED" },
                    "the zoomed badge stays inside the selection while previewing Imbued Flame Barrier");
                Move(new(20, 20));
            }
            list.ScrollVertical = Mathf.Max(0, Mathf.CeilToInt(lane.GetChild<Control>(-1).GetRect().End.Y - list.Size.Y));
            await Screenshot(filtered ? "decisions-relics-filtered" : "decisions-relics");
        }
        await CheckRewardSections(false);
        list.ScrollVertical = 90;
        await Delay(.2);
        var roomsOffset = list.ScrollVertical;
        await SwitchTo("Cards");
        Check(list.ScrollVertical == offset && roomsOffset > 0, "scrolling Rooms leaves Cards at its previous position");
        ToggleCards();
        Move(new(20, 20));
        await Screenshot("decisions-off");
        Check(state.ButtonPressed && !Tab("Cards").ButtonPressed && !state.HasFocus() && !Tips().Any() && !list.Visible &&
            filter.Disabled && controls.Select(b => b.GetGlobalRect()).SequenceEqual(positions) &&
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
        if (scenario == "decisions")
        {
            await Screenshot("inventory-boss");
            var preview = NGame.Instance!.HoverTipsContainer!.GetNode<Control>("RoomDetails");
            Check(!preview.GetGlobalRect().Intersects(Tab("Cards").GetGlobalRect()), "the boss preview leaves Cards clickable");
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
        Check(inventory.ScrollVertical == inventoryOffset && (longPair || inventoryOffset > 0),
            $"restoring the final inventory retains its scroll offset ({inventoryOffset})");
        ToggleCards();
        await Delay(.3);
        (string Tab, int Column, string Mark, string Values)[] Snapshot(bool filtering = false) =>
            pages.SelectMany(id => PageRows(id).Select(row =>
            {
                // A shared reroll floor returns to its own row when its partner is hidden.
                var values = filtering && longPair && id == "Cards"
                    ? Descendants(row).OfType<Label>().Where(l => !l.Name.ToString().StartsWith("DecisionFloor")).Select(l => l.Text)
                    : Values(row);
                return (id, row.GetParent().GetIndex(), Mark(row)!.AccessibilityName, string.Join("/", values));
            })).ToArray();
        var unfiltered = Snapshot();
        var expected = Snapshot(filtering: true).Where(r => r.Mark != NoticeText.Comparison("Match")).ToArray();
        void Filter() => Click(At("DecisionFilter").GetGlobalRect().GetCenter());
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
                ink.All(p => p.color.IsEqualApprox(p.x < split.GetWidth() / 2 ? leftColor : rightColor)) &&
                At("ComparisonBar").GetGlobalRect() == bar, "filtering splits the same funnel between run colors without adding a tick or moving the controls");
        }
        ToggleCards();
        Move(new(20, 20));
        await Screenshot("decisions-filter-suspended");
        Check(FilterEdge() < .5f, "a suspended filter has no active outline");
        Check(state.ButtonPressed && filter.Disabled && filter.ButtonPressed && !feedback.Visible, "Inventory hides feedback and suspends the checked filter without clearing it");
        CheckTabArc(state, false);
        ToggleCards();
        await Delay(.2);
        if (scenario == "decisions")
            Check(!Descendants(Page("Rooms")).OfType<Label>().Any(l => l.Text == NoticeText.Comparison("Ancients")),
                "filtering hides the empty Ancients section");
        Check(On() && ((Button)At("DecisionFilter")).ButtonPressed && pages.All(id => Page(id).ScrollVertical == 0) &&
            Snapshot(filtering: true).SequenceEqual(expected) && unfiltered.Length > expected.Length &&
            At("FrozenRoutes").GetGlobalRect() == route,
            "Differences only keeps each difference in its tab, column and order and leaves the route fixed");
        if (longPair)
            Check(Values(PageRows("Cards")[0]) is ["19", "19", ..] &&
                !PageRows("Cards").Any(r => Values(r)[0] == "29") &&
                !PageRows("Cards").Any(r => Values(r) is ["33", "33", ..]) &&
                PageRows("Cards").Count(r => r.FindChild("RerollArrow", true, false) != null) == 3,
                "filtering hides used and unused reroll matches, restores floor markers and links only visible pairs");
        if (scenario == "decisions-branch")
            Check(cardsScroll && !list.GetVScrollBar().Visible, "filtering the branching pair removes the Cards scrollbar");
        await SwitchTo("Potions");
        await SwitchTo("Rooms");
        Check(pages.All(id => LaneBounds(id).SequenceEqual(originalLanes[id])),
            "filtering keeps each tab's column positions and widths even when the scrollbar disappears");
        Check(VerbWidths().All(w => w == verbWidth), "filtering keeps potion icons aligned after the action labels");
        CheckDecisionLayout(Rows());
        await CheckRewardSections(true);
        await SwitchTo("Cards");
        if (!longPair)
        {
            Hover("MapHover1_0_4");
            await Delay(.1);
            Check(CardRow().SelfModulate != Colors.White && Tab("Potions").SelfModulate == Colors.White,
                "the matching pickup on floor 5 no longer lights the Potions tab after filtering");
            if (scenario == "decisions")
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
        Check(!((Button)At("DecisionFilter")).ButtonPressed && Snapshot().SequenceEqual(unfiltered),
            "turning off the filter restores all rows in their original tabs, columns and order");
        if (longPair)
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
        if (scenario == "decisions")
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
        CheckPotionTables();
        CheckTabArc(Tab("Potions"), true);
        CheckDecisionLayout(PageRows("Potions"));
        CheckExtraColors();
        bool HasTrace(int from, int to, string action) =>
            Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetNode<RichTextLabel>("%Description")
                .GetParsedText().Contains($"{from} {NoticeText.Comparison("Gained")} – {to} {NoticeText.Comparison(action)}");
        if (scenario == "decisions")
        {
            var duplicate = PageRows("Potions").Single(r => Is(r, "Extra") && Values(r)[0] == "35");
            var pickup = Descendants(duplicate).OfType<TextureRect>().Single(ItemIcon);
            var replacement = PageRows("Potions").Single(r => Values(r) is ["36", "37", ..]);
            Check(replacement.Size.Y == rowHeight, "the longest exchange fits on one line at normal width");
            var discarded = Descendants(replacement).OfType<TextureRect>().Single(t => ItemIcon(t) && t.Texture == pickup.Texture);
            await HoverItem(pickup, discarded);
            Check(HasTrace(35, 36, "Discarded"), "the extra Duplication Potion traces floor 35 to its shop discard on 36");
            Check(replacement.SelfModulate != Colors.White && duplicate.SelfModulate != Colors.White,
                $"both shifted potion rows light up (pickup {duplicate.SelfModulate}, discard {replacement.SelfModulate})");
            var fire = PageRows("Potions").Single(r => Is(r, "Extra") && Values(r)[0] == "40");
            list.ScrollVertical += Mathf.RoundToInt(fire.GetGlobalRect().End.Y - list.GetGlobalRect().End.Y + 60);
            await Delay(.2);
            var flask = Descendants(fire).OfType<TextureRect>().Single(ItemIcon);
            var use = PageRows("Potions").Single(r => Is(r, "Extra") && Values(r)[0] == "44");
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
        Check(On() && Tab("Potions").ButtonPressed && ((Button)At("DecisionFilter")).ButtonPressed && !Rows().Any(r => Is(r, "Match")) &&
            Values(CardRow()) is ["5", "7", ..] && Framed(CardRow(), headbutt, LeftPick) && Framed(CardRow(), eye, RightPick),
            "swapping keeps the filter and reverses the displayed picks and floors");
        Move(new(20, 20));
        picks.Single(p => p.Name == "RightRun").Choose(-1);
        await WaitForComparison(screen);
        Check(!At("ComparisonBar").IsVisibleInTree() && controls.All(b => !b.IsVisibleInTree()) &&
            At("HpTrend").Visible && inventory.Visible && !list.Visible,
            "solo inspection restores inventory and keeps only HP");
    }

    // Vary the timing and choices on copies of the recorded Driftwood offers.
    private static async Task CheckTwoDriftwoods(Control screen, Control first)
    {
        var drift = RunComparisonScreen.LocalHistories().Single(r =>
            r.Records!["offers"]!.AsArray().Any(o => (string?)o!["state"] == "rerolled"));
        var source = drift.Records!["offers"]!.AsArray().OfType<JsonObject>()
            .Where(o => (string?)o["kind"] == "reward" && (string?)o["items"]?[0]?["type"] == "card")
            .SkipWhile(o => (string?)o["state"] != "rerolled").Take(8).ToArray();
        var rare = RunComparisonOffer.AtPoint(drift.Records, 2, 6).Single(o => (string?)o["items"]?[0]?["type"] == "card");
        RunComparisonPair.Side Side(bool left)
        {
            var offers = new JsonArray();
            void Visit(int act, int point, int menu, JsonObject? replacement, int? pick)
            {
                void Add(JsonObject template, bool reroll, bool child)
                {
                    var copy = template.DeepClone().AsObject();
                    copy["at"] = new JsonArray(act, point, 0);
                    copy["state"] = reroll ? "rerolled" : "closed";
                    copy["alternatives"] = child ? new JsonArray("Skip") : new JsonArray("Skip", "REROLL");
                    if (child) copy["parent"] = new JsonObject { ["offer"] = offers.Count - 1 };
                    else copy.Remove("parent");
                    var action = new JsonObject { ["order"] = offers.Count, ["result"] = "success", ["items"] = new JsonArray() };
                    if (reroll || pick == null) action["alternative"] = reroll ? "REROLL" : "Skip";
                    else action["items"] = new JsonArray(pick.Value);
                    copy["actions"] = new JsonArray(action);
                    offers.Add(copy);
                }
                Add(source[menu], replacement != null, false);
                if (replacement != null) Add(replacement, false, true);
            }
            if (!left)
            {
                Visit(1, 1, 0, source[1], null);
                Visit(1, 9, 2, source[3], 1);
                Visit(1, 11, 4, source[5], 0);
                Visit(1, 13, 6, source[7], 1);
            }
            else
            {
                Visit(1, 1, 0, null, 1);
                Visit(1, 9, 1, source[2], 2);
                Visit(1, 11, 3, null, 0);
                // The unused Reroll sits above the midpoint and must not shorten the incoming arrow.
                offers[^1]!["items"]![1]!["value"]!["current_upgrade_level"] = 1;
                Visit(1, 13, 4, source[5], 2);
                Visit(2, 1, 6, rare, 2);
            }
            var records = new JsonObject
            {
                ["schema_version"] = drift.Records!["schema_version"]!.DeepClone(),
                ["complete"] = true,
                ["offers"] = offers
            };
            return RunComparisonPair.Side.History(drift.Json, records);
        }

        var columns = Enumerable.Range(0, drift.History.MapPointHistory.Count)
            .Select(act => RunComparisonData.RouteColumns(drift.View, drift.View, act)).ToArray();
        var lines = new DecisionComparison(RunComparisonScreen.DecisionName).Compare(drift.Json, drift.Json, new(Side(true), Side(false)), columns)
            .Where(l => l.Section == DecisionComparison.Section.Cards).ToArray();
        var floors = drift.Room.MapPointHistory.SelectMany(act => act).ToArray();
        VBoxContainer Sample(float x)
        {
            var column = new VBoxContainer { Size = new(first.Size.X, 0), Position = new(x, first.GlobalPosition.Y) };
            column.AddThemeConstantOverride("separation", 0);
            return column;
        }
        RunComparisonScreen.DecisionEntry Entry(VBoxContainer column, DecisionComparison.Line line, int i)
        {
            var targets = new RunComparisonScreen.DecisionTargets(drift, drift, line) { ReserveRelicAction = true };
            var row = RunComparisonScreen.DecisionRow(line, i, floors, floors, targets);
            column.AddChild(row);
            return new(line, row, targets);
        }
        var sample = Sample(first.GlobalPosition.X);
        var entries = lines.Select((line, i) => Entry(sample, line, i)).ToArray();
        var links = DecisionComparison.RerollLinks(lines).ToArray();
        foreach (var link in links) RunComparisonScreen.LinkReroll(entries[link.From], entries[link.To], link);

        // Mirror only the linked pair whose replacement stacks two card versions.
        var split = links.Single(link => link.Right && !link.Left && !link.Separate &&
            Is(entries[link.To].Row, "Offer") && entries[link.To].Targets.RerollLabel is { Modulate.A: < 1 });
        var mirror = Sample(first.GetGlobalRect().End.X + 12);
        var reversed = new[] { lines[split.From], lines[split.To] }.Select(line => line with
        {
            LeftFloor = line.RightFloor,
            RightFloor = line.LeftFloor,
            Left = line.Right,
            Right = line.Left,
            LeftDetail = line.RightDetail,
            RightDetail = line.LeftDetail
        }).ToArray();
        var pair = reversed.Select((line, i) => Entry(mirror, line, i)).ToArray();
        RunComparisonScreen.LinkReroll(pair[0], pair[1], DecisionComparison.RerollLinks(reversed).Single());
        screen.AddChild(mirror);
        screen.AddChild(sample);
        first.GetParent<Control>().Hide();
        await Screenshot("decisions-two-driftwoods");
        first.GetParent<Control>().Show();
        Check(links is [{ Left: false, Right: true }, { Left: true, Right: false }, { Left: false, Right: true },
        { Left: true, Right: true }, { Separate: true }, { Separate: true }] &&
            entries.Length == 9 && lines.All(l => l.Difference != DecisionComparison.Difference.Unknown) &&
            Descendants(sample).OfType<Control>().Count(c => c.Name == "RerollArrow") == 6,
            "two Driftwoods alternate rerolls, share a reroll and then receive distinct replacement offers");
        Check(links[0].To == links[1].From && Is(entries[links[0].To].Row, "Choice"),
            "skipping a replacement with Driftwood differs from rerolling the same cards");
        void CheckCenter(Control original, RunComparisonScreen.DecisionEntry replacement, int side)
        {
            var marker = replacement.Targets.Floors.Single(f => f.Side == side).Owner;
            var center = (original.GlobalPosition.Y + replacement.Row.GetGlobalRect().End.Y) / 2;
            Check(replacement.Row.Size.Y > original.Size.Y && Math.Abs(marker.GetGlobalRect().GetCenter().Y - center) < 1,
                $"the rerolling visit on side {side} centers across both unequal-height rows");
        }
        CheckCenter(entries[split.From].Row, entries[split.To], 1);
        CheckCenter(pair[0].Row, pair[1], 0);
        mirror.QueueFree();
        sample.QueueFree();
    }

    private static void CheckHeartPlacement(Control screen)
    {
        Rect2 Bounds(string name) => ((Control)screen.FindChild(name, true, false)!).GetGlobalRect();
        var heart = Bounds("HpTrend");
        var act = Bounds("RouteAct0");
        var routes = Bounds("FrozenRoutes");
        Check(Math.Abs(heart.End.X - routes.End.X) <= 1 && Math.Abs(heart.GetCenter().Y - act.GetCenter().Y) < 1 &&
            heart.Position.X >= act.End.X + 11 && screen.GetGlobalRect().Encloses(heart),
            $"heart {heart} stays at the right edge of {routes}, level with and clear of Act 1 {act}");
    }

    private static async Task CheckHpTrend(Control screen, RunPicker[] picks)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        var icon = (TextureButton)At("HpTrend");
        var defeated = picks.Single(p => p.Name == "LeftRun").Selected;
        Color HpText(string name) => At(name).GetThemeColor("font_color");
        Line2D HpLine(int side, int act) => (Line2D)screen.FindChild($"HpLine{side}_{act}", true, false)!;
        Color StrokeAt(Image chart, Line2D line, int start, float t)
        {
            var pixels = chart.GetSize() / PointerViewport.GetVisibleRect().Size;
            var sample = line.Points[start].Lerp(line.Points[start + 1], t);
            var center = (Vector2I)((line.GetGlobalTransform() * sample) * pixels);
            return Enumerable.Range(-2, 5).Select(y => chart.GetPixel(center.X, center.Y + y)).MaxBy(c => c.R + c.G + c.B);
        }
        var firstAct = At("RouteAct0");
        var lastRoom = At("Map0_0_16").GetGlobalRect();
        CheckHeartPlacement(screen);
        Check(icon.GlobalPosition.X > lastRoom.End.X, "the final room stays clear of the heart");
        var scroll = (ScrollContainer)At("ComparisonScroll");
        var original = scroll.GetGlobalRect();
        var boss = At("SharedMap_2_14");
        var node = At("Map0_2_14");
        bool Shown(string name) => screen.FindChild(name, true, false) is Control c && c.IsVisibleInTree();
        Move(icon.GlobalPosition + Vector2.One);
        await Delay(.2);
        Check(!Shown("HpChart0") && icon.TextureClickMask != null && icon.TextureHover != null,
            "the outlined heart excludes the transparent corners from its hover area");
        await Screenshot("hp-trend-rest");
        Move(icon.GetGlobalRect().GetCenter());
        await Screenshot("hp-trend-chart");
        var paired = RunComparisonScreen.LayoutHpChart(null, act: 0, peak: 125);
        Check(!paired.Overlaps(42, 102) && paired.Overlaps(42, 101),
            "touching icons for separate rooms stay apart, one HP closer they overlap");
        var lines = Descendants(screen).OfType<Line2D>().Where(t => t.Name.ToString().StartsWith("HpLine")).ToArray();
        var values = Descendants(screen).OfType<Label>().Where(t => t.Name.ToString().StartsWith("HpValue") && t.IsVisibleInTree()).ToArray();
        Check(lines.Length == 6 && lines.Sum(l => l.Points.Length) == 97 && values.All(l => int.TryParse(l.Text, out _)) &&
            ((Label)At("HpValue0_0_0")).Text == "64" && !Shown("HpValue1_0_0") &&
            ((Label)At("HpValue0_0_2")).Text == "61" && !Shown("HpValue0_0_3") &&
            ((Label)At("HpValue0_2_14")).Text == "0" && ((Label)At("HpValue1_2_15")).Text == "45",
            "lines cover all visits, labeling only initial and changed HP through defeat and the extra boss");
        var points = HpLine(0, 0).Points;
        Check(lines.All(l => l.IsVisibleInTree()) && HpText("HpValue0_0_0") == Colors.White &&
            HpText("HpValue0_0_1") == Colors.White && HpText("HpValue0_2_14").ToHtml(false) == "ff542d" &&
            HpText("HpValue0_1_13").ToHtml(false) == "fff69a" && HpText("HpValue1_1_3").ToHtml(false) == "57ffd2",
            "shared values stay white, the left run reaches red-orange at zero, and full HP is pale yellow or turquoise");
        Check(HpText("HpValue0_0_7").G < HpText("HpValue0_0_8").G && HpText("HpValue0_0_8").G < HpText("HpValue0_0_2").G &&
            HpText("HpValue1_1_13").G < HpText("HpValue1_1_12").G && HpText("HpValue1_1_12").G < HpText("HpValue1_1_14").G,
            "paired labels brighten with HP on both the warm (15, 39, 61) and cool (26, 45, 65) scales");
        Check(points[1].Y < points[2].Y && points[2].Y == points[3].Y && points[2].Y > HpLine(1, 0).Points[2].Y &&
            Math.Abs(points[^1].X + firstAct.GlobalPosition.X - lastRoom.GetCenter().X) < 5,
            "both runs share a scale, preserve flat rooms and align to the route");
        Check(Shown("HpChart2") && !node.Visible && scroll.GetGlobalRect() == original &&
            At("Map0_0_16").GetGlobalRect() == lastRoom, "hover replaces the route without moving nodes or inventory");
        var miniature = (TextureRect)At("HpRoom0_2_14");
        Check(miniature.Texture == node.GetNode<TextureRect>("%Icon").Texture && miniature.Size.X == 24 &&
            Shown("HpRoom1_2_15") && !Shown("HpRoom0_2_15") &&
            Shown("HpRoom0_0_0") && !Shown("HpRoom1_0_0") && Shown("HpRoom0_0_3"),
            "miniatures use route icons, show unchanged rooms and stop at defeat");
        var lower = HpLine(0, 2).Points[14].Y;
        var upper = HpLine(1, 2).Points[14].Y;
        Check(lower - upper > miniature.Size.Y && !Shown("HpRoom1_2_14") && miniature.Material == null &&
            miniature.GetRect().GetCenter().Y == (lower + upper) / 2,
            "one shared boss keeps its native colors midway between the 0 and 60 HP lines");
        Check(At("HpValue0_2_14").GetRect().GetCenter().Y >= lower + 8 &&
            At("HpValue1_2_14").GetRect().GetCenter().Y <= upper - 8,
            "both HP numbers clear the lines when they are farther apart than the shared icon");
        var gold = At("HpRoom0_0_1");
        var blue = At("HpRoom1_0_1");
        Check(gold.SelfModulate == new Color("ffcd59") &&
            blue.SelfModulate == new Color("6bd5ff") && gold.GlobalPosition.X == blue.GlobalPosition.X &&
            gold.GetGlobalRect().End.Y <= blue.GlobalPosition.Y && !Shown("HpValue1_0_1"),
            "independent fights stack gold above blue at equal HP with one common value");
        CheckHpLabel(screen, "HpValue0_0_1", "HpRoom0_0_1", above: true);
        var actTwo = RunComparisonScreen.LayoutHpChart(null, act: 1, peak: 80);
        Check(HpLine(1, 1).Points[7].Y == actTwo.Y(80) && HpLine(0, 1).Points[7].Y == actTwo.Y(79),
            "fitting the stack at peak HP leaves the lines at 80 and 79 HP");
        CheckHpLabel(screen, "HpValue1_1_7", "HpRoom1_1_7", above: true);
        CheckHpLabel(screen, "HpValue0_1_7", "HpRoom0_1_7", above: false);
        CheckHpLabel(screen, "HpValue0_2_14", "HpRoom0_2_14", above: false);
        CheckHpLabel(screen, "HpValue1_2_14", "HpRoom0_2_14", above: true);
        CheckHpLabel(screen, "HpValue1_2_15", "HpRoom1_2_15", above: true);
        using (var chart = PointerViewport.GetTexture().GetImage())
        {
            var warmHigh = StrokeAt(chart, HpLine(0, 1), 13, .5f);
            var warmLow = StrokeAt(chart, HpLine(0, 2), 13, .75f);
            var coolHigh = StrokeAt(chart, HpLine(1, 2), 7, .5f);
            var coolLow = StrokeAt(chart, HpLine(1, 1), 12, .75f);
            Check(warmHigh.G > .9f * warmHigh.R && warmLow.G < .65f * warmLow.R &&
                coolHigh.G > coolHigh.B && coolLow.G < .8f * coolLow.B,
                $"paired lines fade from yellow to orange ({warmHigh}, {warmLow}) and turquoise to blue ({coolHigh}, {coolLow})");
            var scale = chart.GetSize() / PointerViewport.GetVisibleRect().Size;
            // Sample the artwork's center, away from the background and neighboring labels.
            foreach (var (side, slot) in new[] { (0, 6), (0, 14), (0, 8), (1, 11), (1, 3), (1, 5) })
            {
                var marker = At($"HpRoom{side}_0_{slot}");
                var rect = marker.GetGlobalRect();
                var center = (Vector2I)(rect.GetCenter() * scale);
                var radius = (Vector2I)(rect.Size * scale * .25f);
                var ink = (from y in Enumerable.Range(-radius.Y, 2 * radius.Y + 1)
                           from x in Enumerable.Range(-radius.X, 2 * radius.X + 1)
                           let pixel = chart.GetPixel(center.X + x, center.Y + y)
                           where side == 0 ? pixel.R > pixel.B + .08f : pixel.B > pixel.R + .08f
                           select side == 0 ? pixel.R : pixel.B).ToArray();
                Check(ink.Any(v => v > .8f) && ink.Any(v => v is > .24f and < .52f),
                    $"{marker.Name} retains contrasting details in the run's color");
            }
            var flame = chart.GetPixelv((Vector2I)(At("HpRoom0_0_15").GetGlobalRect().GetCenter() * scale));
            Check(flame.R > 2 * flame.G && flame.R > flame.B, "shared rest sites keep their red flame");
        }
        Check(At("HpRoom1_0_2").GetGlobalRect().End.Y <= At("HpRoom0_0_2").GlobalPosition.Y &&
            At("HpRoom1_0_2").GlobalPosition.X == At("HpRoom0_0_2").GlobalPosition.X &&
            At("HpRoom1_0_2").SelfModulate == blue.SelfModulate, "higher HP goes above lower HP for separate rooms");
        foreach (var down in new[] { true, false })
        {
            var center = icon.GetGlobalRect().GetCenter();
            PointerViewport.PushInput(new InputEventMouseButton
            {
                Position = center,
                GlobalPosition = center,
                ButtonIndex = MouseButton.Left,
                Pressed = down
            }, true);
            await Delay(.2);
            Check(Shown("HpChart2") && At("HpRoom0_2_14") == miniature && !node.Visible,
                $"mouse {(down ? "press" : "release")} does not change the chart");
        }
        Move(new(20, 20));
        await Delay(.3);
        Check(!Shown("HpChart2") && node.Visible && scroll.GetGlobalRect() == original,
            "clicking cannot latch the chart and leaving restores the route");
        Click(boss.GetGlobalRect().GetCenter(), MouseButton.Right);
        await Delay(.4);
        Move(icon.GetGlobalRect().GetCenter());
        await Delay(.3);
        Check(Shown("HpChart2") && screen.HasNode("PinnedRooms/RoomPanel0") && screen.HasNode("PinnedRooms/RoomPanel1"),
            "the normal node still pins both rooms and hover preserves them");
        Click(At("SwapRuns").GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        Move(At("HpTrend").GetGlobalRect().GetCenter());
        await Screenshot("hp-trend-swapped");
        Check(((Label)At("HpValue1_2_14")).Text == "0" && HpText("HpValue1_2_14").ToHtml(false) == "4673fa" &&
            HpText("HpValue0_1_3").ToHtml(false) == "fff69a" && Shown("HpRoom0_2_15"),
            "swapping runs gives the defeat deep blue and the new left run pale yellow at full HP");
        Move(new(20, 20));
        picks.Single(p => p.Name == "RightRun").Choose(-1);
        await WaitForComparison(screen);
        await Screenshot("hp-trend-route-single");
        CheckHeartPlacement(screen);
        var finalInventory = SoloInventoryBounds(screen);
        Move(At("HpTrend").GetGlobalRect().GetCenter());
        await Screenshot("hp-trend-chart-single");
        Check(SoloInventoryBounds(screen) == finalInventory,
            "hovering the heart keeps the final relic and card grids and their viewport in place");
        void CheckSoloLabels()
        {
            var labels = Descendants(screen).OfType<Label>().Where(t => t.Name.ToString().StartsWith("HpValue") && t.IsVisibleInTree()).ToArray();
            Check(labels.Length > 0 && labels.All(label =>
            {
                var value = label.GetGlobalRect().GetCenter();
                var room = At(label.Name.ToString().Replace("HpValue", "HpRoom")).GetGlobalRect();
                return label.HorizontalAlignment == HorizontalAlignment.Center &&
                    Math.Abs(value.X - room.GetCenter().X) < 1 && value.Y < room.Position.Y;
            }), "every solo HP number is centered above its own map icon");
        }
        CheckSoloLabels();
        Check(Shown("HpChart0") && !Shown("HpValue1_0_0") && Shown("HpValue0_1_0") &&
            !Shown("HpValue0_0_2") && ((Label)At("HpValue0_2_15")).Text == "45",
            "solo chart labels only the selected run's act starts and HP changes");
        var soloIcons = Descendants(screen).OfType<TextureRect>().Where(t => t.Name.ToString().StartsWith("HpRoom")).ToArray();
        var routeIcon = At("Map0_0_1").GetNode<TextureRect>("%Icon");
        var routeWidth = routeIcon.GetGlobalRect().Size.X;
        var chartWidth = At("HpRoom0_0_1").GetGlobalRect().Size.X;
        Check(chartWidth == Mathf.RoundToInt(routeWidth * .75f),
            $"solo chart uses {chartWidth}px icons, three quarters of the {routeWidth:F2}px route icons rounded to whole pixels");
        Check(soloIcons.Length == 49 && soloIcons.All(t => t.Material == null && t.SelfModulate == Colors.White),
            "solo inspection preserves the original colors and opacity of every room icon");
        Move(new(20, 20));
        await Delay(.15);
        Check(!Shown("HpChart0") && SoloInventoryBounds(screen) == finalInventory,
            "leaving the heart keeps the final inventory in place");
        picks.Single(p => p.Name == "LeftRun").Choose(defeated);
        await WaitForComparison(screen);
        picks.Single(p => p.Name == "RightRun").Choose(-1);
        await WaitForComparison(screen);
        var soloHeart = At("HpTrend").GetGlobalRect();
        var selected = At("MapHover0_2_8");
        Click(selected.GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        var entryInventory = SoloInventoryBounds(screen);
        var frame = At("RouteSelection");
        var selectionBounds = frame.GetGlobalRect();
        Check(frame.Visible && frame.Modulate.A == 1, "Act 3 selection is visible before preview");
        Move(soloHeart.GetCenter());
        await Screenshot("hp-trend-low");
        CheckSoloLabels();
        var healthy = HpText("HpValue0_1_0");
        var highHp = HpText("HpValue0_1_2");
        var upperMiddle = HpText("HpValue0_0_0");
        var recovered = HpText("HpValue0_0_8");
        var lowHp = HpText("HpValue0_0_7");
        Check(healthy.ToHtml(false) == "65ed89" && healthy.R < highHp.R && highHp.R < upperMiddle.R &&
            upperMiddle.R < upperMiddle.G && upperMiddle.G > recovered.G && recovered.R > recovered.G,
            "solo HP text goes from amber at 39 through yellow-green at 64 to green at 74 and 80");
        var warning = RunComparisonScreen.HpColor(20, 20);
        Check(RunComparisonScreen.HpColor(64, 64).IsEqualApprox(healthy) &&
            RunComparisonScreen.HpColor(15, 15).IsEqualApprox(lowHp) &&
            warning.IsEqualApprox(RunComparisonScreen.HpColor(20, 64)) &&
            warning.IsEqualApprox(RunComparisonScreen.HpColor(20, 100)),
            "the gradient reaches green at full HP but keeps the warning through 20 HP regardless of max HP");
        var lime = RunComparisonScreen.HpColor(60, 80);
        Check(Math.Abs(lime.R8 - 197) <= 1 && Math.Abs(lime.G8 - 209) <= 1 && Math.Abs(lime.B8 - 106) <= 1 &&
            lime.IsEqualApprox(RunComparisonScreen.HpColor(80, 110)),
            "the Oklab midpoint between amber and green tracks max HP above the warning range");
        Check(HpText("HpValue0_2_14").ToHtml(false) == "ff4545" && lowHp.R > 2 * lowHp.G &&
            lowHp.G < HpText("HpValue0_0_6").G && HpText("HpValue0_0_6").G < recovered.G &&
            RunComparisonScreen.HpColor(40, 80).ToHtml(false) == "ffb045",
            "the solo gradient distinguishes zero, 15, 22 and 39 HP on the way to amber at 40/80");
        var finalDrop = HpLine(0, 2);
        var firstActPoints = HpLine(0, 0).Points;
        var roomGap = firstActPoints[1].X - firstActPoints[0].X;
        var drop = finalDrop.Points[^1].Y - finalDrop.Points[^2].Y;
        var actOneSwing = firstActPoints[7].Y - firstActPoints[15].Y;
        Check(drop >= roomGap && Mathf.IsEqualApprox(drop, actOneSwing),
            "the 63 HP changes in Acts 1 and 3 span at least one column vertically at the same scale");
        Check(frame.Modulate.A == 0 && frame.GetGlobalRect() == selectionBounds && At("HpTrend").GetGlobalRect() == soloHeart &&
            SoloInventoryBounds(screen) == entryInventory && At("HpRoom0_2_14").GetGlobalRect().End.Y < scroll.GlobalPosition.Y,
            "the solo chart hides the selection without moving the heart or overlapping the fixed entry inventory");
        using var rendered = PointerViewport.GetTexture().GetImage();
        var high = StrokeAt(rendered, HpLine(0, 0), 14, .5f);
        var middle = StrokeAt(rendered, finalDrop, 13, .5f);
        var low = StrokeAt(rendered, finalDrop, 13, .78f);
        Check(high.G > high.R && middle.R > middle.G && middle.G > .55f * middle.R &&
            middle.G < .7f * middle.R && low.G < .5f * low.R,
            $"the green plateau and final drop pass through orange at 31 HP and red-orange at 14 HP ({high}, {middle}, {low})");
        Move(new(20, 20));
        await Delay(.15);
        Check(SoloInventoryBounds(screen) == entryInventory && At("HpTrend").GetGlobalRect() == soloHeart &&
            !Shown("HpChart0") && Shown("Map0_2_14"), "leaving the heart restores the route without moving the entry inventory");
        Check(frame.Visible && frame.Modulate.A == 1 && frame.GetGlobalRect() == selectionBounds &&
            frame.GetGlobalRect().GetCenter().DistanceTo(selected.GetGlobalRect().GetCenter()) < 1,
            $"selection {frame.GetGlobalRect()} returns to room {selected.GetGlobalRect()} after the chart closes");
        Click(selected.GetGlobalRect().GetCenter());
        Move(new(20, 20));
        await WaitForComparison(screen);

        scroll.ScrollVertical = 40;
        await Delay(.2);
        var scrolled = SoloInventoryBounds(screen);
        Move(soloHeart.GetCenter());
        await Delay(.3);
        Check(scroll.ScrollVertical > 0 && Shown("HpChart0") && SoloInventoryBounds(screen) == scrolled,
            "HP hover preserves a partially scrolled solo deck");
        Move(new(20, 20));
        await Delay(.2);
        Check(!Shown("HpChart0") && SoloInventoryBounds(screen) == scrolled,
            "leaving the heart preserves the same scroll position");
        scroll.ScrollVertical = 0;

        var soloLastRoom = At("Map0_0_16");
        var originalRoom = soloLastRoom.GetGlobalRect();
        // Reproduce the centered single-act layout without changing the saved history.
        var laterActs = new[] { At("RouteAct1").GetParent<Control>(), At("RouteAct2").GetParent<Control>() };
        foreach (var row in laterActs) row.Hide();
        await Delay(.3);
        var shortHeart = At("HpTrend").GetGlobalRect();
        CheckHeartPlacement(screen);
        var shortInventory = SoloInventoryBounds(screen);
        Move(shortHeart.GetCenter());
        await Delay(.4);
        Check(Shown("HpChart0") && SoloInventoryBounds(screen) == shortInventory &&
            At("HpTrend").GetGlobalRect() == shortHeart, "a single act keeps the heart and inventory in place during hover");
        Move(new(20, 20));
        await Delay(.3);
        Check(!Shown("HpChart0") && At("HpTrend").GetGlobalRect() == shortHeart, "the heart stays in place after hover");
        foreach (var row in laterActs) row.Show();

        var originalSize = captureViewport!.Size2DOverride;
        captureViewport.Size2DOverride = new(1440, 1260);
        await Screenshot("hp-trend-narrow");
        CheckHeartPlacement(screen);
        Check(soloLastRoom.GetGlobalRect().End.X < At("HpTrend").GlobalPosition.X &&
            At("CloseComparison").GetGlobalRect().End.X < At("ActTitle1").GlobalPosition.X,
            "narrowing the window keeps the final room clear of the heart and the act title clear of Back");
        captureViewport.Size2DOverride = originalSize;
        await Delay(.3);
        Check(At("HpTrend").GetGlobalRect() == soloHeart && soloLastRoom.GetGlobalRect() == originalRoom,
            "the heart and final room return to their original positions after resizing");
    }

    private static async Task DoubleBoss(Control screen, string[] files)
    {
        var records = files.Select(f => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))!.AsObject())
            .OrderBy(h => h["ascension"]!.GetValue<int>()).ToArray();
        var all = Descendants(screen).ToArray();
        CheckInventorySlots(screen, records);
        await Screenshot("overview");
        await CheckFrozen(screen);
        await CheckDefeatFloor(screen);
        await Hover(all.OfType<Control>().Single(c => c.Name == "MapHover1_2_15"), "second-boss-hover");
        CheckRoomDetails((records[1], 1, 2, 15));
    }

    private static async Task CheckDefeatFloor(Control screen)
    {
        var all = Descendants(screen).ToArray();
        var loss = new Color("ff8a84");
        var summaryFloor = Descendants(all.OfType<RunPicker>().Single(p => p.Name == "LeftRun"))
            .OfType<Label>().Single(l => l.Text == "48" && l.IsVisibleInTree());
        Check(summaryFloor.GetThemeColor("font_color") == loss, "the defeated A9 summary shows its final floor in red");
        await Hover(all.OfType<Control>().Single(c => c.Name == "SharedMap_2_14"), "first-boss-hover");
        var panels = Descendants(Tree.Root).OfType<PanelContainer>().Where(c => c.IsVisibleInTree() && c.Name.ToString().StartsWith("RoomPanel"))
            .OrderBy(c => c.Name.ToString()).ToArray();
        var floorColors = panels.Select(p => RoomFloorLabel(p).GetThemeColor("font_color"));
        Check(floorColors.SequenceEqual(new[] { loss, new Color("aeb7c4") }), "only the run defeated at Test Subject shows floor 48 in red");
        var vitals = Descendants(panels[0]).OfType<GridContainer>().Single(c => c.Name == "RoomVitals");
        string[] HpRow(int row) => Descendants(vitals.GetChild(row * vitals.Columns)).OfType<Label>().Select(l => l.Text).Where(s => s != "").ToArray();
        Check(HpRow(0).SequenceEqual(["63", "/", "80"]) && HpRow(1).SequenceEqual(["−65", "+2"]) && HpRow(2).SequenceEqual(["0"]),
            "the A9 death preserves Blood Vial healing and the zero-HP exit");
        CheckHeart(Descendants(vitals.GetChild(2 * vitals.Columns)).OfType<TextureProgressBar>().Single(), 0, 80);
    }

    private static async Task BootsCompass(Control screen, string[] files)
    {
        var histories = files.Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToArray();
        var records = histories.Where(r => RunComparisonData.GoldenCompassAct(r) == 1).OrderBy(h => (int)h["ascension"]!).ToArray();
        Check(records.Select(r => (int)r["ascension"]!).SequenceEqual(new[] { 9, 10 }) &&
            records.All(r => (string?)r["seed"] == "BOOTSCOMPASS197" && (bool)r["win"]!), "A9 and A10 won on the filtered seed");
        var nodes = Descendants(screen).OfType<Control>().ToArray();
        for (int side = 0; side < 2; side++)
        {
            var r = records[side];
            var offers = r["seedline_comparison"]!["offers"]!.AsArray().Where(o => (string?)o!["kind"] == "ancient").ToArray();
            foreach (var (act, source, relic) in new[] { (0, "EVENT.NEOW", "RELIC.WINGED_BOOTS"), (1, "EVENT.TEZCATARA", "RELIC.GOLDEN_COMPASS") })
            {
                var offer = offers.Single(o => (int)o!["at"]![0]! == act)!;
                var picked = offer["actions"]!.AsArray().First(a => (string?)a!["result"] == "success")!["items"]![0]!.GetValue<int>();
                Check((string?)offer["source"] == source && (string?)offer["items"]![picked]!["value"]!["relic"]!["id"] == relic,
                    $"run {side} received {relic} from {source}");
            }
            var uses = r["seedline_comparison"]!["winged_boots_floors"]!.AsArray().Select(f => (int)f!).ToArray();
            var badges = nodes.Where(c => c.Name == $"BootsUse{side}" || c.Name == "SharedBootsUse").ToArray();
            Check(badges.Cast<PanelContainer>().All(b => ((StyleBoxFlat)b.GetThemeStylebox("panel")).BorderWidthLeft == 0) && uses.SequenceEqual(new[] { 7, 14, 15 }) && badges.Select(c => c.GetParent<Line2D>().Name.ToString()).SequenceEqual(uses.Select(f => $"RouteEdge0_{f - 1}")),
                $"run {side} marks all three recorded Boots transitions");
            Check(RunComparisonData.GoldenCompassAct(r) == 1 && r["map_point_history"]![1]!.AsArray().Count == 18, $"run {side} took the Golden Path in act two");
        }
        await Screenshot("overview");
        var trend = nodes.Single(t => t.Name == "HpTrend");
        var scroll = nodes.Single(t => t.Name == "ComparisonScroll");
        var inventory = scroll.GetGlobalRect();
        Move(trend.GetGlobalRect().GetCenter());
        await Screenshot("hp-chart-shared");
        Control RoomMarker(int slot) => (Control)screen.FindChild($"HpRoom0_0_{slot}", true, false)!;
        Check(new[] { 3, 7, 9 }.All(i => RoomMarker(i).Material != null && RoomMarker(i).SelfModulate == Colors.White) &&
            RoomMarker(1).Material == null && RoomMarker(5).Material == null,
            "shared question marks, resolved unknown fights and chests use white while monsters and campfires retain their artwork");
        // Only Act 3 has an unshared room (the extra boss). The pair peaks at 80 HP.
        var splitIcon = (TextureRect)screen.FindChild("HpRoom0_2_3", true, false)!;
        Check(RoomMarker(3).Size == new Vector2(24, 24) && RoomMarker(3).Size == splitIcon.Size,
            "fully shared and split acts use the same 24px room icons");
        var sharedPath = ((Line2D)screen.FindChild("HpLine0_0", true, false)!).Points;
        var splitPath = ((Line2D)screen.FindChild("HpLine0_2", true, false)!).Points;
        const float sevenHp = 7 * 50f / 80;
        Check(sharedPath[13].Y - sharedPath[6].Y == sevenHp && splitPath[14].Y - splitPath[13].Y == sevenHp,
            "the drop from 78 to 71 HP spans the same distance in Acts 1 and 3");
        Check(scroll.GetGlobalRect() == inventory, "hovering the HP chart keeps the inventory in place on shared routes");
        CheckHpLabel(screen, "HpValue0_0_3", "HpRoom0_0_3", above: true);
        CheckHpLabel(screen, "HpValue0_0_12", "HpRoom0_0_12", above: true);
        CheckHpLabel(screen, "HpValue1_0_12", "HpRoom0_0_12", above: false);
        Check(screen.FindChild("HpRoom0_2_4", true, false) is TextureRect &&
            screen.FindChild("HpRoom0_2_5", true, false) is TextureRect &&
            screen.FindChild("HpValue0_2_5", true, false) == null, "flat sections keep their room icons without repeating HP");
        Check(screen.FindChild("HpValue0_2_11", true, false) is Label { Text: "78" } healed &&
            healed.GetThemeColor("font_color").ToHtml(false) == "fff69a",
            "healing to 78/78 reaches pale yellow after max HP falls from 80");
        Move(new(20, 20));
        await Delay(.3);
        Check(!nodes.Any(c => c.Name == "WingedBootsUses") && nodes.Count(c => c.Name == "SharedBootsUse") == 3,
            "shared Boots edges have one badge each and neither selector repeats a use count");
        await Hover(nodes.Single(c => c.Name == "SharedMap_0_3"), "tablet");
        var tablet = Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        var slot = Descendants(tablet).OfType<NPotionHolder>().First();
        var clip = Descendants(tablet).OfType<ScrollContainer>().First().GetGlobalRect();
        Move(slot.GetGlobalRect().GetCenter());
        await Screenshot("checkpoint-potion-hover", .125);
        var raised = slot.Potion!.Image.GetGlobalRect();
        Check(raised.Position.Y < slot.GetParent<Control>().GlobalPosition.Y && clip.Encloses(raised),
            "the top-row potion rises above the belt without being clipped by the room scroll area");
        var tabletOptions = Descendants(tablet).OfType<Label>().Where(l => l.Text is "×" or "✓").ToArray();
        Check(tabletOptions.Select(l => l.Text).SequenceEqual(new[] { "×", "✓" }) &&
            tabletOptions[1].GetParent().GetChild<Label>(1).Text == "Smash", "Tablet keeps Smash second with its native option title");
        var padding = tablet.GetThemeStylebox("panel");
        Check(padding.ContentMarginLeft == 20 && padding.ContentMarginTop == 16 &&
            padding.ContentMarginRight == 16 && padding.ContentMarginBottom == 12, "room contents have extra padding on the left and top");
        await Hover(nodes.Single(c => c.Name == "SharedMap_0_6"), "boots-combat");
        var phrogs = Descendants(Tree.Root).OfType<TextureRect>().Where(c => c.Name == "MonsterPortrait" && c.IsVisibleInTree()).ToArray();
        Check(phrogs.Length == 2 && phrogs[0].Texture is ImageTexture && phrogs[0].Texture == phrogs[1].Texture,
            "both shared elite boxes show the same cached opening Phrog still");
        await Hover(nodes.Single(c => c.Name == "SharedMap_1_0"), "golden-compass");
        await Hover(nodes.Single(c => c.Name == "SharedMap_2_4"), "max-hp-change");
        foreach (var grid in Descendants(Tree.Root).OfType<GridContainer>().Where(g => g.Name == "RoomVitals" && g.IsVisibleInTree()))
        {
            var exit = grid.GetChild(2 * grid.Columns);
            Check(Descendants(exit).OfType<Label>().Select(l => l.Text).SequenceEqual(new[] { "78", "/", "78" }),
                "when both HP values change the exit shows both with a slash");
        }
        var maxLoss = Descendants(Tree.Root).OfType<Label>().First(l => l.IsVisibleInTree() && l.AccessibilityName == "Max HP lost");
        var segments = maxLoss.GetParent().GetParent().GetChildren().OfType<HBoxContainer>().ToArray();
        var totals = maxLoss.GetParent().GetParent().GetParent().GetParent().GetChild(0).GetChild(1).GetChildren().OfType<Label>().ToArray();
        Check(maxLoss.Text == "−2" && segments.Length == 2 && totals.Length == 3 &&
            segments.Select((group, i) => Math.Abs(group.GetGlobalRect().GetCenter().X - totals[2 * i].GetGlobalRect().GetCenter().X) <= 1).All(ok => ok) &&
            totals[1].GetThemeFontSize("font_size") == 14 && totals[1].GetThemeColor("font_color") == new Color("858585"),
            "HP and max HP changes center under their respective totals with a subdued slash");
        await Hover(nodes.Single(c => c.Name == "SharedMap_2_14"), "queen");
        var queenRoom = Descendants(Tree.Root).OfType<PanelContainer>().First(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        var cast = Descendants(queenRoom).First(c => c.Name == "MonsterPortrait").GetParent().GetChildren().OfType<TextureRect>().ToArray();
        Check(cast.Length == 2 && cast[1].AccessibilityName == "Queen" && cast[0].Size.Y < cast[1].Size.Y, "Queen and her servant retain different native portrait sizes");
        await Hover(nodes.Single(c => c.Name == "MapHover1_2_15"), "extra-boss");
        CheckRoomDetails((records[1], 1, 2, 15));
        await Hover(nodes.Single(c => c.Name == "SharedMap_0_15"), "campfire");
        var camp = Descendants(Tree.Root).OfType<PanelContainer>().First(c => c.Name == "RoomPanel1" && c.IsVisibleInTree());
        var choice = Descendants(camp).OfType<TextureRect>().Single(t => t.Name == "CampfireChoice");
        var upgrade = Descendants(camp).OfType<Label>().Single(l => l.Text.StartsWith("↑ "));
        Check(upgrade.Text.EndsWith('+') && choice.Texture != null && choice.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered && Math.Abs(choice.Size.Aspect() - choice.Texture.GetSize().Aspect()) < .02f && choice.GetGlobalRect().End.Y <= upgrade.GlobalPosition.Y,
            "campfire shows the uncropped native option before the upgraded card");
        var flames = nodes.OfType<TextureRect>().Where(t => t.Name == "AscensionBadge" && t.IsVisibleInTree()).ToArray();
        Check(flames.Length == 2 && flames.All(t => t.GetChild<Label>(0).GetThemeConstant("outline_size") == 8 && t.MouseFilter == Control.MouseFilterEnum.Ignore && t.TooltipText == "") &&
            flames.Select(t => t.GetChild<Label>(0).Text).Order().SequenceEqual(new[] { "10", "9" }),
            "A9 and A10 appear inside tooltip-free selector flames");
        await Hover(nodes.Single(c => c.Name == "SharedMap_1_7"), "slippery-bridge");
        var bridge = Descendants(Tree.Root).OfType<PanelContainer>().First(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        var bridgeLabels = Descendants(bridge).OfType<Label>().ToArray();
        var bridgeOffers = bridgeLabels.Where(l => l.Text is "×" or "✓")
            .Select(l => l.GetParent().GetChildren().OfType<Label>()).ToArray();
        Check(bridgeOffers.Length == 2 && bridgeOffers.All(row => row.Count(NeutralItemDot) == 1) &&
            bridgeOffers.Count(row => row.Any(l => l.Text.Contains("Iron Wave"))) == 1 &&
            !bridgeLabels.Any(l => l.Text.Contains("Hold On", StringComparison.OrdinalIgnoreCase)) &&
            !Descendants(bridge).Any(c => c.Name == "ChoiceDivider"), "each Slippery Bridge offer has one neutral dot and no divider");
        await Hover(nodes.Single(c => c.Name == "SharedMap_1_9"), "doll-room");
        var doll = Descendants(Tree.Root).OfType<PanelContainer>().First(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        var marks = Descendants(doll).OfType<Label>().Where(l => l.Text is "×" or "✓").ToArray();
        Check(Descendants(doll).OfType<ColorRect>().Count(c => c.Name == "ChoiceDivider") == 1 &&
            marks.Count(l => l.Text == "×") == 3 && marks.Select(l => l.GetParent().GetChild<Label>(1).GlobalPosition.X).Distinct().Count() == 1,
            "Doll Room separates its two decisions and aligns all option titles");

        await Hover(nodes.Single(c => c.Name == "SharedMap_1_15"), "entomancer-potions");
        var entomancer = Descendants(Tree.Root).OfType<PanelContainer>().First(c => c.Name == "RoomPanel0" && c.IsVisibleInTree());
        var potionImages = Descendants(entomancer).OfType<TextureRect>()
            .Where(t => t.AccessibilityName is "Stable Serum" or "Strength Potion" && t.IsVisibleInTree()).ToArray();
        Check(potionImages.Length == 2 && potionImages.All(t => t.Size == Vector2.One * (t.AccessibilityName == "Stable Serum" ? 21 : 46)),
            "Entomancer shows the used potion smaller than a belt slot and the acquired potion at reward size");
        var belted = Descendants(entomancer).OfType<NPotionHolder>().First(h => h.Potion?.Model.Title.GetFormattedText() == "Stable Serum");
        Check(belted.Potion!.Image.GetGlobalRect().Size.X > potionImages.Single(t => t.AccessibilityName == "Stable Serum").GetGlobalRect().Size.X,
            "the same potion renders larger in the checkpoint belt than in the change row");
        Move(belted.GetGlobalRect().GetCenter()); await Delay(.8);
        Check(belted.Get("IsFocused").AsBool() && !Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>().Any(),
            "hovering a checkpoint potion keeps the room panel without a native potion tooltip");

        Move(new(20, 20));
        var left = nodes.OfType<RunPicker>().Single(c => c.Name == "LeftRun");
        var right = nodes.OfType<RunPicker>().Single(c => c.Name == "RightRun");
        var earring = nodes.OfType<ComparisonRelicSlot>().Single(c => c.Name == "Relic0_WHISPERING_EARRING");
        var parasol = nodes.OfType<ComparisonRelicSlot>().Single(c => c.Name == "Relic1_LORDS_PARASOL");
        await Hover(earring, "act-three-relic-hover");
        CheckRoundedHighlight(parasol);
        right.EmitSignal(Button.SignalName.Pressed);
        await Delay(.2);
        right.Rows.GetChild<Button>(1).EmitSignal(Button.SignalName.Pressed);
        await Delay(.3);
        left.EmitSignal(Button.SignalName.Pressed);
        await Delay(.2);
        left.Rows.GetChild<Button>(1).EmitSignal(Button.SignalName.Pressed);
        await Delay(.5);
        left.EmitSignal(Button.SignalName.Pressed);
        await Delay(.2);
        Check(left.Selected == 1 && left.Rows.GetChild<Button>(right.Selected).Disabled, "reopening keeps the new choice and disables the opposite run");
        CheckPickerRows(left, left.Selected);
        left.Menu.Hide();
        var cocoa = histories.Single(r => RunComparisonData.GoldenCompassAct(r) != 1);
        var cols = RunComparisonData.RouteColumns(records[1], cocoa, 1);
        Check((int)cocoa["ascension"]! == 10 && cols.Count(c => c.HasA && !c.HasB) == 2 &&
            cocoa["players"]![0]!["relics"]!.AsArray().Any(r => (string?)r!["id"] == "RELIC.VERY_HOT_COCOA"),
            "the two real A10s differ by two Golden Compass columns in Act 2");
        var route = Descendants(screen).OfType<Control>().Single(c => c.Name == "RouteAct1");
        var restEdge = Descendants(route).OfType<Line2D>().Single(e => e.Name == "RouteEdge1_16").Points;
        Check(restEdge.Length > 4 && restEdge[1].Y == restEdge[0].Y && restEdge[1].X > (restEdge[0].X + restEdge[^1].X) / 2 &&
            restEdge.Skip(1).Zip(restEdge.Skip(2)).All(p => p.First.Y >= p.Second.Y),
            "Cocoa stays on its lane across the Compass-only columns and curves up on the final approach");
        await Screenshot("alternate-a10");
        trend = (Control)screen.FindChild("HpTrend", true, false)!;
        Move(trend.GetGlobalRect().GetCenter());
        await Screenshot("hp-chart-compass");
        var upper = ((Line2D)route.FindChild("HpLine0_1", true, false)!).Points;
        var lower = ((Line2D)route.FindChild("HpLine1_1", true, false)!).Points;
        Check(upper.Length == 18 && lower.Length == 16 && lower[^1].X == upper[^1].X &&
            lower[15].X - lower[13].X > 3 * (lower[13].X - lower[12].X),
            "HP lines skip missing rooms and meet at the aligned boss");
        Move(new(20, 20));
        await Delay(.3);
        async Task<PanelContainer> CocoaRoom(int act, int index, string screenshot)
        {
            var column = RunComparisonData.RouteColumns(records[1], cocoa, act).Single(c => c.B == index);
            var name = column.Shared ? $"SharedMap_{act}_{column.Index}" : $"MapHover1_{act}_{index}";
            await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == name), screenshot);
            return Descendants(Tree.Root).OfType<PanelContainer>().Single(c => c.IsVisibleInTree() && c.Name == "RoomPanel1");
        }
        Color RewardBorder(PanelContainer room, string title)
        {
            var reward = Descendants(room).OfType<PanelContainer>().Single(c => c.AccessibilityName.StartsWith(title + " · "));
            return ((StyleBoxFlat)reward.GetThemeStylebox("panel")).BorderColor;
        }
        var compass = Descendants(screen).OfType<ComparisonRelicSlot>().Single(c => c.Name == "Relic0_GOLDEN_COMPASS");
        var cocoaRelic = Descendants(screen).OfType<ComparisonRelicSlot>().Single(c => c.Name == "Relic1_VERY_HOT_COCOA");
        await Hover(compass, "ancient-relic-hover");
        CheckRoundedHighlight(cocoaRelic);
        await Hover(cocoaRelic, "ancient-relic-reverse");
        CheckRoundedHighlight(compass);
        var unusedShop = await CocoaRoom(0, 4, "unused-shop-removal");
        var service = Descendants(unusedShop).OfType<TextureRect>().Single(t => t.AccessibilityName == "Removal");
        Check(service.Texture.ResourcePath.EndsWith("merchant_room/card_removal_00.png") && service.Size.X == service.Size.Y &&
            service.Size.X == 100, "an unused shop removal uses the gold merchant token at shop-card width");
        var paidShop = await CocoaRoom(2, 3, "purchased-shop-removal");
        var shopRemoval = Descendants(paidShop).OfType<PanelContainer>().Single(c => c.AccessibilityName == "Strike · removed");
        Check(Descendants(shopRemoval).OfType<NCard>().Count() == 1 && Descendants(shopRemoval).Any(c => c.Name == "TrashMark") &&
            ((StyleBoxFlat)shopRemoval.GetThemeStylebox("panel")).BorderColor == new Color("626d7a"), "a purchased shop removal shows the card once with a gray frame and trash icon");
        CheckRemovedCardPose(shopRemoval);
        var discards = Descendants(paidShop).OfType<PanelContainer>().Where(c => c.AccessibilityName is "Dexterity Potion · removed" or "Attack Potion · removed").ToArray();
        Check(discards.Length == 2 && discards.All(c => OpacityWithin(c.GetChild<TextureRect>(0), c) == 1 &&
            ((StyleBoxFlat)c.GetThemeStylebox("panel")).BorderColor == new Color("626d7a")),
            "discarded potion previews stay opaque and share the removed card's gray frame");
        foreach (var frame in discards.Append(shopRemoval)) CheckTrashCorner(frame);
        var hopper = await CocoaRoom(1, 1, "hopper-removals");
        var removed = Descendants(hopper).OfType<PanelContainer>().Single(c => c.AccessibilityName == "Stampede+ · removed");
        var removedCard = Descendants(removed).OfType<NCard>().Single();
        Check(removedCard.Model!.Title == "Stampede+" &&
            ((StyleBoxFlat)removed.GetThemeStylebox("panel")).BorderColor == new Color("626d7a") &&
            Descendants(removed).Any(c => c.Name == "TrashMark"), "Hopper shows the removed upgraded card with a gray border and trash icon");
        CheckTrashCorner(removed);
        CheckRemovedCardPose(removed);
        var prism = await CocoaRoom(1, 12, "prism-potion");
        Check(RewardBorder(prism, "Strength Potion") == new Color("99df9e") && RewardBorder(prism, "Vambrace") == new Color("99df9e"),
            "Infested Prism marks the taken potion green and marks the taken relic green");
        var delta = Descendants(prism).Single(c => c.Name == "PotionChanges");
        Check(Descendants(delta).OfType<TextureRect>().Select(t => t.AccessibilityName).SequenceEqual(new[] { "Stable Serum" }) &&
            Descendants(Descendants(prism).Single(c => c.Name == "RoomRewards")).OfType<TextureRect>().Any(t => t.AccessibilityName == "Strength Potion"),
            "Infested Prism folds only the used potion into the belt column and keeps the acquired potion with rewards");
        var future = await CocoaRoom(1, 13, "future-potions");
        Check(!Descendants(future).OfType<Label>().Any(l => l.Text == "Card reward skipped") &&
            Descendants(future).OfType<Label>().Count(l => l.Name == "SkippedReward" && l.GetThemeColor("font_color") == new Color("aeb7c4") &&
                l.AnchorRight == 1 && l.AnchorBottom == 1 && l.AnchorLeft == 1 && l.AnchorTop == 1) == 3 &&
            Descendants(future).OfType<Label>().Single(l => l.Text == "Traded").GetParent().GetChildren()
                .OfType<TextureRect>().Single().AccessibilityName == "Strength Potion" &&
            !Descendants(future).OfType<Control>().Any(c => c.AccessibilityName == "Discard / remove"),
            "The Future of Potions distinguishes the actual trade from the skipped card reward");
        Check(Descendants(future).OfType<Control>().Where(c => c.HasMeta("outcome") && c.GetMeta("outcome").AsString() == "skipped" && Descendants(c).OfType<NCard>().Any())
            .All(c => ((StyleBoxFlat)c.GetThemeStylebox("panel")).BorderColor.A == 0 &&
                Descendants(c).Any(n => n is Control f && f.Scale.IsEqualApprox(new Vector2(.9f, .9f)) &&
                    Mathf.IsEqualApprox(f.CustomMinimumSize.X, 100))),
            "skipped reward faces are 90 units wide in 100-unit slots without red outlines");
        var nexus = await CocoaRoom(2, 12, "nexus-potion");
        Check(RewardBorder(nexus, "Flex Potion") == new Color("ff8a84") && RewardBorder(nexus, "Red Skull") == new Color("99df9e"),
            "Soul Nexus marks the skipped Flex Potion red and the taken Red Skull green");
        await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == "SharedMap_1_0"), "alternate-ancient");
        var path = Descendants(Tree.Root).OfType<Control>().Where(c => (c.Name == "RoomPanel0" || c.Name == "RoomPanel1") && c.IsVisibleInTree()).ToArray();
        Check(path.All(p => !Descendants(p).OfType<Label>().Any(l => l.Text == "Ancient")) && path.Length == 2 && new[] { "Golden Compass", "Very Hot Cocoa" }.Select((relic, side) =>
            Descendants(path.Single(c => c.Name == $"RoomPanel{side}")).OfType<PanelContainer>().Any(c => c.AccessibilityName == relic + " · success")).All(ok => ok),
            "Tezcatara shows the different chosen relics side by side");

    }

    private static void CheckRoomPanelGap(Control left, Control right)
    {
        var gap = right.Position.X - left.GetRect().End.X;
        Check(Mathf.IsEqualApprox(gap, 12), $"paired room panels have a 12-unit gap (actual {gap})");
    }

    private static Label RoomFloorLabel(Node room) =>
        Descendants(room.FindChild("RoomHeader", true, false)).OfType<Label>()
            .Single(l => l.IsVisibleInTree() && int.TryParse(l.Text, out _));

    private static void CheckRoomDetails(params (System.Text.Json.Nodes.JsonObject Run, int Side, int Act, int Index)[] expected)
    {
        var rooms = Descendants(Tree.Root).OfType<PanelContainer>().Where(c => c.IsVisibleInTree() && c.Name.ToString().StartsWith("RoomPanel")).OrderBy(c => c.GlobalPosition.X).ToArray();
        Check(rooms.Length == expected.Length, $"hover shows exactly {expected.Length} room histories");
        if (rooms.Length == 2) CheckRoomPanelGap(rooms[0], rooms[1]);
        foreach (var (room, entry) in rooms.Zip(expected))
        {
            var acts = entry.Run["map_point_history"]!.AsArray();
            var floor = acts.Take(entry.Act).Sum(a => a!.AsArray().Count) + entry.Index + 1;
            var stats = acts[entry.Act]![entry.Index]!["player_stats"]![0]!;
            var header = room.FindChild("RoomHeader", true, false);
            var floorLabel = RoomFloorLabel(room);
            var icons = Descendants(header).OfType<TextureRect>().Where(i => i.IsVisibleInTree()).OrderBy(i => i.GlobalPosition.X).ToArray();
            var floorIcon = icons[0];
            var nodeIcon = icons[1];
            Check(floorIcon.AccessibilityName == NoticeText.Comparison("Floor") && floorLabel.Text == floor.ToString() &&
                floorIcon.GetGlobalRect().End.X <= floorLabel.GlobalPosition.X && floorLabel.GetGlobalRect().End.X <= nodeIcon.GlobalPosition.X &&
                nodeIcon.Texture != null && floorIcon.SelfModulate.A == 1 && nodeIcon.SelfModulate.A == 1,
                $"floor {floor} and resolved node icons lead run {entry.Side} history at full opacity");
            Check(nodeIcon.CustomMinimumSize == floorIcon.CustomMinimumSize + new Vector2(3, 3),
                $"floor {floor} room icon is slightly larger than the floor icon");
            if (Descendants(header).OfType<Label>().FirstOrDefault(l => l.Text.EndsWith(" turns")) is { } turns)
            {
                var title = Descendants(header).OfType<Label>().Single(l => l.IsVisibleInTree() && l.Text == nodeIcon.AccessibilityName);
                float Baseline(Label label)
                {
                    var font = label.GetThemeFont("font");
                    var size = label.GetThemeFontSize("font_size");
                    return label.GetGlobalRect().GetCenter().Y + font.GetAscent(size) - font.GetHeight(size) / 2;
                }
                Check(Math.Abs(Baseline(turns) - Baseline(title)) <= 1, $"floor {floor} title and turns share a text baseline");
            }
            var vitals = Descendants(room).OfType<GridContainer>().Single(c => c.Name == "RoomVitals");
            var cells = vitals.GetChildren().Cast<Control>().Where((_, i) => i % vitals.Columns < 2).ToArray();
            string Values(Control cell) => string.Join(" ", Descendants(cell).OfType<Label>().Select(c => c.Text).Where(t => t != ""))
                .Replace(" / ", "/").Replace("+ ", "+").Replace("− ", "−");
            var hpMoved = cells.Length == 6 && (Values(cells[2]) is not ("" or "0") || Values(cells[0]) != $"{stats["current_hp"]}/{stats["max_hp"]}");
            var goldMoved = cells.Length == 6 && (Values(cells[3]) != "" || Values(cells[1]) != stats["current_gold"]!.ToString());
            var entryHp = Values(cells[0]).Split('/');
            var finalHp = new[] { stats["current_hp"]!.ToString(), stats["max_hp"]!.ToString() };
            var exitHp = string.Join("/", finalHp.Where((value, i) => cells.Length != 6 || value != entryHp[i]));
            var exitGold = !goldMoved && hpMoved ? "" : stats["current_gold"]!.ToString();
            Check(Values(cells[^2]) == exitHp && Values(cells[^1]) == exitGold,
                $"floor {floor} shows the saved exit values without repeating an unchanged stat beside a changed one");
            var exitHeart = Descendants(cells[^2]).OfType<TextureProgressBar>().SingleOrDefault();
            Check((exitHeart != null) == (exitHp != ""),
                $"floor {floor} shows the exit heart only with a changed HP total or a standalone total");
            if (exitHeart != null)
                CheckHeart(exitHeart, int.Parse(finalHp[0]), int.Parse(finalHp[1]));
            if (cells.Length == 6)
            {
                CheckHeart(Descendants(cells[0]).OfType<TextureProgressBar>().Single(), int.Parse(entryHp[0]), int.Parse(entryHp[1]));
                Check(!Descendants(cells[2]).OfType<Label>().Any(l => l.Text == "0"), "zero HP variation is omitted");
                var previous = acts.SelectMany(a => a!.AsArray()).Take(floor - 1).LastOrDefault()?["player_stats"]?[0];
                if (previous != null)
                    Check(Values(cells[0]) == $"{previous["current_hp"]}/{previous["max_hp"]}" && Values(cells[1]) == previous["current_gold"]!.ToString(),
                        $"floor {floor} starts from the preceding snapshot");
                Check(cells[0].Position.X == cells[2].Position.X && cells[2].Position.X == cells[4].Position.X &&
                    cells[1].Position.X == cells[3].Position.X && cells[3].Position.X == cells[5].Position.X &&
                    cells[0].Position.Y < cells[2].Position.Y && cells[2].Position.Y < cells[4].Position.Y &&
                    !Descendants(cells[2]).Concat(Descendants(cells[3])).OfType<TextureRect>().Any(),
                    $"floor {floor} has aligned entry, icon-free change and exit rows");
                for (int column = 0; column < 2; column++)
                {
                    var changes = Descendants(cells[column + 2]).OfType<Label>().Where(l => l.Text != "").ToArray();
                    if (changes.Length == 0) continue;
                    if (column == 1)
                        Check(changes.All(l => l.GetThemeColor("font_color") == new Color(l.Text switch
                        { "+" => "99df9e", "−" => "ff8a84", _ => "dfbb72" })),
                            $"floor {floor} gold changes color the sign by direction and keep the amount gold");
                    var total = Descendants(cells[column]).OfType<Label>().First();
                    var center = (changes[0].GetGlobalRect().Position.X + changes[^1].GetGlobalRect().End.X) / 2;
                    Check(Math.Abs(center - total.GetGlobalRect().GetCenter().X) <= 1 &&
                        total.HorizontalAlignment == HorizontalAlignment.Right && changes.All(l => l.GetThemeFontSize("font_size") < total.GetThemeFontSize("font_size")),
                        $"floor {floor} column {column} changes are smaller and centered under the number column");
                }
                if (floor == 1)
                    Check(Values(cells[0]) == "64/80" && Values(cells[2]) == "" && Values(cells[3]) == "+150",
                        "Neow starts at 64/80 without a setup-heal delta and retains the gold reward");
                if (floor == 14)
                    Check(Values(cells[2]) == "−4 +6" && Values(cells[3]) == "+33",
                        "elite history retains separate damage, healing and gold changes");
                if (floor == 15 && entry.Side == 0)
                    Check(Values(cells[2]) == "−6 +6" && Values(cells[4]) == "",
                        "equal damage and healing remain visible without repeating exit HP");
            }
            CheckRoomFrame(room, entry.Side, .75f);
        }
    }

    private static ScrollContainer RoomScroll(Node panel) => Descendants(panel).OfType<ScrollContainer>().First();

    private static bool RoomFitsWithoutScrolling(Node panel)
    {
        var scroll = RoomScroll(panel);
        return !scroll.GetVScrollBar().Visible && scroll.GetGlobalRect().Encloses(scroll.GetChild<Control>(0).GetGlobalRect());
    }

    private static void CheckRoomFrame(Control room, int side, float opacity)
    {
        var frame = room.GetNode<CanvasGroup>("RoomFrame");
        var bg = frame.GetNode<NinePatchRect>("Bg");
        var shadow = frame.GetNode<NinePatchRect>("Shadow");
        var fill = new Color(side == 0 ? "574b1e" : "233c4d");
        Check(bg.Texture.ResourcePath == "res://images/ui/hover_tip.png" && shadow.Texture == bg.Texture &&
            (new Color("222d32") * bg.SelfModulate).IsEqualApprox(fill) &&
            Mathf.IsEqualApprox(frame.SelfModulate.A, opacity) && room.Modulate.A == 1,
            $"room {side} uses the native tooltip artwork and shadow with the run tint and {opacity:P0} frame opacity");
    }

    private static void CheckRemovedCardPose(PanelContainer frame)
    {
        var card = Descendants(frame).OfType<NCard>().Single();
        var slot = frame.GetParent<Control>().GetGlobalTransform().AffineInverse();
        var pose = slot * card.GetGlobalTransform();
        var trash = Descendants(frame).OfType<TextureRect>().Single(c => c.Name == "TrashMark");
        Check(OpacityWithin(card, frame) == 1 && OpacityWithin(trash, frame) == 1 &&
            Mathf.IsEqualApprox(pose.X.Length() * NCard.defaultSize.X, 90) &&
            Mathf.IsEqualApprox(Mathf.RadToDeg(pose.Rotation), 10) &&
            Mathf.IsEqualApprox((slot * frame.GetGlobalTransform()).Rotation, pose.Rotation) &&
            Mathf.IsEqualApprox((slot * trash.GetGlobalTransform()).Rotation, pose.Rotation),
            "the full-opacity 90-unit removed card, border and trash icon tilt ten degrees clockwise together");
    }

    private static void CheckTrashCorner(PanelContainer frame)
    {
        var trash = Descendants(frame).OfType<TextureRect>().Single(c => c.Name == "TrashMark");
        var corner = trash.GetParent<Control>().Size;
        Check(OpacityWithin(trash, frame) == 1 && trash.Size == new Vector2(18, 18) && trash.GetRect().End.DistanceTo(corner) <= 1,
            "the fully opaque trash icon has equal right and bottom margins inside the frame");
    }

    private static readonly Lazy<int[]> HeartRowWidths = new(() =>
    {
        var sprite = GD.Load<AtlasTexture>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_heart.tres");
        using var atlas = sprite.Atlas.GetImage();
        if (atlas.IsCompressed()) atlas.Decompress();
        // Measure the original sprite independently of the fill texture's crop and lookup table.
        var bounds = (Rect2I)sprite.Region;
        var widths = new List<int>();
        for (int y = bounds.End.Y - 1; y >= bounds.Position.Y; y--)
        {
            int width = 0;
            for (int x = bounds.Position.X; x < bounds.End.X; x++)
            {
                var pixel = atlas.GetPixel(x, y);
                if (pixel.R8 > 100 && pixel.A8 > 96) width++;
            }
            if (width > 0) widths.Add(width);
        }
        return widths.ToArray();
    });

    private static void CheckHeart(TextureProgressBar heart, int hp, int maxHp)
    {
        var width = heart.Size.X;
        var areaRatio = width * width / (28 * 28);
        var sized = maxHp switch
        {
            < 62 => areaRatio < 62f / 89 && areaRatio > maxHp / 89f,
            > 89 => areaRatio > 1 && areaRatio < maxHp / 89f,
            _ => Mathf.IsEqualApprox(areaRatio, maxHp / 89f)
        };
        var slot = heart.GetParent<Control>();
        var background = heart.GetChild<TextureRect>(0);
        var sprite = GD.Load<AtlasTexture>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_heart.tres");
        Check(background.ShowBehindParent && background.Texture is AtlasTexture full && full.Region == sprite.Region &&
            background.GetGlobalRect().End.X <= slot.GetParent().GetChild<Control>(1).GlobalPosition.X,
            $"the {maxHp} max HP heart keeps the full shadow clear of the numbers");
        var widths = HeartRowWidths.Value;
        var height = heart.Ratio * widths.Length;
        var filled = widths.Select((pixels, row) => pixels * Math.Clamp(height - row, 0, 1)).Sum();
        var fraction = filled / widths.Sum();
        Check(Math.Abs(fraction - Math.Clamp((double)hp / maxHp, 0, 1)) < .001 &&
            heart.TextureProgress?.GetHeight() == widths.Length,
            $"the {hp}/{maxHp} fill covers {fraction:P2} of the heart face, excluding its shadow");
        Check(heart.FillMode == (int)TextureProgressBar.FillModeEnum.BottomToTop &&
            heart.TextureProgress != null && sized && slot.Size.X == 28 &&
            heart.GetGlobalRect().GetCenter().DistanceTo(slot.GetGlobalRect().GetCenter()) < 1,
            $"the {hp}/{maxHp} heart fills from the bottom at {width:F2}px in a fixed-width slot");
    }

    private static void CheckCompactHp(Control panel, bool maxOnly)
    {
        var totals = Descendants(panel).OfType<Control>().Where(t => t.Name == "Heart")
            .Select(t => t.GetParent().GetChild(1).GetChildren().OfType<Label>().ToArray()).ToArray();
        var hearts = Descendants(panel).OfType<TextureProgressBar>().Where(t => t.AccessibilityName == "HP").ToArray();
        var reason = maxOnly ? "Max HP gained" : "Damage";
        var changes = Descendants(panel).OfType<Label>().First(l => l.AccessibilityName == reason).GetParent<Control>();
        var column = maxOnly ? 2 : 0;
        Check(totals.Length == 2 && totals.All(parts => parts.Length == 3 &&
            Math.Abs(parts[column].GetGlobalRect().GetCenter().X - changes.GetGlobalRect().GetCenter().X) <= 1 &&
            parts[column].HorizontalAlignment == HorizontalAlignment.Right) &&
            Math.Abs(totals[0][column].GetGlobalRect().End.X - totals[1][column].GetGlobalRect().End.X) <= 1,
            $"{reason} centers under its column while the entry and exit totals still align on the right");
        Check(totals[1][1].Text == "" && totals[1][maxOnly ? 0 : 2].Text == "" && totals[1][maxOnly ? 2 : 0].Text != "",
            $"{reason} alone shows only the changed exit value in its column without a slash");
        CheckHeart(hearts[0], int.Parse(totals[0][0].Text), int.Parse(totals[0][2].Text));
        CheckHeart(hearts[1], int.Parse(totals[maxOnly ? 0 : 1][0].Text), int.Parse(totals[maxOnly ? 1 : 0][2].Text));
        Check(hearts[1].Ratio != hearts[0].Ratio && (maxOnly ? hearts[1].Size.X > hearts[0].Size.X : hearts[1].Size.X == hearts[0].Size.X),
            $"{reason} changes the fill and only max HP changes the heart size");
    }

    private static void CheckSavedInventoryVisuals(string file)
    {
        var run = new RunComparisonScreen.SavedRun(SaveManager.Instance.LoadRunHistory(file).SaveData!);
        static RunComparisonInventory.Copy Copy(string json) => new(JsonNode.Parse(json)!);
        var deprecated = ComparisonCardRow.Describe(run, Copy("""{"id":"CARD.REMOVED_TEST_CARD","current_upgrade_level":1,"enchantment":{"id":"ENCHANTMENT.SOWN","amount":1}}"""));
        Check(deprecated.Model is MegaCrit.Sts2.Core.Models.Cards.DeprecatedCard && deprecated.Upgrade == 0 && deprecated.Enchantment == null,
            "a missing saved card ignores upgrades and enchantments like the native inspector");
        var dagger = Copy("""{"id":"CARD.DINGY_DAGGER","current_upgrade_level":3}""");
        var fine = ComparisonCardRow.Describe(run, dagger);
        Check(fine.Title == run.Card(dagger).Title && fine.Title.Contains("Fine") && fine.Upgrade == 3, "Dingy Dagger uses its saved tier's title");
        var science = Copy("""{"id":"CARD.MAD_SCIENCE","props":{"ints":[{"name":"TinkerTimeType","value":3}]}}""");
        Check(ComparisonCardRow.Describe(run, science).Model.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Power,
            "Mad Science uses its saved card type for the tiny portrait");
        var wax = Copy("""{"id":"RELIC.BURNING_BLOOD","props":{"bools":[{"name":"IsWax","value":true},{"name":"IsMelted","value":true}]}}""");
        var slot = new ComparisonRelicSlot();
        try
        {
            slot.Bind(run.Relic(wax, 0), false);
            var icon = slot.GetChild<TextureRect>(0);
            Check(((ShaderMaterial)icon.Material).GetShaderParameter("is_wax").AsBool() && icon.SelfModulate == Colors.DarkRed,
                "melted wax relics retain their shader and dark red tint");
        }
        finally { slot.Free(); }
    }

    private static JsonObject AddCourierCards(JsonArray offers)
    {
        var shop = offers.OfType<JsonObject>().First(o => (string?)o["kind"] == "shop");
        for (var i = 0; i < 2; i++)
        {
            var restock = shop.DeepClone().AsObject();
            restock["source"] = "MerchantEntry.RestockAfterPurchase";
            restock["parent"] = new JsonObject { ["offer"] = offers.IndexOf(shop), ["item"] = i };
            var item = shop["items"]![i]!.DeepClone();
            item["value"] = new JsonObject { ["id"] = i == 0 ? "CARD.CLEAVE" : "CARD.POMMEL_STRIKE" };
            var address = new JsonArray("Courier card identity", "Attack", "Common", i).ToJsonString();
            restock["address"] = address;
            item["entry"] = address;
            restock["items"] = new JsonArray(item);
            restock["actions"] = new JsonArray();
            offers.Add(restock);
        }
        return shop;
    }

    private static async Task CheckRareRoomContents(Control screen, JsonObject record)
    {
        // Synthetic outcomes on copies of actual offers. Never rewrite the saved history.
        var history = JsonSerializationUtility.FromJson<MegaCrit.Sts2.Core.Runs.RunHistory>(record.ToJsonString()).SaveData!;
        var run = new RunComparisonScreen.SavedRun(history);
        var offers = run.Records!["offers"]!.AsArray();
        var original = offers.OfType<JsonObject>().First(o => (string?)o["kind"] == "reward" && (string?)o["items"]![0]!["type"] == "card");
        original["state"] = "rerolled";
        original["actions"] = new JsonArray();
        var next = original.DeepClone().AsObject();
        next["parent"] = new JsonObject { ["offer"] = offers.IndexOf(original) };
        next["state"] = "closed";
        next["items"]!.AsArray().Add(new JsonObject { ["type"] = "card", ["value"] = new JsonObject { ["id"] = "CARD.HAVOC" } });
        next["actions"] = new JsonArray(new JsonObject { ["items"] = new JsonArray(), ["order"] = 999, ["result"] = "success", ["alternative"] = "SACRIFICE" });
        offers.Add(next);
        history.MapPointHistory[0][(int)original["at"]![1]!].GetEntry(history.Players[0].Id).CardsGained.Clear();
        var panel = RunComparisonScreen.RoomPanel(run, 0, 0, (int)original["at"]![1]!, 960);
        screen.AddChild(panel);
        panel.Position = new(150, 60);
        await Delay(.4);
        var grids = Descendants(panel).OfType<GridContainer>().Where(g => g.HasMeta("offer_items")).ToArray();
        Check(grids.Any(g => g.GetChildCount() == 3 && g.GetChildren().All(c => c.GetMeta("outcome").AsString() == "rerolled")),
            "rerolled choices remain visible as their own offer");
        var four = grids.Single(g => g.GetChildCount() == 4);
        Check(four.GetChildren().Cast<Control>().Select(c => c.GlobalPosition.Y).Distinct().Count() == 1 &&
            four.GetGlobalRect().End.X <= panel.GetGlobalRect().End.X && Descendants(panel).OfType<TextureRect>().Any(t => t.AccessibilityName.Contains("Pael")),
            "four card faces fit on one row and the sacrifice shows Pael's Wing");
        await Screenshot("synthetic-reroll");
        panel.QueueFree();
        var shop = AddCourierCards(offers);
        var purchases = shop["actions"]!.AsArray();
        var bought = purchases.Count(a => (string?)a!["result"] == "bought");
        foreach (var slot in Enumerable.Range(0, shop["items"]!.AsArray().Count))
            purchases.Add(new JsonObject { ["items"] = new JsonArray(slot), ["order"] = 1000 + slot, ["result"] = "failed" });
        int shopIndex = (int)shop["at"]![1]!;
        var shopStats = history.MapPointHistory[0][shopIndex].GetEntry(history.Players[0].Id);
        shopStats.DamageTaken = shopStats.HpHealed = 0;
        var beforeShop = history.MapPointHistory[0][shopIndex - 1].GetEntry(history.Players[0].Id);
        beforeShop.MaxHp = 47;
        shopStats.CurrentHp = beforeShop.CurrentHp = 35;
        shopStats.MaxHpLost = 10;
        shopStats.MaxHpGained = 112;
        shopStats.MaxHp = 149;
        panel = RunComparisonScreen.RoomPanel(run, 0, 0, shopIndex, 960);
        screen.AddChild(panel);
        panel.Position = new(24, 120);
        await Delay(.3);
        CheckCompactHp(panel, maxOnly: true);
        await Screenshot("heart-size-range");
        var stockCells = Descendants(panel).OfType<PanelContainer>().Where(c => c.HasMeta("outcome")).ToArray();
        Check(stockCells.Count(c => c.GetMeta("outcome").AsString() == "bought") == bought &&
            stockCells.All(c => !c.AccessibilityName.Contains("failed")), "failed attempts neither mark stock nor hide a successful purchase");
        var strip = Descendants(panel).OfType<ScrollContainer>().Single(c => c.Name == "CourierStock");
        Check(strip.GetChild<HBoxContainer>(0).GetChildCount() == 2, "Courier replacements occupy one row apart from the initial shelves");
        panel.QueueFree();

        beforeShop.MaxHp = 62;
        shopStats.MaxHp = 89;
        shopStats.MaxHpLost = 0;
        shopStats.MaxHpGained = 27;
        panel = RunComparisonScreen.RoomPanel(run, 0, 0, shopIndex, 960);
        screen.AddChild(panel);
        panel.Position = new(24, 120);
        await Screenshot("heart-area-ratio");
        CheckCompactHp(panel, maxOnly: true);
        panel.QueueFree();

        beforeShop.MaxHp = shopStats.MaxHp = 80;
        beforeShop.CurrentHp = 60;
        shopStats.CurrentHp = 40;
        shopStats.DamageTaken = 20;
        shopStats.MaxHpLost = shopStats.MaxHpGained = 0;
        panel = RunComparisonScreen.RoomPanel(run, 0, 0, shopIndex, 960);
        screen.AddChild(panel);
        panel.Position = new(24, 120);
        await Screenshot("heart-area");
        CheckCompactHp(panel, maxOnly: false);
        panel.QueueFree();
    }

    private static void CheckInventorySlots(Control screen, System.Text.Json.Nodes.JsonObject[] records)
    {
        var all = Descendants(screen).OfType<Control>().ToArray();
        var inventory = RunComparisonInventory.Final(records[0], records[1]);
        foreach (var (type, prefix) in new[] { ("card", "Card"), ("relic", "Relic") })
        {
            var expected = type == "card"
                ? inventory.CardSlots.Select(s => (HasA: s.A.Length > 0, HasB: s.B.Length > 0)).ToArray()
                : inventory.RelicSlots.Select(s => (HasA: s.A != null, HasB: s.B != null)).ToArray();
            var grids = Enumerable.Range(0, 2).Select(side => (GridContainer)all.Single(c => c.Name == $"{prefix}Slots{side}")).ToArray();
            Check(grids.All(g => g.GetChildCount() == expected.Length), $"{type} grids reserve identical slot counts");
            var blank = false;
            for (var i = 0; i < expected.Length; i++)
            {
                var a = grids[0].GetChild<Control>(i); var b = grids[1].GetChild<Control>(i);
                if (Math.Abs(a.GlobalPosition.Y - b.GlobalPosition.Y) > 1 || Math.Abs(a.Position.X - b.Position.X) > 1)
                    throw new Exception($"{type} slot {i} is not aligned: {a.Position}/{b.Position}");
                if ((!a.HasMeta("vacant")) != expected[i].HasA || (!b.HasMeta("vacant")) != expected[i].HasB)
                    throw new Exception($"{type} slot {i} has incorrect vacancy");
                foreach (var empty in new[] { a, b }.Where(c => c.HasMeta("vacant")))
                    if (!empty.HasNode(type == "card" ? "EmptyCardDash" : "EmptyRelicDot") || empty.MouseFilter != Control.MouseFilterEnum.Ignore)
                        throw new Exception($"{type} empty slot is missing its noninteractive marker");
                blank |= a.HasMeta("vacant") || b.HasMeta("vacant");
            }
            Check(true, $"{type} counterparts occupy corresponding positions");
            Check(blank, $"{type} unmatched acquisitions leave vacant slots");
            Check(blank, type == "card" ? "card vacancies display left-aligned long dashes" : "relic vacancies display round dots");
            Check(grids.All(g => g.GetGlobalRect().End.X <= screen.GetViewportRect().End.X), $"{type} grids fit inside viewport");
            if (type == "relic")
                for (var side = 0; side < 2; side++)
                    Check(Descendants(grids[side]).OfType<ComparisonRelicSlot>().Where(c => c.Modulate.A == 1).Select(c => c.Name.ToString()).SequenceEqual(
                        records[side]["players"]![0]!["relics"]!.AsArray().Select(r => $"Relic{side}_" + r!["id"]!.GetValue<string>().Split('.')[1])),
                        $"run {side} relics retain saved acquisition order");
        }
        var cardsA = (GridContainer)all.Single(c => c.Name == "CardSlots0");
        var cardsB = (GridContainer)all.Single(c => c.Name == "CardSlots1");
        var inner = cardsA.GetChild<Control>(1).GlobalPosition.X - cardsA.GetChild<Control>(0).GetGlobalRect().End.X;
        var between = cardsB.GlobalPosition.X - cardsA.GetGlobalRect().End.X;
        Check(inner <= 6 && between >= 80, "card columns tightened and player gap enlarged");
        var stack = Descendants(cardsA).OfType<ComparisonCardRow>().Where(c => c.Name.ToString().EndsWith("STRIKE_IRONCLAD")).ToArray();
        Check(stack.Length <= 2 && stack.Any(c => c.Title.Text.StartsWith("4x ")),
            "four starting Strikes remain one displayed stack");
        Check(!all.OfType<Label>().Any(c => c.Text.StartsWith("Hover for details")), "footer hint removed");
        Check(all.OfType<NBackButton>().Single(c => c.Name == "CloseComparison").SceneFilePath == screen.GetParent().GetNode<Control>("BackButton").SceneFilePath, "comparison Back uses the vanilla icon button scene");
        var body = all.OfType<Control>().Single(c => c.Name == "InventoryBody");
        var relicHeading = all.OfType<Control>().Single(c => c.Name == "RelicsHeading");
        var deckHeading = all.OfType<Control>().Single(c => c.Name == "DeckHeading");
        var middle = body.GetGlobalRect().GetCenter().X;
        Check(new[] { relicHeading, deckHeading }.All(c => Math.Abs(c.GetGlobalRect().GetCenter().X - middle) < 1), "section headings sit on the central separator");
        foreach (var title in new[] { "Relics", "Deck" })
        {
            var label = all.OfType<Label>().Single(c => c.Text == title);
            var countA = all.OfType<Label>().Single(c => c.Name == title + "Count0");
            var countB = all.OfType<Label>().Single(c => c.Name == title + "Count1");
            Check(label.GetThemeColor("font_color") == new Color("aeb7c4") && countA.GetGlobalRect().End.X < middle && countB.GlobalPosition.X > middle && countA.GlobalPosition.Y >= label.GetGlobalRect().End.Y,
                title + " uses one neutral heading with counts below on opposite sides");
            Check(label.GetThemeFontSize("font_size") == 26, title + " heading enlarged");
            Check(countA.GetThemeColor("font_color") == new Color("dfbb72") && countB.GetThemeColor("font_color") == new Color("82cbd8"), title + " counts preserve run colors");
        }
        using var capture = Tree.Root.GetTexture().GetImage();
        Check(all.OfType<GridContainer>().Where(c => c.Name.ToString().StartsWith("CardSlots") || c.Name.ToString().StartsWith("RelicSlots")).All(c => c.GetParent() is MarginContainer m && m.GetThemeConstant("margin_left") == 40), "both inventories shift right equally inside their comparison halves");
        var scale = capture.GetWidth() / Tree.Root.GetVisibleRect().Size.X;
        var gapY = (relicHeading.GetGlobalRect().End.Y + deckHeading.GlobalPosition.Y) / 2;
        Check(Enumerable.Range(-2, 5).Any(dx => capture.GetPixel((int)(middle * scale) + dx, (int)(gapY * scale)).IsEqualApprox(new Color("35414e"))), "separator continues through the section gap");
        Check(all.OfType<RunPicker>().All(p => !p.GetParent().GetChildren().OfType<Label>().Any(l => l.Text is "A" or "B")), "selector-side A/B labels removed");
        using var icon = all.OfType<Button>().Single(c => c.Name == "SwapRuns").Icon.GetImage();
        var pixels = Enumerable.Range(0, icon.GetWidth()).SelectMany(x => Enumerable.Range(0, icon.GetHeight()).Select(y => icon.GetPixel(x, y))).Where(c => c.A > .8f).ToArray();
        Check(pixels.Any(c => c.R > .8f && c.B < .6f) && pixels.Any(c => c.R < .6f && c.B > .7f), "swap arrows use A gold and B blue");
    }
}
