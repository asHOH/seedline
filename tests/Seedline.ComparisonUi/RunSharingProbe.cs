using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static async Task CheckRunSharing()
    {
        var game = NGame.Instance!;
        var saves = SaveManager.Instance;
        var files = saves.GetAllRunHistoryNames();
        var count = saves.Progress.GetTotalNumberOfRuns();
        var runs = LocalHistories().ToArray();
        var originalRun = runs[0];
        var withPacks = Directory.EnumerateFiles(root, "*.run.pack", SearchOption.AllDirectories).Any();
        if (withPacks) InstallInspectionArchives(runs);
        var total = originalRun.Records is { } records ?
            Enum.GetValues<ReplayPoint>().Sum(p => ComparisonState.FloorEntries(records, p).Length) : 0;
        var included = withPacks ? total : 0;
        var noReplay = NoticeText.Comparison("No room replay in this file");
        var exportSummary = total == 0 ? noReplay : NoticeText.Comparison("Checkpoints: {0}", $"{included}/{total}") +
            (included == 0 ? " · " + noReplay : "");
        var importSummary = included == 0 ? noReplay : NoticeText.Comparison("Checkpoints: {0}", included);
        var success = NoticeText.Comparison("Run exported") + " · " + exportSummary;
        var history = game.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(2);
        var bar = history.GetNode<RunComparisonScreen.HistoryBar>("RunLibrary");
        var export = bar.GetNode<NButton>("Actions/ExportRun");
        var import = bar.GetNode<NButton>("Actions/ImportRun");
        var folder = export.GetNode<Button>("ExportTo");
        var shared = bar.GetNode<NTickbox>("Details/SharedRuns");
        var status = bar.GetNode<Label>("Details/TransferStatus");
        var path = "";
        var storage = ModStorage.For(ModEntry.Id);
        string? Destination() => storage.ReadText("export-folder.txt") is { } dir ? Path.GetFullPath(dir) : null;
        bar.Reveal = file =>
        {
            path = file;
            return Error.Ok;
        };
        void Drop(string file) => game.GetWindow().EmitSignal(Window.SignalName.FilesDropped, new[] { file });
        bool PickerClosed() => !bar.HasNode("RunFile") && !WindowsPickerOpen();
        async Task SelectFile(Control button, FileDialog.FileModeEnum mode, string? file, string? pendingShot = null)
        {
            var dots = bar.GetNode<RichTextLabel>("Actions/PickerDots");
            var position = button.GetGlobalRect();
            Click(position.GetCenter());
            if (pendingShot != null)
            {
                var exportButton = bar.GetNode<NButton>("Actions/ExportRun");
                Check(dots.IsVisibleInTree() && !exportButton.IsEnabled && !import.IsEnabled &&
                    exportButton.GetNode<Button>("ExportTo").Disabled && PickerClosed(),
                    "sharing locks immediately before creating the picker");
                Click(position.GetCenter());
                import.ForceClick();
                Drop(path.Length > 0 ? path : Path.Combine(root, "missing.seedline"));
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                SaveScreenshot(pendingShot);
                Check(dots.GetParsedText() == ". . ." && dots.GetLineCount() == 1 &&
                    dots.GetGlobalRect().End.X <= (exportButton.Visible ? exportButton : import).GlobalPosition.X &&
                    button.GetGlobalRect() == position &&
                    !RunBundle.Names().Any() && NModalContainer.Instance?.OpenModal == null,
                    "dots leave the button in place and a drop cannot interrupt the picker");
            }
            var dialog = await WaitForWindowsPicker();
            Check(dots.IsVisibleInTree() && !bar.GetNode<NButton>("Actions/ImportRun").IsEnabled,
                "sharing stays locked while the Windows picker is open");
            await RespondToPicker(dialog, mode == FileDialog.FileModeEnum.OpenDir, file);
            Move(new(20, 20));
            await Delay(.6);
            Check(!dots.Visible && PickerClosed(), "choosing or canceling clears the picker");
        }

        await Screenshot("sharing-personal");
        var bounds = history.GetGlobalRect();
        (Rect2 Export, Rect2 Import) ActionRects() => (export.GetGlobalRect(), import.GetGlobalRect());
        var actions = ActionRects();
        var replay = history.GetNode<Control>("ReplaySeedlineRun").GetGlobalRect();
        Check(bounds.Encloses(actions.Import) && actions.Import.GetCenter().X >= replay.Position.X &&
            actions.Import.GetCenter().X <= replay.End.X &&
            actions.Export.Position.Y >= replay.End.Y && actions.Export.End.X < actions.Import.Position.X,
            "sharing actions sit below Play again at the right edge");
        Check(!shared.Visible && !shared.IsTicked && !folder.Visible, "no source switch or change-folder action before first use");
        Move(actions.Import.GetCenter());
        await Screenshot("sharing-import-tip");
        var importTip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0);
        Check(importTip.GetNode<RichTextLabel>("%Description").GetParsedText().Contains(".seedline") &&
            bounds.Encloses(importTip.GetGlobalRect()) && importTip.GetGlobalRect().End.X <= actions.Export.Position.X,
            "the native Import tip explains file drops without covering either action");
        Move(new(20, 20));
        const FileDialog.FileModeEnum chooseFolder = FileDialog.FileModeEnum.OpenDir;
        await SelectFile(export, chooseFolder, null, "sharing-opening-folder");
        Check(path == "" && Destination() == null && export.IsEnabled && import.IsEnabled,
            "canceling the first export writes nothing and unlocks the controls");
        await Pad(JoyButton.DpadRight);
        export.GrabFocus();
        await Pad(JoyButton.DpadRight);
        Check(import.HasFocus() && Tips().Any(), "Right from Export skips the hidden folder and shows the Import tip");
        await Pad(JoyButton.A);
        var controllerPicker = bar.GetNode<FileDialog>("RunFile");
        Check(controllerPicker.Visible && !import.IsEnabled && controllerPicker.Filters.SequenceEqual(["*.seedline"]),
            "controller opens the in-game picker for shared runs");
        await Pad(JoyButton.B);
        await WaitForDraw("focus after cancel", () => import.HasFocus());
        Check(import.IsEnabled, "canceling a controller import returns focus to Import");
        await Pad(JoyButton.A);
        Check(!import.IsEnabled, "controller reopens the picker");
        foreach (var down in new[] { true, false })
            Input.ParseInputEvent(new InputEventAction { Action = Controller.faceButtonEast, Pressed = down });
        await WaitForDraw("Steam Input cancel", () => import.IsEnabled && import.HasFocus());
        NControllerManager.Instance!.ForceMouseMode();
        Click(export.GetGlobalRect().GetCenter());
        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        game.MainMenu.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(1);
        Check(PickerClosed() && export.IsEnabled && import.IsEnabled,
            "leaving history before the first draw abandons the picker");
        var firstFolder = Directory.CreateDirectory(Path.Combine(root, "My runs 我的对局")).FullName;
        await SelectFile(export, chooseFolder, firstFolder);
        Check(Path.GetDirectoryName(path) == firstFolder && File.Exists(path) && Destination() == firstFolder &&
            folder.Visible && !RunBundle.Names().Any(), "first export reveals the file and remembers its folder without importing");
        var exported = originalRun.History;
        var character = SaveUtil.CharacterOrDeprecated(exported.Players[0].Character);
        var expectedName = RunBundle.ExportName(RunFormat.LocalStart(exported), character.ShortTitle.GetFormattedText(), exported.Seed);
        Check(Path.GetFileName(path) == expectedName,
            "export uses the run's local start time, localized short character name and seed");
        Check(status.Text == success, "export describes the checkpoints in the file");
        await Screenshot("sharing-exported");
        Check(actions == ActionRects() && actions.Export.Encloses(folder.GetGlobalRect()) &&
            export.GetNode<Control>("Label").GetGlobalRect().End.X <= folder.GlobalPosition.X,
            "the folder has its own target inside Export without moving the actions or overlapping the caption");
        var first = path;
        Move(actions.Export.End - new Vector2(15, 10));
        Check(PointerViewport.GuiGetHoveredControl() == folder, "the outer edge of the folder segment cannot trigger default export");
        Move(folder.GetGlobalRect().GetCenter());
        await Screenshot("sharing-folder");
        var tip = Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetGlobalRect();
        Check(bounds.Encloses(tip) && tip.End.X <= export.GlobalPosition.X && tip.End.X <= status.GlobalPosition.X,
            "the folder tip opens inward clear of the actions and feedback");
        await SelectFile(folder, chooseFolder, null, "sharing-changing-folder");
        Check(path == first && Destination() == firstFolder && !folder.Disabled, "canceling a change keeps the original folder");
        await Pad(JoyButton.DpadRight);
        export.GrabFocus();
        await Pad(JoyButton.DpadRight);
        Check(folder.HasFocus(), "Right from Export reaches the folder shortcut");
        await Pad(JoyButton.DpadRight);
        Check(import.HasFocus(), "Right from the folder reaches Import");
        await Pad(JoyButton.DpadLeft);
        Check(folder.HasFocus(), "Left from Import reaches the folder shortcut");
        await Pad(JoyButton.DpadLeft);
        Check(export.HasFocus(), "Left from the folder returns to Export");
        folder.EmitSignal(BaseButton.SignalName.Pressed);
        await WaitForDraw("controller folder picker", () => bar.GetNodeOrNull<FileDialog>("RunFile")?.Visible == true);
        var picker = bar.GetNode<FileDialog>("RunFile");
        Check(picker.FileMode == chooseFolder, "controller opens the in-game folder picker");
        Click(history.GetNode<NRunHistoryArrowButton>("LeftArrow").GetGlobalRect().GetCenter());
        Check(picker.Visible && history.Get("_index").AsInt32() == 0, "the in-game picker blocks history navigation");
        // Simulate a chosen folder becoming unusable before the save.
        picker.Hide();
        picker.EmitSignal(FileDialog.SignalName.DirSelected, first);
        await Delay(.6);
        NControllerManager.Instance!.ForceMouseMode();
        Check(path == first && Destination() == firstFolder &&
            status.Text == NoticeText.Comparison("Can't write to this folder. Choose another folder."),
            "an unusable folder prompts for another choice and leaves the previous default intact");
        await Screenshot("sharing-unwritable");
        await Delay(5.5);
        Check(status.Modulate.A == 1 && status.Text == NoticeText.Comparison("Can't write to this folder. Choose another folder."),
            "a previous success fade cannot hide a later failure");
        Click(folder.GetGlobalRect().GetCenter());
        history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick();
        await WaitForDraw("switch before picker", () => import.IsEnabled &&
            history.GetNode<Control>("ScreenContents").Position.IsEqualApprox(Vector2.Zero));
        Check(PickerClosed() && export.IsEnabled && status.Text == "",
            "switching runs before the picker opens abandons the request and clears the old run's error");
        File.WriteAllBytes(first, [42]);
        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        game.MainMenu.SubmenuStack.PushSubmenuType<NRunHistory>();
        await Delay(1);
        Click(export.GetGlobalRect().GetCenter());
        await WaitForDraw("repeat export", () => path != first);
        Check(Path.GetDirectoryName(path) == firstFolder && File.ReadAllBytes(first).SequenceEqual(new byte[] { 42 }) &&
            File.Exists(path), "one click after reopening uses the default without overwriting the first file");
        var other = Directory.CreateDirectory(Path.Combine(root, "Other")).FullName;
        await SelectFile(folder, chooseFolder, other);
        Check(Path.GetDirectoryName(path) == other && Destination() == other, "exporting elsewhere changes the default");
        File.Delete(path);
        Directory.Delete(other);
        await SelectFile(export, chooseFolder, null);
        Check(export.IsEnabled && import.IsEnabled && !folder.Disabled && Destination() == other &&
            status.Text == NoticeText.Comparison("Can't write to this folder. Choose another folder."),
            "canceling a retry keeps the previous folder and its write error");
        bar.Reveal = file =>
        {
            path = file;
            return Error.Failed;
        };
        await SelectFile(export, chooseFolder, root);
        Check(Path.GetDirectoryName(path) == root && File.Exists(path) && Destination() == root, "a missing default prompts for a new folder");
        Check(NModalContainer.Instance?.OpenModal != null && status.Text.Contains(NoticeText.Comparison("Run exported")),
            "file manager failure preserves export success and displays a notice");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.5);
        var original = File.ReadAllBytes(path);
        await SelectFile(import, FileDialog.FileModeEnum.OpenFile, null, "sharing-opening-file");
        Check(export.IsEnabled && import.IsEnabled && !folder.Disabled && status.Text.Contains(NoticeText.Comparison("Run exported")),
            "canceling import restores the controls without clearing export feedback");
        static string Problem() => ReplayChooser().GetNode<RichTextLabel>("Description").GetParsedText();
        File.WriteAllBytes(path, original[..^1]);
        await SelectFile(import, FileDialog.FileModeEnum.OpenFile, path);
        Check(Problem() == NoticeText.Comparison("Invalid or damaged .seedline file. Ask the sender for a new copy.") &&
            !RunBundle.Names().Any(), "a truncated share is reported as damaged in personal history");
        Check(status.Text.Length == 0, "a failed import clears the previous success message");
        await Screenshot("sharing-invalid");
        File.WriteAllBytes(path, original);
        Drop(path);
        Check(!RunBundle.Names().Any(), "a modal blocks drops");
        ReplayChooser().NoButton.ForceClick();
        await Delay(.5);
        async Task Reject(string file, string expected, string shot, params string[] imports)
        {
            Drop(file);
            await Screenshot(shot);
            Check(Problem() == NoticeText.Comparison(expected) && bar.Source == HistorySource.Personal &&
                RunBundle.Names().SequenceEqual(imports), shot + " explains the failure without changing libraries or imports");
            ReplayChooser().NoButton.ForceClick();
            await Delay(.5);
        }
        await Reject(Path.Combine(root, "missing.seedline"), "Could not read the file. Check its location and permissions.", "sharing-unreadable");
        var edited = JsonNode.Parse(RunBundle.Split(original).History.Span)!;
        var stats = edited["map_point_history"]![0]![0]!["player_stats"]![0]!.AsObject();
        stats["completed_quests"] = null;
        File.WriteAllBytes(path, RunBundle.Create(edited.ToJsonString(), null).File);
        await Reject(path, "Invalid or damaged .seedline file. Ask the sender for a new copy.", "sharing-malformed");
        stats.Remove("completed_quests");
        edited["schema_version"] = 1;
        var incompatible = RunBundle.Create(edited.ToJsonString(), null).File;
        File.WriteAllBytes(path, incompatible);
        await Reject(path, "Incompatible run. Ask the sender to export it with matching game and Seedline versions.", "sharing-incompatible");
        File.WriteAllBytes(path, original);
        Check(storage.WriteBytes("imports", [1]), "block the private import directory with a file");
        await Reject(path, "Could not save the run. Check free space and write permissions.", "sharing-storage");
        Check(storage.Delete("imports"), "restore the import directory");
        Check(bar.Source == HistorySource.Personal, "personal history is active before the drop");
        Check(actions == ActionRects(), "clearing feedback keeps the actions in place before the drop");
        Drop(path);
        await Delay(.6);
        bool ImportsView() => shared.Visible && shared.IsTicked && !bar.GetNode<Control>("Details/SharedOnly").Visible &&
            !export.IsVisibleInTree() && !folder.IsVisibleInTree() && !export.IsEnabled && folder.Disabled &&
            import.IsEnabled && import.IsVisibleInTree();
        Check(ImportsView(), "the first import checks the library switch and hides both export targets");
        var toggle = shared.GetGlobalRect();
        Check(bounds.Encloses(toggle) && toggle.Position.Y >= actions.Import.End.Y && actions.Import == import.GetGlobalRect() &&
            status.GetGlobalRect().End.X < toggle.Position.X, "feedback and the library switch fit below the stationary import button");
        var source = HistoryLibrary.Current.Files(HistorySource.Imported).Single();
        Check(status.Text == NoticeText.Comparison("Imported") + " · " + importSummary, "the import reports its room replay coverage");
        if (withPacks)
            Check(included > 0 && FloorReplay.Resolve(HistoryLibrary.Current.LoadInspectable(source)!, 1).Save.StartTime == originalRun.History.StartTime,
                "the imported file resolves a real room checkpoint");
        Check(bar.Source == HistorySource.Imported && saves.GetAllRunHistoryNames().SequenceEqual(files) &&
            saves.Progress.GetTotalNumberOfRuns() == count, "the shared run opens without changing personal histories or statistics");
        await Screenshot("sharing-imported");
        static bool Imported(Control control) => control.FindChild("ImportedBadge", true, false) != null &&
            control.AccessibilityName.Contains(NoticeText.Comparison("Imported"), StringComparison.Ordinal);
        if (withPacks)
        {
            var run = HistoryLibrary.Current.LoadInspectable(source)!;
            var victories = ComparisonState.FloorEntries(run.Records!, ReplayPoint.Victory);
            var combatFloor = victories.FirstOrDefault(e => e.Floor > SavedRun.FloorCount(run.History) / 2 &&
                !ReplayVisit.IsFinalBoss(run.History, e.Floor) && FloorReference.Find(run.Records, e.Floor) != null).Floor;
            var floor = combatFloor == 0 ? 1 : combatFloor;
            var room = Descendants(history.GetNode<NMapPointHistory>("%MapPointHistory"))
                .OfType<NMapPointHistoryEntry>().Single(r => r.FloorNum == floor);
            Click(room.GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.55);
            var popup = ReplayChooser();
            var single = popup.GetNode<PanelContainer>("ReplaySource0");
            Check(Imported(single) && single.FindChild("AscensionBadge", true, false) != null &&
                Descendants(single).OfType<Label>().First().Text == RunFormat.FormatDate(run.History),
                "an imported room shows its date and badges without an inline origin label or separator");
            Move(new(20, 20));
            await Screenshot("sharing-room-entry");
            var entry = FloorReplay.Resolve(run, floor).Save;
            CheckReplayHp(entry);
            if (combatFloor != 0)
            {
                Click(popup.GetNode<Button>("ReplayVictory").GetGlobalRect().GetCenter());
                Move(new(20, 20));
                await Screenshot("sharing-room-victory");
                CheckReplayHp(FloorReplay.Resolve(run, floor, ReplayPoint.Victory).Save);
                Click(popup.GetNode<Button>("ReplayEntry").GetGlobalRect().GetCenter());
                await Delay(.25);
                CheckReplayHp(entry);
            }
            popup.NoButton.ForceClick();
            await Delay(.5);
        }
        async Task<(Control Screen, RunPicker Left, RunPicker Right)> Inspect()
        {
            history.GetNode<NConfirmButton>("CompareSeedlineRuns").ForceClick();
            var view = history.GetNode<Control>("SeedlineComparison");
            await WaitForComparison(view);
            return (view, (RunPicker)view.FindChild("LeftRun", true, false)!, (RunPicker)view.FindChild("RightRun", true, false)!);
        }
        var (screen, left, right) = await Inspect();
        Drop(Path.Combine(root, "missing.seedline"));
        Check(NModalContainer.Instance?.OpenModal == null, "comparison blocks drops on the underlying history");
        var alternative = runs.First(r => r != originalRun && RunComparisonData.Problems(r.Setup, originalRun.Setup).Length == 0);
        static bool Shows(RunPicker picker, SavedRun run) =>
            picker.AccessibilityName == RunFormat.AccessibleName(RunFormat.FormatDate(run.History), run);
        Check(Imported(left) && Shows(right, alternative), "an import prefers another playthrough over its personal original");
        await Screenshot("sharing-comparison");
        async Task<NVerticalPopup> SharedRoom(Control view)
        {
            Click(((Control)view.FindChild("SharedMap_0_0", true, false)!).GetGlobalRect().GetCenter(), MouseButton.Right);
            await Delay(.55);
            return ReplayChooser();
        }
        var paired = await SharedRoom(screen);
        var importedSide = paired.GetNode<Button>("ReplaySource0");
        var personalSide = paired.GetNode<Button>("ReplaySource1");
        Check(Imported(importedSide) && personalSide.FindChild("ImportedBadge", true, false) == null &&
            !personalSide.AccessibilityName.Contains(NoticeText.Comparison("Imported"), StringComparison.Ordinal) &&
            importedSide.GetChildren().OfType<Label>().Single().Text == left.Text,
            "only the imported source in a mixed replay pair has the import badge and accessible name");
        await Screenshot("sharing-room-pair");
        paired.NoButton.ForceClick();
        await Delay(.5);
        Click(((Button)screen.FindChild("SwapRuns", true, false)!).GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        Check(!Imported(left) && Imported(right), "the import badge follows a swap");
        await Screenshot("sharing-swapped");
        left.EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        left.Rows.GetChild<Button>(0).EmitSignal(Button.SignalName.Pressed);
        await WaitForComparison(screen);
        Check(Shows(left, originalRun) && Imported(right), "manual selection keeps the original and its imported copy together");
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.4);
        void ToggleSource() => Click(shared.GetNode<Label>("Caption").GetGlobalRect().GetCenter());
        ToggleSource();
        await Delay(.5);
        Check(bar.Source == HistorySource.Personal && !shared.IsTicked && export.IsEnabled && folder.IsVisibleInTree() &&
            toggle == shared.GetGlobalRect() && actions == ActionRects(), "clicking the caption restores export without moving the switch");
        Move(new(20, 20));
        await Screenshot("sharing-both");
        (screen, left, right) = await Inspect();
        Check(Shows(left, originalRun) && Shows(right, alternative), "personal history also prefers a distinct playthrough");
        screen.GetNode<NBackButton>("CloseComparison").ForceClick();
        await Delay(.4);
        Click(toggle.Position + new Vector2(16, toggle.Size.Y / 2));
        await Delay(.5);
        Check(bar.Source == HistorySource.Imported && history.GetNode<Control>("ScreenContents").Visible && ImportsView() &&
            toggle == shared.GetGlobalRect(), "clicking the checkbox opens the read-only copy");
        ToggleSource();
        await Delay(.5);
        Check(bar.Source == HistorySource.Personal, "return to personal history for another import");

        // Hold the export at the checkpoint queue until navigation has completed.
        async Task NavigateDuringExport(Action navigate, bool chooseNewFolder = false)
        {
            var resume = new TaskCompletionSource();
            FloorArchive.Enqueue(Guid.NewGuid(), _ => resume.Task.Wait(TimeSpan.FromSeconds(10)));
            try
            {
                if (chooseNewFolder) await SelectFile(folder, chooseFolder, other);
                else Click(export.GetGlobalRect().GetCenter());
                Check(!import.IsEnabled && status.Text == NoticeText.Comparison("Exporting…"), "export is pending before switching");
                navigate();
            }
            finally { resume.SetResult(); }
            await WaitForDraw("export after switching runs", () => import.IsEnabled);
        }
        Directory.CreateDirectory(other);
        var revealed = "";
        bar.Reveal = file => { revealed = file; return Error.Ok; };
        await NavigateDuringExport(ToggleSource, chooseNewFolder: true);
        Check(File.Exists(revealed) && Destination() == other && ImportsView() &&
            status.Text == NoticeText.Comparison("Previous run · {0}", success),
            "switching to imports preserves reveal, the chosen default and the previous run's count");
        File.Delete(revealed);
        ToggleSource();
        await Delay(.25);
        await NavigateDuringExport(() =>
        {
            ToggleSource();
            Check(bar.Source == HistorySource.Imported, "leave the exporting run");
            ToggleSource();
        });
        Check(bar.Source == HistorySource.Personal && File.Exists(revealed) && status.Text == success,
            "returning to the same run keeps its export result");
        File.Delete(revealed);
        Directory.Delete(other);
        await NavigateDuringExport(() => history.GetNode<NRunHistoryArrowButton>("LeftArrow").ForceClick());
        Check(PickerClosed() && export.IsEnabled &&
            status.Text == NoticeText.Comparison("Export failed. Return to the previous run to retry."),
            "a failed export reports the previous run without opening a retry picker over another personal run");
        await Screenshot("sharing-previous");
        Check(bounds.Encloses(status.GetGlobalRect()) && status.GetGlobalRect().End.X < shared.GlobalPosition.X &&
            actions == ActionRects(), "feedback fits beside the switch without shifting the actions");

        var key = $"imports/{source.Name}";
        var storedPath = Directory.GetFiles(root, source.Name, SearchOption.AllDirectories).Single();
        using (File.Open(storedPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
            await Reject(path, "Could not read the existing import. Try again later.", "sharing-duplicate-unreadable", source.Name);
        Check(original.AsSpan().SequenceEqual(storage.ReadBytes(key)), "a failed read leaves the existing import intact");
        Check(storage.WriteBytes(key, incompatible), "place a different intact file under the original name");
        await Reject(path, "The existing import differs from this file and was not replaced.", "sharing-duplicate-mismatch", source.Name);
        Check(incompatible.AsSpan().SequenceEqual(storage.ReadBytes(key)), "an unsupported version is not damage");

        var damaged = original.ToArray();
        damaged[^1] ^= 1;
        Check(storage.WriteBytes(key, damaged), "damage the stored copy without changing its length");
        using (File.Open(storedPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
            await Reject(path, "Could not save the run. Check free space and write permissions.", "sharing-restore-blocked", source.Name);
        Check(damaged.AsSpan().SequenceEqual(storage.ReadBytes(key)), "failed restoration leaves the previous bytes intact");
        Drop(path);
        await Screenshot("sharing-restored");
        Check(ImportsView() && RunBundle.Names().Single() == source.Name && original.AsSpan().SequenceEqual(storage.ReadBytes(key)) &&
            status.Text == NoticeText.Comparison("Restored import") + " · " + importSummary &&
            bounds.Encloses(status.GetGlobalRect()) && status.GetGlobalRect().End.X < shared.GlobalPosition.X,
            "reimporting restores the exact original and shows its checkpoint coverage beside the switch");
        ToggleSource();
        await Delay(.5);
        Check(bar.Source == HistorySource.Personal, "return to personal history after restoration");
        using (File.Open(storedPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
            await SelectFile(import, FileDialog.FileModeEnum.OpenFile, path);
        Check(bar.Source == HistorySource.Imported && ImportsView() && RunBundle.Names().Count() == 1,
            "Import file in personal history opens the existing copy and hides export");
        Check(status.Text == NoticeText.Comparison("Opened existing import") + " · " + importSummary && status.Modulate.A == 1,
            "a duplicate opens the existing import with fresh feedback");
        await Screenshot("sharing-duplicate");
        Move(actions.Import.GetCenter());
        await Screenshot("sharing-duplicate-tip");
        Check(Tips().Single().GetNode("textHoverTipContainer").GetChild<Control>(0).GetGlobalRect().End.X <= status.GlobalPosition.X,
            "the Import tip leaves duplicate feedback and the library switch visible");
        Move(new(20, 20));
        await Delay(4.5);
        Check(status.Text == "" && status.Modulate.A == 0 && toggle == shared.GetGlobalRect(),
            "success fades without moving the library switch");

        var otherPath = Directory.GetFiles(root, alternative.HistoryId.File.Name, SearchOption.AllDirectories).Single();
        File.Move(otherPath, otherPath + ".hidden");
        try
        {
            (screen, left, right) = await Inspect();
            Check(Imported(left) && Shows(right, originalRun), "the original is the automatic fallback when no other playthrough matches");
            screen.GetNode<NBackButton>("CloseComparison").ForceClick();
            await Delay(.4);
        }
        finally { File.Move(otherPath + ".hidden", otherPath); }

        async Task CheckImportedPair(string shot)
        {
            var (view, _, picker) = await Inspect();
            picker.EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(view);
            picker.Rows.GetChildren().OfType<Button>().Single(Imported).EmitSignal(Button.SignalName.Pressed);
            await WaitForComparison(view);
            var popup = await SharedRoom(view);
            var first = popup.GetNode<Button>("ReplaySource0");
            var second = popup.GetNode<Button>("ReplaySource1");
            Check(Imported(first) && Imported(second) && first.AccessibilityName != second.AccessibilityName,
                "two imported rooms keep both badges and distinct accessible names");
            foreach (var side in new[] { first, second })
            {
                var badge = (Control)side.FindChild("ImportedBadge", true, false)!;
                var label = side.GetChildren().OfType<Label>().Single();
                Check(badge.IsVisibleInTree() && side.GetGlobalRect().Encloses(badge.GetGlobalRect()) &&
                    !label.GetGlobalRect().Intersects(badge.GetGlobalRect()), "the import badge fits beside the replay caption");
            }
            await Screenshot(shot);
            popup.NoButton.ForceClick();
            await Delay(.5);
            view.GetNode<NBackButton>("CloseComparison").ForceClick();
            await Delay(.4);
        }

        File.WriteAllBytes(path, RunBundle.Create(RunHistoryLabels.SerializeHistory(alternative.History), null).File);
        Drop(path);
        await Delay(.6);
        await CheckImportedPair("sharing-room-imports");
        Check(storage.Delete($"imports/{RunBundle.Names().Single(n => n != source.Name)}"), "remove the second playthrough");

        async Task CheckLimitedImport(byte[] bytes, string reason, string shot, bool historyOnly)
        {
            File.WriteAllBytes(path, bytes);
            Drop(path);
            await Delay(.6);
            await Screenshot(shot);
            Check(ImportsView() && history.GetNode<Control>("ScreenContents").Visible &&
                history.GetNode<Control>("CompareSeedlineRuns").Visible == !historyOnly &&
                history.GetNode<Control>("ReplaySeedlineRun").Visible == !historyOnly &&
                status.Text == NoticeText.Comparison("Imported") + " · " + NoticeText.Comparison(reason) &&
                bounds.Encloses(status.GetGlobalRect()) && status.GetGlobalRect().End.X < shared.GlobalPosition.X,
                shot + " shows the native run, only supported actions and a reason beside the switch");
            await Delay(5.1);
            Check(status.Text == NoticeText.Comparison(reason) && status.Modulate.A == 1,
                "the compatibility warning remains visible after import confirmation fades");
            if (historyOnly) await Screenshot("sharing-history-only-warning");
            else await CheckImportedPair("sharing-room-identical-imports");
            var name = RunBundle.Names().Single(n => n != source.Name);
            Check(storage.Delete($"imports/{name}"), "remove the extra compatibility sample");
        }
        if (withPacks)
            await CheckLimitedImport(SharedRunFixture.NewerPack(original),
                "Newer checkpoint format. Room replay unavailable.", "sharing-newer-pack", false);
        var future = JsonNode.Parse(RunBundle.Split(original).History.Span)!;
        future[RunHistoryLabels.ComparisonName]!["schema_version"] = ComparisonState.SchemaVersion + 1;
        await CheckLimitedImport(RunBundle.Create(future.ToJsonString(), null).File,
            "Newer comparison format. View history only.", "sharing-newer-comparison", true);
        File.WriteAllBytes(path, original);

        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        saves.SwitchProfileId(2);
        saves.InitPrefsData();
        saves.InitProgressData();
        game.ReloadMainMenu();
        await Delay(2.2);
        var sample = RunBundle.Read(source.Name)!;
        Check(storage.Delete($"imports/{source.Name}"), "start the second profile with both libraries empty");
        // Compendium requires a completed run, even when there are no history files.
        saves.Progress.GetOrCreateCharacterStats(sample.Players[0].Character).GetStatsForMode(sample.GameMode, true).TotalWins = 1;
        game.MainMenu!.RefreshButtons();
        var compendium = game.MainMenu.GetNode<NButton>("MainMenuTextButtons/CompendiumButton");
        Check(compendium.IsVisibleInTree() && saves.GetRunHistoryCount() == 0, "Compendium is available with no personal history");
        compendium.ForceClick();
        await Delay(.8);
        var open = game.MainMenu.SubmenuStack.GetSubmenuType<NCompendiumSubmenu>().GetNode<NButton>("%RunHistoryButton");
        Check(open.IsVisibleInTree(), "Compendium offers Run History for imports");
        open.ForceClick();
        await Delay(2);
        history = game.MainMenu.SubmenuStack.GetSubmenuType<NRunHistory>();
        bar = history.GetNode<RunComparisonScreen.HistoryBar>("RunLibrary");
        import = bar.GetNode<NButton>("Actions/ImportRun");
        Check(!history.GetNode<Control>("ScreenContents").Visible && !history.GetNode<Control>("ReplaySeedlineRun").Visible &&
            import.IsVisibleInTree() && !bar.GetNode<Control>("Actions/ExportRun").Visible &&
            !bar.GetNode<Control>("Details/SharedRuns").Visible && !bar.GetNode<Control>("Details/SharedOnly").Visible,
            "empty history offers only import");
        await Screenshot("sharing-empty");
        Check(import.GetGlobalRect() == actions.Import, "Import stays put in empty history");
        await Pad(JoyButton.DpadDown);
        Check(import.HasFocus(), "switching to controller in empty history focuses Import");
        await Pad(JoyButton.A);
        await WaitForDraw("empty history picker", () => bar.GetNodeOrNull<FileDialog>("RunFile")?.Visible == true);
        await Pad(JoyButton.B);
        await WaitForDraw("empty history picker canceled", () => import.HasFocus() && import.IsEnabled);
        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        open.ForceClick();
        await WaitForDraw("entering empty history with a controller", () => import.HasFocus());
        await Screenshot("sharing-empty-controller");
        NControllerManager.Instance!.ForceMouseMode();
        await SelectFile(import, FileDialog.FileModeEnum.OpenFile, path, "sharing-opening-empty");
        Check(history.GetNode<Control>("ScreenContents").Visible && history.GetNode<Control>("ReplaySeedlineRun").Visible &&
            history.DefaultFocusedControl != import,
            "importing into empty history reveals the run and its actions");
        game.MainMenu.SubmenuStack.Pop();
        await Delay(.5);
        open.ForceClick();
        await Delay(1);
        Check(history.IsVisibleInTree() && bar.Source == HistorySource.Imported && !bar.GetNode<Control>("Details/SharedRuns").Visible &&
            bar.GetNode<Control>("Details/SharedOnly").Visible && !bar.GetNode<Control>("Actions/ExportRun").Visible && import.IsVisibleInTree(),
            "import-only history shows no source switch or export actions");
        await Screenshot("sharing-imports-only");
        await Pad(JoyButton.DpadDown);
        await Pad(JoyButton.DpadRight);
        Check(history.GetViewport().GuiGetFocusOwner() is { } focused &&
            history.GetNode<NMapPointHistory>("%MapPointHistory").IsAncestorOf(focused),
            "populated history returns directional focus to the map");
        NControllerManager.Instance!.ForceMouseMode();
        history.GetNode<NConfirmButton>("ReplaySeedlineRun").ForceClick();
        await Delay(.6);
        ReplayChooser().GetNode<Button>("Disposable").EmitSignal(Button.SignalName.Pressed);
        await Delay(.25);
        ReplayChooser().YesButton.ForceClick();
        await WaitForReplay(2, disposable: true);
        var (partner, ahead) = await OpenRouteSettings();
        if (!ahead.IsTicked) ahead.ForceToggleTick();
        await Screenshot("sharing-map", 4);
        Check(Imported(partner) && LiveMapComparison.ActivePartner?.HistoryId.File == source && saves.GetRunHistoryCount() == 0,
            "Play again pins the imported live route and keeps personal history empty");

        await game.ReturnToMainMenu();
        // Use a fresh seed so the map's first search finishes with no eligible routes.
        const string seed = "LATEIMPORT";
        var json = JsonNode.Parse(RunHistoryLabels.SerializeHistory(sample))!;
        json["seed"] = seed;
        File.WriteAllBytes(path, RunBundle.Create(json.ToJsonString(), null).File);
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(sample.Players[0].Character), UnlockState.all, 1);
        HistoryReplay.MarkSeeded(player);
        await game.StartNewSingleplayerRun(player, false, sample.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], seed, sample.GameMode, false, sample.Ascension);
        var map = NMapScreen.Instance!;
        map.Open(true);
        await Delay(1);
        Check(!map.HasNode("%MapLegend/RouteSettings/PartnerRow"), "no matching partner before the in-run import");
        map.Close(false);
        var menu = NRun.Instance!.GlobalUi.SubmenuStack;
        menu.ShowScreen(CapstoneSubmenuType.Compendium).GetNode<NButton>("%RunHistoryButton").ForceClick();
        await Delay(2);
        bar = menu.Stack.GetSubmenuType<NRunHistory>().GetNode<RunComparisonScreen.HistoryBar>("RunLibrary");
        Drop(path);
        await Delay(.6);
        Check(RunBundle.Names().Count() == 2, "a drop opens a new run from the in-run Compendium");
        await SelectFile(bar.GetNode<NButton>("Actions/ImportRun"), FileDialog.FileModeEnum.OpenFile, path);
        menu.Stack.Pop();
        menu.Stack.Pop();
        await Delay(.5);
        (partner, _) = await OpenRouteSettings();
        CompareToggle(partner).ForceToggleTick();
        partner.EmitSignal(Button.SignalName.Pressed);
        Check(Imported(partner) && partner.Rows.GetChildCount() == 1 && LiveMapComparison.ActivePartner?.History.Seed == seed,
            "a late import enables Compare without a reload and reimporting does not duplicate it");
    }
}
