using Godot;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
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
            await HistoryReplay.Start(RunComparisonScreen.LoadInspectable(HistoryFile.Personal($"{source}.run"))!);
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
        const string imported = "000-friend.run";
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
            RunComparisonScreen.FormatDate(saves.LoadRunHistory($"{source}.run").SaveData!, showYear: true), StringComparison.Ordinal),
            "picker selects the restored replay source");
        if (!manual) Check(rows.Length == 2, "recent replay source is not duplicated");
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

        picker.Choose(1);
        Check(picker.AccessibilityName.StartsWith(RunComparisonScreen.FormatDate(saves.LoadRunHistory(imported).SaveData!),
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
        Check(picker.Rows.GetChildCount() == 2 && picker.Selected == 1 && ahead.IsTicked,
            "picker includes exactly the source and selected partner from outside the recent ten");
        CompareToggle(picker).ForceToggleTick();
        Check(!picker.Menu.Visible, "disabling comparison closes an open partner list");
        await game.ReturnToMainMenu();
        await ContinueSavedRun();
        Check(Overlay() == null, "explicit Off survives Continue without reselecting the source");
        (picker, ahead) = await OpenRouteSettings();
        Check(!CompareToggle(picker).IsTicked && !picker.Visible && !ahead.Visible, "comparison stays collapsed after Continue");
        CompareToggle(picker).ForceToggleTick();
        Check(picker.Visible && picker.Selected == 1 && ahead.IsTicked, "reenabling restores the previous partner and route setting");
        File.Move(Path.Combine(library, imported), Path.Combine(library, $"{other}.run"));
        picker.Choose(0);
        await game.ReturnToMainMenu();
        var legacyOff = JsonNode.Parse(File.ReadAllText(preferenceFile))!.AsObject();
        legacyOff.Remove("Enabled");
        legacyOff["Partner"] = null;
        File.WriteAllText(preferenceFile, legacyOff.ToJsonString());
        await ContinueSavedRun();
        Check(Overlay() == null, "legacy Off does not reselect its available replay source");
        (picker, ahead) = await OpenRouteSettings();
        Check(!CompareToggle(picker).IsTicked && !picker.Visible && !ahead.Visible, "legacy Off keeps Compare collapsed");
        CompareToggle(picker).ForceToggleTick();
        Check(picker.Visible && picker.AccessibilityName.StartsWith(RunComparisonScreen.FormatDate(saves.LoadRunHistory($"{source}.run").SaveData!),
            StringComparison.Ordinal), "enabling a legacy Off comparison selects the available replay source");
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
        Complete("live-partner-resume/continue");
    }
}
