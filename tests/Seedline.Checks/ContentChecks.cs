using Godot;
using HarmonyLib;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Ftue;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Test;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Timeline;
using MegaCrit.Sts2.Core.Timeline.Epochs;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline.Checks;

public static partial class Checks
{
    private static int contentProceedCount;
    private static void ContentProceedProbe(object? _) => contentProceedCount++;

    private static async Task CheckRunContent()
    {
        var partial = new UnlockState(EpochModel.AllEpochIds.Except([EpochModel.GetId<Fool6Epoch>()]), [], 0, 1968);
        // Vanilla records starting relic discovery when constructing a player.
        _ = Player.CreateForNewRun<Fool>(partial, 1);
        var progress = JsonSerializationUtility.ToJson(SaveManager.Instance.Progress.ToSerializable());
        Assert(RunContent.Missing(partial).Contains(ModelDb.Relic<WhittlingKnife>().Title.GetFormattedText()) &&
            RunContent.Missing(UnlockState.all) == "", "notice names missing content and skips fully unlocked pools");
        var previous = TestMode.IsOn;
        TestMode.IsOn = true;
        try
        {
            foreach (var mode in new[] { GameMode.Standard, GameMode.Dread })
            {
                var player = Player.CreateForNewRun<Fool>(partial, 1);
                var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
                    [], mode, false, 7, "CONTENTCHECK");
                Assert(!player.UnlockState.IsEpochRevealed<Fool6Epoch>() && !run.UnlockState.IsEpochRevealed<Fool6Epoch>(),
                    $"{mode}: unattached players and runs keep their original unlocks");
                RunManager.Instance.SetUpNewSingleplayer(run, true);
                Assert(RunContent.Missing(player.UnlockState) == "" && player.UnlockState.WongoPoints == 1968 &&
                    run.UnlockState == UnlockState.all && run.UnlockState.WongoPoints == 0 && run.AscensionLevel == 7,
                    $"{mode}: new Seedline run grants full content before initialization and preserves selected Ascension");
                if (mode == GameMode.Dread)
                {
                    RelicRewards.Draw(player, "generic", RelicRarity.Common);
                    RunCheckpoints.Require(run).Random.NextUInt64(RandomAddress.For("content preservation"));
                }
                var snapshot = RunManager.Instance.ToSave(null);
                var bytes = RunCheckpoints.Encode(snapshot);
                var savedState = RunCheckpoints.Require(snapshot);
                RelicRewards.Initialize(player);
                Assert(RunCheckpoints.Require(run).Rewards.RelicsInitialized,
                    $"{mode}: previously locked Fool relics satisfy allocation sizes");
                RunManager.Instance.CleanUp();

                var loaded = RunCheckpoints.Decode(System.Text.Encoding.UTF8.GetString(bytes), snapshot.SchemaVersion);
                var restored = RunState.FromSerializable(loaded);
                var restoredUnlocks = restored.UnlockState;
                var playerUnlocks = restored.Players[0].UnlockState;
                await RunManager.Instance.SetUpSavedSingleplayer(restored, loaded);
                Assert(restored.UnlockState == restoredUnlocks && restored.Players[0].UnlockState == playerUnlocks &&
                    RunContent.Missing(restored.UnlockState) == "" && playerUnlocks.WongoPoints == 1968 &&
                    restored.AscensionLevel == 7 && SameState(RunCheckpoints.Require(restored), savedState) &&
                    JsonNode.DeepEquals(JsonNode.Parse(bytes)!["seedline"]!["rewards"],
                        JsonNode.Parse(RunCheckpoints.Encode(RunManager.Instance.ToSave(null)))!["seedline"]!["rewards"]),
                    $"{mode}: Continue preserves full unlocks, saved reward and random state");
                RelicRewards.Initialize(restored.Players[0]);
                Assert(RunCheckpoints.Require(restored).Rewards.RelicsInitialized && RunCheckpoints.Encode(snapshot).SequenceEqual(bytes),
                    $"{mode}: resumed full-content save preserves relic supplies and the frozen source snapshot");
                await SaveManager.Instance.SaveRun(null, saveProgress: false);
                var saved = SaveManager.Instance.LoadRunSave().SaveData!;
                Assert(UnlockState.FromSerializable(saved.Players[0].UnlockState).IsEpochRevealed<Fool6Epoch>(),
                    $"{mode}: the next normal checkpoint retains full run content");
                RunManager.Instance.CleanUp();
            }
        }
        finally
        {
            RunManager.Instance.CleanUp();
            TestMode.IsOn = previous;
        }
        Assert(JsonSerializationUtility.ToJson(SaveManager.Instance.Progress.ToSerializable()) == progress &&
            !partial.IsEpochRevealed<Fool6Epoch>() && partial.NumberOfRuns == 0,
            "run grants preserve profile progress, Ascension limits and the source unlock snapshot");

