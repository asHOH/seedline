using Godot;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunFormat;

namespace Seedline;

internal sealed record ReplaySource(string Caption, int? Ascension = null, string? Duration = null, bool Imported = false)
{
    internal static ReplaySource[] Labels(SavedRun left, SavedRun right)
    {
        var labels = Distinguish(left, right);
        if (left.HistoryId.Source == HistorySource.Imported) labels[0] = labels[0] with { Imported = true };
        if (right.HistoryId.Source == HistorySource.Imported) labels[1] = labels[1] with { Imported = true };
        return labels;
    }

    private static ReplaySource[] Distinguish(SavedRun left, SavedRun right)
    {
        var a = left.History;
        var b = right.History;
        var showYear = ShowYear(left, right);
        var first = FormatDate(a, showYear);
        var second = FormatDate(b, showYear);
        ReplaySource[] With(string x, string y) => [new($"{first}\n{x}"), new($"{second}\n{y}")];
        static string Source(SavedRun run) => SourceLabel(run) ?? ProfileName(SaveManager.Instance.CurrentProfileId);

        static ReplaySource Origin(SavedRun run, string date) => run.HistoryId.Source == HistorySource.Imported
            ? new(date) : new($"{date}\n{Source(run)}");
        if (left.HistoryId.Source != right.HistoryId.Source) return [Origin(left, first), Origin(right, second)];
        if (a.Ascension != b.Ascension) return [new(first, a.Ascension), new(second, b.Ascension)];
        if (Result(a) != Result(b)) return With(Result(a), Result(b));
        if (a.GameMode != b.GameMode) return With(Comparison(a.GameMode.ToString()), Comparison(b.GameMode.ToString()));
        if (!a.Win && SavedRun.FloorCount(a) != SavedRun.FloorCount(b))
        {
            var floor = Comparison("Final floor");
            return With($"{floor} {SavedRun.FloorCount(a)}", $"{floor} {SavedRun.FloorCount(b)}");
        }
        var leftTime = RunDuration(left);
        var rightTime = RunDuration(right);
        if (leftTime != rightTime) return [new(first, Duration: leftTime), new(second, Duration: rightTime)];

        if (first != second) return [new(first), new(second)];
        if (left.HistoryId.Profile != right.HistoryId.Profile) return With(Source(left), Source(right));
        if (LocalStart(a).Second != LocalStart(b).Second)
            return [new($"{first}:{LocalStart(a):ss}"), new($"{second}:{LocalStart(b):ss}")];
        return [new(first), new(second)];
    }
}

internal sealed record ReplayVisit(int Floor, MapPointHistoryEntry Point, ReplaySource Side, Color Accent,
    bool Entry, bool Victory, string? Problem, Func<ReplayPoint, SerializableRun> Resolve,
    Func<ReplayProfiles.Choice?, ReplayPoint, Task> Start)
{
    // Room totals can include rewards taken after victory. Preview the checkpoint itself,
    // caching only the numbers for this dialog. Launch always checks the archive again.
    private readonly Dictionary<ReplayPoint, (int Current, int Max)?> health = [];

    internal (int Current, int Max)? Hp(ReplayPoint start)
    {
        if (health.TryGetValue(start, out var hp)) return hp;
        try
        {
            var player = Resolve(start).Players[0];
            hp = (player.CurrentHp, player.MaxHp);
        }
        catch (Exception error)
        {
            // A synced history can outlive the local archive. Keep the existing launch error.
            MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: could not preview floor {Floor} HP: {error.Message}");
        }
        return health[start] = hp;
    }

    internal string Title => Comparison("Replay from floor {0}", Floor);
    internal bool CanChoose => Problem == null && Entry && Victory;
    internal ReplayPoint Default => !Entry && Victory ? ReplayPoint.Victory : ReplayPoint.Entry;

    internal static ReplayVisit FromHistory(SavedRun run, int floor, ReplaySource? side = null, Color? accent = null)
    {
        var point = run.History.MapPointHistory.SelectMany(a => a).ElementAt(floor - 1);
        var entry = FloorReference.Find(run.Records, floor) != null;
        var victory = FloorReference.Find(run.Records, floor, ReplayPoint.Victory) != null &&
            !IsFinalBoss(run.History, floor);
        var problem = RunBundle.Limit(run.History) != null
            ? Comparison("Newer checkpoint format. Room replay unavailable.")
            : !entry && !victory
            ? Comparison("No checkpoint was recorded for this visit.")
            : !HistoryReplay.CanReplay(run.History) ? Comparison("This run is incompatible with the current game.") : null;
        side ??= new(FormatDate(run.History), run.History.Ascension, Imported: run.HistoryId.Source == HistorySource.Imported);
        return new(floor, point, side, accent ?? Neutral, entry, victory, problem,
            start => FloorReplay.Resolve(run, floor, start).Save,
            (choice, start) => HistoryReplay.StartFloor(run, floor, choice, start));
    }

    // Older archives can include a victory after the run ended. History lacks the save's WinTime.
    internal static bool IsFinalBoss(RunHistory history, int floor)
    {
        if (history.MapPointHistory.Count != history.Acts.Count || floor != SavedRun.FloorCount(history)) return false;
        var act = history.MapPointHistory[^1];
        return act[^1].MapPointType == MapPointType.Boss &&
            (history.Ascension < (int)AscensionLevel.DoubleBoss || act is [.., { MapPointType: MapPointType.Boss }, _]);
    }
}

internal static class FloorReplayMenu
{
    internal static void Choose(Control owner, ReplayVisit[] visits, bool live = false, Action? cancel = null)
    {
        if (HistoryReplay.Launching || NModalContainer.Instance?.OpenModal != null) return;
        NHoverTipSet.Clear();
        if (visits.Length == 1 && visits[0].Problem is { } reason)
        {
            Notice(visits[0].Title, reason);
            return;
        }
        ReplayProfilePicker.ChooseForFloor(visits, live, cancel, Start);

        async Task Start(ReplayVisit visit, ReplayProfiles.Choice? choice, ReplayPoint start)
        {
            if (!GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree()) return;
            try { await visit.Start(choice, start); }
            catch (Exception error)
            {
                MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: floor replay failed: {error}");
                Notice(visit.Title, error is InvalidDataException
                    ? Comparison("The checkpoint is missing or incompatible on this device.")
                    : Comparison("Could not start the replay. Check the selected profile and Continue."));
            }
        }
    }

    internal static void Notice(string title, string reason)
    {
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        panel.SetText(title, reason);
        panel.YesButton.Hide();
        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        panel.NoButton.SetText(Comparison("Close"));
        PopupNavigation.Bind(popup, panel, () => panel.NoButton);
    }
}
