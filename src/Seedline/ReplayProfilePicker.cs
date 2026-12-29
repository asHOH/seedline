using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunFormat;
using static Seedline.RunSummary;

namespace Seedline;

internal static class ReplayProfilePicker
{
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

    internal static void ChooseProfile(ReplayProfiles profiles, bool once, Action<ReplayProfiles.Choice?> launch) =>
        ShowProfiles(profiles, once, (choice, _, _) => launch(choice));

    internal static void ChooseForFloor(ReplayVisit[] visits, Action? cancel,
        Func<ReplayVisit, ReplayProfiles.Choice?, ReplayPoint, Task> launch) =>
        ShowProfiles(new ReplayProfiles(), false, (choice, visit, start) => TaskHelper.RunSafely(launch(visit!, choice, start)),
            visits, cancel);

    private const int SourceGap = 8;

    private static (Label Caption, Control? Detail) SourceControls(ReplaySource source, Color color)
    {
        Control? detail = source.Ascension is { } level ? AscensionBadge(level.ToString())
            : source.Duration is { } time ? Metric("timer_icon", time, "Duration", color) : null;
        if (source.Imported)
        {
            var icons = Row(SourceGap);
            if (detail != null) icons.AddChild(detail);
            icons.AddChild(ImportedBadge());
            detail = icons;
        }
        if (detail != null) IgnoreMouse(detail);
        return (Text(source.Caption, 20, color), detail);
    }

    internal static bool TryCompactSources((Label Caption, Control? Detail)[] sources, float width)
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

