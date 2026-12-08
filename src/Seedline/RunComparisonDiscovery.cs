using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Runs;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    // A visit owns the catalog and search progress; only an open screen schedules reads.
    // Stable option IDs are independent of when the selected history was first opened.
    private sealed class Catalog
    {
        internal RunHistory? Selected;
        internal readonly List<SavedRun> Runs = [];
        private readonly Dictionary<string, int> known = [];
        private readonly List<int> checkedFiles = [];
        private readonly Dictionary<int, PartnerSearch> searches = [];
        internal bool Complete => files != null && checkedFiles.Count == files.Length;

        internal PartnerSearch SearchFor(int id)
        {
            if (!searches.TryGetValue(id, out var search)) searches.Add(id, search = new(Runs[id].Setup));
            return search;
        }
        private string[]? files;
        internal int FileCount => (files ??= SaveManager.Instance.GetAllRunHistoryNames().OrderDescending().ToArray()).Length;

        internal int Remember(SavedRun run)
        {
            var name = $"{run.History.StartTime}.run";
            if (known.TryGetValue(name, out var id)) return id;
            known.Add(name, id = Runs.Count);
            Runs.Add(run);
            return id;
        }

        // Each cursor visits filenames newest first, including failed reads and non-Seedline runs.
        internal int Read(int position)
        {
            if (position < checkedFiles.Count) return checkedFiles[position];
            var file = files![position];
            var id = known.TryGetValue(file, out var existing) ? existing :
                LoadInspectable(file) is { } run ? Remember(run) : -1;
            checkedFiles.Add(id);
            return id;
        }
    }

    private sealed class PartnerSearch(RunComparisonData.Setup setup)
    {
        private int cursor;
        internal int? Result { get; private set; }

        internal void Advance(Catalog catalog, int selected, long started)
        {
            var count = catalog.FileCount;
            while (Result == null && cursor < count)
            {
                var id = catalog.Read(cursor);
                cursor++;
                if (id >= 0 && id != selected && RunComparisonData.Problems(setup, catalog.Runs[id].Setup).Length == 0)
                    Result = id;
                if (Stopwatch.GetElapsedTime(started) >= discoveryBudget) break;
            }
            if (cursor == count) Result ??= SingleRun;
        }
    }

    // A native one-shot timer runs at most one slice per idle frame. It belongs to the
    // overlay, so closing the screen (or a failed slice) cannot leave callbacks running.
    private readonly Godot.Timer discovery = new() { WaitTime = .001, OneShot = true };

    private readonly Label loading = Text(Comparison("Finding runs…"), 21, Muted);
    private bool rendered, autoPair = true;
    private int menuCursor;
    private MenuColumns menuColumns = new();
    private static readonly TimeSpan discoveryBudget = TimeSpan.FromMilliseconds(4);

    private void Discover()
    {
        var started = Stopwatch.GetTimestamp();
        var count = catalog.FileCount;
        var picker = left.Menu.Visible ? left : right.Menu.Visible ? right : null;
        if (picker != null)
        {
            var opposite = picker == left ? right.Selected : left.Selected;
            var added = false;
            var reveal = false;
            while (menuCursor < count)
            {
                var id = catalog.Read(menuCursor);
                menuCursor++;
                if (id >= 0)
                {
                    AddHistoryRow(picker, runs[id], id, id == opposite, picker == left ? Gold : Blue,
                        runs.ElementAtOrDefault(opposite)?.History.GameMode, menuColumns);
                    added = true;
                    reveal |= id == picker.Selected;
                }
                if (Stopwatch.GetElapsedTime(started) >= discoveryBudget) break;
            }
            if (added)
            {
                menuColumns.Align();
                picker.OpenMenu(root.Size.Y / 2, revealSelection: reveal && !picker.HasNavigated);
            }
            FinishSlice(menuCursor < count);
            return;
        }

        var search = catalog.SearchFor(left.Selected);
        if (autoPair) search.Advance(catalog, left.Selected, started);
        if (!rendered || (autoPair && search.Result is >= 0 && right.Selected != search.Result))
        {
            right.Select(search.Result ?? SingleRun);
            Refresh();
            rendered = true;
        }
        left.Disabled = right.Disabled = catalog.Complete && runs.Count == 1;
        FinishSlice(autoPair && search.Result == null);
    }

    private void FinishSlice(bool more)
    {
        loading.Visible = more;
        if (more) discovery.Start();
    }
}
