using Godot;
using Seedline;

public static partial class Probe
{
    private static string TimeText(Node value) => string.Concat(value.GetChildren().OfType<Label>().Select(l => l.Text));

    private static async Task CheckPartialTimeTrend(Control screen)
    {
        Move(((Control)screen.FindChild("TimeTrend", true, false)!).GetGlobalRect().GetCenter());
        await Screenshot("time-trend-partial");
        var unknown = (Panel)screen.FindChild("TimeTile1_0_0", true, false)!;
        var zero = (Panel)screen.FindChild("TimeTile0_0_9", true, false)!;
        Check(TimeText(unknown.GetChild(0)) == "–" && unknown.Material == null &&
            ((StyleBoxFlat)unknown.GetThemeStylebox("panel")).BgColor == ComparisonUi.Background,
            "unknown floor times have no heat");
        Check(TimeText(zero.GetChild(0)) == "0:00" && zero.Material == null &&
            ((StyleBoxFlat)zero.GetThemeStylebox("panel")).BgColor == ComparisonUi.Background &&
            zero.GetChild(0).GetChild<Label>(0).GetThemeColor("font_color") != ComparisonUi.Muted,
            "a recorded zero retains colored digits without heat");
        Move(new(20, 20));
    }

    private static void CheckDoubleBossTimes()
    {
        var run = LocalHistories().Single(r => r.History.StartTime == 1797661074);
        var records = run.Records!.DeepClone().AsObject();
        // The recording ends at victory. Give the copy a later end so the two cutoffs differ.
        records["elapsed_ms"] = 160_000L;
        double?[] Times() => TimeChartData.Create(RoomRun.FromHistory(run.History, records), null)!.Left;
        var times = Times();
        Check(times[^2] == 13.596 && times[^1] == 9.624,
            "the first boss includes rewards and only the final boss stops at victory");
        var floors = records["floor_times_ms"]!.AsArray();
        floors[^1] = floors[^1]![0]!.GetValue<long>();
        Check(Times()[^1] == 13.119, "the last boss uses run end when the victory time is missing");
    }

