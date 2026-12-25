using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.NoticeText;
using static Seedline.RunPickerRows;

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
            var arrow = Icon(DisclosureOpenIcon, "");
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
        internal static readonly Texture2D Selected = SvgIcon("<circle cx='16' cy='16' r='11'/><circle cx='16' cy='16' r='5' fill='#dfbb72'/>");
        internal static readonly Texture2D Unselected = SvgIcon("<circle cx='16' cy='16' r='11'/>", Muted);
    }

    internal static void ChooseReplayProfile(ReplayProfiles profiles, bool once, Action<ReplayProfiles.Choice> launch) =>
        ShowProfiles(profiles, once, (choice, _) => launch(choice!));

    private static void ShowProfiles(ReplayProfiles profiles, bool once, Action<ReplayProfiles.Choice?, ReplayVisit?> launch,
        ReplayVisit[]? visits = null, bool live = false, Action? cancel = null)
    {
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        var visit = visits?.FirstOrDefault(v => v.Problem == null) ?? visits?.FirstOrDefault();
        var available = profiles.Slots.Any(s => s.CanStart);
        var sharedVisit = visits?.Length == 2;
        string Description(ReplayVisit entry) => entry.Problem ?? (live
            ? entry.Room + "\n" + Comparison("Your original run is saved.") : entry.Room);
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
        var rows = new Dictionary<ReplayProfiles.Slot, Godot.Button>();
        Godot.Button? disposable = null;
        var navigation = new List<Control>();
        var sources = new List<Godot.Button>();
        if (sharedVisit)
        {
            foreach (var option in visits!)
            {
                var side = Button(option.Side!, $"ReplaySource{sources.Count}", sources.Count == 0 ? Gold : Blue);
                side.AccessibilityName = option.Side!;
                side.Position = new(68 + sources.Count * 268, top);
                side.Size = new(260, 52);
                panel.AddChild(side);
                sources.Add(side);
                navigation.Add(side);
                side.Pressed += () =>
                {
                    visit = option;
                    panel.SetText(option.Title, Description(option));
                    Refresh();
                };
            }
            top += 64;
        }
        if (visit != null)
        {
            disposable = Button(Comparison("Disposable"), "Disposable", Neutral);
            disposable.AccessibilityName = disposable.Text;
            disposable.Position = new(68, top);
            disposable.Size = new(528, 60);
            panel.AddChild(disposable);
            navigation.Add(disposable);
            top += 68;
        }
        const int rowStep = 68;
        int maxRows = visit == null ? 6 : 4;
        var bottom = top + Math.Min(profiles.Slots.Length, maxRows) * rowStep;
        var rowOrigin = new Vector2(68, top);
        var rowWidth = panel.Size.X - 136;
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
            if (visit != null)
            {
                if (visit.Problem != null) return;
                var destination = selected == null ? null : new ReplayProfiles.Choice(profiles.Origin, selected);
                Callable.From(() => launch(destination, visit)).CallDeferred();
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
            Callable.From(() => launch(choice, null)).CallDeferred();
        });
        panel.YesButton.SetText(visit == null ? Comparison("Play again") : Comparison("Replay"));
        if (disposable != null) disposable.Pressed += () => { selected = null; Refresh(); };
        void Refresh()
        {
            var enabled = visit != null ? visit.Problem == null : selected != null;
            panel.YesButton.SetEnabled(enabled);
            panel.YesButton.Modulate = enabled ? Colors.White : new Color(.5f, .5f, .5f);
            void Mark(Godot.Button button, bool chosen)
            {
                button.AddThemeStyleboxOverride("normal", chosen ? Panel(new("344857"), Gold, 2) : Panel(Ink, PickerEdge));
                button.Text = (chosen ? "✓  " : "") + button.AccessibilityName;
            }
            if (disposable != null) Mark(disposable, selected == null);
            for (int i = 0; i < sources.Count; i++) Mark(sources[i], visits![i] == visit);
            // Re-enabling the button also re-registers its global Select shortcut.
            panel.YesButton.DisconnectHotkeys();
            PopupNavigation.Link(panel, [.. navigation]);
            if (sharedVisit)
            {
                sources[0].FocusNeighborRight = sources[1].GetPath();
                sources[1].FocusNeighborLeft = sources[0].GetPath();
            }
            foreach (var (slot, row) in rows)
            {
                row.AddThemeStyleboxOverride("normal", slot == selected ? Panel(new("344857"), Gold, 2) : Panel(Ink, PickerEdge));
                row.GetNode<TextureRect>("Mark").Texture = slot == selected ? Radio.Selected : Radio.Unselected;
            }
        }

        foreach (var slot in profiles.Slots)
        {
            var name = slot == profiles.Origin ? Comparison("{0} (current)", ProfileName(slot.Number)) : ProfileName(slot.Number);
            var status = slot.Unavailable ? Comparison("Unavailable") : slot.Busy ? Comparison("Unfinished run") :
                slot.Id == null ? Comparison("Empty slot") : TimeFormatting.Format(slot.Playtime);
            var row = Button("", $"Profile{slot.Number}", Blue);
            row.AccessibilityName = $"{name} · {status}";
            row.Disabled = !slot.CanStart;
            row.AddThemeStyleboxOverride("disabled", Panel(new("212c37"), new("424d58")));
            if (row.Disabled) row.FocusMode = Control.FocusModeEnum.None;
            row.Position = rowOrigin + new Vector2(0, rows.Count * rowStep);
            row.Size = new(rowWidth, 60);
            rowParent.AddChild(row);
            rows.Add(slot, row);
            if (!row.Disabled) navigation.Add(row);
            var mark = Icon(Radio.Unselected, "");
            mark.Name = "Mark";
            mark.Position = new(14, 16);
            mark.Visible = slot.CanStart;
            row.AddChild(mark);
            var icon = ProfileBadge(slot.Number, 44);
            icon.Position = new(56, 8);
            row.AddChild(icon);
            var title = Text(name, 23, slot.CanStart ? Colors.White : Muted);
            title.Position = new(112, 0);
            title.Size = new(225, 60);
            title.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(title);
            var detail = Text(status, 21, slot.CanStart ? Blue : Gold);
            detail.Position = new(0, 0);
            detail.Size = new(row.Size.X - 20, 60);
            detail.HorizontalAlignment = HorizontalAlignment.Right;
            detail.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(detail);
            row.Pressed += () => { selected = slot; Refresh(); };
        }
        if (remember != null) navigation.Add(remember);
        Refresh();
        // Mouse users don't grab focus on open. Reveal the destination after the scroll range is laid out.
        if (selected != null) scroll?.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, rows[selected]);
        PopupNavigation.Bind(popup, panel, () => selected != null ? rows[selected] : disposable ?? navigation.FirstOrDefault() ?? panel.NoButton);
    }
}
