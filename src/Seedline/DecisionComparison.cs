using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

// A read-only comparison of opportunities. Room agreement and route highlighting have different units.
internal sealed partial class DecisionComparison(Func<string, string> name)
{
    internal enum Section { Cards, Campfires, Events, Shops, Rewards, Potions, Coverage }
    internal enum Difference { Choice, Partial, Offer, Result, Extra, Unknown, End }
    internal readonly record struct Detail(int Room, string? Options = null);
    internal sealed record Line(Section Section, Difference Difference, int? LeftFloor, string Left, int? RightFloor, string Right,
        Detail LeftDetail = default, Detail RightDetail = default, string? Action = null);

    // Compare saved values, never localized strings. An identity can be shared by two different states.
    private sealed record Value(string Id, string Text, string State = "", int? Price = null)
    {
        internal string Key => $"{Id}|{State}|{Price}";
    }
    private sealed record Observation(Section Section, string Address, int Floor, Value[] Picks,
        Value[]? Menu = null, Value[]? Results = null, bool Unknown = false, string? Subject = null,
        bool PairedOnly = false, bool Forced = false, bool ResultOnly = false, int Room = 0);

    private sealed record Visit(int Act, int Point, int Floor, string Type, string Source, JsonNode Stats,
        JsonObject[] Offers, JsonObject[] Menus, bool PreBoss, JsonArray Rooms, JsonObject[] Fights)
    {
        internal int HopperRoom { get; } = Rooms.ToList().FindIndex(r => (r?["monster_ids"] as JsonArray)?
            .Any(id => (string?)id == "MONSTER.THIEVING_HOPPER") == true);
    }
    private sealed record History(Visit[] Visits, JsonObject? Records)
    {
        internal bool Complete => (bool?)Records?["complete"] == true && Records["offers"] is JsonArray;

        internal static History Read(JsonObject history, JsonObject? records)
        {
            ILookup<(int, int), JsonObject> Index(string key) => (records?[key] as JsonArray ?? []).OfType<JsonObject>()
                .Where(o => o["at"] is JsonArray { Count: 3 }).ToLookup(o => ((int)o["at"]![0]!, (int)o["at"]![1]!));
            var offers = Index("offers");
            var menus = Index("event_menus");
            var fights = Index("combat_hp_loss");
            var visits = new List<Visit>();
            int floor = 0, act = 0, shop = 0;
            foreach (var points in history["map_point_history"]!.AsArray().OfType<JsonArray>())
            {
                var counts = new Dictionary<string, int>();
                for (var i = 0; i < points.Count; i++)
                {
                    floor++;
                    var point = points[i]!;
                    if (point["rooms"] is not JsonArray { Count: > 0 } rooms) continue;
                    var type = (string)rooms[0]!["room_type"]!;
                    var id = (string?)rooms[0]!["model_id"];
                    counts[type] = counts.GetValueOrDefault(type) + 1;
                    var source = type switch
                    {
                        "event" when (string?)point["map_point_type"] == "ancient" => $"ancient/{act}/{id}",
                        "event" => id!,
                        "shop" => $"shop/{++shop}",
                        _ => $"{act}/{type}/{counts[type]}/{id}"
                    };
                    var preBoss = type == "rest_site" &&
                        (points.ElementAtOrDefault(i + 1)?["rooms"] as JsonArray)?.FirstOrDefault()?["room_type"]?.ToString() == "boss";
                    visits.Add(new(act, i, floor, type, source, point["player_stats"]![0]!,
                        offers[(act, i)].ToArray(), menus[(act, i)].ToArray(), preBoss, rooms, fights[(act, i)].ToArray()));
                }
                act++;
            }
            return new(visits.ToArray(), records);
        }
    }

