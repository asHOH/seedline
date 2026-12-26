namespace Seedline;

internal sealed record RewardFloorLinks(RunComparisonPair Pair, RoomRun Left, RoomRun Right,
    Func<int, int, int, bool>? Visible = null);

// One saved-history view. All panels share the same recorded offers.
internal sealed class HistorySelection
{
    internal SavedRun Left { get; }
    internal SavedRun? Right { get; }
    internal RunComparisonData.RouteColumn[][] Columns { get; }
    internal RewardFloorLinks? RewardFloors { get; }
    internal Lazy<DecisionComparison.Line[]>? Decisions { get; }
    private readonly ILookup<(int Act, int Point), string>[] matches;

    internal HistorySelection(SavedRun left, SavedRun? right, DecisionComparison reader)
    {
        Left = left;
        Right = right;
        Columns = Enumerable.Range(0, Math.Max(left.History.MapPointHistory.Count, right?.History.MapPointHistory.Count ?? 0))
            .Select(act => RunComparisonData.RouteColumns(left.View, right?.View, act)).ToArray();
        if (right == null)
        {
            matches = [RunComparisonData.HoverMatches(left.Json, left.Records)];
            return;
        }

        var pair = new RunComparisonPair(left.ComparisonSide(), right.ComparisonSide());
        RewardFloors = new(pair, left.Room, right.Room);
        matches = [RunComparisonData.HoverMatches(left.Json, pair.LeftRecords, pair.Rewards),
            RunComparisonData.HoverMatches(right.Json, pair.RightRecords, pair.Rewards)];
        if (Columns.FirstOrDefault() is { Length: > 0 })
            Decisions = new(() => reader.Compare(left.Json, right.Json, pair, Columns));
    }

    internal IEnumerable<string> HoverMatches(int side, int act, int point) => matches[side][(act, point)];
}
