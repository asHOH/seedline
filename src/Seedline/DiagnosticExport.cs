using System.IO.Compression;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline;

[HarmonyPatch(typeof(GetLogsConsoleCmd), "ArchiveLogFile")]
internal static class DecisionLogExport
{
    private static bool Prefix(string file, ZipArchive archive, string entryName)
    {
        const string name = "logs/seedline/decisions.jsonl";
        if (entryName.Replace('\\', '/') != name) return true;
        var unreadable = new List<string>();
        using var writer = new StreamWriter(archive.CreateEntry(name, CompressionLevel.Fastest).Open());
        // Legacy decisions.previous.jsonl is still exported independently until its first rotation.
        foreach (var block in DecisionSegments.Blocks(Path.GetDirectoryName(file)!, unreadable, includePrevious: false))
        {
            writer.Write(LogSanitizer.Sanitize(block));
            if (!block.EndsWith('\n')) writer.Write('\n');
        }
        foreach (var skipped in unreadable)
            Log.Warn($"Seedline: could not export decision segment {skipped}.");
        return false;
    }
}

internal static class DiagnosticExport
{
    private static bool exporting;

    internal static async Task Export(NSettingsScreen screen, NButton button)
    {
        if (exporting)
            return;
        exporting = true;
        button.Disable();
        var capture = RunManager.Instance.IsInProgress;
        string message;
        try
        {
            var path = GetLogsConsoleCmd.GetBugReportPath("-Seedline-" + Guid.NewGuid().ToString("N"));
            if (capture)
            {
                // Match vanilla feedback capture: show the game, not the settings overlay.
                screen.Visible = false;
                NGame.Instance!.MainMenu?.DisableBackstopInstantly();
                NCapstoneContainer.Instance?.DisableBackstopInstantly();
                NRun.Instance?.GlobalUi.RelicInventory.ShowImmediately();
                NRun.Instance?.GlobalUi.MultiplayerPlayerContainer.ShowImmediately();
                await screen.AwaitProcessFrame();
                await screen.AwaitProcessFrame();
                await screen.AwaitProcessFrame();
                await GetLogsConsoleCmd.GrabLogs(path);
            }
            else
            {
                using (var stream = new FileStream(path, FileMode.CreateNew))
                    GetLogsConsoleCmd.ZipFiles(stream, []);
                // The game collector always creates this entry, even without image data.
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                    zip.GetEntry("screenshot.png")!.Delete();
                Reveal(path);
            }
            message = NoticeText.Get("DiagnosticsSaved", path.Replace('\\', '/'));
        }
        catch (Exception error)
        {
            Log.Error($"Seedline: diagnostic export failed.\n{error}");
            message = NoticeText.Get("DiagnosticsFailed", error.Message);
        }
        finally
        {
            if (capture)
            {
                if (GodotObject.IsInstanceValid(screen))
                    screen.Visible = true;
                NRun.Instance?.GlobalUi.RelicInventory.HideImmediately();
                NRun.Instance?.GlobalUi.MultiplayerPlayerContainer.HideImmediately();
                NGame.Instance!.MainMenu?.EnableBackstopInstantly();
                NCapstoneContainer.Instance?.EnableBackstopInstantly();
            }
            exporting = false;
            if (GodotObject.IsInstanceValid(button))
                button.Enable();
        }
        ShowResult(message);
    }

    internal static async Task ExportComparison(Button button, RunComparisonScreen.SavedRun left, RunComparisonScreen.SavedRun right,
        int? selectedLeft, int? selectedRight, int? pinnedLeft, int? pinnedRight)
    {
        if (exporting) return;
        exporting = true;
        button.Disabled = true;
        string message;
        try
        {
            var path = GetLogsConsoleCmd.GetBugReportPath("-Seedline-Comparison-" + Guid.NewGuid().ToString("N"));
            var directory = Path.Combine(OS.GetUserDataDir(), "logs", "seedline");
            var a = Capture(left, selectedLeft, pinnedLeft);
            var b = Capture(right, selectedRight, pinnedRight);
            using var image = button.GetViewport().GetTexture().GetImage();
            var screenshot = image.SavePngToBuffer();
            if (screenshot.Length == 0) throw new IOException("Empty comparison screenshot.");
            await Task.Run(() =>
            {
                var temporary = path + ".partial";
                var output = new FileStream(temporary, FileMode.CreateNew);
                try
                {
                    using (output) ComparisonReport.Write(output, a, b, screenshot, directory, LogSanitizer.Sanitize);
                    File.Move(temporary, path);
                }
                finally { File.Delete(temporary); }
            });
            Reveal(path);
            message = NoticeText.Get("DiagnosticsSaved", path.Replace('\\', '/'));
        }
        catch (Exception error)
        {
            Log.Error($"Seedline: comparison export failed.\n{error}");
            message = NoticeText.Get("DiagnosticsFailed", error.Message);
        }
        finally
        {
            exporting = false;
            if (GodotObject.IsInstanceValid(button)) button.Disabled = false;
        }
        ShowResult(message);
    }

    private static ComparisonReport.Side Capture(RunComparisonScreen.SavedRun run, int? selected, int? pinned)
    {
        var history = Encoding.UTF8.GetBytes(RunHistoryLabels.SerializeHistory(run.History));
        return new(Guid.TryParse((string?)run.Records?["run_id"], out var id) ? id : null,
            run.History.StartTime, selected, pinned, LogSanitizer.AnonymizeSteamIds(history));
    }

    private static void Reveal(string path)
    {
        var error = OS.ShellShowInFileManager(ProjectSettings.GlobalizePath(path));
        if (error != Error.Ok)
            Log.Error($"Error {error}: Cannot open OS file manager. Files zipped to '{path}'");
    }

    private static void ShowResult(string message)
    {
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var result = popup.GetNode<NVerticalPopup>("VerticalPopup");
        result.SetText(NoticeText.Get("DiagnosticsTitle"), message.EscapeBbcodeTags());
        result.InitYesButton(new LocString("main_menu_ui", "GENERIC_POPUP.ok"), _ => { });
        result.HideNoButton();
        result.YesButton.FocusMode = Control.FocusModeEnum.All;
        result.YesButton.GrabFocus();
    }
}
