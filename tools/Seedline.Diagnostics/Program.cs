using System.IO.Compression;
using System.Text.Json;
using Seedline.Diagnostics;

const string usage = """
    Seedline.Diagnostics REPORT.zip [--left RUN --right RUN] [--floor N | --floors LEFT RIGHT]
    Seedline.Diagnostics REPORT.zip --list
    RUN is a start time or run ID. Floors start at 1. Comparison ZIPs default to the displayed pair.
    """;
if (args is [] or ["--help"])
{
    Console.WriteLine(usage);
    return args.Length == 0 ? 2 : 0;
}
try
{
    using var zip = ZipFile.OpenRead(args[0]);
    if (args is [_, "--list"])
    {
        foreach (var run in ReportReader.Histories(zip, Console.Error.WriteLine))
            Console.WriteLine($"{run.Start}  {run.Id?.ToString() ?? "-"}  {run.Seed}  {run.Character}  A{run.Ascension}");
        return 0;
    }

    string? left = null, right = null;
    int? a = null, b = null;
    int Floor(string value) => int.TryParse(value, out var n) && n > 0 ? n : throw new ArgumentException(usage);
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--left" when left == null && i + 1 < args.Length: left = args[++i]; break;
            case "--right" when right == null && i + 1 < args.Length: right = args[++i]; break;
            case "--floor" when a == null && i + 1 < args.Length: a = b = Floor(args[++i]); break;
            case "--floors" when a == null && i + 2 < args.Length: a = Floor(args[++i]); b = Floor(args[++i]); break;
            default: throw new ArgumentException(usage);
        }
    }
    var report = ReportReader.Load(zip, left, right, a, b);
    foreach (var line in Analysis.Describe(report)) Console.WriteLine(line);
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or JsonException or ArgumentException
    or InvalidOperationException or FormatException or OverflowException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Cannot analyze report. {error.Message}");
    return 2;
}
