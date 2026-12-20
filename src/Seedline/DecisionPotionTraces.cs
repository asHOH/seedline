using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    // The two endpoints share an instance. Even identical histories have separate copies.
    internal sealed class PotionTrace(int gained, int spent, string action)
    {
        internal int Gained => gained;
        internal int Spent => spent;
        internal string Action => action;
    }

    private sealed class PotionTracker
    {
        private readonly Dictionary<string, int> carried = [];
        private readonly List<(string Id, PotionTrace Trace)> completed = [];
        private int previous;

        internal void Observe(Visit visit, JsonArray? entry, JsonArray? victory, JsonArray? after,
            List<string> used, List<string> discarded, bool final)
        {
            var floor = visit.Floor;
            if (floor != previous + 1 || entry == null) carried.Clear();
            previous = floor;
            if (entry == null) return;
            var gains = (from offer in visit.Offers
                         where (string?)offer["kind"] is "reward" or "grant" || RunComparisonOffer.IsStock(offer)
                         from acquired in RunComparisonOffer.AcquiredItems(offer)
                         let item = offer["items"]![acquired.Position]!
                         where (string?)item["type"] == "potion"
                         select (string)item["value"]!["id"]!).ToArray();
            foreach (var id in carried.Keys.Union(gains).ToArray())
            {
                int? Copies(JsonArray? belt) => belt?.Count(slot => (string?)slot == id);
                var start = Copies(entry);
                var middle = Copies(victory);
                var end = Copies(after);
                var gained = gains.Count(g => g == id);
                var uses = used.Count(p => p == id);
                var discards = discarded.Count(p => p == id);
                var spent = uses + discards;
                var known = carried.Remove(id, out var pickup) && start == 1;
                if (start > 1 || middle > 1 || end > 1 || gained > 1 || spent > 1) continue;
                if (gained == 0 && spent == 0)
                {
                    if (known && middle != 0 && end == 1) carried[id] = pickup;
                    continue;
                }
                // A fatal fight can record the use without another belt snapshot.
                var gone = (end ?? middle) == 0 || final && end == null && middle == null && uses == 1;
                var verb = uses == 1 ? "Used" : "Discarded";
                if (gained == 1 && spent == 1)
                {
                    if (start == 0 && gone)
                    {
                        completed.Add((id, new(floor, floor, verb)));
                        continue;
                    }
                    // With an existing copy, the new one could itself be the one spent.
                    // Require a checkpoint with neither copy or a single forced exchange.
                    var forced = discards == 1 && discarded.Count == 1 && used.Count == 0 && gains.Length == 1 &&
                        entry.Count == after?.Count && entry.All(slot => slot != null);
                    if (start != 1 || end != 1 || middle != 0 && !forced) continue;
                }
                else if (gained == 1 && (start != 0 || end != 1)) continue;
                else if (spent == 1 && !gone) continue;
                if (known && spent == 1)
                    completed.Add((id, new(pickup, floor, verb)));
                if (gained == 1) carried[id] = floor;
            }
        }

        // Bind after draw pairing, so a moved pickup has just one target. Don't
        // attach a tip to a lone endpoint if the other action isn't in the list.
        internal void Link(List<Line> rows, bool left)
        {
            if (completed.Count == 0) return;
            var parts = new Dictionary<(int Floor, string Id, string Verb), (Part[] Items, int Index)?>();
            foreach (var row in rows)
            {
                Index(row);
                foreach (var next in row.Shift?.Following ?? []) Index(next);
            }
            foreach (var (id, trace) in completed)
            {
                if (parts.GetValueOrDefault((trace.Gained, id, "Gained")) is not { } a ||
                    parts.GetValueOrDefault((trace.Spent, id, trace.Action)) is not { } b) continue;
                a.Items[a.Index] = a.Items[a.Index] with { Trace = trace };
                b.Items[b.Index] = b.Items[b.Index] with { Trace = trace };
            }

            void Index(Line row)
            {
                if ((left ? row.LeftFloor : row.RightFloor) is not { } floor) return;
                foreach (var action in (left ? row.LeftDetail : row.RightDetail).Potions ?? [])
                {
                    Add(action.Parts, action.Verb);
                    Add(action.Replaced, "Discarded");
                }
                void Add(Part[]? items, string verb)
                {
                    if (items == null) return;
                    for (var i = 0; i < items.Length; i++)
                    {
                        if ((string?)items[i].Item?["id"] is not { } id) continue;
                        var key = (floor, id, verb);
                        if (!parts.TryAdd(key, (items, i))) parts[key] = null;
                    }
                }
            }
        }
    }
}
