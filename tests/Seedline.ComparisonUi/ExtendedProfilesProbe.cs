using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Test;
using Seedline;

public static partial class Probe
{
    private sealed class ReplayCloud() : MockCloudGodotFileIo("remote"), ICloudSaveStore
    {
        internal bool FailLookup;
        bool ISaveStore.FileExists(string path) => FailLookup ? throw new IOException("Cloud unavailable") : FileExists(path);
    }

    private static async Task CheckCloudReplay()
    {
        var local = new MockGodotFileIo("local") { getCurrentTime = () => DateTimeOffset.UtcNow };
        var remote = new ReplayCloud { getCurrentTime = () => DateTimeOffset.UtcNow };
        var saves = new SaveManager(new CloudSaveStore(local, remote));
        var startup = ProfileSlots.StartupCount;
        var enabled = ProfileSlots.EnabledCount;
        SaveManager.MockInstanceForTesting(saves);
        try
        {
            saves.InitProfileId(5);
            saves.InitProgressData();
            var current = new ReplayProfiles().Origin;
            var choice = new ReplayProfiles.Choice(current, current, ReplayProfiles.PreferenceChange.Remember);
            choice.ApplyPreferenceAfterStart();
            Check(new ReplayProfiles().Default is { Number: 5, CanStart: true }, "empty shared slot accepts a remembered replay");

            var path = RunSaveManager.GetRunSavePath(5, RunSaveManager.runSaveFileName);
            remote.WriteFile(path, "unfinished");
            var blocked = new ReplayProfiles();
            Check(blocked.Default is { Busy: true } && !choice.Matches(blocked) && blocked.Slots[0].CanStart &&
                !saves.HasRunSave && remote.ReadFile(path) == "unfinished",
                "a cloud-only run blocks both the shortcut and a pending confirmation without changing either store");
            remote.FailLookup = true;
            var failed = new ReplayProfiles();
            Check(failed.Default is { Unavailable: true } && !choice.Matches(failed) && failed.Slots[0].CanStart,
                "a failed cloud check blocks only the affected destination");
            remote.hasUserEnabledCloudSync = false;
            Check(choice.Matches(new ReplayProfiles()), "a stale cloud cache does not block a local replay with sync disabled");

            remote.hasUserEnabledCloudSync = true;
            saves.InitProfileId(3);
            saves.InitProgressData();
            Check(new ReplayProfiles().Origin.CanStart, "the last native slot needs no extra cloud lookup");

            UserDataPathProvider.IsRunningModded = true;
            remote.FailLookup = false;
            saves.InitProfileId(4);
            saves.InitProgressData();
            ProfileSlots.StartupCount = 4;
            ProfileSlots.EnabledCount = () => 5;
            var progress = ProgressSaveManager.GetProgressPathForProfile(5);
            remote.WriteFile(progress, "remote progress");
            Check(ProfileSlots.ForHistory.Count == 5 && new ReplayProfiles().Slots.Length == 4 &&
                !local.FileExists(progress) && remote.ReadFile(progress) == "remote progress",
                "expanding before opening history cannot offer a profile with cloud-only progress");
            remote.hasUserEnabledCloudSync = false;
            var expanded = new ReplayProfiles();
            Check(expanded.Slots.Single(s => s.Number == 5).CanStart, "sync disabled allows new local slots immediately");
            saves.InitProfileId(5);
            saves.InitProgressData();
            var pending = new ReplayProfiles.Choice(expanded.Origin, new ReplayProfiles().Origin,
                ReplayProfiles.PreferenceChange.Remember);
            pending.ApplyPreferenceAfterStart();
            remote.hasUserEnabledCloudSync = true;
            var run = RunSaveManager.GetRunSavePath(5, RunSaveManager.runSaveFileName);
            remote.WriteFile(run, "unfinished");
            Check(new ReplayProfiles().Slots.Single(s => s.Number == 5).Busy,
                "the active slot above the startup limit retains its cloud check");
            remote.DeleteFile(run);
            saves.InitProfileId(4);
            saves.InitProgressData();
            var capped = new ReplayProfiles();
            Check(capped.Default == null && !pending.Matches(capped),
                "a remembered destination cannot bypass the startup limit");
            ReplayProfiles.Choice? fallback = null;
            RunComparisonScreen.ChooseReplayProfile(capped, false, choice => fallback = choice);
            await Delay(.6);
            var panel = ReplayChooser();
            Check(!panel.HasNode("Profile5") && !panel.GetNode<LabeledTickbox>("RememberProfile").IsTicked,
                "the hidden destination is not offered or selected");
            await Screenshot("extended-replay-capped");
            panel.YesButton.ForceClick();
            await Delay(.5);
            Check(fallback?.Destination.Number == 4 && fallback.Matches(new ReplayProfiles()),
                "confirming without changing Remember chooses the current profile");
            fallback!.ApplyPreferenceAfterStart();
            ProfileSlots.StartupCount = 5;
            Check(new ReplayProfiles().Default?.Number == 5, "a fallback replay preserves the destination across restart");
            ProfileSlots.EnabledCount = () => 4;
            Check(!pending.Matches(new ReplayProfiles()), "reducing the count invalidates a pending replay");
            ProfileSlots.EnabledCount = () => 5;
            Check(new ReplayProfiles().Default?.Number == 5 && pending.Matches(new ReplayProfiles()),
                "restoring a startup slot needs no restart");
        }
        finally
        {
            ProfileSlots.StartupCount = startup;
            ProfileSlots.EnabledCount = enabled;
            UserDataPathProvider.IsRunningModded = false;
            SaveManager.ClearInstanceForTesting();
        }
    }

