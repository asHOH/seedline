using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    // A visit owns the catalog and search progress; only an open screen schedules reads.
    // Stable option IDs are independent of when the selected history was first opened.
    private sealed class Catalog
    {
        internal SavedRun? Selected;
        internal readonly List<SavedRun> Runs = [];
        private readonly Dictionary<(SavedRun Left, SavedRun? Right, int? FloorA, int? FloorB), RunComparisonInventory.View> inventories = [];

        internal RunComparisonInventory.View Inventory(SavedRun a, SavedRun? b, SelectedRoom? room)
        {
            var key = (a, b, room?.FloorA, room?.FloorB);
            if (inventories.TryGetValue(key, out var view)) return view;
            if (b != null && inventories.TryGetValue((b, a, room?.FloorB, room?.FloorA), out var reverse))
                return inventories[key] = reverse.Swap();
            return inventories[key] = room == null ? a.Inventory.Final(b?.Inventory)
                : a.Inventory.AtEntry(a.Entry(room.FloorA), b?.Inventory, b?.Entry(room.FloorB));
        }
        private readonly Dictionary<string, int> known = [];
        private readonly List<int> checkedFiles = [];
        private readonly Dictionary<int, PartnerSearch> searches = [];
        internal int? KnownPartner(int id) => searches.GetValueOrDefault(id)?.Result;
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
            var name = run.HistoryId.FileName;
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

        internal bool IsPartner(Catalog catalog, int selected, int candidate) =>
            candidate >= 0 && candidate != selected && RunComparisonData.Problems(setup, catalog.Runs[candidate].Setup).Length == 0;

        internal void Advance(Catalog catalog, int selected, long started)
        {
            var count = catalog.FileCount;
            while (Result == null && cursor < count)
            {
                var id = catalog.Read(cursor);
                cursor++;
                if (IsPartner(catalog, selected, id)) Result = id;
                if (Stopwatch.GetElapsedTime(started) >= discoveryBudget) break;
            }
            if (cursor == count) Result ??= SingleRun;
        }
    }

    // A native one-shot timer runs at most one slice per idle frame. It belongs to the
    // overlay, so closing the screen (or a failed slice) cannot leave callbacks running.
    internal sealed partial class ViewWork : Godot.Timer
    {
        internal System.Collections.IEnumerator? Routes, Inventory;
        internal bool Building => Routes != null || Inventory != null;
        private ulong renderFrame;
        private TimeSpan spent;

        internal void RenderSlice(long started)
        {
            // Input and the idle timer can both run in the same process frame.
            var frame = Engine.GetProcessFrames();
            if (renderFrame != frame) { renderFrame = frame; spent = TimeSpan.Zero; }
            while (Building && spent + Stopwatch.GetElapsedTime(started) < renderBudget)
            {
                if (Routes != null)
                {
                    if (!Routes.MoveNext()) Routes = null;
                }
                else if (!Inventory!.MoveNext()) Inventory = null;
            }
            spent += Stopwatch.GetElapsedTime(started);
        }
    }

    private readonly ViewWork work = new() { Name = "ComparisonWork", WaitTime = .001, OneShot = true };

    private readonly Label loading = Text(Comparison("Finding runs…"), 21, Muted);
    private bool rendered, autoPair = true;
    private readonly Stopwatch searchTime = new();
    private sealed class MenuScan
    {
        internal int Cursor;
        internal readonly RunPickerRows Rows = new();
    }

    private readonly MenuScan leftScan = new();
    private MenuScan rightScan = new();
    private const int PageSize = 20;
    private int leftRemaining = PageSize;
    private Godot.Button? showMore;
    private static readonly TimeSpan discoveryBudget = TimeSpan.FromMilliseconds(4);
    private static readonly TimeSpan renderBudget = TimeSpan.FromMilliseconds(8);
    private bool renderTurn;

    private void Discover()
    {
        var started = Stopwatch.GetTimestamp();
        var picker = left.Menu.Visible ? left : right.Menu.Visible ? right : null;
        var search = catalog.SearchFor(left.Selected);
        var scan = picker == left ? leftScan : rightScan;
        bool MenuNeedsWork() => scan.Cursor < catalog.FileCount && !(picker == left && showMore is { Disabled: false });
        var searching = picker != null ? MenuNeedsWork() : autoPair && search.Result == null;
        if (work.Building && (!searching || renderTurn))
        {
            renderTurn = false;
            work.RenderSlice(started);
            FinishSlice(searching);
            return;
        }
        renderTurn = true;
        if (picker != null)
        {
            var opposite = picker == left ? right.Selected : left.Selected;
            var added = false;
            var reveal = false;
            while (MenuNeedsWork())
            {
                var id = catalog.Read(scan.Cursor);
                // Peek past a full page: only offer another page if an inspectable run exists.
                if (picker == left && id >= 0 && leftRemaining == 0)
                {
                    if (showMore == null)
                    {
                        showMore = Button(Comparison("Show more"), "ShowMore");
                        left.Rows.AddChild(showMore);
                        showMore.Pressed += () =>
                        {
                            leftRemaining = PageSize;
                            showMore.Disabled = true;
                            work.Start();
                        };
                    }
                    showMore.Disabled = false;
                    break;
                }
                scan.Cursor++;
                if (picker == left ? id >= 0 : search.IsPartner(catalog, left.Selected, id))
                {
                    scan.Rows.Add(picker, runs[id], id, id == opposite, picker == left ? Gold : Blue);
                    if (picker == left) leftRemaining--;
                    added = true;
                    reveal |= id == picker.Selected;
                }
                if (Stopwatch.GetElapsedTime(started) >= discoveryBudget) break;
            }
            if (picker == left && showMore != null)
            {
                if (scan.Cursor == catalog.FileCount)
                {
                    left.Rows.RemoveChild(showMore);
                    showMore.QueueFree();
                    showMore = null;
                }
                else if (added) left.Rows.MoveChild(showMore, -1);
            }
            if (added)
            {
                scan.Rows.Align();
                picker.OpenMenu(root.Size.Y / 2, revealSelection: picker == right && reveal);
            }
            FinishSlice(MenuNeedsWork());
            return;
        }

        if (autoPair) search.Advance(catalog, left.Selected, started);
        if (!rendered || (autoPair && search.Result is >= 0 && right.Selected != search.Result))
        {
            if (autoPair) right.Select(search.Result ?? SingleRun);
            RefreshView();
            rendered = true;
            work.RenderSlice(started);
        }
        left.Disabled = right.Disabled = catalog.Complete && runs.Count == 1;
        FinishSlice(autoPair && search.Result == null);
    }

    private void FinishSlice(bool more)
    {
        if (more) searchTime.Start();
        else searchTime.Reset();
        loading.Visible = searchTime.Elapsed >= TimeSpan.FromSeconds(1);
        if (more || work.Building) work.Start();
    }

    private void ResetSearchNotice()
    {
        searchTime.Reset();
        loading.Hide();
    }
}
