using System.Text.Json;
using System.Text.Json.Nodes;

namespace Seedline;

// A read-only comparison of opportunities. Room agreement and route highlighting have different units.
internal sealed partial class DecisionComparison(Func<string, string> name)
{
    internal enum Section { Cards, Campfires, Events, Shops, Rewards, Potions, Coverage }
    internal enum Difference { Match, Choice, Partial, Offer, Result, Extra, Unknown, End }
    internal sealed record CardOption(string Id, string Key, string Text, bool Picked)
    {
        internal bool Skip => Id == "alternative/Skip";
    }
    internal readonly record struct CardSlot(CardOption? Left, CardOption? Right)
    {
        internal bool Shared => Left != null && Left.Key == Right?.Key;
    }
    internal sealed record PotionAction(string Verb, string Text);
    internal readonly record struct Detail(int Room, string? Options = null, CardOption[]? Cards = null, string? Status = null,
        PotionAction[]? Potions = null);
    internal sealed record Line(Section Section, Difference Difference, int? LeftFloor, string Left, int? RightFloor, string Right,
        Detail LeftDetail = default, Detail RightDetail = default);

    // Compare saved values, never localized strings. An identity can be shared by two different states.
    private sealed record Value(string Id, string Text, string State = "", int? Price = null)
    {
        internal string Key => $"{Id}|{State}|{Price}";
    }
    private sealed record Observation(Section Section, string Address, int Floor, Value[] Picks,
        Value[]? Menu = null, Value[]? Results = null, bool Unknown = false, string? Subject = null,
        bool PairedOnly = false, bool Forced = false, bool ResultOnly = false, int Room = 0,
        PotionAction[]? Potions = null, string? PickupPhase = null);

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
                        onLeft ? Details(side, text) : default, onLeft ? default : Details(side, text)));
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
    private static Detail Details(Observation row, string text, string? extraOptions = null, Value[]? order = null)
    {
        if (row.Section == Section.Potions)
        {
            if (row.Potions != null) return new(row.Room, Potions: row.Potions);
            if (row.Subject == null || text == "—") return new(row.Room);
            return new(row.Room, Potions: [new(row.Subject, text)]);
        }
        if (row.Section != Section.Cards) return new(row.Room, extraOptions);
        var picks = row.Picks.ToList();
        var options = new List<CardOption>();
        foreach (var option in order ?? row.Menu!)
        {
            var index = picks.FindIndex(p => p.Key == option.Key);
            if (index >= 0) picks.RemoveAt(index);
            options.Add(new(option.Id, option.Key, option.Text, index >= 0));
        }
        // Older menus may omit alternatives. Keep an observed action visible.
        options.AddRange(picks.Select(p => new CardOption(p.Id, p.Key, p.Text, true)));
        return new(row.Room, Cards: options.ToArray(), Status: row.Results?.Single().Text);
    }

    // Reserve exact matches before pairing changed versions or filling gaps with replacements.
    // Skip has its own fixed column outside the card grid.
    internal static CardSlot[] CardSlots(Line line)
    {
        var slots = (line.LeftDetail.Cards ?? []).Where(o => !o.Skip).Select(o => new CardSlot(o, null)).ToList();
        var right = (line.RightDetail.Cards ?? []).Where(o => !o.Skip).ToList();
        void Pair(Func<CardOption, CardOption, bool> matches)
        {
            for (int i = 0; i < slots.Count && right.Count > 0; i++)
            {
                if (slots[i].Right != null) continue;
                var index = right.FindIndex(o => matches(slots[i].Left!, o));
                if (index < 0) continue;
                slots[i] = slots[i] with { Right = right[index] };
                right.RemoveAt(index);
            }
        }
        Pair((a, b) => a.Key == b.Key);
        Pair((a, b) => a.Id == b.Id);
        Pair((_, _) => true);
        slots.AddRange(right.Select(o => new CardSlot(null, o)));
        return slots.ToArray();
    }

    private string Describe(Observation row)
    {
        var text = Join(row.Picks.Length == 0 ? row.Results ?? [] : row.Picks);
        if (text.Length == 0) text = row.Section == Section.Potions && !row.Unknown ? "—" : name(row.Unknown ? "Unknown" : "None");
        return row.Subject == null || row.Section == Section.Potions ? text : $"{row.Subject} · {text}";
    }

    private void ComparePair(List<Line> rows, Observation a, Observation b)
    {
        void Add(Difference kind, string left, string right, string? leftOptions = null, string? rightOptions = null) =>
            rows.Add(new(a.Section, kind, a.Floor, left, b.Floor, right, Details(a, left, leftOptions), Details(b, right, rightOptions)));
        var (m, n) = Changes(a.Menu ?? [], b.Menu ?? []);
        var (x, y) = Changes(a.Picks, b.Picks);
        var shared = a.Picks.Any(l => b.Picks.Any(r => r.Id == l.Id));
        if (a.Section == Section.Cards)
        {
            var sameMenu = m.Length + n.Length == 0;
            var kind = a.Unknown || b.Unknown ? Difference.Unknown : !sameMenu ? Difference.Offer :
                x.Length + y.Length == 0 ? Difference.Match : shared ? Difference.Partial : Difference.Choice;
            // Preserve the first run's presentation order. Match selections by saved state and count.
            var order = a.Menu!;
            if (sameMenu && kind != Difference.Unknown)
            {
                foreach (var side in new[] { a, b })
                    order = [.. order, .. Changes(side.Picks, order).Left];
            }
            var left = Describe(a);
            var right = Describe(b);
            rows.Add(new(a.Section, kind, a.Floor, left, b.Floor, right,
                Details(a, left, order: order), Details(b, right, order: sameMenu ? order : null)));
            return;
        }
        if (a.Forced && b.Forced && m.Length + n.Length == 0) return;
        if (a.Address.StartsWith("retain/", StringComparison.Ordinal) && m.Length + n.Length > 0) return;
        // Same-phase pickups are already covered by the full belt comparison.
        if (a.PickupPhase != null && a.PickupPhase == b.PickupPhase) return;
        if (a.Unknown || b.Unknown)
        {
            Add(Difference.Unknown, Describe(a), Describe(b));
            return;
        }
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
            string Choice(Observation side, Value[] delta) => a.Section == Section.Shops
                ? delta.Length == 0 ? "—" : Join(delta) : Describe(side);
            var costOnly = a.Section == Section.Shops &&
                x.Select(v => v.State).Order().SequenceEqual(y.Select(v => v.State).Order());
            var resultOnly = costOnly || a.ResultOnly || b.ResultOnly;
            var kind = resultOnly ? Difference.Result : shared ? Difference.Partial : Difference.Choice;
            Add(kind, Choice(a, x), Choice(b, y));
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
        var taken = RunComparisonOffer.AcquiredItems(offer).Select(a => a.Position).ToHashSet();
        var menu = new List<Value>();
        var picked = new List<Value>();
        if (offer["bundles"] is JsonArray bundles)
        {
            foreach (var bundle in bundles)
            {
                var indices = bundle!.AsArray().Select(i => (int)i!).ToArray();
                var group = indices.Select(i => cards[i]).OrderBy(c => c.Key, StringComparer.Ordinal).ToArray();
                var option = new Value(string.Join("/", group.Select(v => v.Key)), Join(group));
                menu.Add(option);
                if (indices.All(taken.Contains)) picked.Add(option);
                else picked.AddRange(indices.Where(taken.Contains).Select(i => cards[i]));
            }
        }
        else
        {
            menu.AddRange(cards);
            picked.AddRange(taken.Select(i => cards[i]));
        }
        Value Alternative(string id) => new("alternative/" + id, name(id switch
        {
            "Skip" => "Skipped",
            "REROLL" => "Rerolled",
            _ => "alternative/" + id
        }));
        foreach (var alt in offer["alternatives"] as JsonArray ?? []) menu.Add(Alternative((string)alt!));
        var state = (string?)offer["state"];
        if (state == "rerolled") picked = [Alternative("REROLL")];
        else if (state == "unresolved") picked.Clear();
        else if (picked.Count == 0)
        {
            var last = offer["actions"]!.AsArray().MaxBy(a => (int)a!["order"]!);
            if ((string?)last?["alternative"] is { } id) picked.Add(Alternative(id));
        }
        // Departing the reward screen closes the offer without choosing Skip.
        Value[]? status = picked.Count == 0 ? [Label(state == "unresolved" ? "Unresolved" : "Unclaimed")] : null;
        var linked = links.CardOffer(offer);
        // Older relic pickers can be recorded as a lone grant. It cannot establish a choice.
        var unknown = status != null || linked != null && (string?)linked.Other.Record["kind"] != "reward" ||
            linked == null && !links.UniqueCardOffer(offer);
        return new(Section.Cards, key, visit.Floor, picked.ToArray(), menu.ToArray(), Results: status, Unknown: unknown,
            Room: (int)offer["at"]![2]!);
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
