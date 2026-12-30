using System.Globalization;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.NoticeText;

namespace Seedline;

internal static class RunFormat
{
    internal static (string? Build, string? Version) CompatibilityWarnings(RunComparisonData.Setup setup, JsonObject? records, SavedRun? partner)
    {
        if (partner == null) return default;
        var versions = RunComparisonData.MismatchedRecordVersions(records, partner.Records);
        return (setup.Build.Complete && partner.Setup.Build.Complete ? null : Comparison("Game build unverified"),
            versions == null ? null : Comparison("Seedline version mismatch ({0})", versions));
    }

    internal static string Result(RunHistory h) => Comparison(h.Win ? "Victory" : h.WasAbandoned ? "Abandoned" : "Defeat");
    internal static DateTime LocalStart(RunHistory h) => DateTimeOffset.FromUnixTimeSeconds(h.StartTime).LocalDateTime;
    internal static bool NeedsYear(DateTime start, DateTime today) =>
        start.Year < today.Year && start.Date <= today.AddMonths(-11);

    internal static bool ShowYear(SavedRun first, SavedRun? second)
    {
        var today = DateTime.Today;
        return NeedsYear(LocalStart(first.History), today) || (second != null && NeedsYear(LocalStart(second.History), today));
    }

    internal static string FormatDate(RunHistory h, bool? showYear = null) => FormatDate(LocalStart(h), showYear);

    internal static string FormatDate(DateTime start, bool? showYear = null) =>
        start.ToString((showYear ?? NeedsYear(start, DateTime.Today)) ? "yyyy-MM-dd HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);

    internal static string ReloadLabel(int count) => count == 0 ? "NoSL" : $"SL {count}";

    internal static string FloorDuration(double? seconds)
    {
        if (seconds == null) return "–";
        var whole = (long)Math.Round(seconds.Value, MidpointRounding.AwayFromZero);
        if (whole == 0 && seconds > 0) return "<1";
        return whole < 60 ? whole.ToString(CultureInfo.InvariantCulture) : $"{whole / 60}:{whole % 60:00}";
    }

    internal static string RunDuration(SavedRun run)
    {
        var record = run.Records;
        var ms = (long?)record?["elapsed_ms"] ?? (long?)record?["run_time_ds"] * 100;
        var duration = ms.HasValue ? TimeSpan.FromMilliseconds(ms.Value) : TimeSpan.FromSeconds(run.History.RunTime);
        var hours = duration.Ticks / TimeSpan.TicksPerHour;
        var remainder = duration.ToString(ms.HasValue ? @"mm\:ss\.f" : @"mm\:ss");
        return $"{hours}:{remainder}";
    }

    internal static string? ModeLabel(GameMode mode) => mode == GameMode.Dread ? ComparisonLabel("PickerDread", "Dread") : null;

    internal static string ProfileName(int profile) => Comparison("Profile {0}", profile);

    internal static string? SourceLabel(SavedRun run) => run.HistoryId switch
    {
        { Source: HistorySource.Imported } => Comparison("Imported"),
        { Profile: 0 } => null,
        var id => ProfileName(id.Profile)
    };

    internal static string AccessibleName(string date, SavedRun run, string? details = null)
    {
        // Keep the visible clock compact but distinguish runs started in the same minute.
        var name = $"{date}:{LocalStart(run.History):ss}";
        if (details != null) name += $" · {details}";
        name += $" · {Comparison("Duration")} {RunDuration(run)}";
        if (ModeLabel(run.History.GameMode) is { } label) name += $" · {label}";
        return SourceLabel(run) is { } source ? $"{name} · {source}" : name;
    }
}
