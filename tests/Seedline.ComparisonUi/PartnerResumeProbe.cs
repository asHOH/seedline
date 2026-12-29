using Godot;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

public static partial class Probe
{
    private static async Task ContinueSavedRun()
    {
        var game = NGame.Instance!;
        while (game.Transition.InTransition) await Delay(.1);
        game.MainMenu!.RefreshButtons();
        await (Task)HarmonyLib.AccessTools.Method(game.MainMenu.GetType(), "OnContinueButtonPressedAsync")
            .Invoke(game.MainMenu, null)!;
        Check(NRun.Instance != null, "Continue opens the saved run");
    }

    private static async Task CheckPartnerResume(bool manual)
    {
        const long source = 1797362837;
        const long other = 1797361345;
        var saves = SaveManager.Instance;
        var game = NGame.Instance!;
        if (manual || !File.Exists(Path.Combine(root, "before-restart.json")))
        {
            await HistoryReplay.Start(HistoryLibrary.Current.LoadInspectable(HistoryFile.Personal($"{source}.run"))!);
            Check(saves.LoadRunSave().SaveData?.IsCustomGame == true, "the replay checkpoint retains the Custom Run flag");
            await game.ReturnToMainMenu();
            if (!manual)
            {
                Complete("live-partner-resume/save");
                return;
            }
        }

        MapRouteInk? Overlay()
        {
            var map = NMapScreen.Instance!;
            if (!map.IsOpen) map.Open(true);
            return Descendants(map).OfType<MapRouteInk>().SingleOrDefault(n => !n.IsQueuedForDeletion());
        }
        var library = Path.GetDirectoryName(Directory.GetFiles(root, $"{source}.run", SearchOption.AllDirectories).Single())!;
        var preferenceFile = Directory.GetFiles(root, LiveMapPreference.FileName, SearchOption.AllDirectories).Single();
        // Sort the other partner ahead of the replay source but behind the ten later files.
        var imported = $"{source}_friend.run";
        if (!manual)
        {
            File.Move(Path.Combine(library, $"{other}.run"), Path.Combine(library, imported));
            var legacy = JsonNode.Parse(File.ReadAllText(preferenceFile))!.AsObject();
            legacy.Remove("Enabled");
            var oldProfileFile = UserDataPathProvider.GetProfileScopedPath(saves.CurrentProfileId, LiveMapPreference.FileName);
            File.WriteAllText(ProjectSettings.GlobalizePath(oldProfileFile), legacy.ToJsonString());
            File.Delete(preferenceFile);
            Check(LiveMapPreference.Read(Guid.Empty) == null && !File.Exists(preferenceFile),
                "a preference from another run is not migrated");
        }
        await ContinueSavedRun();
        if (!manual) Check(File.Exists(preferenceFile), "Continue migrates the matching legacy preference to mod storage");
        Check(RunManager.Instance.DebugOnlyGetState()!.IsCustomGame &&
            NRun.Instance!.GlobalUi.TopBar.GetNode<Control>("%AchievementLock").IsVisibleInTree(),
            "Continue restores the replay with the vanilla progression lock visible");
        Check(Overlay() != null, "replay source restored before Pause");
        var (picker, ahead) = await OpenRouteSettings();
        picker.EmitSignal(Button.SignalName.Pressed);
        var rows = picker.Rows.GetChildren().Cast<Button>().ToArray();
        Check(picker.Selected >= 0 && rows[picker.Selected].AccessibilityName.StartsWith(
            RunFormat.FormatDate(saves.LoadRunHistory($"{source}.run").SaveData!, showYear: true), StringComparison.Ordinal),
            "picker selects the restored replay source");
        if (!manual) Check(rows.Length == 2 && picker.Selected == 1, "the older replay source stays selected in filename order");
        picker.Menu.Hide();
        ahead.ForceToggleTick();
        if (manual)
        {
            await game.ReturnToMainMenu();
            await ContinueSavedRun();
            Check(Overlay()?.Marks.Count > 1, "restored route visible for inspection");
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Continued run with its partner route and Show ahead restored.");
            return;
        }

        picker.Choose(0);
        Check(picker.AccessibilityName.StartsWith(RunFormat.FormatDate(saves.LoadRunHistory(imported).SaveData!),
            StringComparison.Ordinal), "manually selected a renamed history");
        var filler = JsonNode.Parse(File.ReadAllText(Path.Combine(library, $"{source}.run")))!;
        filler["seed"] = "UNRELATED";
        for (int i = 1; i <= LiveMapComparison.RecentHistoryLimit; i++)
        {
            filler["start_time"] = source + i;
            File.WriteAllText(Path.Combine(library, $"{source + i}.run"), filler.ToJsonString());
        }
        await game.ReturnToMainMenu();
        await ContinueSavedRun();
        Check(Overlay()?.Marks.Count > 1, "manually selected partner and Show ahead survive immediate quit");
        (picker, ahead) = await OpenRouteSettings();
        picker.EmitSignal(Button.SignalName.Pressed);
        Check(picker.Rows.GetChildCount() == 2 && picker.Selected == 0 && ahead.IsTicked,
            "picker includes exactly the source and selected partner from outside the recent ten");
        CompareToggle(picker).ForceToggleTick();
        Check(!picker.Menu.Visible, "disabling comparison closes an open partner list");
        await game.ReturnToMainMenu();
        await ContinueSavedRun();
        Check(Overlay() == null, "explicit Off survives Continue without reselecting the source");
        (picker, ahead) = await OpenRouteSettings();
        Check(!CompareToggle(picker).IsTicked && !picker.Visible && !ahead.Visible, "comparison stays collapsed after Continue");
        CompareToggle(picker).ForceToggleTick();
        Check(picker.Visible && picker.Selected == 0 && ahead.IsTicked, "reenabling restores the previous partner and route setting");
        picker.Choose(1);
        await game.ReturnToMainMenu();
        // Bring the newer match back into the search so row zero is not the replay source.
        File.Delete(Path.Combine(library, $"{source + LiveMapComparison.RecentHistoryLimit}.run"));
        var legacyOff = JsonNode.Parse(File.ReadAllText(preferenceFile))!.AsObject();
        legacyOff.Remove("Enabled");
        legacyOff["Partner"] = null;
        File.WriteAllText(preferenceFile, legacyOff.ToJsonString());
        await ContinueSavedRun();
        Check(Overlay() == null, "legacy Off does not reselect its available replay source");
        (picker, ahead) = await OpenRouteSettings();
        Check(!CompareToggle(picker).IsTicked && !picker.Visible && !ahead.Visible, "legacy Off keeps Compare collapsed");
        CompareToggle(picker).ForceToggleTick();
        Check(picker.Visible && picker.AccessibilityName.StartsWith(RunFormat.FormatDate(saves.LoadRunHistory($"{source}.run").SaveData!),
            StringComparison.Ordinal), "enabling a legacy Off comparison selects the available replay source");
        File.Move(Path.Combine(library, imported), Path.Combine(library, $"{other}.run"));
        await game.ReturnToMainMenu();
        var sourceFile = Path.Combine(library, $"{source}.run");
        File.Move(sourceFile, sourceFile + ".hidden");
        try
        {
            await ContinueSavedRun();
            Check(Overlay() == null, "a missing history does not block Continue");
        }
        finally { File.Move(sourceFile + ".hidden", sourceFile); }
        await game.ReturnToMainMenu();
        File.WriteAllText(preferenceFile, "{");
        await ContinueSavedRun();
        Check(Overlay() == null, "an unreadable preference does not block Continue");

        // Two newer forks refer to different endings under the same parent filename.
        var original = JsonNode.Parse(File.ReadAllText(sourceFile))!;
        var revision = Guid.NewGuid().ToString();
        original["seedline_comparison"]!["history_revision"] = revision;
        File.WriteAllText(sourceFile, original.ToJsonString());
        var id = HistoryId.From(source);
        var link = new JsonObject
        {
            ["history"] = JsonSerializer.SerializeToNode(id),
            ["run_id"] = original["seedline_comparison"]!["run_id"]!.DeepClone(),
            ["floor"] = 2
        };
        var fork = JsonNode.Parse(File.ReadAllText(Path.Combine(library, $"{other}.run")))!;
        fork["seedline_comparison"]!["replay_source"] = link;
        var stamp = source;
        foreach (var ending in new[] { revision, Guid.NewGuid().ToString() })
        {
            stamp += 60; // The picker displays minutes.
            fork["start_time"] = stamp;
            link["history_revision"] = ending;
            fork["seedline_comparison"]!["run_id"] = Guid.NewGuid().ToString();
            File.WriteAllText(Path.Combine(library, $"{stamp}.run"), fork.ToJsonString());
        }
        var path = Directory.GetFiles(root, "current_run.save", SearchOption.AllDirectories).Single();
        var save = JsonNode.Parse(File.ReadAllText(path))!;
        save["seedline"]!["comparison"]!["replay_source"] = link.DeepClone();
        File.WriteAllText(path, save.ToJsonString());
        await game.ReturnToMainMenu();
        new LiveMapPreference(Guid.Parse((string)save["seedline"]!["run_id"]!), id, id, false).Write();
        await ContinueSavedRun();
        (picker, ahead) = await OpenRouteSettings();
        Check(!CompareToggle(picker).IsTicked && Overlay() == null, "Continue rejects a replaced remembered parent");
        CompareToggle(picker).ForceToggleTick();
        Check(picker.Visible && picker.Selected == -1 && Overlay() == null,
            "enabling comparison with a missing parent waits for a manual choice");
        await Screenshot("unpaired-floor-replay");
        await game.ReturnToMainMenu();
        await ContinueSavedRun();
        (picker, ahead) = await OpenRouteSettings();
        Check(CompareToggle(picker).IsTicked && picker.Selected == -1, "Continue keeps the unpaired picker open");
        picker.Choose(0);
        Check(Overlay() != null && picker.Text == "", "choosing a partner replaces the single-run label");
        await game.ReturnToMainMenu();
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        int ParentReads(bool failed = false) => HistoryReads($"{source}.run", "continue.log", failed);
        async Task<(Control, RunPicker)> Inspect()
        {
            history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
            var view = history.GetNode<Control>("SeedlineComparison");
            await WaitForComparison(view);
            return (view, (RunPicker)view.FindChild("RightRun", true, false)!);
        }
        var before = ParentReads();
        var (screen, right) = await Inspect();
        Check(right.Selected == -1, "inspection does not substitute another matching history for a replaced parent");
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.35);
        (screen, right) = await Inspect();
        Check(right.Selected == -1 && ParentReads() == before + 1,
            "a readable but different ending stays ineligible without a second read");
        var left = (RunPicker)screen.FindChild("LeftRun", true, false)!;
        left.EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        using (File.Open(sourceFile, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
        {
            var failed = ParentReads(failed: true);
            left.Rows.GetChild<Button>(1).EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(screen);
            Check(right.Selected == -1 && ParentReads(failed: true) == failed + 1,
                "an unreadable parent does not fall back to another matching history");
        }
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.35);
        history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
        await Delay(.35);
        (screen, right) = await Inspect();
        Check(right.Text == RunFormat.FormatDate(saves.LoadRunHistory($"{source}.run").SaveData!),
            "reopening inspection retries the exact parent and prefers it over a newer match");
        Complete("live-partner-resume/continue");
    }
}