    internal Line[] Compare(JsonObject left, JsonObject right, RunComparisonPair pair,
        RunComparisonData.RouteColumn[][] columns)
    {
        try
        {
            var a = History.Read(left, pair.LeftRecords);
            var b = History.Read(right, pair.RightRecords);
            var rows = new List<Line>();
            if (!a.Complete || !b.Complete)
                rows.Add(new(Section.Coverage, Difference.Unknown, null, a.Complete ? "" : name("Incomplete history"),
                    null, b.Complete ? "" : name("Incomplete history")));
            var fires = Campfires(a, b, columns);
            var totalsOnly = a.Visits.Concat(b.Visits).Where(v => v.Rooms.Count(room =>
                (string?)room!["room_type"] is "monster" or "elite" or "boss") != v.Fights.Count(f => f["potion_uses"] != null))
                .Select(v => v.Source).ToHashSet();
            var x = Observations(a, pair.Rewards, fires, totalsOnly).ToLookup(o => (o.Section, o.Address));
            var y = Observations(b, pair.Rewards, fires, totalsOnly).ToLookup(o => (o.Section, o.Address));
            var endA = a.Visits.LastOrDefault()?.Floor;
            var endB = b.Visits.LastOrDefault()?.Floor;
            foreach (var key in x.Select(g => g.Key).Union(y.Select(g => g.Key)))
            {
                var first = x[key].ToArray();
                var second = y[key].ToArray();
                if (first is [var l] && second is [var r])
                {
                    ComparePair(rows, l, r);
                    continue;
                }
                // An ambiguous match, absent coverage or interrupted choice cannot prove an extra opportunity.
                var unknown = first.Length > 1 || second.Length > 1 || !a.Complete || !b.Complete;
                foreach (var (side, onLeft) in first.Select(o => (o, true)).Concat(second.Select(o => (o, false))))
                {
                    if (side.PairedOnly || side.Floor > (onLeft ? endB : endA)) continue;
                    var text = Describe(side);
                    rows.Add(new(side.Section, unknown || side.Unknown ? Difference.Unknown : Difference.Extra,
                        onLeft ? side.Floor : null, onLeft ? text : "", onLeft ? null : side.Floor, onLeft ? "" : text,
                        onLeft ? new(side.Room) : default, onLeft ? default : new(side.Room)));
                }
            }
            if (endA != endB)
                rows.Add(new(Section.Coverage, Difference.End, endA, name("Run end"), endB, name("Run end")));
            return rows.OrderBy(r => r.Section).ThenBy(r => Math.Min(r.LeftFloor ?? int.MaxValue, r.RightFloor ?? int.MaxValue)).ToArray();
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException or
            ArgumentException or IndexOutOfRangeException or NullReferenceException or FormatException or OverflowException)
        {
            return [new(Section.Coverage, Difference.Unknown, null, name("Incomplete history"), null, name("Incomplete history"))];
        }
    }

    private static (Value[] Left, Value[] Right) Changes(Value[] left, Value[] right)
    {
        var extra = new List<Value>();
        var remaining = right.ToList();
        foreach (var value in left)
        {
            var i = remaining.FindIndex(r => r.Key == value.Key);
            if (i < 0) extra.Add(value);
            else remaining.RemoveAt(i);
        }
        return (extra.ToArray(), remaining.ToArray());
    }

    private static string Join(IEnumerable<Value> values) => string.Join(" · ", values.Select(v => v.Text));
    private string Describe(Observation row)
    {
        var text = Join(row.Picks.Length == 0 ? row.Results ?? [] : row.Picks);
        if (text.Length == 0) text = name(row.Unknown ? "Unknown" : "None");
        return row.Subject == null ? text : $"{row.Subject} · {text}";
    }

