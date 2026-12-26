using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;

namespace Seedline;

// The live map already uses right-click for drawing. Replay doesn't require a comparison partner.
[OptionalPatch("RunHistoryComparison")]
[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
internal static class LiveFloorReplay
{
    private static void Postfix(NMapScreen __instance, RunState ____runState)
    {
        var run = ____runState;
        if (!RunManager.Instance.ShouldSave || run.Players.Count != 1 || RunCheckpoints.Find(run) == null) return;
        var controls = LiveMapControls.Below(__instance.GetNode<Control>("%MapLegend"));
        if (controls.HasNode("ReplayRooms")) return;
        var button = Button(Comparison("Replay from room…"), "ReplayRooms", framed: true);
        controls.AddChild(button);
        controls.MoveChild(button, 0);
        controls.LinkFocus();
        button.Pressed += () => TaskHelper.RunSafely(ShowRooms(__instance, run));
    }

    private static async Task ShowRooms(NMapScreen map, RunState run)
    {
        if (SaveManager.Instance.CurrentRunSaveTask is { } write)
        {
            try { await write; }
            catch (Exception) { /* Vanilla logs write failures. Check the actual checkpoint below. */ }
        }
        await FloorArchive.Pending;
        if (!GodotObject.IsInstanceValid(map) || !map.IsOpen || map.IsTraveling ||
            NModalContainer.Instance?.OpenModal != null || HistoryReplay.Launching) return;
        NHoverTipSet.Clear();
        var title = Comparison("Replay from room…");
        if (RunCheckpoints.CurrentCheckpoint(run) == null)
        {
            FloorReplayMenu.Notice(title, Comparison("The current room has no matching Continue."));
            return;
        }

        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        panel.SetText(title, "");
        panel.YesButton.Hide();
        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        panel.NoButton.SetText(Comparison("Cancel"));
        var list = new ScrollContainer
        {
            Position = new(68, 130),
            Size = new(panel.Size.X - 136, panel.Size.Y - 298),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        panel.AddChild(list);
        var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddChild(rows);
        var records = RunCheckpoints.Require(run).Comparison.Records;
        var entries = ComparisonState.FloorEntries(records).Select(e => e.Floor).ToHashSet();
        var victories = ComparisonState.FloorEntries(records, ReplayPoint.Victory).Select(e => e.Floor).ToHashSet();
        if (RunManager.Instance.WinTime > 0) victories.Remove(run.TotalFloor);
        var choices = new List<Control>();
        int floor = 0;
        for (int act = 0; act < run.MapPointHistory.Count; act++)
        {
            rows.AddChild(Text(Comparison("Act {0} · {1}", act + 1, run.Acts[act].Title.GetFormattedText()), 23, Gold));
            foreach (var point in run.MapPointHistory[act])
            {
                var number = ++floor;
                var available = entries.Contains(number) || victories.Contains(number);
                var row = RoomButton(number, point, available);
                rows.AddChild(row);
                if (!available)
                {
                    row.Disabled = true;
                    row.FocusMode = Control.FocusModeEnum.None;
                    continue;
                }
                choices.Add(row);
                row.Pressed += () =>
                {
                    NModalContainer.Instance!.ClearIfOpen(panel);
                    if (!FloorReplay.CanLeave(run))
                    {
                        FloorReplayMenu.Notice(title, Comparison("The current room has no matching Continue."));
                        return;
                    }
                    var visit = new ReplayVisit(number, point, new(Comparison("Current"), run.AscensionLevel), Neutral,
                        entries.Contains(number), victories.Contains(number), null,
                        (choice, start) => HistoryReplay.StartFloor(run, number, choice, start));
                    FloorReplayMenu.Choose(map, [visit], live: true, cancel: () => TaskHelper.RunSafely(ShowRooms(map, run)));
                };
            }
        }
        panel.YesButton.SetEnabled(false);
        PopupNavigation.Link(panel, [.. choices]);
        PopupNavigation.Bind(popup, panel, () => choices.LastOrDefault() ?? panel.NoButton);
        if (choices.Count > 0) list.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, choices[^1]);
    }

    private static Button RoomButton(int number, MapPointHistoryEntry point, bool available)
    {
        var name = RoomSource.VisitName(point);
        var button = Button("", $"Floor{number}", framed: true);
        button.CustomMinimumSize = new(0, 50);
        button.AccessibilityName = $"{number} " + (available ? name : Comparison("{0} (not recorded)", name));

        var content = Row(8);
        button.AddChild(content);
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var style = button.GetThemeStylebox("normal");
        content.OffsetLeft = style.ContentMarginLeft;
        content.OffsetRight = -style.ContentMarginRight;
        var floor = RunSummary.Metric("top_bar_floor", number.ToString(), "Floor", ButtonText);
        floor.CustomMinimumSize = new(64, 0);
        floor.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        content.AddChild(floor);
        content.AddChild(RoomSource.From(point, 0)?.Icon("RoomIcon") ?? new Control { CustomMinimumSize = new(RoomSource.Size, 0) });
        var title = Text(name, 22, ButtonText);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        content.AddChild(title);
        if (!available)
        {
            content.AddChild(Text(Comparison("{0} (not recorded)", "").Trim(), 22, ButtonText));
            content.Modulate = Unavailable;
        }
        IgnoreMouse(content);
        return button;
    }
}
