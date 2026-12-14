using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal enum HistorySource { Personal, Imported }

internal readonly record struct HistoryFile(HistorySource Source, string Name)
{
    internal static HistoryFile Personal(string name) => new(HistorySource.Personal, name);
}

// Keep StartTime and Alias readable from older live-map preferences. A renamed
// personal file is still personal, even if its name looks like an import.
internal sealed record HistoryId(long StartTime, string? Alias,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HistorySource Source = HistorySource.Personal)
{
    internal static HistoryId From(long stamp, HistoryFile? file = null) =>
        new(stamp, file?.Name == $"{stamp}.run" ? null : file?.Name, file?.Source ?? HistorySource.Personal);

    internal HistoryFile File => new(Source, Alias ?? $"{StartTime}.run");
}

// Only the personal reader touches the game's history manager. Neither the
// catalog nor replay needs a write operation or a path to another library.
internal sealed class HistoryLibrary(HistoryLibrary.Reader personal, HistoryLibrary.Reader? imported = null)
{
    internal sealed record Reader(Func<IEnumerable<string>> Names, Func<string, RunHistory?> Read);

    internal static readonly HistoryLibrary Current = new(new Reader(
        () => SaveManager.Instance.GetAllRunHistoryNames(),
        name => SaveManager.Instance.LoadRunHistory(name) is { Success: true } result ? result.SaveData : null));

    private Reader? For(HistorySource source) => source switch
    {
        HistorySource.Personal => personal,
        HistorySource.Imported => imported,
        _ => null
    };

    internal IEnumerable<HistoryFile> Files(HistorySource source) =>
        (For(source)?.Names() ?? []).OrderDescending(StringComparer.Ordinal).Select(name => new HistoryFile(source, name));

    // A preference can outlive the source or the file. Never resolve an alias
    // supplied by a preference outside the selected reader's own listing.
    internal RunHistory? Load(HistoryFile file, long? expectedStart = null)
    {
        if (For(file.Source) is not { } reader) return null;
        if (expectedStart != null && !reader.Names().Contains(file.Name, StringComparer.Ordinal)) return null;
        var run = reader.Read(file.Name);
        return expectedStart == null || run?.StartTime == expectedStart ? run : null;
    }
}
