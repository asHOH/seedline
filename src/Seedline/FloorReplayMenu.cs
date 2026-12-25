using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private readonly Godot.Timer roomClick = new() { Name = "RoomClick", OneShot = true, WaitTime = .32 };
    private Control? pendingNode;
    private Action? pendingEntry;

    internal sealed record ReplaySource(string Caption, int? Ascension = null, string? Duration = null);

    private sealed record ReplayVisit(int Floor, MapPointHistoryEntry Point, ReplaySource Side, Color Accent,
        bool Entry, bool Victory, string? Problem, Func<ReplayProfiles.Choice?, ReplayPoint, Task> Start)
    {
        internal string Title => Comparison("Replay from floor {0}", Floor);
        internal bool CanChoose => Problem == null && Entry && Victory;
        internal ReplayPoint Default => !Entry && Victory ? ReplayPoint.Victory : ReplayPoint.Entry;
    }

    private static ReplayVisit HistoryVisit(SavedRun run, int floor, ReplaySource? side = null, Color? accent = null)
    {
        var point = run.History.MapPointHistory.SelectMany(a => a).ElementAt(floor - 1);
        var entry = FloorReference.Find(run.Records, floor) != null;
        var victory = FloorReference.Find(run.Records, floor, ReplayPoint.Victory) != null &&
            !IsFinalBoss(run.History, floor);
        var problem = !entry && !victory
            ? Comparison("No checkpoint was recorded for this visit.")
            : !HistoryReplay.CanReplay(run.History) ? Comparison("This run is incompatible with the current game.") : null;
        side ??= new(FormatDate(run.History), run.History.Ascension);
        return new(floor, point, side, accent ?? Neutral, entry, victory, problem,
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

    internal static ReplaySource[] ReplaySourceLabels(SavedRun left, SavedRun right)
    {
        var a = left.History;
        var b = right.History;
        var showYear = ShowYear(left, right);
        var first = FormatDate(a, showYear);
        var second = FormatDate(b, showYear);
        ReplaySource[] With(string x, string y) => [new($"{first}\n{x}"), new($"{second}\n{y}")];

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
        if (left.HistoryId.Profile != right.HistoryId.Profile)
        {
            static string Profile(SavedRun run) => RunPickerRows.ProfileName(
                run.HistoryId.Profile == 0 ? SaveManager.Instance.CurrentProfileId : run.HistoryId.Profile);
            return With(Profile(left), Profile(right));
        }
        if (LocalStart(a).Second != LocalStart(b).Second)
            return [new($"{first}:{LocalStart(a):ss}"), new($"{second}:{LocalStart(b):ss}")];
        return [new(first), new(second)];
    }

    private static string RoomTypeLabel(string type) =>
        ComparisonLabel(type, type == nameof(RoomType.RestSite) ? "Rest Site" : type);

    private static string VisitName(MapPointHistoryEntry point) =>
        point.Rooms.FirstOrDefault() is { } room ? RoomName(room) : RoomTypeLabel(point.MapPointType.ToString());

    private static string RoomName(MapPointRoomHistoryEntry room) => room.RoomType switch
    {
        RoomType.Event when room.ModelId != null => SaveUtil.EventOrDeprecated(room.ModelId).Title.GetFormattedText(),
        _ when room.RoomType.IsCombatRoom() && room.ModelId != null => SaveUtil.EncounterOrDeprecated(room.ModelId).Title.GetFormattedText(),
        _ => RoomTypeLabel(room.RoomType.ToString())
    };

    private static bool ReplayInput(InputEvent input) =>
        input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } or
            InputEventKey { Keycode: Key.R, Pressed: true, Echo: false } || input.IsActionPressed(MegaInput.confirm);

    // Only the native route uses act entries. Comparison has separate hit areas for shared visits.
    [OptionalPatch("RunHistoryComparison")]
    [HarmonyPatch(typeof(NActHistoryEntry), nameof(NActHistoryEntry._Ready))]
    private static class HistoryRooms
    {
        private static void Postfix(NActHistoryEntry __instance, RunHistory ____runHistory)
        {
            if (RunManager.Instance.IsInProgress || !SavedRun.CanInspect(____runHistory)) return;
            Node? owner = __instance;
            while (owner != null && owner is not NRunHistory) owner = owner.GetParent();
            if (owner is not NRunHistory history) return;
            foreach (var room in __instance.Entries)
            {
                room.GuiInput += input =>
                {
                    if (!ReplayInput(input) && !input.IsActionPressed(MegaInput.select) &&
                        input is not InputEventKey { Keycode: Key.Enter, Pressed: true }) return;
                    if (!catalogs.TryGetValue(history, out var catalog) || catalog.Selected is not { } run ||
                        run.History != ____runHistory || history.HasNode("SeedlineComparison")) return;
                    room.AcceptEvent();
                    ChooseFloor(room, [HistoryVisit(run, room.FloorNum)]);
                };
            }
        }
    }

    private static void ChooseFloor(Control owner, ReplayVisit[] visits, bool live = false, Action? cancel = null)
    {
        if (HistoryReplay.Launching || NModalContainer.Instance?.OpenModal != null) return;
        NHoverTipSet.Clear();
        if (visits.Length == 1 && visits[0].Problem is { } reason)
        {
            ReplayNotice(visits[0].Title, reason);
            return;
        }
        var profiles = new ReplayProfiles();
        ShowProfiles(profiles, false, (choice, visit, start) => TaskHelper.RunSafely(Start(visit!, choice, start)),
            visits, live, cancel);
        async Task Start(ReplayVisit visit, ReplayProfiles.Choice? choice, ReplayPoint start)
        {
            if (!GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree()) return;
            try { await visit.Start(choice, start); }
            catch (Exception error)
            {
                MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: floor replay failed: {error}");
                ReplayNotice(visit.Title, error is InvalidDataException
                    ? Comparison("The checkpoint is missing or incompatible on this device.")
                    : Comparison("Could not start the replay. Check the selected profile and Continue."));
            }
        }
    }

    private static void ReplayNotice(string title, string reason)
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