        var screen = new Control();
        NGame.Instance!.AddChild(screen);
        var lobby = new StartRunLobby(GameMode.Standard, false, new NetSingleplayerGameService(), null!, 1);
        lobby.Players.Add(new StartRunLobbyPlayer { id = lobby.NetService.NetId, character = ModelDb.Character<Fool>(), unlockState = partial.ToSerializable() });
        var method = AccessTools.Method(typeof(Checks), nameof(ContentProceedProbe));
        var getUnlocks = AccessTools.Method(typeof(StartRunLobby), "GetUnlockState");
        Assert((UnlockState)getUnlocks.Invoke(lobby, null)! == UnlockState.all, "single-player act selection uses full content before run creation");
        foreach (var mode in new[] { GameMode.Daily, GameMode.Blitz })
        {
            lobby.GameMode = mode;
            Assert(!RunContent.Covers(lobby), $"{mode}: content grant excludes unsupported lobbies");
        }
        lobby.GameMode = GameMode.Standard;
        var launch = new LaunchProbe();
        var custom = new StartRunLobby(GameMode.Standard, true, new NetSingleplayerGameService(), launch, 1);
        Assert(RunContent.Covers(custom), "custom lobby without modifiers receives the content grant");
        foreach (var type in new[] { typeof(NCharacterSelectScreen), typeof(NDreadScreen) })
            Assert(Harmony.GetPatchInfo(AccessTools.Method(type, "OnEmbarkPressed"))?.Owners.Contains(ModEntry.Id) == true,
                $"{type.Name}: notice intercepts Start before the original handler");
        Assert(!ContentNoticePatch.Prefix(screen, lobby, method), "partial unlocks pause Start for the content notice");
        var panel = ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
        Assert(panel.YesButton.HasFocus() && panel.YesButton.IsYes && panel.NoButton.Visible &&
            !panel.GetNode<MegaRichTextLabel>("AdditionalContent").Visible, "notice defaults to Proceed with Cancel available and details collapsed");
        Assert(!ContentNoticePatch.Prefix(screen, lobby, method) &&
            ((Node)NModalContainer.Instance.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup") == panel,
            "repeated Start clicks keep one pending notice");
        var hideNotice = panel.GetNode<NTickbox>("DontShowAgain");
        Assert(!hideNotice.IsTicked && panel.YesButton.FocusNeighborTop == hideNotice.GetPath() &&
            panel.NoButton.FocusNeighborTop == hideNotice.GetPath() && hideNotice.FocusNeighborBottom == panel.YesButton.GetPath(),
            "the unchecked notice preference is reachable from both buttons");
        hideNotice.ForceToggleTick();
        panel.NoButton.EmitSignal(NClickableControl.SignalName.Released, panel.NoButton);
        Assert(NModalContainer.Instance.OpenModal == null && contentProceedCount == 0 && !lobby.LocalPlayer.isReady,
            "Cancel closes the notice without starting or changing readiness");
        var local = lobby.Players[0];
        local.unlockState = UnlockState.none.ToSerializable();
        lobby.Players[0] = local;
        Assert(!ContentNoticePatch.Prefix(screen, lobby, method), "Start after Cancel asks again");
        panel = ((Node)NModalContainer.Instance.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
        await NGame.Instance.ToSignal(NGame.Instance.GetTree(), SceneTree.SignalName.ProcessFrame);
        Assert(!panel.GetNode<NTickbox>("DontShowAgain").IsTicked, "Cancel discards the checked preference");
        var toggle = panel.GetNode<Button>("ToggleContent");
        toggle.EmitSignal(Button.SignalName.Pressed);
        await NGame.Instance.ToSignal(NGame.Instance.GetTree(), SceneTree.SignalName.ProcessFrame);
        var description = panel.GetNode<MegaRichTextLabel>("AdditionalContent");
        Assert(description.Visible && description.ScrollActive && toggle.AccessibilityName == NoticeText.Get("HideContent") &&
            description.GetRect().End.Y < panel.GetNode<NTickbox>("DontShowAgain").Position.Y, "expanded list scrolls separately above the notice preference");
        Assert(ModelDb.AllCharacters.All(character => description.Text.Contains(character.Title.GetFormattedText() + ":")) &&
            description.Text.Contains("Ancients:") &&
            description.GetContentHeight() > description.Size.Y && description.GetVScrollBar().MaxValue > description.GetVScrollBar().Page,
            "a fresh profile's character-grouped content summary retains working scrolling");
        panel.YesButton.EmitSignal(NClickableControl.SignalName.Released, panel.YesButton);
        await NGame.Instance.ToSignal(NGame.Instance.GetTree(), SceneTree.SignalName.ProcessFrame);
        Assert(contentProceedCount == 1 && NModalContainer.Instance.OpenModal == null &&
            ContentNoticePatch.Prefix(screen, lobby, method), "Proceed resumes once after closing the notice and allows tutorial reentry");
        Assert(JsonSerializationUtility.ToJson(SaveManager.Instance.Progress.ToSerializable()) == progress,
            "Cancel and Proceed leave permanent progress unchanged");
        var tutorialResumed = false;
        var tutorial = NAcceptTutorialsFtue.Create(null!, () => tutorialResumed = ContentNoticePatch.Prefix(screen, lobby, method))!;
        NModalContainer.Instance.Add(tutorial);
        var tutorialButtons = tutorial.GetNode<NVerticalPopup>("VerticalPopup");
        tutorialButtons.YesButton.EmitSignal(NClickableControl.SignalName.Released, tutorialButtons.YesButton);
        Assert(tutorialResumed && NModalContainer.Instance.OpenModal == null,
            "first-run tutorial callback can resume Start before its own modal closes");
        var afterTutorial = JsonSerializationUtility.ToJson(SaveManager.Instance.Progress.ToSerializable());
        custom.Players.Add(lobby.LocalPlayer);
        Assert(!ContentNoticePatch.Prefix(screen, custom, method), "unchecked Proceed keeps the notice for a new lobby");
        panel = ((Node)NModalContainer.Instance.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
        panel.GetNode<NTickbox>("DontShowAgain").ForceToggleTick();
        panel.YesButton.EmitSignal(NClickableControl.SignalName.Released, panel.YesButton);
        await NGame.Instance.ToSignal(NGame.Instance.GetTree(), SceneTree.SignalName.ProcessFrame);
        var next = new StartRunLobby(GameMode.Dread, false, new NetSingleplayerGameService(), null!, 1);
        next.Players.Add(lobby.LocalPlayer);
        Assert(contentProceedCount == 2 && ContentNoticePatch.Prefix(screen, next, method) && NModalContainer.Instance.OpenModal == null,
            "checked Proceed resumes once and skips the notice in a new lobby");
        Assert((UnlockState)getUnlocks.Invoke(next, null)! == UnlockState.all &&
            JsonSerializationUtility.ToJson(SaveManager.Instance.Progress.ToSerializable()) == afterTutorial,
            "hiding the notice preserves full run unlocks and profile progress");
        screen.QueueFree();
        custom.SetSeed("ACT1");
        custom.SetReady(true);
        Assert(launch.Starts.Single().Acts[0] is Overgrowth && !SaveManager.Instance.Progress.DiscoveredActs.Contains(ModelDb.GetId<Underdocks>()),
            "ACT1 selects Overgrowth without discovering Underdocks on the profile");
        await CheckSeededStartOptOut(partial);
        await CheckVanillaSeedStarts(partial);
        await CheckNoticeLocalization();
    }

    // Capture the vanilla lobby launch without transitioning the test host out of its scene.
    private sealed class LaunchProbe : IStartRunLobbyListener
    {
        internal readonly List<(string Seed, List<ActModel> Acts, IReadOnlyList<ModifierModel> Modifiers)> Starts = [];
        public void BeginRun(string seed, List<ActModel> acts, IReadOnlyList<ModifierModel> modifiers) => Starts.Add((seed, acts, modifiers));
        public void PlayerConnected(StartRunLobbyPlayer player) { }
        public void PlayerChanged(StartRunLobbyPlayer player) { }
        public void AscensionChanged() { }
        public void SeedChanged() { }
        public void ModifiersChanged() { }
        public void GameModeChanged() { }
        public void MaxAscensionChanged() { }
        public void RemotePlayerDisconnected(StartRunLobbyPlayer player) { }
        public void LocalPlayerDisconnected(NetErrorInfo info) { }
    }

    private static (NCustomRunScreen Setup, LaunchProbe Probe, NConfirmButton Button) CustomSetup(UnlockState partial)
    {
        var game = NGame.Instance!;
        var setup = GD.Load<PackedScene>("res://scenes/screens/custom_run/custom_run_screen.tscn").Instantiate<NCustomRunScreen>();
        var probe = new LaunchProbe();
        var lobby = new StartRunLobby(GameMode.Standard, true, new NetSingleplayerGameService(), probe, 1);
        lobby.Players.Add(new StartRunLobbyPlayer { id = lobby.NetService.NetId, character = ModelDb.Character<Fool>(), unlockState = partial.ToSerializable() });
        AccessTools.Field(typeof(NCustomRunScreen), "_lobby").SetValue(setup, lobby);
        game.AddChild(setup);
        var button = setup.GetNode<NConfirmButton>("ConfirmButton");
        setup.Show();
        button.Show();
        button.Enable();
        return (setup, probe, button);
    }

    private static async Task CheckVanillaSeedStarts(UnlockState partial)
    {
        var account = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
        string History(int profile, bool modded, string name)
        {
            var path = Path.Combine(account, RunHistorySaveManager.GetHistoryPath(profile, modded));
            Directory.CreateDirectory(path);
            return Path.GetFullPath(Path.Combine(path, name + ".run"));
        }

        var current = History(SaveManager.Instance.CurrentProfileId, true, "70001");
        var other = History(2, true, "70001");
        var original = History(3, false, "70001");
        File.WriteAllText(current, """{"seed":"ACT1","seedline":true}""");
        File.WriteAllText(other, """{"seed":"ACT1","seedline":""");
        File.WriteAllText(original, """{"seed":"OTHER"}""");
        var cache = (System.Collections.IDictionary)AccessTools.Field(typeof(VanillaSeedHistory), "cache").GetValue(null)!;
        var first = History(1, false, "70002");
        var second = History(1, false, "70003");
        File.WriteAllText(first, "{}");
        File.WriteAllText(second, "{}");
        await CheckSupersededScans(cache);
        File.Delete(first);
        File.Delete(second);
        Assert(!await VanillaSeedHistory.Matches("ACTI") && await VanillaSeedHistory.Matches(" 0ther "),
            "ignore Seedline-only and truncated matches, normalize case, whitespace and O in another unmodded profile");
        var failed = cache[other];
        Assert(!await VanillaSeedHistory.Matches("ACT1") && failed != null && ReferenceEquals(cache[other], failed),
            "unchanged malformed histories reuse the negative result");
        File.WriteAllText(other, """{"seed":"act1","seedline":false}""");
        using (File.Open(other, FileMode.Open, System.IO.FileAccess.ReadWrite, FileShare.None))
            Assert(!await VanillaSeedHistory.Matches("ACTI"), "a locked replacement is skipped");
        Assert(await VanillaSeedHistory.Matches("ACTI"), "another modded profile's vanilla match wins over a same-name Seedline history");
        File.Delete(other);
        Assert(!await VanillaSeedHistory.Matches("ACT1"), "removed vanilla histories stop matching");
        File.WriteAllText(current, """{"seed":"ACT1"}""");
        Assert(await VanillaSeedHistory.Matches("ACTI"), "a replaced history in the active profile is checked again");

        var modal = NModalContainer.Instance!;
        async Task Start(string seed, bool expectWarning, Action<StartRunLobby>? editBeforeResume = null)
        {
            var (setup, probe, button) = CustomSetup(partial);
            try
            {
                setup.Lobby.SetSeed(seed);
                button.ForceClick();
                var tree = setup.GetTree();
                for (int i = 0; i < 120 && modal.OpenModal == null && probe.Starts.Count == 0; i++)
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                Assert((modal.OpenModal != null) == expectWarning, $"{seed}: expected vanilla warning = {expectWarning}");
                if (expectWarning)
                {
                    var panel = ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
                    Assert(probe.Starts.Count == 0 && panel.GetNode<MegaLabel>("Header").Text == NoticeText.Get("VanillaSeedTitle"),
                        "hiding full content does not hide the vanilla warning");
                    button.ForceClick();
                    panel.GetNode<NTickbox>("DontShowAgain").ForceToggleTick();
                    panel.YesButton.ForceClick();
                    editBeforeResume?.Invoke(setup.Lobby);
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    if (editBeforeResume != null)
                    {
                        Assert(probe.Starts.Count == 0 && !setup.Lobby.LocalPlayer.isReady && modal.OpenModal == null,
                            "an edited setup invalidates the pending Start and its dismissal");
                        return;
                    }
                }
                Assert(probe.Starts.Count == 1 && RunContent.Covers(setup.Lobby) && modal.OpenModal == null,
                    $"{seed}: starts exactly once with Seedline enabled");
            }
            finally
            {
                modal.Clear();
                setup.QueueFree();
            }
        }
        await Start("UNSEEN", false);
        await Start("ACTI", true, lobby => lobby.SetLocalCharacter(ModelDb.Character<Ironclad>()));
        await Start("ACTI", true, lobby => lobby.SetModifiers([ModelDb.Modifier<Flight>().ToMutable()]));
        await Start("ACTI", true);
        await Start("OTHER", false);
        File.Delete(current);
        File.Delete(original);
    }

    private static async Task CheckSupersededScans(System.Collections.IDictionary cache)
    {
        // Hold the active scan after its first new file. Supersede it and a second scan waiting
        // for the same lock, then check actual work rather than depending on thread timings.
        var before = cache.Count;
        using var paused = new ManualResetEventSlim();
        using var queued = new ManualResetEventSlim();
        using var stop = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(5);
        var active = VanillaSeedHistory.Matches("UNSEEN", () =>
        {
            if (!Monitor.IsEntered(cache) || cache.Count == before) return false;
            paused.Set();
            return stop.Wait(timeout);
        });
        Assert(paused.Wait(timeout), "the first scan pauses with a populated cache");
        var waiting = VanillaSeedHistory.Matches("UNSEEN", () =>
        {
            if (Monitor.IsEntered(cache)) return stop.IsSet;
            queued.Set();
            return false;
        });
        var ready = queued.Wait(timeout);
        stop.Set();
        await Task.WhenAll(active, waiting);
        Assert(ready && !active.Result && !waiting.Result && cache.Count == before + 1,
            "superseded active and queued scans leave all but the first file unread");
        var canceled = VanillaSeedHistory.Matches("UNSEEN", () => true);
        Assert(!await canceled && cache.Count == before + 1, "an already superseded lookup reads no histories");
    }

    private static async Task CheckSeededStartOptOut(UnlockState partial)
    {
        var game = NGame.Instance!;
        var (setup, probe, button) = CustomSetup(partial);
        var lobby = setup.Lobby;
        var seedInput = setup.GetNode<LineEdit>("%SeedInput");
        var viewport = setup.GetViewport();
        void MouseButtonAt(Vector2 point, MouseButton which, bool down)
        {
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
            viewport.PushInput(new InputEventMouseButton { ButtonIndex = which, Position = point, GlobalPosition = point, Pressed = down }, true);
        }
        Vector2 Center(Control control) => control.GetGlobalTransformWithCanvas() * (control.Size / 2);
        void RightClick()
        {
            MouseButtonAt(Center(button), MouseButton.Right, true);
            MouseButtonAt(Center(button), MouseButton.Right, false);
        }
        var modal = NModalContainer.Instance!;
        var manager = RunManager.Instance;
        var language = LocManager.Instance.Language;
        var previous = TestMode.IsOn;
        try
        {
            LocManager.Instance.SetLanguage("zhs");
            await game.ToSignal(game.GetTree().CreateTimer(.45), SceneTreeTimer.SignalName.Timeout);
            RightClick();
            Assert(modal.OpenModal == null && probe.Starts.Count == 0, "random-seed Start ignores right-click");
            seedInput.GrabFocus();
            seedInput.Edit();
            foreach (var letter in "ACTI")
                viewport.PushInput(new InputEventKey { Keycode = (Key)letter, Unicode = letter, Pressed = true }, true);
            await game.ToSignal(game.GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(seedInput.IsEditing() && seedInput.HasFocus() && lobby.Seed == "ACTI",
                $"typing a seed updates the lobby before Start (editing={seedInput.IsEditing()}, focus={seedInput.HasFocus()}, text={seedInput.Text}, seed={lobby.Seed})");
            var outside = Center(button) - new Vector2(0, button.Size.Y + 20);
            MouseButtonAt(outside, MouseButton.Right, true);
            MouseButtonAt(Center(button), MouseButton.Right, false);
            Assert(modal.OpenModal == null, "right press outside Start and release over Start leaves setup unchanged");
            MouseButtonAt(Center(button), MouseButton.Middle, true);
            MouseButtonAt(outside, MouseButton.Right, true);
            MouseButtonAt(Center(button), MouseButton.Right, false);
            MouseButtonAt(Center(button), MouseButton.Middle, false);
            Assert(modal.OpenModal == null, "a different button capturing Start cannot turn a right drag-in into a click");
            seedInput.GrabFocus();
            seedInput.Edit();
            RightClick();
            Assert(modal.OpenModal != null, $"seeded Start receives the viewport click at {Center(button)} (hover={viewport.GuiGetHoveredControl()?.GetPath()})");
            var panel = ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
            Assert(panel.YesButton.HasFocus() && !seedInput.HasFocus() && !seedInput.IsEditing(), "confirmation takes keyboard focus away from the seed editor");
            Assert(panel.GetNode<MegaRichTextLabel>("Description").Text == NoticeText.Get("InactiveRun") && panel.NoButton.Visible,
                "right-click on seeded Start opens the localized inactive-run confirmation");
            RightClick();
            Assert(((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup") == panel, "repeated right-click keeps one popup");
            panel.NoButton.EmitSignal(NClickableControl.SignalName.Released, panel.NoButton);
            Assert(probe.Starts.Count == 0 && !lobby.LocalPlayer.isReady && modal.OpenModal == null && RunContent.Covers(lobby),
                "Cancel leaves the seeded lobby active and unstarted");

            RightClick();
            panel = ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
            panel.YesButton.EmitSignal(NClickableControl.SignalName.Released, panel.YesButton);
            lobby.SetSeed(null);
            await game.ToSignal(game.GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(probe.Starts.Count == 0 && RunContent.Covers(lobby), "clearing the seed before deferred confirmation cannot mark or start the lobby");
            lobby.SetSeed("ACTI");
            RightClick();
            panel = ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
            panel.YesButton.ForceClick();
            lobby.SetModifiers([ModelDb.Modifier<Flight>().ToMutable()]);
            await game.ToSignal(game.GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(probe.Starts.Count == 0 && RunContent.Covers(lobby), "editing modifiers invalidates deferred opt-out");
            lobby.SetModifiers([]);
            RightClick();
            panel = ((Node)modal.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
            panel.YesButton.EmitSignal(NClickableControl.SignalName.Released, panel.YesButton);
            await game.ToSignal(game.GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(probe.Starts.Count == 1 && modal.OpenModal == null && !RunContent.Covers(lobby), "Confirm starts once without the full-content grant");
            Assert(probe.Starts.Single().Acts[0] is Underdocks, "the same ACT1 seed keeps vanilla Underdocks discovery priority on opt-out");

            TestMode.IsOn = true;
            var launch = probe.Starts.Single();
            // Once the lobby commits the launch, the opt-out no longer depends on its seed field.
            lobby.SetSeed(null);
            var players = lobby.GeneratePlayers(launch.Seed);
            Assert(SeededRunOptOut.IsMarked(players.Single()) && !HistoryReplay.HasExplicitSeed(players.Single()),
                "the accepted opt-out reaches the player independently of seed tracking");
            var run = RunState.CreateForNewRun(players, launch.Acts.Select(a => a.ToMutable()).ToList(),
                launch.Modifiers, lobby.GameMode, true, lobby.Ascension, launch.Seed);
            manager.SetUpNewSingleplayer(run, true);
            Assert(RunScope.IsBypassed && RunCheckpoints.Find(run) == null && !run.UnlockState.IsEpochRevealed<Fool6Epoch>(),
                "confirmed run uses profile unlocks and no Seedline state");
            var store = new MockGodotFileIo("seeded-opt-out");
            var saves = new RunSaveManager(1, store, new MigrationManager(store));
            await saves.SaveRun(manager.ToSave(null), false);
            manager.CleanUp();
            var saved = saves.LoadRunSave().SaveData!;
            var path = RunSaveManager.GetRunSavePath(1, RunSaveManager.runSaveFileName);
            var bytes = store.ReadFile(path)!.TrimEnd();
            var json = JsonNode.Parse(bytes)!;
            Assert((bool?)json[SeededRunOptOut.SavedName] == true && json["seedline"] == null && saved.SerializableRng.Seed == "ACT1",
                "ordinary seeded save records the opt-out, not a Seedline checkpoint");
            json[SeededRunOptOut.SavedName] = false;
            store.WriteFile(path, json.ToJsonString());
            Assert(saves.LoadRunSave().Status == ReadSaveStatus.ValidationFailed, "a false opt-out marker does not bypass missing checkpoint validation");
            store.WriteFile(path, bytes);
            store.WriteFile(path, "{torn");
            var backup = saves.LoadRunSave();
            Assert(backup.Success && SeededRunOptOut.IsMarked(backup.SaveData!), "backup recovery retains the opt-out");
            store.DeleteFile(path + ".backup");
            store.WriteFile(path, bytes[..^1]);
            var repaired = saves.LoadRunSave();
            Assert(repaired.Status == ReadSaveStatus.JsonRepaired && SeededRunOptOut.IsMarked(repaired.SaveData!),
                "vanilla JSON repair retains the opt-out");
            run = RunState.FromSerializable(saved);
            await manager.SetUpSavedSingleplayer(run, saved);
            Assert(RunScope.IsBypassed && RunCheckpoints.Find(run) == null && RunScope.Bypasses(manager.ToSave(null)),
                "Continue preserves the opt-out on subsequent saves");
            CheckOptOutHistories(manager.ToSave(null), saved);
        }
        finally
        {
            manager.CleanUp();
            TestMode.IsOn = previous;
            modal.Clear();
            LocManager.Instance.SetLanguage(language);
            setup.QueueFree();
        }
    }

    private static async Task CheckNoticeLocalization()
    {
        var locale = LocManager.Instance;
        var originalLanguage = locale.Language;
        var cards = ModelDb.AllCards.OrderBy(c => c, CardOrder.Identity).Select(c => c.Id).ToArray();
        var partial = new UnlockState(EpochModel.AllEpochIds.Except([EpochModel.GetId<Fool6Epoch>()]), [], 0);
        using var englishStream = typeof(NoticeText).Assembly.GetManifestResourceStream("Seedline.Localization.eng.json")!;
        var english = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(englishStream)!;
        Assert(NoticeText.GetTemplate("untranslated", "Title") == english["Title"], "an untranslated locale falls back to English");
        try
        {
            var liveLocales = LocManager.Languages.Where(l => l is "zhs" or "jpn").Append("eng").Distinct().ToHashSet();
            foreach (var language in LocManager.Languages.Append("eng").Distinct())
            {
                using var stream = typeof(NoticeText).Assembly.GetManifestResourceStream($"Seedline.Localization.{language}.json")!;
                var translation = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
                Assert(english.Keys.ToHashSet().SetEquals(translation.Keys) &&
                    translation.All(p => !string.IsNullOrEmpty(p.Value) && NoticeText.GetTemplate(language, p.Key) == p.Value) &&
                    !translation["Body"].Contains("{0}") &&
                    string.Format(translation["VanillaSeedBody"], translation["PlayWithSeedline"]).Contains(translation["PlayWithSeedline"]) &&
                    new[] { 1, 2, 5, 12 }.All(count => !string.IsNullOrEmpty(string.Format(System.Globalization.CultureInfo.InvariantCulture, translation["More"], count))),
                    $"{language}: packaged translations cover every notice key and format cleanly");
                if (!liveLocales.Contains(language))
                    continue;
                locale.SetLanguage(language);
                var missing = RunContent.Missing(UnlockState.none);
                var panel = RunContent.Notice(missing, _ => { });
                await NGame.Instance!.ToSignal(NGame.Instance.GetTree(), SceneTree.SignalName.ProcessFrame);
                var summary = panel.GetNode<MegaRichTextLabel>("Description");
                var caption = panel.GetNode<Label>("DontShowAgain/Caption");
                Assert(caption.GetThemeFont("font") == summary.GetThemeFont("normal_font") &&
                    caption.GetThemeFontSize("font_size") == summary.GetThemeFontSize("normal_font_size") &&
                    caption.GetThemeColor("font_color") == summary.GetThemeColor("default_color") &&
                    caption.GetThemeColor("font_shadow_color") == summary.GetThemeColor("font_shadow_color") &&
                    caption.GetThemeConstant("shadow_offset_x") == summary.GetThemeConstant("shadow_offset_x") &&
                    caption.GetThemeConstant("shadow_offset_y") == summary.GetThemeConstant("shadow_offset_y"),
                    $"{language}: checkbox matches the native summary font, color and shadow");
                Assert(panel.GetNode<MegaLabel>("Header").Text == translation["Title"] &&
                    summary.Text == translation["Body"] && summary.GetContentHeight() <= summary.Size.Y &&
                    panel.GetNode<Button>("ToggleContent").AccessibilityName == translation["ShowContent"] &&
                    panel.GetNode<MegaRichTextLabel>("AdditionalContent").Text == missing &&
                    caption.Text == translation["DontShowAgain"] &&
                    missing.Contains(translation["Ancients"]) &&
                    new[] { 1, 2, 5, 12 }.All(count => NoticeText.Get("More", count) == string.Format(locale.CultureInfo, translation["More"], count)),
                    $"{language}: notice title, body, checkbox, headings and counts follow the selected locale");
                Assert(RunContent.Missing(partial).Contains(ModelDb.Relic<WhittlingKnife>().Title.GetFormattedText()) &&
                    RunContent.Missing(UnlockState.all) == "",
                    $"{language}: content names use game translations and full unlocks still skip the notice");
                Assert(cards.SequenceEqual(ModelDb.AllCards.OrderBy(c => c, CardOrder.Identity).Select(c => c.Id)),
                    $"{language}: notice localization preserves gameplay card ordering");
                NModalContainer.Instance!.Clear();
            }
        }
        finally
        {
            NModalContainer.Instance!.Clear();
            locale.SetLanguage(originalLanguage);
        }
    }
}
