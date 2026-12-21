using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.RunComparisonScreen;

namespace Seedline;

internal sealed class RunPickerRows
{
    private string? previousDate;
    private readonly List<Control> portraits = [], days = [], outcomes = [];
    private readonly List<Control>[] clock = [[], []], durations = [[], [], []];
    private readonly List<Control> years = [];
    private readonly DateTime today = DateTime.Today;
    private bool showYears;

    private readonly Dictionary<List<Control>, (int Count, float Width)> aligned = new();

    internal static string? ModeLabel(GameMode mode) => mode == GameMode.Dread ? NoticeText.ComparisonLabel("PickerDread", "Dread") : null;

    internal static string ProfileName(int profile) => NoticeText.Comparison("Profile {0}", profile);

    internal static TextureRect ProfileBadge(int profile, int size = 28)
    {
        var icon = (profile - 1) % ProfileSlots.NativeCount + 1;
        var badge = Icon(GD.Load<Texture2D>(ImageHelper.GetImagePath($"ui/profile/profile_icon_{icon}.png")), ProfileName(profile));
        badge.Name = "ProfileBadge";
        badge.MouseFilter = Control.MouseFilterEnum.Ignore;
        badge.Size = new(size, size);
        if (profile > ProfileSlots.NativeCount)
        {
            // Cover the native icon's Roman numeral with the actual slot number.
            var number = Text(profile.ToString(CultureInfo.InvariantCulture), size * 3 / 5, Colors.White, localizeFont: false);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;
            var plate = new StyleBoxFlat { BgColor = new Color("101624") };
            plate.SetCornerRadiusAll(size / 7);
            number.AddThemeStyleboxOverride("normal", plate);
            badge.AddChild(number);
            number.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            number.OffsetLeft = number.OffsetTop = size / 4;
        }
        return badge;
    }

    internal static string AccessibleName(string date, SavedRun run, string? details = null)
    {
        // Keep the visible clock compact but distinguish runs started in the same minute.
        var name = $"{date}:{LocalStart(run.History):ss}";
        if (details != null) name += $" · {details}";
        name += $" · {NoticeText.Comparison("Duration")} {RunDuration(run)}";
        if (ModeLabel(run.History.GameMode) is { } label) name += $" · {label}";
        return run.HistoryId.Profile == 0 ? name : $"{name} · {ProfileName(run.HistoryId.Profile)}";
    }

    internal static void AddProfile(HBoxContainer row, SavedRun run)
    {
        var profile = run.HistoryId.Profile;
        if (profile == 0) return;
        row.AddChild(ProfileBadge(profile));
    }

    private void AddYear(Label prefix, DateTime start)
    {
        if (!showYears && NeedsYear(start, today))
        {
            showYears = true;
            foreach (var earlier in years) earlier.Show();
        }
        prefix.Visible = showYears;
        years.Add(prefix);
    }

    internal void Align()
    {
        List<Control>[] columns = [portraits, years, days, .. clock, outcomes, .. durations];
        foreach (var cells in columns)
        {
            var (previous, width) = aligned.GetValueOrDefault(cells);
            var widest = width;
            for (var i = previous; i < cells.Count; i++)
                widest = Math.Max(widest, cells[i].GetCombinedMinimumSize().X);
            for (var i = widest > width ? 0 : previous; i < cells.Count; i++)
                cells[i].CustomMinimumSize = new(widest, cells[i].CustomMinimumSize.Y);
            aligned[cells] = (cells.Count, widest);
        }
    }

    internal void Add(RunPicker picker, SavedRun run, int index, bool disabled, Color accent, Label? note = null)
    {
        var start = LocalStart(run.History);
        var date = start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var name = AccessibleName(date, run, Result(run.History));
        var details = picker.AddOption(index, name, disabled, accent, note);
        Control portrait = CharacterIcon(run.History) is { } character ? Icon(character, "") : new Control();
        portrait.Name = "Character";
        details.AddChild(portrait);
        portraits.Add(portrait);
        var dateCell = Row(0);
        dateCell.Name = "RunDate";
        details.AddChild(dateCell);
        var year = date[..5]; // Include the separator in the reserved prefix.
        var color = new Color("ede7d9");
        var prefix = Text(previousDate?.StartsWith(year, StringComparison.Ordinal) == true ? "" : year, 22, color);
        prefix.Name = "Year";
        dateCell.AddChild(prefix);
        AddYear(prefix, start);
        var day = Text(previousDate == date[..10] ? "" : date[5..10], 22, color);
        day.Name = "MonthDay";
        dateCell.AddChild(day);
        days.Add(day);
        previousDate = date[..10];
        var timestamp = MenuTime(date[10..], 22, color, clock);
        dateCell.AddChild(timestamp);
        details.AddChild(AscensionBadge(run.History.Ascension.ToString()));
        var outcome = Row(details.GetThemeConstant("separation"));
        outcome.Name = "Outcome";
        details.AddChild(outcome);
        outcomes.Add(outcome);
        Summary(run, color, details, outcome: outcome, duration: durations);
    }
}
