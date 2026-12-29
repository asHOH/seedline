using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    internal readonly record struct RouteAgreement(Rate Composition, Rate Order, double? Score)
    {
        internal static RouteAgreement Measure(JsonObject left, JsonObject right, RunComparisonData.RouteColumn[][] columns)
        {
            Rate composition = default, order = default;
            double credit = 0;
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
                credit += matches;
                if (types.Length < 2) continue;

                int inOrder = InOrder(visits);
                order = new(order.Matches + inOrder, order.Total + matches);
                int moved = matches - inOrder;
                if (moved == 0) continue;

                // An adjacent exchange costs half a visit. Normalize extra displacement
                // by the span of the matches in this act, never by the whole run.
                int distance = MinimumDistance(visits);
                credit -= (moved + (double)(distance - moved) / (matches - 1)) / 2;
            }
            // Pool unrounded credit so every comparable visit has the same weight.
            return new(composition, order, composition.Total == 0 ? null : credit / composition.Total);
        }

        // Dropping surplus copies can give a different optimum from the longest common
        // subsequence. At each boundary between retained visits, the prefix imbalance
        // counts how many copies of each symbol must cross it. Summing over boundaries
        // gives the total displacement, counting both directions of each exchange.
        private static int MinimumDistance(List<(string A, string B)> visits)
        {
            var symbols = visits.Select(v => v.A).Union(visits.Select(v => v.B)).ToArray();
            var surplus = symbols.ToDictionary(t => t, t => visits.Count(v => v.A == t) - visits.Count(v => v.B == t));
            var balance = symbols.ToDictionary(t => t, _ => 0);
            var memo = new Dictionary<(int, int, string), int>();
            return Search(0, 0);

            int Search(int i, int j)
            {
                if (i == visits.Count && j == visits.Count)
                    return surplus.Values.All(n => n == 0) ? 0 : int.MaxValue;

                // The two cursors and remaining surplus determine both retained prefixes' counts.
                var key = (i, j, string.Join(',', surplus.Values));
                if (memo.TryGetValue(key, out int best)) return best;
                best = int.MaxValue;
                if (i < visits.Count && surplus[visits[i].A] > 0)
                {
                    surplus[visits[i].A]--;
                    best = Search(i + 1, j);
                    surplus[visits[i].A]++;
                }
                if (j < visits.Count && surplus[visits[j].B] < 0)
                {
                    surplus[visits[j].B]++;
                    best = Math.Min(best, Search(i, j + 1));
                    surplus[visits[j].B]--;
                }
                if (i < visits.Count && j < visits.Count)
                {
                    balance[visits[i].A]++;
                    balance[visits[j].B]--;
                    int rest = Search(i + 1, j + 1);
                    if (rest != int.MaxValue)
                        best = Math.Min(best, rest + balance.Values.Sum(Math.Abs) / 2);
                    balance[visits[i].A]--;
                    balance[visits[j].B]++;
                }
                return memo[key] = best;
            }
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
