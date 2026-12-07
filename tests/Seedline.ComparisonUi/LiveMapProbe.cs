using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;

public static partial class Probe
{
    private static (MenuButton Picker, CheckButton Ahead) OpenRouteSettings(RunState run)
    {
        var pause = (NPauseMenu)NRun.Instance!.GlobalUi.SubmenuStack.ShowScreen(CapstoneSubmenuType.PauseMenu);
        pause.Initialize(run);
        return (pause.GetNode<MenuButton>("RouteSettings/PartnerPicker"), pause.GetNode<CheckButton>("RouteSettings/ShowAhead"));
    }

    private static void ResumeMap(NMapScreen map)
    {
        NCapstoneContainer.Instance!.Close();
        map.Open(true);
    }

    private static async Task CheckLiveMap(Dictionary<string, string> originals, bool manual)
    {
        // Render a real running map. Seed its visited prefix from the connected floor-7 branch.
        var sample = SaveManager.Instance.LoadRunHistory("1796588684.run").SaveData!;
        var path = new RunComparisonScreen.SavedRun(sample);
        var player = Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(sample.Players[0].Character), UnlockState.all, 1);
        var run = await NGame.Instance!.StartNewSingleplayerRun(player, false, sample.Acts.Select(SaveUtil.ActOrDeprecated).ToList(),
            [], sample.Seed, sample.GameMode, false, sample.Ascension);
        for (var i = run.MapPointHistory.FirstOrDefault()?.Count ?? 0; i < 9; i++)
        {
            var (x, y) = RunComparisonData.Coordinate(path.Json, 0, i)!.Value;
            run.AddVisitedMapCoord(new(x, y));
            var entry = sample.MapPointHistory[0][i];
            run.ActFloor = y + 1;
            run.AppendToMapPointHistory(entry.MapPointType, entry.Rooms[0].RoomType, entry.Rooms[0].ModelId);
            ((List<MapPointHistoryEntry>)run.MapPointHistory[0])[i] = entry;
        }
        var map = NMapScreen.Instance!;
        map.SetMap(run.Map, run.Rng.Seed, true);
        var (picker, ahead) = OpenRouteSettings(run);
        await Delay(.4);
        Check(Descendants(picker.GetParent()).OfType<Label>().Any(label => label.Text == "Partner"), "pause menu labels the picker Partner");
        Check(picker.Text == "Off" && !ahead.Visible, "partner off by default");
        picker.ShowPopup();
        var menu = picker.GetPopup();
        Check(manual ? menu.ItemCount >= 3 : menu.ItemCount == 3, "eligible fixture pair and Off");
        menu.Hide();
        var boots = SaveManager.Instance.LoadRunHistory("1796580527.run").SaveData!;
        var stamp = DateTimeOffset.FromUnixTimeSeconds(boots.StartTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var item = Enumerable.Range(1, menu.ItemCount - 1).First(i => menu.GetItemText(i).StartsWith(stamp, StringComparison.Ordinal));
        menu.EmitSignal(PopupMenu.SignalName.IdPressed, (long)menu.GetItemId(item));
        if (!manual) await Screenshot("live-pause-settings");
        var hiddenAhead = !ahead.ButtonPressed;
        ResumeMap(map);
        await Delay(.6);
        map.Set("_targetDragPos", new Vector2(0, map.Call("GetRowScrollPos", 6).AsSingle() - 80));
        if (!manual) AttachCaptureViewport(map);
        await Delay(.4);
        MapRouteInk Ink() => Descendants(map).OfType<MapRouteInk>().Single(n => !n.IsQueuedForDeletion());
        var ink = Ink();
        Check(map.FindChild("PartnerPicker", true, false) == null && map.FindChild("ShowAhead", true, false) == null, "map has no comparison settings overlay");
        Check(hiddenAhead && ink.Marks.Count == 8 && ink.Marks.All(m => m.Index < 8), "no route or edge to current or future rows");
        Check(ink.Marks.Single(m => m.Index == 6).Jump, "recorded Boots jump is dashed");
        var from = ink.Center(ink.Marks[5].Art);
        var to = ink.Center(ink.Marks[6].Art);
        using (var curve = MapRouteInk.JumpCurve(from, to))
        {
            var length = curve.GetBakedLength();
            var depart = (curve.SampleBaked(12) - from).Normalized();
            var arrive = (to - curve.SampleBaked(length - 12)).Normalized();
            Check(depart.X > .95f && arrive.Y < -.95f, "Boots jump leaves toward the elite horizontally and arrives vertically");
        }
        if (manual)
        {
            File.WriteAllText(Path.Combine(root, "inspection.ready"), "Live map at the floor-7 split.");
            return;
        }
        await Screenshot("live-route-split");
        var tips = NGame.Instance.HoverTipsContainer!;
        async Task Inspect(int x, int row, int panels)
        {
            Move(new(25, 75)); await Delay(.3);
            var node = Descendants(map).OfType<NMapPoint>().Single(n => n.Point.coord == new MapCoord(x, row));
            var center = node.GetGlobalRect().GetCenter();
            Move(center); await Delay(.6);
            var box = tips.GetNodeOrNull<RoomDetailsBox>("LiveMapRoomDetails");
            Check((box?.GetChildCount() ?? 0) == panels, $"map hover ({x},{row}) shows {panels} comparison panels at {center}; pointer {PointerViewport.GuiGetHoveredControl()?.Name}");
            if (panels == 0) Check(Descendants(tips).Any(n => n is MegaCrit.Sts2.Core.Nodes.HoverTips.NMapPointHistoryHoverTip), "current-only node keeps native history tip");
            else
            {
                if (panels == 2) Check(Descendants(box!).OfType<Label>().Any(l => l.Text == "Current"), "current side uses the short heading");
                await Screenshot(panels == 1 ? "live-partner-only" : "live-shared");
            }
        }
        await Inspect(3, 6, 1);
        await Inspect(1, 6, 0);
        await Inspect(2, 7, 2);
        Move(new(25, 75)); await Delay(.2);
        (picker, ahead) = OpenRouteSettings(run);
        Check(picker.Text.StartsWith(stamp, StringComparison.Ordinal), "pause menu retains the chosen partner");
        ahead.ButtonPressed = true; ResumeMap(map); await Delay(.2);
        Check(Ink().Marks.Any(m => m.Index > 8), "look-ahead reveals remaining recorded route");
        map.Close(false); map.Open(true); await Delay(.4);
        Check(Ink().Marks.Count > 8, "same selection and look-ahead after reopening");
        (picker, ahead) = OpenRouteSettings(run);
        Check(ahead.ButtonPressed, "look-ahead retained in pause menu");
        picker.ShowPopup(); menu = picker.GetPopup(); menu.Hide();
        menu.EmitSignal(PopupMenu.SignalName.IdPressed, 0L); await Delay(.2);
        Check(!ahead.Visible, "Off hides look-ahead in pause menu");
        ResumeMap(map); await Delay(.2);
        Check(!Descendants(map).OfType<MapRouteInk>().Any(), "Off removes overlay");
        Check(originals.All(p => File.ReadAllText(p.Key) == p.Value), "inspection leaves histories unchanged");
        Write("passed");
        Tree.Quit();
    }
}
