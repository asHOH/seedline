using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    // A reward can appear in a belt change, a drop check and a shared draw.
    // Keep compound belt actions together, then let checks, pairs and extras
    // claim the remaining actions in that order, before linking potion traces.
    private sealed class PotionRows(DecisionComparison comparison, RewardCorrespondence links, List<Line> rows)
    {
        private readonly HashSet<JsonObject> shown = [];
        private readonly Dictionary<(JsonObject, JsonObject), (Line Row, bool Belt)> pickups = [];
        private readonly List<(JsonObject Item, Line Row)> extras = [];

        internal void Compare(Observation a, Observation b)
        {
            // The same potion in both fights may belong to different draws.
            var shifted = a.PotionItem is { } left && b.PotionItem is { } right &&
                (links.Item(left) is { } lm && lm.Other.Item != right ||
                 links.Item(right) is { } rm && rm.Other.Item != left);
            if ((a.BeltItems != null || b.BeltItems != null) &&
                (shifted || Changes(a.Menu ?? [], b.Menu ?? []) is not ([], [])))
            {
                // Carried discards still pair by visit when the offers cannot pair.
                comparison.ComparePair(rows.Add, a.Standalone?.Single() ?? a, b.Standalone?.Single() ?? b);
                return;
            }
            if (shifted) return;
            if (a.IndependentDiscards != null && b.IndependentDiscards != null)
                comparison.ComparePair(rows.Add, a.IndependentDiscards, b.IndependentDiscards);

            if (a.PotionItem != null && b.PotionItem != null)
            {
                // A single pickup can move into a check. Prefer the belt comparison
                // over the individual draw regardless of which arrives first.
                var items = (a.PotionItem, b.PotionItem);
                if (a.PairedOnly) pickups.TryAdd(items, (ComparePickup(a, b), false));
                else comparison.ComparePair(row => pickups[items] = (row, true), a, b);
                return;
            }
            comparison.ComparePair(row =>
            {
                rows.Add(row);
                if (a.BeltItems != null) shown.UnionWith(a.BeltItems);
                if (b.BeltItems != null) shown.UnionWith(b.BeltItems);
            }, a, b);
        }

        internal void AddUnpaired(Observation side, Line row)
        {
            if (side.PotionItem != null) extras.Add((side.PotionItem, row));
            else rows.Add(row);
        }

        internal void Resolve(History left, History right, Func<string, string> name)
        {
            AddDropChecks(left, right, name);
            AddRemainingPickups();
            foreach (var (item, row) in extras)
                if (!shown.Contains(item)) rows.Add(row);
        }

        private static Line ComparePickup(Observation a, Observation b)
        {
            var left = a.Potions![0];
            var right = b.Potions![0];
            var same = Changes(a.Picks, b.Picks) is ([], []);
            var automatic = left.Automatic || right.Automatic;
            var kind = a.Unknown || b.Unknown || automatic && (left.Verb == "Left" || right.Verb == "Left") ? Difference.Unknown :
                automatic ? same ? Difference.Offer : Difference.Result :
                same ? Difference.Match : left.Verb == right.Verb ? Difference.Partial : Difference.Choice;
            return new(Section.PotionRewards, kind, a.Floor, left.Text, b.Floor, right.Text,
                new(a.Room, Potions: a.Potions), new(b.Room, Potions: b.Potions));
        }

        private sealed record DropCheck(int Floor, int Room, bool Dropped, JsonObject? Item);

        private void AddDropChecks(History left, History right, Func<string, string> name)
        {
            // Guaranteed drops consume a draw but not a check. They cannot start or close a shift.
            static Dictionary<long, DropCheck> Checks(History run) =>
                (from visit in run.Visits
                 from check in run.DropChecks[(visit.Act, visit.Point)]
                 where check[1] != null
                 group (visit, check) by (long)check[1]! into checks
                 where checks.Count() == 1
                 let row = checks.Single()
                 let offer = RunComparisonOffer.PotionDropReward(row.visit.Recorded, row.check)
                 select (checks.Key, Check: new DropCheck(row.visit.Floor, (int)row.check[0]![2]!, (bool)row.check[2]!,
                     offer != null && row.visit.Readable(offer) ? offer["items"]![0]!.AsObject() : null))).ToDictionary(p => p.Key, p => p.Check);

            (string Text, Detail Detail) DescribeCheck(History run, DropCheck? check, bool early)
            {
                if (check == null) return ("", default);
                if (!check.Dropped) return (name("No drop"), new(check.Room));
                if (check.Item == null) return (name("Unknown"), new(check.Room));
                // A comparison with other belt changes cannot move into the check.
                // Keep its actions together and show only the drop result here.
                if (!shown.Add(check.Item)) return (name(early ? "Early drop" : "Dropped"), new(check.Room));
                var action = run.PotionActions[check.Item];
                return (action.Text, new(check.Room, Potions: [action with { Early = early }]));
            }
            Line Row(DropCheck? a, DropCheck? b, Difference difference = Difference.Result, bool early = false)
            {
                var x = DescribeCheck(left, a, early);
                var y = DescribeCheck(right, b, early);
                return new(Section.PotionRewards, difference, a?.Floor, x.Text, b?.Floor, y.Text, x.Detail, y.Detail);
            }

            var first = Checks(left);
            var second = Checks(right);
            long through = -1;
            foreach (var ordinal in first.Keys.Intersect(second.Keys).Order())
            {
                var a = first[ordinal];
                var b = second[ordinal];
                if (ordinal <= through || a.Dropped == b.Dropped) continue;

                // In 110 vs 011 the middle check drops on both sides, but it finishes
                // the first pair and starts the next. Common misses add no new pair.
                var leading = a.Dropped ? first : second;
                var trailing = a.Dropped ? second : first;
                var pending = leading[ordinal];
                var bands = new List<(DropCheck Early, DropCheck Later, Difference Kind)>();
                for (long i = ordinal + 1; trailing.TryGetValue(i, out var later); i++)
                {
                    var next = leading.GetValueOrDefault(i);
                    if (next == null && (!(a.Dropped ? left : right).Complete || leading.Keys.Any(k => k > i))) break;
                    if (!later.Dropped)
                    {
                        if (next?.Dropped == true) break;
                        continue;
                    }
                    // Generic rewards can shift the draws independently of combat checks.
                    if (pending.Item == null || later.Item == null || links.Item(pending.Item)?.Other.Item != later.Item) break;
                    // Each later check closes a band. The symbol compares the choices
                    // for that draw, not the two checks on the same horizontal row.
                    var items = a.Dropped ? (pending.Item, later.Item) : (later.Item, pending.Item);
                    var kind = pickups.TryGetValue(items, out var pickup) ? pickup.Row.Difference : Difference.Unknown;
                    bands.Add((pending, later, kind));
                    through = i;
                    if (next?.Dropped != true) break;
                    pending = next;
                }
                if (bands.Count == 0)
                {
                    rows.Add(Row(a, b));
                    continue;
                }

                // Only claim a drop if it starts a confirmed band. A draw beyond
                // the last pair belongs to its own pickup comparison or extra row.
                var end = leading.GetValueOrDefault(through);
                var following = new Line[bands.Count];
                for (var i = 0; i < bands.Count; i++)
                {
                    var (_, later, kind) = bands[i];
                    var next = i + 1 < bands.Count ? bands[i + 1].Early : end is { Dropped: false } ? end : null;
                    following[i] = a.Dropped ? Row(next, later, kind) : Row(later, next, kind);
                }
                rows.Add(Row(a, b, early: true) with { Shift = new(a.Dropped, following) });
                if (end is { Dropped: true, Item: null })
                    rows.Add(a.Dropped ? Row(end, null, Difference.Unknown) : Row(null, end, Difference.Unknown));
            }
        }

        private void AddRemainingPickups()
        {
            // A check can show just one half of a paired draw. Preserve the other action
            // and both floor references without repeating the item opposite the miss.
            foreach (var ((a, b), (pickup, belt)) in pickups)
            {
                var firstShown = shown.Contains(a);
                var secondShown = shown.Contains(b);
                static bool Recorded(Detail side) => side.Potions is [{ Verb: "Gained" or "Discarded" or "Skip" or "Blocked" }];
                var wholeBelt = belt && !firstShown && !secondShown;
                var unseenAction = !firstShown && Recorded(pickup.LeftDetail) || !secondShown && Recorded(pickup.RightDetail);
                if (!wholeBelt && !unseenAction) continue;
                shown.Add(a);
                shown.Add(b);
                if (firstShown) rows.Add(pickup with { Left = "—", LeftDetail = new(pickup.LeftDetail.Room) });
                else if (secondShown) rows.Add(pickup with { Right = "—", RightDetail = new(pickup.RightDetail.Room) });
                else rows.Add(pickup);
            }
        }
    }
}
