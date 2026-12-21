using System.Text.Json.Nodes;

namespace Seedline;

// One history selection or live map refresh. Keep the original records for offer
// identity, and project only the act needed for a whole-visit comparison.
internal sealed class RunComparisonPair(RunComparisonPair.Side left, RunComparisonPair.Side right)
{
    internal sealed class Side(JsonObject? records, Func<int, RoomComparison> project)
    {
        internal JsonObject? Records { get; } = records;
        private readonly Dictionary<int, RoomComparison> acts = [];

        internal RoomComparison Act(int act)
        {
            if (!acts.TryGetValue(act, out var rooms)) acts.Add(act, rooms = project(act));
            return rooms;
        }

        internal static Side History(JsonObject history, JsonObject? records) =>
            new(records, act => RoomComparison.FromHistory(history, records, act));
    }

    private RewardCorrespondence? rewards;
    internal JsonObject? LeftRecords => left.Records;
    internal JsonObject? RightRecords => right.Records;

    internal RewardCorrespondence Rewards => rewards ??= new(left.Records, right.Records);

    internal VisitAgreement CompareVisit(int act, int a, int b) =>
        left.Act(act).Compare(a, right.Act(act), b);
}
