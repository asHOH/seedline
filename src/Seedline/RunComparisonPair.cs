using System.Text.Json.Nodes;

namespace Seedline;

// Keep the same offer objects as the room panels for one history selection or live map refresh.
internal sealed class RunComparisonPair(JsonObject? leftRecords, JsonObject? rightRecords)
{
    private RewardCorrespondence? rewards;
    internal JsonObject? LeftRecords => leftRecords;
    internal JsonObject? RightRecords => rightRecords;
    internal RewardCorrespondence Rewards => rewards ??= new(leftRecords, rightRecords);
}