    private static async Task CheckSharedProfiles(string account, string source, Action<int> switchProfile)
    {
        string DirectoryFor(int slot) => Path.Combine(account, RunHistorySaveManager.GetHistoryPath(slot));
        var extended = ProfileSlots.EnabledCount;
        UserDataPathProvider.IsRunningModded = false;
        try
        {
            void CheckPartner(int slot)
            {
                var file = new HistoryFile(HistorySource.Personal, $"{slot}.run", slot);
                Check(HistoryLibrary.Current.Files(HistorySource.Personal).Contains(file) &&
                    HistoryLibrary.PersonalHints()!(file)?.Marked == true &&
                    RunComparisonScreen.LoadInspectable(file, 1797361345)?.HistoryId.File == file,
                    $"shared slot {slot} is discoverable and reloads as a live partner");
            }
            switchProfile(4);
            File.Copy(source, Path.Combine(DirectoryFor(4), "4.run"));
            var origin = new ReplayProfiles().Origin;
            switchProfile(5);
            File.Copy(source, Path.Combine(DirectoryFor(5), "5.run"));
            CheckPartner(4);
            await CheckCloudReplay();
            var remembered = new ReplayProfiles.Choice(origin, new ReplayProfiles().Origin, ReplayProfiles.PreferenceChange.Remember);
            remembered.ApplyPreferenceAfterStart();
            switchProfile(4);
            CheckPartner(5);
            var replay = new ReplayProfiles();
            Check(replay.Origin.SameProfile(origin) && replay.Slots.Select(s => s.Number).SequenceEqual([1, 2, 3, 4]) &&
                replay.Default == null && !remembered.Matches(replay),
                "a readable shared slot cannot become a replay destination through a remembered choice");

            File.WriteAllText(Path.Combine(DirectoryFor(5), "1.run"), """{"seed":"SHARED"}""");
            Check(await VanillaSeedHistory.Matches("SHARED") && await VanillaSeedHistory.Matches("BASEGAME") &&
                !HistoryLibrary.Current.Files(HistorySource.Personal).Any(f => f.Profile == 12),
                "seed warnings include the separate slot 12 without offering its runs for comparison");
            switchProfile(12);
            CheckPartner(5);
            File.WriteAllText(Path.Combine(DirectoryFor(12), "1.run"), """{"seed":"ACTIVE"}""");
            ProfileSlots.EnabledCount = () => 4;
            Check(!HistoryLibrary.Current.Files(HistorySource.Personal).Any(f => f.Profile == 5) &&
                !await VanillaSeedHistory.Matches("SHARED"), "reducing the shared slot count hides slot 5");
            Check(await VanillaSeedHistory.Matches("ACTIVE") && !await VanillaSeedHistory.Matches("BASEGAME"),
                "only the active slot 12 remains visible after reducing the count");
        }
        finally
        {
            ProfileSlots.EnabledCount = extended;
            UserDataPathProvider.IsRunningModded = true;
            switchProfile(1);
        }
        Check(await VanillaSeedHistory.Matches("SHARED"),
            "seed warnings still find shared slot 5 after returning to separate saves");
    }