    private void ComparePair(List<Line> rows, Observation a, Observation b)
    {
        void Add(Difference kind, string left, string right, string? leftOptions = null, string? rightOptions = null,
            string? action = null) =>
            rows.Add(new(a.Section, kind, a.Floor, left, b.Floor, right, new(a.Room, leftOptions), new(b.Room, rightOptions), action));
        var (m, n) = Changes(a.Menu ?? [], b.Menu ?? []);
        if (a.Forced && b.Forced && m.Length + n.Length == 0) return;
        if (a.Address.StartsWith("retain/", StringComparison.Ordinal) && m.Length + n.Length > 0) return;
        if (a.Unknown || b.Unknown)
        {
            Add(Difference.Unknown, Describe(a), Describe(b));
            return;
        }
        var (x, y) = Changes(a.Picks, b.Picks);
        if (m.Length + n.Length > 0)
        {
            (string Text, string? Options) WithMenu(Observation row, Value[] changes)
            {
                if (row.Section == Section.Shops) return (changes.Length == 0 ? "—" : Join(changes), null);
                // A claim already names the reward, whether collected or left behind.
                if (row.Section == Section.Rewards) return (Describe(row), null);
                var other = changes.Where(c => !row.Picks.Any(p => p.Key == c.Key)).ToArray();
                return (Describe(row), other.Length == 0 ? null : Join(other));
            }
            var left = WithMenu(a, m);
            var right = WithMenu(b, n);
            Add(Difference.Offer, left.Text, right.Text, left.Options, right.Options);
        }
        if (x.Length + y.Length > 0 && (m.Length + n.Length == 0 || a.Section == Section.Shops))
        {
            var shared = a.Picks.Any(l => b.Picks.Any(r => r.Id == l.Id));
            string Choice(Observation side, Value[] delta) => a.Section == Section.Shops
                ? delta.Length == 0 ? "—" : Join(delta) : Describe(side);
            var costOnly = a.Section == Section.Shops &&
                x.Select(v => v.State).Order().SequenceEqual(y.Select(v => v.State).Order());
            var resultOnly = costOnly || a.ResultOnly || b.ResultOnly;
            var kind = resultOnly ? Difference.Result : shared ? Difference.Partial : Difference.Choice;
            if (a.Section == Section.Potions && kind == Difference.Choice)
                Add(kind, Describe(a with { Subject = null }), Describe(b with { Subject = null }), action: a.Subject);
            else Add(kind, Choice(a, x), Choice(b, y));
            if (a.Section is Section.Campfires or Section.Potions) return;
        }
        var (u, v) = Changes(a.Results ?? [], b.Results ?? []);
        if (u.Length + v.Length > 0)
            Add(Difference.Result, u.Length == 0 ? "—" : Join(u), v.Length == 0 ? "—" : Join(v));
    }

    private Value Label(string id) => new(id, name(id));
    private Value Item(JsonNode value)
    {
        var id = (string)value["id"]!;
        var state = value.AsObject().DeepClone().AsObject();
        RunComparisonInventory.RemoveCardProvenance(state);
        state.Remove("slot_index");
        var upgrades = (int?)value["current_upgrade_level"] ?? 0;
        var text = name(id) + (upgrades > 0 ? "+" + (upgrades > 1 ? upgrades.ToString() : "") : "");
        if (value["enchantment"]?["id"] is JsonValue enchantment) text += " · " + name((string)enchantment!);
        return new(id, text, state.ToJsonString());
    }

    private IEnumerable<Observation> Observations(History run, RewardCorrespondence links,
        Dictionary<Visit, string> campfires, HashSet<string> totalsOnly)
    {
        foreach (var visit in run.Visits)
        {
            if (visit.Type == "rest_site")
                foreach (var row in RestActions(visit, campfires[visit])) yield return row;
            if (visit.Type == "event")
                foreach (var row in Events(visit)) yield return row;
            if (visit.Type == "shop" || visit.Offers.Any(o => (string?)o["kind"] == "fake_merchant"))
                yield return Shop(visit);
            foreach (var offer in visit.Offers)
            {
                if ((string?)offer["kind"] != "reward" || offer["items"] is not JsonArray { Count: > 0 } items ||
                    (string?)items[0]!["type"] != "card" || RunComparisonOffer.IsReturnedCard(offer)) continue;
                yield return Cards(offer, visit, links);
            }
        }
        foreach (var row in Rewards(run, links, campfires, totalsOnly)) yield return row;
    }

