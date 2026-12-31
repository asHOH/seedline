using Godot;
using static Seedline.ComparisonUi;
using static Seedline.RunFormat;
using static Seedline.RunSummary;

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
        var date = FormatDate(start, showYear: true);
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
        var color = ButtonText;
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
        AddSummary(run, color, details, outcome: outcome, duration: durations);
    }
}