    private static async Task CheckExtendedProfiles(bool manual)
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var account = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath(null));
        // The stock fixture runs without any other mods. Also exercise a configured host unchanged.
        var initial = ProfileSlots.EnabledCount();
        var stock = ModManager.GetLoadedMods().All(m => m.manifest?.id is ModEntry.Id or "Seedline.Checks");
        if (stock) ProfileSlots.EnabledCount = () => 12;
        var extended = ProfileSlots.EnabledCount;
        Check(ProfileSlots.StartupCount == initial && new ReplayProfiles().Slots.Length == 12,
            $"twelve replay slots available (host supplied {initial})");
        saves.SaveProgressFile();
        var origin = new ReplayProfiles().Origin;
        void Switch(int number)
        {
            saves.SwitchProfileId(number);
            Check(saves.CurrentProfileId == number, $"switched to profile {number}");
            saves.InitPrefsData();
            saves.InitProgressData();
        }

        Switch(12);
        var historyDir = Path.Combine(account, RunHistorySaveManager.GetHistoryPath(12));
        // Sort the foreign copy ahead of the local match. Keep both originals for -KeepOpen.
        const string name = "1797361346.run";
        File.Copy(Path.Combine(account, RunHistorySaveManager.GetHistoryPath(1), "1797361345.run"), Path.Combine(historyDir, name));
        var occupied = Path.Combine(account, RunSaveManager.GetRunSavePath(11, RunSaveManager.runSaveFileName));
        Directory.CreateDirectory(Path.GetDirectoryName(occupied)!);
        File.WriteAllText(occupied + ".backup", "occupied");
        ProfileSlots.EnabledCount = () => 3;
        var fallback = new ReplayProfiles();
        Check(fallback.Slots.Select(s => s.Number).SequenceEqual([1, 2, 3, 12]) &&
            new ReplayProfiles.Choice(fallback.Origin, fallback.Origin).Matches(fallback),
            "an outlying active slot stays selectable without exposing disabled slots");
        new ReplayProfiles.Choice(origin, fallback.Origin, ReplayProfiles.PreferenceChange.Remember).ApplyPreferenceAfterStart();
        Switch(1);
        var other = new HistoryFile(HistorySource.Personal, name, 12);
        var seedFile = Path.Combine(historyDir, "1.run");
        File.WriteAllText(seedFile, """{"seed":"BASEGAME"}""");
        Check(new ReplayProfiles().Default == null && HistoryLibrary.Current.Load(other) == null &&
            !await VanillaSeedHistory.Matches("BASEGAME"), "hidden profiles are not offered or searched");
        ProfileSlots.EnabledCount = extended;
        Check(new ReplayProfiles().Default?.Number == 12 && HistoryLibrary.Current.Load(other) != null &&
            HistoryLibrary.PersonalHints()!(other)?.Marked == true && await VanillaSeedHistory.Matches("BASEGAME"),
            "restoring the count refreshes readers, hints, seed warnings and remembered destinations");
        if (stock && !manual) await CheckSharedProfiles(account, Path.Combine(historyDir, name), Switch);
        File.Delete(seedFile);
        if (!manual)
        {
            // An empty destination has no progress ID to reveal a switch that silently failed.
            var progress = saves.Progress;
            var source = RunComparisonScreen.LocalHistories().First();
            var choice = new ReplayProfiles.Choice(origin, new ReplayProfiles().Slots.Single(s => s.Number == 10));
            void Redirect(int id) { if (id == 10) saves.SwitchProfileId(1); }
            saves.ProfileIdChanged += Redirect;
            try
            {
                choice.Activate(source);
                throw new Exception("An unconfirmed switch accepted a replay on the wrong profile");
            }
            catch (InvalidOperationException)
            {
                Check(saves.CurrentProfileId == 1 && saves.Progress == progress, "a rejected switch leaves progress untouched");
            }
            finally { saves.ProfileIdChanged -= Redirect; }

            // Load another profile, fail the identity check and decline the attempted switch back.
            void StayOnDestination(int id) { if (id == 1) saves.SwitchProfileId(12); }
            saves.ProfileIdChanged += StayOnDestination;
            try { await HistoryReplay.Start(source, new(origin, fallback.Origin with { Id = "replaced" })); }
            finally { saves.ProfileIdChanged -= StayOnDestination; }
            Check(NModalContainer.Instance!.OpenModal is NErrorPopup && saves.CurrentProfileId == 12 &&
                saves.Progress.UniqueId == fallback.Origin.Id && saves.Progress != progress,
                "a refused rollback never assigns the original progress to the destination");
            NModalContainer.Instance.Clear();
            Switch(1);
        }

        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        static bool Numbered(Node parent) => parent.FindChild("ProfileBadge", true, false) is TextureRect badge &&
            badge.AccessibilityName == RunPickerRows.ProfileName(12) && badge.GetChild<Label>(0).Text == "12";
        var shortcut = replay.GetNode<Control>("ReplayProfile");
        Check(shortcut.IsVisibleInTree() && Numbered(shortcut), "the remembered shortcut identifies slot 12");
        if (!manual)
        {
            await Screenshot("extended-shortcut");
            history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
            var screen = history.GetNode<Control>("SeedlineComparison");
            await WaitForComparison(screen);
            var right = (RunPicker)screen.FindChild("RightRun", true, false)!;
            Check(Numbered(right), "automatic pairing prefers the newer filename in slot 12");
            right.EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(screen);
            await Screenshot("extended-pair");
            right.Menu.Hide();
            screen.GetNode<NBackButton>("CloseComparison").ForceClick();
            await Delay(.5);
        }
        Click(shortcut.GetGlobalRect().GetCenter());
        await Delay(.6);
        var panel = ReplayChooser();
        Button Row(int n) => (Button)panel.FindChild($"Profile{n}", true, false)!;
        var scroll = Descendants(panel).OfType<ScrollContainer>().Single();
        bool InView(int n) => scroll.GetGlobalRect().Encloses(Row(n).GetGlobalRect());
        Check(InView(12) && !InView(1) && Row(11).Disabled && panel.YesButton.IsEnabled &&
            panel.GetNode<LabeledTickbox>("RememberProfile").IsTicked, "mouse open reveals the remembered last row");
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "12 profiles, with 12 remembered and 11 occupied.");
            return;
        }
        Move(new(20, 20));
        await Screenshot("extended-remembered");
        await Pad(JoyButton.DpadDown);
        Check(Row(12).HasFocus(), "controller starts on the visible remembered destination");
        await Pad(JoyButton.DpadUp);
        Check(Row(10).HasFocus(), "navigation skips an occupied extended slot");
        for (var i = 10; i > 4; i--) await Pad(JoyButton.DpadUp);
        Check(InView(4) && Row(4).HasFocus(), "scrolling follows focus up the list");
        NControllerManager.Instance!.ForceMouseMode();
        for (var i = 0; i < 12 && !InView(1); i++) Click(scroll.GetGlobalRect().GetCenter(), MouseButton.WheelUp);
        await Delay(.2);
        Check(InView(1), "the mouse wheel reveals the first row");
        Click(Row(1).GetGlobalRect().GetCenter());
        await Pad(JoyButton.DpadDown);
        Check(Row(1).HasFocus(), "controller focus follows the newly clicked row");
        await Pad(JoyButton.B);
        Check(saves.CurrentProfileId == 1 && new ReplayProfiles().Default?.Number == 12, "cancel leaves the choice intact");
        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        Switch(12);
        game.ReloadMainMenu();
        await Delay(2.2);
        history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        history.GetNode<NConfirmButton>("ReplaySeedlineRun").ForceClick();
        await Delay(.6);
        panel = ReplayChooser();
        scroll = Descendants(panel).OfType<ScrollContainer>().Single();
        Check(Row(12).HasFocus() && InView(12), "the current extended profile is visible and focused");
        await Screenshot("extended-origin");
        await Pad(JoyButton.DpadUp);
        await Pad(JoyButton.A);
        panel.YesButton.ForceClick();
        await WaitForReplay(10);
        await game.ReturnToMainMenu();
        await ContinueSavedRun();
        var (picker, _) = await OpenRouteSettings();
        Check(LiveMapComparison.ActivePartner?.HistoryId is { Profile: 12, StartTime: 1797361345 } &&
            Numbered(picker), "Continue restores the replay source in profile 12");
        await Screenshot("extended-live", 4);
    }
}