    private static Dictionary<Visit, string> Campfires(History left, History right, RunComparisonData.RouteColumn[][] columns)
    {
        var result = new Dictionary<Visit, string>();
        var a = left.Visits.Where(v => v.Type == "rest_site").ToDictionary(v => (v.Act, v.Point));
        var b = right.Visits.Where(v => v.Type == "rest_site").ToDictionary(v => (v.Act, v.Point));
        for (var act = 0; act < columns.Length; act++)
        {
            int gap = 0, i = 0, j = 0;
            foreach (var column in columns[act])
            {
                var x = a.GetValueOrDefault((act, column.A ?? -1));
                var y = b.GetValueOrDefault((act, column.B ?? -1));
                if (x?.PreBoss == true || y?.PreBoss == true)
                {
                    // An abandoned run might end at this fire, without a following boss record.
                    if (x != null) result[x] = $"{act}/boss";
                    if (y != null) result[y] = $"{act}/boss";
                }
                else if (x != null && y != null)
                {
                    result[x] = result[y] = $"{act}/column/{column.Index}";
                    gap++;
                    i = j = 0;
                }
                else if (x != null) result[x] = $"{act}/gap/{gap}/{i++}";
                else if (y != null) result[y] = $"{act}/gap/{gap}/{j++}";
            }
        }
        return result;
    }

    private IEnumerable<Observation> RestActions(Visit visit, string key)
    {
        var actions = visit.Stats["rest_site_choices"] as JsonArray ?? [];
        if (actions.Count == 0) yield return new(Section.Campfires, key + "/0", visit.Floor, [], Unknown: true);
        for (var i = 0; i < actions.Count; i++)
        {
            var action = (string)actions[i]!;
            var picks = new List<Value> { Label("rest/" + action) };
            var targets = action switch
            {
                "SMITH" => "upgraded_cards",
                "COOK" => "cards_removed",
                _ => null
            };
            var unknown = false;
            if (targets != null)
            {
                if (visit.Stats[targets] is JsonArray { Count: 1 } cards && actions.Count(v => (string?)v == action) == 1)
                    picks.Add(cards[0] is JsonObject card ? Item(card) : Label((string)cards[0]!));
                else
                {
                    picks.Add(Label("Unknown"));
                    unknown = true;
                }
            }
            Value[]? healing = action == "HEAL" && actions.Count == 1 && visit.Stats["hp_healed"] is JsonValue amount
                ? [new(amount.ToString(), $"+{amount} {name("HP")}")] : null;
            yield return new(Section.Campfires, $"{key}/{i}", visit.Floor, picks.ToArray(), Results: healing, Unknown: unknown);
        }
    }

    private Observation Cards(JsonObject offer, Visit visit, RewardCorrespondence links)
    {
        var key = (string)offer["address"]!;
        var cards = offer["items"]!.AsArray().Select(i => Item(i!["value"]!)).ToArray();
        var selections = RunComparisonOffer.AcquiredItems(offer).Select(a => cards[a.Position]).ToArray();
        var state = (string?)offer["state"];
        if (state == "rerolled") selections = [new("alternative/REROLL", name("Rerolled"))];
        else if (state == "unresolved") selections = [Label("Unresolved")];
        else if (selections.Length == 0)
        {
            var last = offer["actions"]!.AsArray().MaxBy(a => (int)a!["order"]!);
            selections = [(string?)last?["alternative"] switch
            {
                "Skip" => new("alternative/Skip", name("Skipped")),
                { } id => Label("alternative/" + id),
                _ => new("alternative/Skip", name("Unclaimed"))
            }];
        }
        var menu = offer["bundles"] is JsonArray bundles
            ? bundles.Select(indices =>
            {
                var group = indices!.AsArray().Select(i => cards[(int)i!]).OrderBy(c => c.Key, StringComparer.Ordinal).ToArray();
                return new Value(string.Join("/", group.Select(v => v.Key)), Join(group));
            }).ToList()
            : cards.ToList();
        foreach (var alt in offer["alternatives"] as JsonArray ?? [])
            menu.Add(Label("alternative/" + (string)alt!));
        var linked = links.CardOffer(offer);
        // Older relic pickers can be recorded as a lone grant. It cannot establish a choice.
        var unknown = state == "unresolved" || linked != null && (string?)linked.Other.Record["kind"] != "reward" ||
            linked == null && !links.UniqueCardOffer(offer);
        return new(Section.Cards, key, visit.Floor, selections, menu.ToArray(), Unknown: unknown, Room: (int)offer["at"]![2]!);
    }

