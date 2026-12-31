using System.Diagnostics;
using Godot;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    // A visit owns the catalog and search progress; only an open screen schedules reads.
    // Stable option IDs are independent of when the selected history was first opened.
    private sealed class Catalog
    {
        internal SavedRun? Selected;
        internal ReplayProfiles? Profiles;
        internal readonly List<SavedRun> Runs = [];
        private readonly Dictionary<(SavedRun Left, SavedRun? Right, int? FloorA, int? FloorB), RunComparisonInventory.View> inventories = [];

        internal RunComparisonInventory.View Inventory(SavedRun a, SavedRun? b, SelectedRoom? room, RewardCorrespondence? rewards)
        {
            var key = (a, b, room?.FloorA, room?.FloorB);
            if (inventories.TryGetValue(key, out var view)) return view;
            if (b != null && inventories.TryGetValue((b, a, room?.FloorB, room?.FloorA), out var reverse))
                return inventories[key] = reverse.Swap();
            return inventories[key] = room == null ? a.Inventory.Final(b?.Inventory, rewards)
                : a.Inventory.AtEntry(a.Entry(room.FloorA), b?.Inventory, b?.Entry(room.FloorB), rewards);
        }
        private readonly Dictionary<HistoryFile, int> known = [];
        private readonly Dictionary<HistoryFile, string> seeds = [];
        private readonly Func<HistoryFile, HistoryLibrary.SeedHint?>? readHint = HistoryLibrary.PersonalHints();
        private readonly Dictionary<int, PartnerSearch> searches = [];
        internal int? KnownPartner(int id) => searches.GetValueOrDefault(id)?.Result;
        internal bool Complete => files != null && known.Count == files.Length;

        internal void BeginInspection()
        {
            // Even a successful match or an unfinished scan can have skipped a newer unreadable file.
            foreach (var (id, search) in searches)
                if (search.RetryOnOpen) searches.Remove(id);
        }

        internal PartnerSearch SearchFor(int id)
        {
            if (!searches.TryGetValue(id, out var search)) searches.Add(id, search = new(Runs[id].Setup));
            return search;
        }
        private HistoryFile[]? files;
        internal int FileCount => (files ??= HistoryLibrary.Current.Files().ToArray()).Length;

        internal int Remember(SavedRun run)
        {
            var file = run.HistoryId.File;
            if (known.TryGetValue(file, out var id) && id >= 0) return id;
            known[file] = id = Runs.Count;
            Runs.Add(run);
            return id;
        }

        // Both partner searches can skip other seeds. Keep them available for the left picker.
        internal int? Read(int position, string? partnerSeed = null)
        {
            var file = files![position];
            if (known.TryGetValue(file, out var id)) return id;
            if (partnerSeed != null)
            {
                if (!seeds.TryGetValue(file, out var seed) && readHint?.Invoke(file) is { } hint)
                {
                    if (!hint.Marked) return known[file] = -1;
                    seeds[file] = seed = hint.Seed!;
                }
                if (seed != null && seed != partnerSeed) return -1;
            }
            // Only a successful read can establish that a history is ineligible.
            var run = HistoryLibrary.Current.LoadInspectable(file, out var unavailable);
            if (unavailable) return null;
            return run != null ? Remember(run) : known[file] = -1;
        }
    }

    private sealed class PartnerSearch(RunComparisonData.Setup setup)
    {
        private int cursor;
        private int? newestCopy;
        internal int? Result { get; private set; }
        internal bool RetryOnOpen { get; private set; }

        internal bool IsPartner(Catalog catalog, int selected, int candidate) =>
            candidate >= 0 && candidate != selected && RunComparisonData.Problems(setup, catalog.Runs[candidate].Setup).Length == 0;

        internal void Advance(Catalog catalog, int selected, long started)
        {
            var fork = catalog.Runs[selected];
            if (fork.Records?["replay_source"] is { } link)
            {
                // An unavailable ending must not fall through to the newest same-seed run.
                Result = SingleRun;
                // The profiles named by an imported fork belong to the sender.
                if (fork.HistoryId.Source != HistorySource.Personal) return;
                var parent = FloorReplay.Parent(link, fork.HistoryId.Profile, out var unavailable);
                RetryOnOpen = unavailable;
                if (parent == null) return;
                var id = catalog.Remember(parent);
                if (FloorReplay.MatchesParent(catalog.Runs[id], link) && IsPartner(catalog, selected, id)) Result = id;
                return;
            }
            var count = catalog.FileCount;
            while (Result == null && cursor < count)
            {
                if (catalog.Read(cursor++, setup.Seed) is not int id) RetryOnOpen = true;
                else if (IsPartner(catalog, selected, id))
                {
                    if (fork.IsSharedCopyOf(catalog.Runs[id])) newestCopy ??= id;
                    else Result = id;
                }
                if (Stopwatch.GetElapsedTime(started) >= discoveryBudget) break;
            }
            if (cursor == count) Result ??= newestCopy ?? SingleRun;
        }
    }

    // A native one-shot timer runs at most one slice per idle frame. It belongs to the
    // overlay, so closing the screen (or a failed slice) cannot leave callbacks running.
    internal sealed partial class ViewWork : Godot.Timer
    {
        internal System.Collections.IEnumerator? Routes, Inventory;
        private bool inventoryVisible;
        private TimeSpan spent;
        internal bool Building => Routes != null || inventoryVisible && Inventory != null;

        internal void ShowInventory(bool visible)
        {
            inventoryVisible = visible;
            // Routes can switch tabs mid-slice. Resume on the timer, after any new floor is selected.
            if (visible && Inventory != null && Routes == null) Start();
        }

        // Input and the idle timer can have different process-frame numbers before the same draw.
        internal void BeginDraw() => spent = TimeSpan.Zero;
        internal void RenderSlice(long started)
        {
            if (!DisplayServer.WindowCanDraw()) BeginDraw();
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
    private static readonly TimeSpan renderBudget = TimeSpan.FromMilliseconds(12);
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
                var id = catalog.Read(scan.Cursor, picker == left ? null : runs[left.Selected].History.Seed) ?? -1;
                // Peek past a full page: only offer another page if an inspectable run exists.
                if (picker == left && id >= 0 && leftRemaining == 0)
                {
                    if (showMore == null)
                    {
                        showMore = Button(Comparison("Show more"), "ShowMore", Gold);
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

        DiscoverPartner(search, started);
    }

    private void ChooseLeft()
    {
        var started = Stopwatch.GetTimestamp();
        var search = catalog.SearchFor(left.Selected);
        if (search.IsPartner(catalog, left.Selected, right.Selected))
        {
            Refresh();
            return;
        }

        // Reset the old inventory before scroll changes can cancel the new search.
        scroll.ScrollVertical = 0;
        autoPair = true;
        rendered = false;
        DiscoverPartner(search, started);
    }

    private void DiscoverPartner(PartnerSearch search, long started)
    {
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