    private static async Task CheckTimeTrend(Control screen, RunPicker partner, bool compassPair)
    {
        Control At(string name) => (Control)screen.FindChild(name, true, false)!;
        bool Shown(string name) => screen.FindChild(name, true, false) is Control c && c.IsVisibleInTree();
        void Hover(string name) => Move(At(name).GetGlobalRect().GetCenter());
        void CheckTimer()
        {
            CheckHeartPlacement(screen);
            var timer = At("TimeTrend").GetGlobalRect();
            var heart = At("HpTrend").GetGlobalRect();
            Check(At("TimeTrend").Size == new Vector2(44, 44) && At("HpTrend").Size == At("TimeTrend").Size,
                "the timer and heart share a 44 by 44 hover area");
            Check(At("TimeTrend").AccessibilityName == NoticeText.Comparison("Time per floor") &&
                timer.Position.X >= At("RouteAct0").GetGlobalRect().End.X + 11 &&
                timer.End.X == heart.Position.X && timer.GetCenter().Y == heart.GetCenter().Y,
                "the timer touches the heart's hover area and stays clear of the route");
        }
        CheckTimer();
        var scroll = (ScrollContainer)At("ComparisonScroll");
        var inventory = scroll.GetGlobalRect();
        Check(!scroll.GetHScrollBar().Visible, "both inventories fit the standard width");
        await Screenshot("time-trend-rest");
        Check(At("TimeTrend").SelfModulate == Colors.White && At("HpTrend").SelfModulate == Colors.White,
            "both trend icons use their original colors at rest");
        Move(At("TimeTrend").GlobalPosition + Vector2.One);
        await Screenshot("time-trend");
        var highlight = At("TimeTrend").SelfModulate;
        Check(highlight.R > 1 && highlight.G > 1 && highlight.B > 1 && At("HpTrend").SelfModulate == Colors.White,
            "only the timer brightens on hover");
        // The first floor rounds to 2s on both Compass runs. Floor seven has distinct labels.
        var slot = compassPair ? 6 : 0;
        string Sample(int side) => TimeText(At($"TimeValue{side}_0_{slot}"));
        static Color Pixel(Image image, Vector2 point) =>
            image.GetPixelv((Vector2I)(point * (image.GetSize() / PointerViewport.GetVisibleRect().Size)));
        var first = Sample(0);
        var second = Sample(1);
        void CheckColumn(int act, int column)
        {
            var upper = At($"TimeTile0_{act}_{column}").GetGlobalRect();
            var lower = At($"TimeTile1_{act}_{column}").GetGlobalRect();
            var row = At($"RouteAct{act}").GetGlobalRect();
            Check(row.Encloses(upper) && row.Encloses(lower) && upper.GetCenter().X == lower.GetCenter().X &&
                upper.End.Y < row.GetCenter().Y && lower.Position.Y > row.GetCenter().Y &&
                At($"TimeValue0_{act}_{column}").GetGlobalRect().GetCenter().IsEqualApprox(upper.GetCenter()) &&
                At($"TimeValue1_{act}_{column}").GetGlobalRect().GetCenter().IsEqualApprox(lower.GetCenter()),
                $"both times stay centered on aligned tiles in column {act}_{column}");
        }
        CheckColumn(0, 0);
        Check(!Shown("Map0_0_0") && inventory == At("ComparisonScroll").GetGlobalRect(),
            "the chart replaces the route and leaves inventory in place");
        void CheckSplit()
        {
            CheckColumn(1, 2);
            var top = At("TimeRoom0_1_2").GetGlobalRect();
            var bottom = At("TimeRoom1_1_2").GetGlobalRect();
            Check(top.Position.X == bottom.Position.X && top.End.Y <= bottom.Position.Y &&
                At("TimeTile0_1_2").GetGlobalRect().End.Y <= top.Position.Y &&
                bottom.End.Y <= At("TimeTile1_1_2").GlobalPosition.Y &&
                top.GetCenter().X == At("TimeTile0_1_2").GetGlobalRect().GetCenter().X,
                "split icons stack directly between their heat tiles");
        }
        if (compassPair)
        {
            CheckDoubleBossTimes();
            var tiles = At("TimeTile0_0_0").GetGlobalRect().Merge(At("TimeTile1_0_0").GetGlobalRect());
            Check(At("TimeRoom0_0_0").GetGlobalRect().GetCenter().IsEqualApprox(tiles.GetCenter()),
                "a shared room stays centered between its two times");
            CheckSplit();
            CheckHeat(0);
            // The Compass runs have only short visits. Render the longer cases between captures.
            Control PlaceTile(int column, TimeChartData chart, int side, int floor)
            {
                var sample = RunComparisonScreen.TimeTile($"Sample{side}_{column}", chart, side, floor, 52);
                sample.Position = At($"TimeTile{side}_0_{column}").Position;
                At("TimeChart0").AddChild(sample);
                return sample;
            }
            Control SampleTile(int column, double time, int side = 0, double reference = 110) =>
                PlaceTile(column, new([time, 3600], [time, 3600], reference), side, 1);
            // Compare unquantized shades so subsecond differences survive pixel rounding.
            double[] times = [0, .4, .5, 1, 5, 9.5, 10, 14, 30, 43, 59, 59.49, 59.5, 60, 61, 69, 70, 89, 89.49, 89.5, 90, 91,
                110, 114, 114.9, 115, 147, 225, 240, 1320];
            var gold = new Dictionary<double, float>();
            foreach (var side in new[] { 0, 1 })
            {
                var previous = ComparisonUi.Background;
                foreach (var time in times)
                {
                    var sample = SampleTile(0, time, side);
                    var tile = ((StyleBoxFlat)sample.GetThemeStylebox("panel")).BgColor;
                    var labels = sample.GetChild(0).GetChildren().OfType<Label>().ToArray();
                    var ink = labels[^1].GetThemeColor("font_color");
                    var light = ink.SrgbToLinear().Luminance + .05f;
                    var shade = tile.SrgbToLinear().Luminance + .05f;
                    if (time < 59.5)
                    {
                        var prefix = labels[^2].GetThemeColor("font_color");
                        var prefixLight = prefix.SrgbToLinear().Luminance + .05f;
                        var scale = time < 10 ? .3 + .07 * time : 1;
                        var tint = new Color(side == 0 ? "ffcd59" : "6bd5ff");
                        var full = tint.Lerp(Colors.White, (float)(1.1 * time / 89.5));
                        var fullContrast = (full.SrgbToLinear().Luminance + .05f) / shade;
                        Check(Math.Abs(light / shade - fullContrast * scale) < .01f,
                            $"side {side} at {time}s uses {scale} times the usual seconds contrast");
                        Check(labels.Length == 3 && labels[0].Text == "0" && labels[1].Text == ":" &&
                            labels[0].GetThemeColor("font_color") == prefix &&
                            Math.Abs(prefixLight / shade - 4.65f * scale) < .01f && prefixLight < light,
                            $"side {side} at {time}s scales the muted zero-minute prefix with the seconds");
                    }
                    else Check(labels.All(l => l.GetThemeColor("font_color") == ink),
                        $"side {side} at {time}s keeps the whole time at full contrast");
                    if (time is 59.49 or 59.5)
                        Check(TimeText(sample.GetChild(0)) == (time < 59.5 ? "0:59" : "1:00"),
                            $"side {side} styles the rounded minute at {time}s");
                    if (side == 0) gold[time] = shade;
                    else Check(Math.Abs(gold[time] - shade) < .003f, $"both rows match in brightness at {time}s");
                    if (time == 43)
                    {
                        var expected = new Color(side == 0 ? "433e31" : "244153");
                        Check(Math.Abs(tile.R8 - expected.R8) <= 1 && Math.Abs(tile.G8 - expected.G8) <= 1 &&
                            Math.Abs(tile.B8 - expected.B8) <= 1, $"side {side} follows the Oklab gradient at 43s");
                    }
                    if (time is 60 or 61 or 70 or 89.5 or 90 or 91)
                        Check(tile.Luminance - previous.Luminance < .01f,
                            $"side {side} brightens gradually near {time}s");
                    Check(time == 0 ? tile == ComparisonUi.Background : tile.Luminance > previous.Luminance,
                        $"side {side} at {time}s has gradual heat");
                    Check((time < 10 || (time < 89.5 ? light >= 4.5f * shade : ink == Colors.White)) &&
                        labels.All(l => l.GetThemeConstant("outline_size") == 0),
                        $"side {side} at {time}s keeps non-maximum times light and unoutlined");
                    previous = tile;
                    sample.Free();
                }
            }
            var slower = SampleTile(0, 147, reference: 225);
            Check(((StyleBoxFlat)slower.GetThemeStylebox("panel")).BgColor.SrgbToLinear().Luminance + .05f < gold[147],
                "the same long visit is dimmer alongside slower floors");
            slower.Free();
            void CheckInk(TimeChartData chart, int side, int floor, Color expected)
            {
                var sample = PlaceTile(0, chart, side, floor);
                Check(sample.GetChild(0).GetChildren().OfType<Label>().All(l =>
                    l.GetThemeColor("font_color") == expected && l.GetThemeConstant("outline_size") == 0),
                    $"side {side} floor {floor} ({TimeText(sample.GetChild(0))}) uses {expected} without an outline");
                sample.Free();
            }
            // The first three values display as 3:45, but only two tie for the longest visit.
            var tied = TimeChartData.FromSeconds([224.9, 225, 225, null], [225, 300])!;
            CheckInk(tied, 0, 1, Colors.White);
            CheckInk(tied, 0, 2, Colors.Black);
            CheckInk(tied, 0, 3, Colors.Black);
            CheckInk(tied, 0, 4, ComparisonUi.Muted);
            CheckInk(tied, 1, 1, Colors.White);
            CheckInk(tied, 1, 2, Colors.Black);
            var capped = TimeChartData.FromSeconds([6000, 6060], [])!;
            CheckInk(capped, 0, 1, Colors.White);
            CheckInk(capped, 0, 2, Colors.Black);
            // At 89.3s black has more contrast on gold but white still wins on blue.
            var crossover = TimeChartData.FromSeconds([89.3], [89.3])!;
            CheckInk(crossover, 0, 1, Colors.Black);
            CheckInk(crossover, 1, 1, Colors.White);
            CheckInk(TimeChartData.FromSeconds([90], [])!, 0, 1, Colors.Black);
            var fiveSeconds = SampleTile(0, 5);
            var one = SampleTile(1, 100);
            var fraction = SampleTile(3, .4);
            var three = SampleTile(1, 225, 1);
            var eleven = SampleTile(4, 700);
            var longTile = SampleTile(7, 1319.7);
            double?[] steps = [0, 5, 10, 90, 100, 114, 115];
            var pair = new TimeChartData([.. steps, 3600, 6060], [.. steps, 300, 5999], 110);
            var paired = (from side in new[] { 0, 1 }
                          from i in Enumerable.Range(0, pair.Left.Length)
                          select (Index: i, Tile: PlaceTile(8 + i, pair, side, i + 1))).ToArray();
            await Screenshot("time-trend-samples");
            using var snapshot = PointerViewport.GetTexture().GetImage();
            foreach (var (index, tile) in paired)
            {
                if (index < steps.Length && steps[index] < 90) continue;
                var value = tile.GetChild<Control>(0);
                if (index == pair.Left.Length - 1)
                    Check(TimeText(value) == "99:59" && value.Scale == Vector2.One,
                        $"{tile.Name} displays 99:59 at full size");
                var y = tile.GetGlobalRect().GetCenter().Y;
                var background = ((StyleBoxFlat)tile.GetThemeStylebox("panel")).BgColor;
                foreach (var part in value.GetChildren().OfType<Label>())
                {
                    var field = part.GetGlobalRect();
                    var darkPixels = Enumerable.Range(0, (int)field.Size.X).Any(dx => Enumerable.Range(-7, 15)
                        .Any(dy => Pixel(snapshot, new Vector2(field.Position.X + dx, y + dy)).Luminance < .75f * background.Luminance));
                    Check(darkPixels == (index == pair.Left.Length - 1), $"{tile.Name} has dark pixels in '{part.Text}' only for its run's longest time");
                }
            }
            // The label boxes touched even when the narrow 1 left a large gap before the colon.
            int MinuteEnd(Control sample)
            {
                var colon = sample.GetChild(0).GetChild<Label>(1).GlobalPosition.X;
                var y = sample.GetGlobalRect().GetCenter().Y;
                return Enumerable.Range(1, 10).First(dx => Enumerable.Range(-8, 17)
                    .Any(dy => Pixel(snapshot, new Vector2(colon - dx, y + dy)).Luminance > .9f));
            }
            var ends = new[] { MinuteEnd(one), MinuteEnd(three), MinuteEnd(eleven) };
            Check(one.GetChild(0).GetChild<Label>(1).GlobalPosition.X == three.GetChild(0).GetChild<Label>(1).GlobalPosition.X &&
                ends.Max() - ends.Min() <= 1, "1:40, 3:45 and 11:40 end the minute digits equally close to the colon");
            var mixed = longTile.GetChild<Control>(0);
            var minutes = mixed.GetChild<Label>(0);
            var longColon = mixed.GetChild<Label>(1);
            var suffix = mixed.GetChild<Label>(2);
            var zeroMinutes = fiveSeconds.GetChild(0).GetChild<Label>(0);
            var colon = fiveSeconds.GetChild(0).GetChild<Label>(1);
            var seconds = fiveSeconds.GetChild(0).GetChild<Label>(2);
            static int SizeOf(Label l) => l.GetThemeFontSize("font_size");
            static float Baseline(Label l) => l.Position.Y + l.GetThemeFont("font").GetAscent(SizeOf(l));
            static float Offset(Control tile, int part) => tile.GetChild(0).GetChild<Label>(part).GlobalPosition.X - tile.GlobalPosition.X;
            Check(zeroMinutes.Text == "0" && colon.Text == ":" && seconds.Text == "05" &&
                minutes.Text == "22" && longColon.Text == ":" && suffix.Text == "00" &&
                SizeOf(zeroMinutes) < SizeOf(seconds) && SizeOf(minutes) > SizeOf(suffix) &&
                new[] { colon, longColon, seconds }.All(l => SizeOf(l) == SizeOf(suffix)) &&
                new[] { minutes, longColon, zeroMinutes, colon, seconds }.All(l => Math.Abs(Baseline(l) - Baseline(suffix)) <= 1) &&
                Offset(fiveSeconds, 1) == Offset(one, 1) && Offset(fiveSeconds, 2) == Offset(one, 2),
                "0:05 uses a smaller zero and aligns its colon, seconds size and baseline with longer times");
            Check(TimeText(fraction.GetChild(0)) == "0:00", "0.4 seconds rounds to 0:00");
            foreach (var sample in new[] { fiveSeconds, fraction, one, three, eleven, longTile }.Concat(paired.Select(p => p.Tile)))
            {
                var value = sample.GetChild<Control>(0);
                var fields = value.GetChildren().OfType<Label>().Select(l => l.GetRect()).ToArray();
                Check(fields.Zip(fields.Skip(1)).All(pair => pair.First.End.X == pair.Second.Position.X) &&
                    fields[^1].End.X == value.Size.X,
                    $"{TimeText(value)} fits its fields after layout ({string.Join(", ", fields)}, {value.Size})");
                sample.Free();
            }
            Check(At("TimeValue0_0_0").GlobalPosition.Y == At("TimeValue0_0_6").GlobalPosition.Y &&
                At("TimeValue1_0_0").GlobalPosition.Y == At("TimeValue1_0_6").GlobalPosition.Y,
                "short and long times share aligned rows");
            Check(!Shown("TimeTile1_1_14") && !Shown("TimeTile1_1_15"), "skipped floors have no heat tiles");
            Check(!Shown("TimeValue1_1_14") && !Shown("TimeValue1_1_15") &&
                TimeText(At("TimeValue1_1_16")) == "0:01" && TimeText(At("TimeValue1_1_17")) == "0:11",
                "the shorter act skips both Compass gaps and keeps its own rest and boss times");
        }
        void CheckHeat(int side)
        {
            using var image = PointerViewport.GetTexture().GetImage();
            var bounds = At($"TimeTile{side}_2_14").GetGlobalRect();
            var center = bounds.GetCenter();
            var edge = bounds.Size.X / 2 - 4;
            var tile = Pixel(image, center + new Vector2(edge, -6));
            var other = Pixel(image, At($"TimeTile{side}_0_0").GetGlobalRect().GetCenter() + new Vector2(-edge, -6));
            // At low heat the blue backdrop can still dominate a gold tile.
            var tint = tile - ComparisonUi.Background;
            var digits = At($"TimeValue{side}_2_14").GetChild<Label>(2).GetThemeColor("font_color");
            Check(side == 0 ? digits.R > digits.B : digits.B > digits.R,
                "a run whose longest visit is only 14 seconds keeps the usual run tint");
            Check((side == 0 ? tint.R > tint.B : tint.B > tint.R) &&
                tile == Pixel(image, center + new Vector2(-edge, -6)) &&
                tile == Pixel(image, center + new Vector2(edge, 6)),
                "the entire 14-second tile uses one shade in the run's color");
            Check(tile.Luminance > other.Luminance, "14 seconds is brighter than 2 seconds across acts");
            var gap = At("TimeRoom0_0_0").GetGlobalRect().GetCenter() + new Vector2(19, 0);
            Check(Pixel(image, gap).ToHtml(false) == ComparisonUi.Background.ToHtml(false),
                "there is no guide line between rooms");
        }
        var heart = At("HpTrend").GetGlobalRect();
        foreach (var dx in new[] { -1, 0, -1 })
        {
            Move(new(heart.Position.X + dx, heart.GetCenter().Y));
            await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Check(!Shown("Map0_0_0") && Shown(dx < 0 ? "TimeChart0" : "HpChart0"),
                "crossing the shared button edge in either direction keeps a chart visible");
        }
        Hover("HpTrend");
        await Screenshot("time-trend-hp");
        Check(At("TimeTrend").SelfModulate == Colors.White && At("HpTrend").SelfModulate == highlight,
            "moving to the heart transfers the same highlight");
        Check(Shown("HpChart0") && !Shown("TimeChart0"), "moving directly to HP replaces the timer chart");
        void CheckRoomSize(string room) =>
            Check(At($"TimeRoom{room}").GetGlobalRect().Size == At($"HpRoom{room}").GetGlobalRect().Size,
                $"room {room} is the same size on the time and HP charts");
        CheckRoomSize("0_0_0");
        if (compassPair)
        {
            CheckRoomSize("0_1_2");
            CheckRoomSize("1_1_2");
        }
        Click(At("SwapRuns").GetGlobalRect().GetCenter());
        await WaitForComparison(screen);
        Hover("TimeTrend");
        await Screenshot("time-trend-swapped");
        Check(Sample(0) == second && Sample(1) == first, "swapping exchanges the two time labels");
        if (compassPair) CheckHeat(1);
        await CheckRoomHelp(screen, "time-trend-help", replay: true);
        var originalSize = captureViewport!.Size2DOverride;
        captureViewport.Size2DOverride = new(1680, 1260);
        await Delay(.3);
        CheckTimer();
        if (compassPair)
        {
            var timer = At("TimeTrend").GetGlobalRect();
            scroll.ScrollHorizontal = (int)scroll.GetHScrollBar().MaxValue;
            await Delay(.2);
            Check(scroll.GetHScrollBar().Visible && scroll.ScrollHorizontal > 0 &&
                At("TimeTrend").GetGlobalRect() == timer && At("CardSlots1").GetGlobalRect().End.X <= scroll.GetGlobalRect().End.X,
                "a 4:3 screen can reach the right deck without moving the timer");
            scroll.ScrollHorizontal = 0;
        }
        Hover("TimeTrend");
        await Screenshot("time-trend-narrow");
        CheckColumn(0, 0);
        if (compassPair)
        {
            CheckSplit();
            CheckHeat(1);
        }
        CheckTimeLabelFit(screen);
        if (compassPair)
        {
            // The decks scroll at 4:3, but all 18 route columns still fit at their preferred spacing.
            float Gap() => At("TimeTile0_0_1").GlobalPosition.X - At("TimeTile0_0_0").GlobalPosition.X;
            var gap = Gap();
            captureViewport.Size2DOverride = new(1440, 1260);
            await Delay(.3);
            CheckTimer();
            Hover("TimeTrend");
            await Screenshot("time-trend-compressed");
            Check(Shown("TimeTile0_0_16") && !Shown("Map0_0_16") && Gap() < gap,
                "narrowing the route shows the time chart with tighter column spacing");
            CheckTimeLabelFit(screen);
            var lastTileX = At("TimeTile0_0_16").GetGlobalRect().GetCenter().X;
            Move(new(20, 20));
            await WaitForDraw("restored route", () => Shown("Map0_0_16"));
            Check(Math.Abs(At("Map0_0_16").GetGlobalRect().GetCenter().X - lastTileX) < 1,
                "the last Act 1 time stays centered over its room after compression");
        }
        else Move(new(20, 20));
        captureViewport.Size2DOverride = originalSize;
        partner.Choose(-1);
        await WaitForComparison(screen);
        CheckTimer();
        Hover("TimeTrend");
        await Screenshot("time-trend-single");
        Check(Shown("TimeTile0_0_0") && !Shown("TimeValue1_0_0") &&
            At("TimeTile0_0_0").GlobalPosition.Y >= At("RouteAct0").GlobalPosition.Y &&
            At("TimeTile0_0_0").GetGlobalRect().End.Y <= At("TimeRoom0_0_0").GlobalPosition.Y &&
            At("TimeRoom0_0_0").GetGlobalRect().End.Y <= At("RouteAct0").GetGlobalRect().End.Y,
            "single-run preview plots only one series and keeps the icon inside the act");
        Check(Sample(0) == second, "the solo preview keeps the remaining run's time");
        Move(new(20, 20));
        await Delay(.2);
        Check(!Shown("TimeChart0") && Shown("Map0_0_0"), "leaving the timer restores the route");
        Hover("HpTrend");
        await Screenshot("time-trend-hp-single");
        CheckRoomSize("0_0_0");
        Move(new(20, 20));
    }

    private static void CheckTimeLabelFit(Control screen)
    {
        var values = Descendants(screen).OfType<Control>().Where(c => c.Name.ToString().StartsWith("TimeValue")).ToArray();
        var rows = values.Select(v => v.GetGlobalRect()).GroupBy(r => r.GetCenter().Y);
        Check(values.Length > 0 && values.All(v => v.Size.X > 0 &&
                v.GetChildren().OfType<Label>().Sum(l => l.GetCombinedMinimumSize().X) <= v.Size.X &&
                v.GetParent<Control>().GetGlobalRect().Encloses(v.GetGlobalRect())) &&
            rows.All(row =>
            {
                var ordered = row.OrderBy(r => r.Position.X).ToArray();
                return ordered.Zip(ordered.Skip(1)).All(pair =>
                    Math.Max(pair.First.Size.X, pair.Second.Size.X) < pair.Second.GetCenter().X - pair.First.GetCenter().X);
            }), "each whole time label fits between adjacent column centers on the narrow route");
    }
}
