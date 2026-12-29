using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    internal readonly record struct RouteAgreement(Rate Composition, Rate Order)
    {
        internal static RouteAgreement Measure(JsonObject left, JsonObject right, RunComparisonData.RouteColumn[][] columns)
        {
            Rate composition = default, order = default;
            for (int act = 0; act < columns.Length; act++)
            {
                var visits = new List<(string A, string B)>();
                foreach (var column in columns[act])
                {
                    if (column.A is not int i || column.B is not int j) continue;

                    // Use the original visit indices, not the padded column or the room a ? became.
                    var a = (string?)left["map_point_history"]![act]![i]!["map_point_type"];
                    var b = (string?)right["map_point_history"]![act]![j]!["map_point_type"];
                    if (a is null or "unassigned" || b is null or "unassigned") continue;
                    // Matching landmarks can occupy different branches.
                    if (a == b && (a is "ancient" or "boss" or "treasure" ||
                        a == "monster" && i == 1 && j == 1 || a == "rest_site" && column.PreBossFire))
                        continue;
                    visits.Add((a, b));
                }

                var types = visits.Select(v => v.A).Intersect(visits.Select(v => v.B)).ToArray();
                int matches = types.Sum(t => Math.Min(visits.Count(v => v.A == t), visits.Count(v => v.B == t)));
                composition = new(composition.Matches + matches, composition.Total + visits.Count);
                if (types.Length >= 2)
                    order = new(order.Matches + InOrder(visits), order.Total + matches);
            }
            return new(composition, order);
        }

        // Longest common subsequence. With repeated symbols, pairing the first available
        // copies can miss a longer match. Each cell compares two prefixes of this act.
        private static int InOrder(List<(string A, string B)> visits)
        {
            int count = visits.Count;
            var lengths = new int[count + 1, count + 1];
            for (int i = 1; i <= count; i++)
                for (int j = 1; j <= count; j++)
                    lengths[i, j] = visits[i - 1].A == visits[j - 1].B
                        ? lengths[i - 1, j - 1] + 1
                        : Math.Max(lengths[i - 1, j], lengths[i, j - 1]);
            return lengths[count, count];
        }
    }
}