    private Value Deal(JsonNode item)
    {
        var value = item["value"]!;
        if (value["option_id"] is JsonValue option)
        {
            var choice = value["relic"] is JsonObject relic ? Item(relic) : Label((string)option!);
            return choice with { State = $"{option}/{choice.State}/{item["initial_price"]}" };
        }
        var selected = Item(value);
        if (item["original"] is not { } original) return selected;
        var outgoing = Item(original);
        return new(outgoing.Id, $"{outgoing.Text} → {selected.Text}", outgoing.State + selected.Key);
    }

    private IEnumerable<Observation> Events(Visit visit)
    {
        foreach (var offer in visit.Offers.Where(o => (string?)o["kind"] is "ancient" or "trade" ||
                     (string?)o["source"] == "EVENT.WELCOME_TO_WONGOS" && (string?)o["kind"] == "shop"))
        {
            var menu = offer["items"]!.AsArray().Select(i => Deal(i!)).ToArray();
            var picks = RunComparisonOffer.AcquiredItems(offer).Select(a => menu[a.Position]).ToArray();
            yield return new(Section.Events, visit.Source, visit.Floor, picks, menu,
                Unknown: picks.Length == 0 || (string?)offer["state"] == "unresolved");
        }
        if (visit.Menus.Length == 0 && visit.Offers.All(o => (string?)o["kind"] is not ("ancient" or "trade" or "shop" or "fake_merchant")))
            yield return new(Section.Events, visit.Source, visit.Floor, [Label(visit.Source.Split('/').Last())], Unknown: true);
        var branch = visit.Source;
        foreach (var page in visit.Menus)
        {
            var options = page["options"]!.AsArray();
            if (options.Count < 2) continue;
            var locked = (page["locked"] as JsonArray ?? []).Select(i => (int)i!).ToHashSet();
            var menu = options.Select((option, i) =>
            {
                var parts = option is JsonArray pair ? pair.Select(p => (string)p!).ToArray() : [(string)option!];
                var text = string.Join(" · ", parts.Select(name));
                if (locked.Contains(i)) text += $" ({name("Locked")})";
                return new Value(parts[0], text, $"{option}/{locked.Contains(i)}");
            }).ToArray();
            int? index = (int?)page["chosen"];
            var picked = index is int n ? menu[n] : Label("Unresolved");
            var forced = options.Count - locked.Count <= 1;
            var picks = new List<Value> { picked };
            if (picked.Id == "FIELD_OF_MAN_SIZED_HOLES.pages.INITIAL.options.ENTER_YOUR_HOLE" &&
                visit.Stats["cards_enchanted"] is JsonArray { Count: 1 } enchantments)
                picks.Add(Item(enchantments[0]!["card"]!));
            yield return new(Section.Events, branch, visit.Floor, picks.ToArray(), menu, Unknown: index == null,
                Subject: name(visit.Source), PairedOnly: forced, Forced: forced);
            branch += "/" + picked.Key;
        }
    }

    private Observation Shop(Visit visit)
    {
        var receipt = new List<Value>();
        var stock = new List<Value>();
        var shelves = visit.Offers.Where(RunComparisonOffer.IsStock).ToArray();
        foreach (var shelf in shelves)
        {
            var items = shelf["items"]!.AsArray();
            foreach (var (i, _) in RunComparisonOffer.AcquiredItems(shelf))
            {
                var item = items[i]!;
                var outcome = RunComparisonOffer.ForItem(shelf, i);
                var value = Item(item["value"]!);
                var removal = (string?)item["type"] == "removal";
                var text = (removal ? "− " : "") + value.Text;
                if (outcome.Paid is int price) text += $" ({price})";
                receipt.Add(new(removal ? "removal" : value.Id, text, $"{item["type"]}/{value.Key}/{outcome.State}", outcome.Paid));
            }
            foreach (var item in items.OfType<JsonObject>())
            {
                var value = (string?)item["type"] == "removal" ? Label("Removal") : Item(item["value"]!);
                var price = (int?)item["initial_price"];
                var text = price == null ? value.Text : $"{value.Text} ({price})";
                stock.Add(new(value.Id, text, $"{value.State}/{item["slot"]}", price));
            }
        }
        return new(Section.Shops, visit.Source, visit.Floor, receipt.ToArray(), stock.ToArray(),
            Unknown: shelves.Length == 0 || shelves.Any(o => (string?)o["state"] != "closed"));
    }
}
