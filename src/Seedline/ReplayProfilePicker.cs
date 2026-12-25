using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunFormat;
using static Seedline.RunSummary;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private sealed partial class ReplayProfileButton : NButton
    {
        private int displayed;
        private TextureRect? badge;

        public override void _Ready()
        {
            ConnectSignals();
            Size = new(88, 68);
            MouseFilter = MouseFilterEnum.Stop;
            FocusMode = FocusModeEnum.All;
            var arrow = Icon(Disclosure.Open, "");
            arrow.Position = new(54, 20);
            arrow.Modulate = new(1.7f, 1.6f, 1.4f);
            arrow.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(arrow);
        }

        internal void SetProfile(int number)
        {
            if (displayed == number) return;
            displayed = number;
            if (badge != null)
            {
                RemoveChild(badge);
                badge.QueueFree();
            }
            badge = ProfileBadge(number, 48);
            badge.Position = new(8, 10);
            AddChild(badge);
            AccessibilityName = Comparison("Replay in {0}", ProfileName(number));
        }

        protected override void OnFocus()
        {
            base.OnFocus();
            NHoverTipSet.CreateAndShow(this, new HoverTip(TipTitle([AccessibilityName]),
                Comparison("Choose a different profile for future replays.")))?.SetAlignment(GetParent<Control>(), HoverTipAlignment.Left);
        }

        protected override void OnUnfocus() => NHoverTipSet.Remove(this);
    }

    private static void UpdateReplayProfile(NConfirmButton replay, ReplayProfiles? profiles)
    {
        var icon = replay.GetNode<ReplayProfileButton>("ReplayProfile");
        icon.Visible = profiles?.Default != null;
        replay.GetNode<TextureRect>("Image/RebootArt").Visible = !icon.Visible;
        replay.FocusNeighborRight = icon.Visible ? icon.GetPath() : new NodePath();
        if (profiles?.Default is { } destination) icon.SetProfile(destination.Number);
    }

    private static void RequestReplay(NRunHistory history, bool edit, ReplayProfiles.Choice? confirmed = null)
    {
        if (HistoryReplay.Launching || RunManager.Instance.IsInProgress || !GodotObject.IsInstanceValid(history) ||
            NModalContainer.Instance?.OpenModal != null || history.HasNode("SeedlineComparison") ||
            !catalogs.TryGetValue(history, out var catalog) || catalog.Selected is not { } source) return;
        var replay = history.GetNode<NConfirmButton>("ReplaySeedlineRun");
        if (!replay.IsVisibleInTree() || !replay.IsEnabled) return;

        // Refresh at both entry and confirmation. Never launch a different profile than the one shown.
        var shown = catalog.Profiles;
        var profiles = catalog.Profiles = new ReplayProfiles();
        UpdateReplayProfile(replay, profiles);
        if (confirmed != null && confirmed.Matches(profiles))
        {
            TaskHelper.RunSafely(HistoryReplay.Start(source, confirmed));
            return;
        }
        if (confirmed == null && !edit && profiles.Default is { CanStart: true } target &&
            shown?.Default is { } previous && previous.SameProfile(target) && shown.Origin.SameProfile(profiles.Origin))
        {
            TaskHelper.RunSafely(HistoryReplay.Start(source, new(profiles.Origin, target)));
            return;
        }

        NHoverTipSet.Remove(replay.GetNode<ReplayProfileButton>("ReplayProfile"));
        ChooseReplayProfile(profiles, !edit && profiles.Default is { CanStart: false }, choice =>
        {
            if (catalog.Selected == source) RequestReplay(history, edit, choice);
        });
    }

    private static class Radio
    {
        internal static readonly Texture2D NoSave = SvgIcon("<path d='M6 6L26 26M26 6L6 26'/>", Neutral, 44);
        internal static readonly Texture2D Selected = SvgIcon("<circle cx='16' cy='16' r='11'/><circle cx='16' cy='16' r='5' fill='white'/>", Colors.White);
        internal static readonly Texture2D Unselected = SvgIcon("<circle cx='16' cy='16' r='11'/>", Muted);

        internal static void Set(Godot.Button button, bool chosen, Color accent)
        {
            var mark = button.GetNode<TextureRect>("Mark");
            mark.Texture = chosen ? Selected : Unselected;
            mark.SelfModulate = chosen ? accent : Colors.White;
            var edge = chosen ? accent : PickerEdge;
            var width = chosen ? 2 : 1;
            button.AddThemeStyleboxOverride("normal", Panel(chosen ? new("344857") : Ink, edge, width));
            button.AddThemeStyleboxOverride("hover", Panel(chosen ? new("405565") : new("29394a"), edge, width));
            button.Modulate = chosen ? Colors.White : new Color(1, 1, 1, .78f);
        }

        internal static void Add(Godot.Button button)
        {
            ComparisonButton.ReleaseFocusOnClick(button);
            // Directional focus brightens the row without drawing a second outline.
            ((StyleBoxFlat)button.GetThemeStylebox("focus")).BgColor = new Color(Colors.White, .14f);
            var mark = Icon(Unselected, "");
            mark.Name = "Mark";
            mark.Position = new(14, (button.Size.Y - 28) / 2);
            mark.Visible = !button.Disabled;
            button.AddChild(mark);
        }
    }

    internal static void ChooseReplayProfile(ReplayProfiles profiles, bool once, Action<ReplayProfiles.Choice> launch) =>
        ShowProfiles(profiles, once, (choice, _, _) => launch(choice!));

    private const int SourceGap = 8;

    private static (Label Caption, Control? Detail) SourceControls(ReplaySource source, Color color)
    {
        Control? detail = source.Ascension is { } level ? AscensionBadge(level.ToString())
            : source.Duration is { } time ? Metric("timer_icon", time, "Duration", color) : null;
        if (detail != null) IgnoreMouse(detail);
        return (Text(source.Caption, 20, color), detail);
    }

    internal static bool TryCompactReplaySources((Label Caption, Control? Detail)[] sources, float width)
    {
        static string Joined(Label label) => label.Text.Replace("\n", " · ");
        foreach (var (label, detail) in sources)
        {
            var font = label.GetThemeFont("font");
            var extra = detail == null ? 0 : SourceGap + detail.GetCombinedMinimumSize().X;
            if (font.GetStringSize(Joined(label), fontSize: label.GetThemeFontSize("font_size")).X + extra > width) return false;
        }
        foreach (var (label, _) in sources) label.Text = Joined(label);
        return true;
    }

    private static string SourceName(ReplaySource source, string caption) => source switch
    {
        { Ascension: { } level } => $"{caption} · {Comparison("Ascension")} {level}",
        { Duration: { } time } => $"{caption} · {Comparison("Duration")} {time}",
        _ => caption
    };

    private static PanelContainer SingleSource(ReplayVisit visit)
    {
        var (label, detail) = SourceControls(visit.Side, visit.Accent);
        label.Text = label.Text.Replace("\n", " · ");
        var row = Row(SourceGap);
        row.Alignment = BoxContainer.AlignmentMode.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        if (detail != null) row.AddChild(detail);
        var source = new PanelContainer { Name = "ReplaySource0", AccessibilityName = SourceName(visit.Side, label.Text) };
        source.AddThemeStyleboxOverride("panel", Panel(Ink, PickerEdge));
        source.AddChild(row);
        IgnoreMouse(source);
        return source;
    }

    private static void ShowProfiles(ReplayProfiles profiles, bool once, Action<ReplayProfiles.Choice?, ReplayVisit?, ReplayPoint> launch,
        ReplayVisit[]? visits = null, bool live = false, Action? cancel = null)
    {
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        var visit = visits?.FirstOrDefault(v => v.Problem == null) ?? visits?.FirstOrDefault();
        var start = visit?.Default ?? ReplayPoint.Entry;
        var available = profiles.Slots.Any(s => s.CanStart);
        var sharedVisit = visits?.Length == 2;
        string Description(ReplayVisit entry)
        {
            if (entry.Problem != null) return entry.Problem;
            var room = RoomSource.VisitName(entry.Point);
            if (RoomSource.From(entry.Point, 0) is { } icon) room += $"\u00a0[img width={RoomSource.Size}]{icon.Path}[/img]";
            return live ? room + "\n" + Comparison("Your original run is saved.") : room;
        }
        panel.SetText(visit?.Title ?? Comparison("Replay profile"), visit != null ? Description(visit) : !available
            ? Comparison("Finish a saved run first.")
            : once ? Comparison("Choose another profile for this replay only.")
            : Comparison("Replay saves, history and some stats go here."));
        panel.Set("stretch_mode", (int)TextureRect.StretchModeEnum.Scale);
        var center = panel.GetRect().GetCenter();
        panel.Size = new(664, panel.Size.Y);
        var body = panel.GetNode<MegaRichTextLabel>("Description");
        body.AutoSizeEnabled = false;
        body.ScrollActive = false;
        body.Call("SetFontSize", 23);
        body.AnchorBottom = 0;
        body.OffsetTop = 126;
        body.OffsetBottom = body.OffsetTop + Math.Max(live || sharedVisit ? 72 : 36, body.GetContentHeight());
        var top = body.OffsetBottom + 12;
        var selected = profiles.Default ?? (visit == null ? profiles.Origin : null);
        if (selected?.CanStart == false) selected = null;
        var disposable = visit != null && Compatibility.RewindBridge.AllowsDisposableReplay;
        bool CanLaunch() => visit?.Problem == null && (selected != null || disposable);
        var rows = new List<(ReplayProfiles.Slot? Slot, Godot.Button Row)>();
        var navigation = new List<Control>();
        var sources = new List<Godot.Button>();
        var checkpoints = new List<Godot.Button>();
        var rowWidth = panel.Size.X - 136;
        const int buttonWidth = 260;
        void Separate()
        {
            panel.AddChild(new ColorRect
            {
                Name = "ReplayDivider" + checkpoints.Count, MouseFilter = Control.MouseFilterEnum.Ignore,
                Color = new Color(Muted, .55f), Position = new(68, top + 11), Size = new(rowWidth, 1)
            });
            top += 23;
        }
        if (sharedVisit)
        {
            const int inset = 52, width = buttonWidth - inset - 10;
            var labels = visits!.Select(v => SourceControls(v.Side, v.Accent)).ToArray();
            var compact = TryCompactReplaySources(labels, width);
            var height = compact ? 52 : 68;
            foreach (var option in visits!)
            {
                var (label, detail) = labels[sources.Count];
                var side = Button("", $"ReplaySource{sources.Count}", option.Accent);
                side.AccessibilityName = visits[0].Side == visits[1].Side
                    ? $"{Comparison(sources.Count == 0 ? "Left run" : "Right run")} · {label.Text}"
                    : SourceName(option.Side, label.Text);
                side.Position = new(68 + sources.Count * (buttonWidth + 8), top);
                side.Size = new(buttonWidth, height);
                panel.AddChild(side);
                Radio.Add(side);
                label.Position = new(inset, 0);
                side.AddChild(label);
                for (var size = 20; size > 16 && label.GetCombinedMinimumSize().X > width; size--)
                    label.AddThemeFontSizeOverride("font_size", size - 1);
                var stacked = detail != null && !compact;
                label.Size = new(compact && detail != null ? label.GetCombinedMinimumSize().X : width, stacked ? height / 2 : height);
                label.VerticalAlignment = VerticalAlignment.Center;
                if (detail != null)
                {
                    side.AddChild(detail);
                    detail.Size = detail.GetCombinedMinimumSize();
                    detail.Position = new(compact ? label.GetRect().End.X + SourceGap : inset,
                        (height - detail.Size.Y) / 2 + (stacked ? height / 4 : 0));
                }
                sources.Add(side);
                navigation.Add(side);
                side.Pressed += () =>
                {
                    visit = option;
                    if (!option.CanChoose) start = option.Default;
                    panel.SetText(option.Title, Description(option));
                    Refresh();
                };
            }
            top += height;
        }
        else if (visit != null)
        {
            var source = SingleSource(visit);
            source.Position = new(68, top);
            source.Size = new(rowWidth, 52);
            panel.AddChild(source);
            top += source.Size.Y;
        }
        if (visit != null) Separate();
        if (visits?.Any(v => v.Victory && v.Problem == null) == true)
        {
            foreach (var point in Enum.GetValues<ReplayPoint>())
            {
                var name = point == ReplayPoint.Entry ? Comparison("Room entry") : Comparison("After combat");
                var button = Button("", $"Replay{point}");
                button.AccessibilityName = name;
                button.Position = new(68 + checkpoints.Count * (buttonWidth + 8), top);
                button.Size = new(buttonWidth, 52);
                panel.AddChild(button);
                Radio.Add(button);
                var label = Text(name, 22, Neutral);
                label.Position = new(52, 0);
                label.Size = new(buttonWidth - 62, 52);
                label.VerticalAlignment = VerticalAlignment.Center;
                button.AddChild(label);
                button.Pressed += () => { start = point; Refresh(); };
                checkpoints.Add(button);
                navigation.Add(button);
            }
            top += 52;
            Separate();
        }
        const int rowStep = 68;
        // Keep Disposable visible even when the profile list scrolls.
        if (visit != null)
        {
            AddDestination(null, panel, new(68, top));
            top += rowStep;
        }
        int maxRows = visit == null ? 6 : 4;
        var bottom = top + Math.Min(profiles.Slots.Length, maxRows) * rowStep;
        var rowOrigin = new Vector2(68, top);
        Control rowParent = panel;
        ScrollContainer? scroll = null;
        if (profiles.Slots.Length > maxRows)
        {
            scroll = new ScrollContainer
            {
                Position = rowOrigin,
                Size = new(rowWidth + 28, bottom - top - 8),
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                FollowFocus = true
            };
            panel.AddChild(scroll);
            rowParent = new Control { CustomMinimumSize = new(rowWidth, profiles.Slots.Length * rowStep - 8) };
            scroll.AddChild(rowParent);
            rowOrigin = Vector2.Zero;
        }
        LabeledTickbox? remember = null;
        if (available && !once && visit == null)
        {
            remember = new LabeledTickbox
            {
                Name = "RememberProfile",
                AccessibilityName = Comparison("Remember for Profile {0}", profiles.Origin.Number),
                CaptionStyle = body
            };
            panel.AddChild(remember);
            remember.IsTicked = profiles.Default != null;
            remember.Size = remember.GetCombinedMinimumSize();
            remember.Position = new((panel.Size.X - remember.Size.X) / 2, bottom + 6);
            bottom = remember.GetRect().End.Y;
        }
        panel.Size = new(panel.Size.X, bottom + 176);
        panel.Position = center - panel.Size / 2;

        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { if (cancel != null) Callable.From(cancel).CallDeferred(); });
        panel.NoButton.SetText(Comparison("Cancel"));
        panel.InitYesButton(NProceedButton.ProceedLoc, _ =>
        {
            if (!CanLaunch()) return;
            if (visit != null)
            {
                var destination = selected == null ? null : new ReplayProfiles.Choice(profiles.Origin, selected);
                Callable.From(() => launch(destination, visit, start)).CallDeferred();
                return;
            }
            if (selected == null) return;
            var change = remember?.IsTicked switch
            {
                true => ReplayProfiles.PreferenceChange.Remember,
                false when !profiles.DefaultAwaitsRestart => ReplayProfiles.PreferenceChange.Forget,
                _ => ReplayProfiles.PreferenceChange.Keep
            };
            var choice = new ReplayProfiles.Choice(profiles.Origin, selected, change);
            Callable.From(() => launch(choice, null, start)).CallDeferred();
        });
        panel.YesButton.SetText(visit == null ? Comparison("Play again") : Comparison("Replay"));
        void Refresh()
        {
            var enabled = CanLaunch();
            panel.YesButton.SetEnabled(enabled);
            panel.YesButton.Modulate = enabled ? Colors.White : new Color(.5f, .5f, .5f);
            for (int i = 0; i < sources.Count; i++)
                Radio.Set(sources[i], visits![i] == visit, visits[i].Accent);
            for (int i = 0; i < checkpoints.Count; i++)
            {
                var button = checkpoints[i];
                Radio.Set(button, visit!.Problem == null && i == (int)start, Neutral);
                button.Disabled = !visit.CanChoose;
                button.FocusMode = button.Disabled ? Control.FocusModeEnum.None : Control.FocusModeEnum.All;
                if (button.Disabled)
                {
                    button.AddThemeStyleboxOverride("disabled", button.GetThemeStylebox("normal"));
                    button.Modulate = new Color(1, 1, 1, .5f);
                }
            }
            foreach (var (slot, row) in rows)
                if (!row.Disabled) Radio.Set(row, slot == selected, Neutral);
            // Re-enabling the button also re-registers its global Select shortcut.
            panel.YesButton.DisconnectHotkeys();
            PopupNavigation.Link(panel, [.. navigation.Where(c => c.FocusMode != Control.FocusModeEnum.None)]);
            foreach (var pair in new[] { sources, checkpoints })
            {
                if (pair.Count == 0 || pair[0].Disabled) continue;
                pair[0].FocusNeighborRight = pair[1].GetPath();
                pair[1].FocusNeighborLeft = pair[0].GetPath();
            }
        }

        void AddDestination(ReplayProfiles.Slot? slot, Control parent, Vector2 position)
        {
            var name = slot == null ? Comparison("Do not save") :
                slot == profiles.Origin ? Comparison("{0} (current)", ProfileName(slot.Number)) : ProfileName(slot.Number);
            var row = Button("", slot == null ? "Disposable" : $"Profile{slot.Number}");
            row.AccessibilityName = name;
            row.Disabled = !(slot?.CanStart ?? disposable);
            row.AddThemeStyleboxOverride("disabled", Panel(new("212c37"), new("424d58")));
            if (row.Disabled) row.FocusMode = Control.FocusModeEnum.None;
            row.Position = position;
            row.Size = new(rowWidth, 60);
            parent.AddChild(row);
            rows.Add((slot, row));
            if (!row.Disabled) navigation.Add(row);
            Radio.Add(row);
            var icon = slot == null ? Icon(Radio.NoSave, "", 44) : ProfileBadge(slot.Number, 44);
            icon.Position = new(56, 8);
            row.AddChild(icon);
            var title = Text(name, 23, row.Disabled ? Muted : Colors.White);
            // The game's Simplified Chinese bold font renders a stray dot inside 保.
            if (slot == null && LocManager.Instance.Language == "zhs")
                title.ApplyLocaleFontSubstitution(FontType.Regular, "font");
            title.Position = new(112, 0);
            title.Size = new(225, 60);
            title.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(title);
            row.Pressed += () => { selected = slot; Refresh(); };
            if (slot == null && disposable) return;

            var status = slot == null ? Comparison("Rewind conflict") :
                slot.Unavailable ? Comparison("Unavailable") : slot.Busy ? Comparison("Unfinished run") :
                slot.Id == null ? Comparison("Empty slot") : TimeFormatting.Format(slot.Playtime);
            row.AccessibilityName = $"{name} · {status}";
            var detail = Text(status, 21, row.Disabled ? Muted : Neutral);
            detail.Position = new(0, 0);
            detail.Size = new(row.Size.X - 20, 60);
            detail.HorizontalAlignment = HorizontalAlignment.Right;
            detail.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(detail);
        }
        for (int i = 0; i < profiles.Slots.Length; i++)
            AddDestination(profiles.Slots[i], rowParent, rowOrigin + new Vector2(0, i * rowStep));
        if (remember != null) navigation.Add(remember);
        Refresh();
        // Mouse users don't grab focus on open. Reveal the destination after the scroll range is laid out.
        Control? Selection() => rows.FirstOrDefault(r => !r.Row.Disabled && r.Slot == selected).Row;
        if (selected != null) scroll?.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, Selection()!);
        PopupNavigation.Bind(popup, panel, () => Selection() ?? navigation.FirstOrDefault(c => c.FocusMode != Control.FocusModeEnum.None) ?? panel.NoButton);
    }
}