    private static string SourceName(ReplaySource source, string caption)
    {
        if (source.Ascension is { } level) caption += $" · {Comparison("Ascension")} {level}";
        if (source.Duration is { } time) caption += $" · {Comparison("Duration")} {time}";
        return source.Imported ? $"{caption} · {Comparison("Imported")}" : caption;
    }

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
        ReplayVisit[]? visits = null, Action? cancel = null)
    {
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        var visit = visits?.FirstOrDefault(v => v.Problem == null) ?? visits?.FirstOrDefault();
        var live = visit?.Replay.Live != null;
        var start = visit?.Default ?? ReplayPoint.Entry;
        var available = profiles.Slots.Any(s => s.CanStart);
        var disposable = Compatibility.RewindBridge.AllowsDisposableReplay;
        var sharedVisit = visits?.Length == 2;
        string Description(ReplayVisit entry) => entry.Problem ?? (live ? Comparison("Your original run is saved.") : "");
        panel.SetText(visit?.Title ?? Comparison("Replay profile"), visit != null ? Description(visit) : !available && !disposable
            ? Comparison("Finish a saved run first.")
            : once ? Comparison("Choose a destination for this replay only.")
            : Comparison("Only saved replays add history and stats."));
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
        var initial = profiles.Default ?? (visit == null ? profiles.Origin : null);
        if (initial?.CanStart == false) initial = null;
        // No selection is different from explicitly choosing the unsaved row.
        (ReplayProfiles.Slot? Slot, Godot.Button Row)? selected = null;
        LabeledTickbox? remember = null;
        var checkpointReady = visit == null;
        bool CanLaunch() => checkpointReady && selected != null;
        var rows = new List<Godot.Button>();
        var navigation = new List<Control>();
        var sources = new List<Godot.Button>();
        var checkpoints = new List<Godot.Button>();
        var rowWidth = panel.Size.X - 136;
        HBoxContainer? room = null;
        if (visit != null)
        {
            room = Row(10);
            room.Name = "ReplayRoom";
            room.Alignment = BoxContainer.AlignmentMode.Center;
            room.Position = new(68, body.OffsetTop);
            room.Size = new(rowWidth, 36);
            if (live) body.OffsetTop += room.Size.Y;
            panel.AddChild(room);
        }
        async Task ShowRoom(ReplayVisit entry, ReplayPoint point)
        {
            checkpointReady = false;
            var header = room!;
            ClearChildren(header);
            if (entry.Problem != null) { Refresh(); return; }
            var name = PopupLabel(RoomSource.VisitName(entry.Point), body);
            name.VerticalAlignment = VerticalAlignment.Center;
            header.AddChild(name);
            if (RoomSource.From(entry.Point, 0) is { } icon) header.AddChild(icon.Icon("RoomIcon"));
            // Packing replaces loose checkpoints. The player can switch rows or close the dialog while it finishes.
            var pending = FloorArchive.Pending;
            if (!pending.IsCompleted) Refresh();
            await pending;
            if (!GodotObject.IsInstanceValid(name) || !name.IsInsideTree()) return;
            if (entry.Hp(point) is { } hp)
            {
                checkpointReady = true;
                var inset = new MarginContainer();
                inset.AddThemeConstantOverride("margin_left", 6);
                inset.AddChild(RunComparisonScreen.RoomHp(hp.Current, hp.Max));
                header.AddChild(inset);
            }
            else
            {
                var warning = Text(FloorReplayMenu.CheckpointWarning, 19, Loss);
                warning.Name = "CheckpointWarning";
                warning.VerticalAlignment = VerticalAlignment.Center;
                header.AddChild(warning);
            }
            for (var size = 23; size > 16 && header.GetCombinedMinimumSize().X > rowWidth; size--)
                name.AddThemeFontSizeOverride("font_size", size - 1);
            IgnoreMouse(header);
            Refresh();
        }

        const int buttonWidth = 260;
        void Separate()
        {
            panel.AddChild(new ColorRect
            {
                Name = "ReplayDivider" + checkpoints.Count,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Color = new Color(Muted, .55f),
                Position = new(68, top + 11),
                Size = new(rowWidth, 1)
            });
            top += 23;
        }
        if (sharedVisit)
        {
            const int inset = 52, width = buttonWidth - inset - 10;
            var labels = visits!.Select(v => SourceControls(v.Side, v.Accent)).ToArray();
            var compact = TryCompactSources(labels, width);
            var height = compact ? 52 : 68;
            foreach (var option in visits!)
            {
                var (label, detail) = labels[sources.Count];
                var side = Button("", $"ReplaySource{sources.Count}", option.Accent);
                var sourceName = SourceName(option.Side, label.Text);
                side.AccessibilityName = visits[0].Side == visits[1].Side
                    ? $"{Comparison(sources.Count == 0 ? "Left run" : "Right run")} · {sourceName}"
                    : sourceName;
                side.Position = new(68 + sources.Count * (buttonWidth + 8), top);
                side.Size = new(buttonWidth, height);
                panel.AddChild(side);
                Radio.Add(side);
                label.Position = new(inset, 0);
                side.AddChild(label);
                var inline = detail != null && (compact || label.Text.Contains('\n'));
                var captionWidth = inline ? width - SourceGap - detail!.GetCombinedMinimumSize().X : width;
                for (var size = 20; size > 16 && label.GetCombinedMinimumSize().X > captionWidth; size--)
                    label.AddThemeFontSizeOverride("font_size", size - 1);
                var stacked = detail != null && !inline;
                label.Size = new(inline ? label.GetCombinedMinimumSize().X : width, stacked ? height / 2 : height);
                label.VerticalAlignment = VerticalAlignment.Center;
                if (detail != null)
                {
                    side.AddChild(detail);
                    detail.Size = detail.GetCombinedMinimumSize();
                    detail.Position = new(inline ? label.GetRect().End.X + SourceGap : inset,
                        (height - detail.Size.Y) / 2 + (stacked ? height / 4 : 0));
                }
                sources.Add(side);
                navigation.Add(side);
                side.Pressed += () =>
                {
                    visit = option;
                    if (!option.CanChoose) start = option.Default;
                    panel.SetText(option.Title, Description(option));
                    TaskHelper.RunSafely(ShowRoom(option, start));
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
                button.Pressed += () => { start = point; TaskHelper.RunSafely(ShowRoom(visit!, point)); };
                checkpoints.Add(button);
                navigation.Add(button);
            }
            top += 52;
            Separate();
        }
        const int rowStep = 68;
        // Keep Disposable visible even when the profile list scrolls.
        AddDestination(null, panel, new(68, top));
        top += rowStep;
        int maxRows = visit == null ? 5 : 4;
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
            var change = remember?.IsTicked switch
            {
                true => ReplayProfiles.PreferenceChange.Remember,
                false when !profiles.DefaultAwaitsRestart => ReplayProfiles.PreferenceChange.Forget,
                _ => ReplayProfiles.PreferenceChange.Keep
            };
            var choice = selected?.Slot is { } slot ? new ReplayProfiles.Choice(profiles.Origin, slot, change) : null;
            Callable.From(() => launch(choice, visit, start)).CallDeferred();
        });
        panel.YesButton.SetText(visit == null ? Comparison("Play again") : Comparison("Replay"));
        void Refresh()
        {
            if (visit == null && !once && selected is { } destination)
                body.Text = destination.Slot is { } slot
                    ? Comparison("Counts toward {0}’s history and stats.", ProfileName(slot.Number))
                    : Comparison("This replay won’t affect history or stats.");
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
            foreach (var row in rows)
                if (!row.Disabled) Radio.Set(row, row == selected?.Row, Neutral);
            if (remember != null) remember.Visible = selected is not { Slot: null };
            // Re-enabling the button also re-registers its global Select shortcut.
            panel.YesButton.DisconnectHotkeys();
            PopupNavigation.Link(panel, [.. navigation.Where(c => c.Visible && c.FocusMode != Control.FocusModeEnum.None)]);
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
            rows.Add(row);
            if (!row.Disabled && slot == initial && (slot != null || visit != null)) selected = (slot, row);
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
            row.Pressed += () => { selected = (slot, row); Refresh(); };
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
        if (visit == null) Refresh();
        else TaskHelper.RunSafely(ShowRoom(visit, start));
        // Mouse users don't grab focus on open. Reveal the destination after the scroll range is laid out.
        if (selected is { Slot: not null } profile) scroll?.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, profile.Row);
        PopupNavigation.Bind(popup, panel, () => selected?.Row ?? navigation.FirstOrDefault(c => c.FocusMode != Control.FocusModeEnum.None) ?? panel.NoButton);
    }
}
