using System.Text.Json.Nodes;

namespace Seedline;

// A read-only comparison of opportunities. Room agreement and route highlighting have different units.
internal sealed partial class DecisionComparison(Func<string, string> name, Func<string, JsonObject, string>? paymentTitle = null)
{
    internal enum Section { Cards, Campfires, Ancients, Events, Shops, Relics, Rewards, PotionUse, PotionRewards, Coverage }
    internal static bool IsReward(Section section) => section is Section.Relics or Section.Rewards;
    private static bool IsEvent(Section section) => section is Section.Events or Section.Ancients;
    internal static bool IsPotion(Section section) => section is Section.PotionUse or Section.PotionRewards;
    internal enum Difference { Match, Choice, Partial, Offer, Result, Extra, Unknown }
    private const string SkipId = "alternative/Skip";
    private const string RerollId = "alternative/REROLL";
    private static bool IsRelicAction(string id) => id is RerollId or "alternative/SACRIFICE";
    internal sealed record CardOption(string Id, string Key, string Text, bool Picked, JsonNode[]? Faces = null)
    {
        internal bool Skip => Id == SkipId;
        internal bool Reroll => Id == RerollId;
        internal bool InCardGrid => !Skip && !IsRelicAction(Id);
    }
    internal readonly record struct CardSlot(CardOption? Left, CardOption? Right)
    {
        internal bool Shared => Left != null && Left.Key == Right?.Key;
    }
    internal sealed record PotionAction(string Verb, string Text, Part[]? Parts = null, Part[]? Replaced = null, bool Early = false,
        bool Automatic = false);
    internal readonly record struct Part(string Text, JsonNode? Item = null, string? Prefix = null, string? Suffix = null,
        PotionTrace? Trace = null, string? Key = null, bool Removed = false);
    internal sealed record MenuOption(string Key, bool Picked, Part[] Parts);
    internal sealed record ShopItem(string Type, int Slot, JsonNode? Value, int? InitialPrice,
        RunComparisonOffer.ItemOutcome Outcome, bool Restock)
    {
        internal bool Bought => Outcome.State == "bought";
        internal int? Price => Bought ? Outcome.Paid : InitialPrice;
    }
    internal sealed record ShopVisit(ShopItem[] Items, string[]? Discounts, string Receipt, bool Incomplete);
    internal readonly record struct Detail(int Room, string? Subject = null, CardOption[]? Cards = null, string? Status = null,
        PotionAction[]? Potions = null, Part[]? Parts = null, MenuOption[][]? Menus = null, Part[]? Outcomes = null)
    {
        internal JsonObject? CardOffer { get; init; }
        internal bool Unopened { get; init; }
        internal ShopVisit? Shop { get; init; }
        internal string? RelicSource { get; init; }
        internal string? RepeatingEvent { get; init; }
        internal CardOption? RelicAction => Cards?.FirstOrDefault(o => IsRelicAction(o.Id));
        internal bool Rerolled => RelicAction is { Reroll: true, Picked: true };
        internal JsonObject? RerollParent => RunComparisonOffer.RerollParent(CardOffer);
    }
    internal sealed record DropShift(bool LeftEarly, Line[] Following);
    internal sealed record Line(Section Section, Difference Difference, int? LeftFloor, string Left, int? RightFloor, string Right,
        Detail LeftDetail = default, Detail RightDetail = default, DropShift? Shift = null)
    {
        // Automatic results such as a missed potion drop have no decision to compare.
        internal bool ResultAfterMatch { get; init; }
        internal Difference? OfferChoice { get; init; }
        internal bool HasUnopened => LeftDetail.Unopened || RightDetail.Unopened;
        internal Line? ShopPurchases { get; init; }
        internal string? RepeatingEvent => LeftDetail.RepeatingEvent ?? RightDetail.RepeatingEvent;
    }

    private enum CardGrant { None, Direct, SharedDraw }

    // Compare saved values, never localized strings. An identity can be shared by two different states.
    private sealed record Value(string Id, string Caption, string State = "", int? Price = null,
        JsonNode[]? Faces = null, string? Prefix = null, string? Suffix = null, bool Removed = false)
    {
        // The removal fee depends on earlier visits. Show it on a differing removal,
        // but compare the service and its target independently of the fee.
        internal string Key => $"{Id}|{State}|{(Id == "Removal" ? null : Price)}";
        internal decimal? PriceFactor { get; init; }
        internal string? PaymentState { get; init; }
        internal string? ExchangeSide { get; init; }
        internal bool Matches(Value other)
        {
            if (Id != other.Id || State != other.State) return false;
            if (PaymentState != null && other.PaymentState != null && PaymentState != other.PaymentState) return false;
            if (Id == "Removal") return true;
            if (Price is not int p || other.Price is not int q ||
                PriceFactor is not decimal a || other.PriceFactor is not decimal b || a == b) return Price == other.Price;
            // MerchantEntry truncates once, after both discounts. Require a possible
            // common integer base price so a different sale slot still compares unequal.
            var price = decimal.Ceiling(Math.Max(p / a, q / b));
            return decimal.Truncate(price * a) == p && decimal.Truncate(price * b) == q;
        }
        private string? Tail => Price == null ? Suffix : $"{Suffix} ({Price})";
        internal string Text => (Removed ? "− " : Prefix == null ? "" : Prefix + " ") + Caption + Tail;
        internal Value? TransformTarget { get; init; }
        internal CardGrant Grant { get; init; }
        internal Part[]? Parts { get; init; }
        internal Part Inline => new(Text, Faces?.Single(), Prefix, Tail, Key: Key, Removed: Removed);
    }

    private static Value Change(string key, Value before, Value after, string state = "") =>
        new(key, $"{before.Text} → {after.Text}", state)
        {
            Parts = before.Faces == null && after.Faces == null ? null : [before.Inline, new("→"), after.Inline]
        };
    private sealed record Observation(Section Section, string Address, int Floor, Value[] Picks,
        Value[]? Menu = null, Value[]? Results = null, bool Unknown = false, string? Subject = null,
        bool PairedOnly = false, bool Forced = false, bool ResultOnly = false, int Room = 0, bool? GoldTaken = null,
        PotionAction[]? Potions = null, bool? PickupResolved = null, JsonObject? PotionItem = null,
        JsonObject[]? BeltItems = null, Observation[]? Standalone = null)
    {
        internal Observation? IndependentDiscards { get; init; }
        internal Value[] Actions => Picks.Length == 0 ? Results ?? [] : Picks;
        internal JsonObject? CardOffer { get; init; }
        internal Value? UnopenedSkip { get; init; }
        internal bool HasCardRelic { get; init; }
        internal Value[]? Discounts { get; init; }
        internal ShopVisit? Shop { get; init; }
        internal RestEffect? Rest { get; init; }
        // Reconstructed buttons are display context, not recorded offers to compare.
        internal MenuOption[]? RestMenu { get; init; }
        internal string? ClaimStatus { get; init; }
        internal string? RelicSource { get; init; }
        internal Value[]? RelicPayout { get; init; }
        internal string? RepeatingEvent { get; init; }
        // Compare selected originals as choices, but display them once in the original → result mappings.
        internal Value[]? TransformTargets { get; init; }
        internal Value[] Choices => UnopenedSkip is { } skip ? [skip] :
            TransformTargets == null ? Picks : [.. Picks, .. TransformTargets];
        // Empty activity is useful opposite a real action. A card menu or shop is an
        // opportunity in its own right, even when the player took nothing.
        internal bool ShowUnpaired => !PairedOnly && !Forced && GoldTaken != true &&
            (!IsReward(Section) && !IsPotion(Section) || Actions.Length != 0 || Potions is { Length: > 0 });
        // A shared relic acquisition is worth listing even when there was no choice to make.
        internal bool ShowMatch => (!ResultOnly || Section == Section.Relics) && GoldTaken == null &&
            (PickupResolved ?? (Picks.Length > 0 || Section == Section.Shops));
    }

    private sealed record Visit(int Act, int Point, int Floor, string Type, string Source, JsonNode Stats,
        JsonObject[] Recorded, JsonObject[] Menus, bool Ancient, bool PreBoss, JsonArray Rooms, JsonObject[] Fights)
    {
        // Keep the original positions for pairing and for inferences that depend on absence.
        internal JsonObject[] Offers { get; } = Recorded.Where(ComparisonEvidence.ReadableContents).ToArray();
        internal bool Readable(JsonObject offer) => Recorded.Length == Offers.Length || Offers.Contains(offer);
        internal IEnumerable<JsonObject> Unreadable => Recorded.Length == Offers.Length ? [] : Recorded.Except(Offers);
        internal bool DamagedStock => Unreadable.Any(o => RunComparisonOffer.IsStock(o) || (string?)o["kind"] == "shop");
        internal int HopperRoom { get; } = Rooms.ToList().FindIndex(r => (r?["monster_ids"] as JsonArray)?
            .Any(id => (string?)id == "MONSTER.THIEVING_HOPPER") == true);
    }
    private sealed record History(Visit[] Visits, JsonObject? Records, bool NightTerrors, bool Midas)
    {
        internal bool Complete => (bool?)Records?["complete"] == true && Records["offers"] is JsonArray;
        internal Dictionary<int, CheckpointInventory> Entries { get; } = CheckpointInventories.Entries(Records);
        internal Dictionary<JsonObject, PotionAction> PotionActions { get; } = [];
        internal PotionTracker Potions { get; } = new();
        internal ILookup<(int Act, int Point), JsonArray> DropChecks { get; } =
            (Records?["potion_drops"] as JsonArray ?? []).OfType<JsonArray>()
                .ToLookup(c => ((int)c[0]![0]!, (int)c[0]![1]!));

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
                    var ancient = (string?)point["map_point_type"] == "ancient";
                    counts[type] = counts.GetValueOrDefault(type) + 1;
                    var source = type switch
                    {
                        "event" when ancient => $"ancient/{act}/{id}",
                        "event" => id!,
                        "shop" => $"shop/{++shop}",
                        _ => $"{act}/{type}/{counts[type]}/{id}"
                    };
                    var preBoss = type == "rest_site" &&
                        (points.ElementAtOrDefault(i + 1)?["rooms"] as JsonArray)?.FirstOrDefault()?["room_type"]?.ToString() == "boss";
                    visits.Add(new(act, i, floor, type, source, point["player_stats"]![0]!,
                        offers[(act, i)].ToArray(), menus[(act, i)].ToArray(), ancient, preBoss, rooms, fights[(act, i)].ToArray()));
                }
                act++;
            }
            bool Modifier(string id) => (history["modifiers"] as JsonArray ?? []).Any(m => (string?)m?["id"] == id);
            return new(visits.ToArray(), records, Modifier("MODIFIER.NIGHT_TERRORS"), Modifier("MODIFIER.MIDAS"));
        }
    }

    internal Line[] Compare(JsonObject left, JsonObject right, RunComparisonPair pair,
        RunComparisonData.RouteColumn[][] columns)
    {
        var a = History.Read(left, pair.LeftRecords);
        var b = History.Read(right, pair.RightRecords);
        var rows = new List<Line>();
        if (!a.Complete || !b.Complete)
            rows.Add(new(Section.Coverage, Difference.Unknown, null, a.Complete ? "" : name("Incomplete history"),
                null, b.Complete ? "" : name("Incomplete history")));
        var fires = Campfires(a, b, columns);
        var potions = new PotionRows(this, pair.Rewards, rows);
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
                if (key.Section == Section.PotionRewards) potions.Compare(l, r);
                else ComparePair(rows.Add, l, r);
                continue;
            }
            // An ambiguous match, absent coverage or interrupted choice cannot prove an extra opportunity.
            var unknown = first.Length > 1 || second.Length > 1 || !a.Complete || !b.Complete;
            foreach (var (observation, onLeft) in first.Select(o => (o, true)).Concat(second.Select(o => (o, false))))
                foreach (var side in observation.Standalone ?? [observation])
                {
                    if (!side.ShowUnpaired || side.Floor > (onLeft ? endB : endA)) continue;
                    var text = Describe(side);
                    var row = new Line(side.Section, unknown || side.Unknown ? Difference.Unknown : Difference.Extra,
                        onLeft ? side.Floor : null, onLeft ? text : "", onLeft ? null : side.Floor, onLeft ? "" : text,
                        onLeft ? Details(side, text) : default, onLeft ? default : Details(side, text));
                    if (side.Section == Section.PotionRewards) potions.AddUnpaired(side, row);
                    else rows.Add(row);
                }
        }
        potions.Resolve(a, b, name);
        a.Potions.Link(rows, left: true);
        b.Potions.Link(rows, left: false);
        var ordered = rows.OrderBy(r => r.Section).ThenBy(r => Math.Min(r.LeftFloor ?? int.MaxValue, r.RightFloor ?? int.MaxValue)).ToArray();
        return KeepRerollsTogether(ordered);
    }

    internal readonly record struct RerollLink(int From, int To, bool Left, bool Right, bool Separate);

    // Only connect recorded parents that are still visible. If the two runs lead from
    // one row to different replacements (or vice versa), neither link spans both runs.
    internal static IEnumerable<RerollLink> RerollLinks(IReadOnlyList<Line> rows)
    {
        var originals = new Dictionary<JsonObject, int>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].LeftDetail is { Rerolled: true, CardOffer: { } a }) originals[a] = i;
            if (rows[i].RightDetail is { Rerolled: true, CardOffer: { } b }) originals[b] = i;
        }
        if (originals.Count == 0) yield break;
        var links = new List<(int From, int To, bool Left)>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].LeftDetail.RerollParent is { } a && originals.TryGetValue(a, out var left)) links.Add((left, i, true));
            if (rows[i].RightDetail.RerollParent is { } b && originals.TryGetValue(b, out var right)) links.Add((right, i, false));
        }
        foreach (var pair in links.GroupBy(l => (l.From, l.To)))
        {
            var (from, to) = pair.Key;
            var separate = links.Any(l => (l.From == from) != (l.To == to));
            yield return new(from, to, pair.Any(l => l.Left), pair.Any(l => !l.Left), separate);
        }
    }

    // A replacement can pair to an earlier floor than its parent, or another
    // reward from the same room may have come between them.
    private static Line[] KeepRerollsTogether(Line[] rows)
    {
        var next = RerollLinks(rows).Where(l => !l.Separate).ToDictionary(l => l.From, l => l.To);
        if (next.Count == 0) return rows;
        var children = next.Values.ToHashSet();
        var placed = new HashSet<int>();
        var ordered = new List<Line>(rows.Length);
        foreach (var start in Enumerable.Range(0, rows.Length).OrderBy(children.Contains))
        {
            var row = start;
            while (placed.Add(row))
            {
                ordered.Add(rows[row]);
                if (!next.TryGetValue(row, out row)) break;
            }
        }
        return ordered.ToArray();
    }

    private static (Value[] Left, Value[] Right) Changes(Value[] left, Value[] right)
    {
        var extra = new List<Value>();
        var remaining = right.ToList();
        foreach (var value in left)
        {
            var i = remaining.FindIndex(value.Matches);
            if (i < 0) extra.Add(value);
            else remaining.RemoveAt(i);
        }
        return (extra.ToArray(), remaining.ToArray());
    }

    private static string Join(IEnumerable<Value> values) => string.Join(" · ", values.Select(v => v.Text));

    private static Part[]? PotionParts(Value[] values) =>
        values.Any(v => v.Faces != null) ? values.Select(v => v.Inline).ToArray() : null;

    private static Part[]? InlineParts(Value[]? values)
    {
        if (values is not { Length: > 0 }) return null;
        var parts = new List<Part>();
        foreach (var value in values)
        {
            if (parts.Count > 0) parts.Add(new("·"));
            if (value.Parts != null) parts.AddRange(value.Parts);
            else parts.Add(value.Inline);
        }
        return parts.ToArray();
    }

    // A changed offer and the purchase verdict belong to one shelf. Group before
    // filtering so a matching purchase stays visible alongside a changed offer.
    internal static IEnumerable<Line> ShopRows(IEnumerable<Line> lines)
    {
        foreach (var visit in lines.GroupBy(line => (line.LeftFloor, line.RightFloor)))
        {
            var first = visit.First();
            yield return first with { ShopPurchases = visit.Skip(1).SingleOrDefault() };
        }
    }

    // Keep branch pairing and filtering per prompt. Only adjacent steps with one common
    // mark and no separate explanation can share an event heading in the list.
    internal static IEnumerable<Line> EventRows(IEnumerable<Line> steps)
    {
        static bool Simple(Detail side) => side == default ||
            side is { Menus: not null, Status: null, Outcomes: null, Parts: null };
        static Detail Append(Detail first, Detail next) => next.Menus == null
            ? first : first with { Menus = [.. first.Menus!, .. next.Menus] };

        Line? pending = null;
        foreach (var step in steps)
        {
            if (pending is { RepeatingEvent: null } && pending.Difference == step.Difference &&
                pending.LeftFloor == step.LeftFloor && pending.RightFloor == step.RightFloor &&
                step.Difference is Difference.Match or Difference.Extra &&
                Simple(pending.LeftDetail) && Simple(pending.RightDetail) && Simple(step.LeftDetail) && Simple(step.RightDetail))
            {
                pending = pending with
                {
                    LeftDetail = Append(pending.LeftDetail, step.LeftDetail),
                    RightDetail = Append(pending.RightDetail, step.RightDetail)
                };
                continue;
            }
            if (pending != null) yield return pending;
            pending = step;
        }
        if (pending != null) yield return pending;
    }

    private Detail EventDetails(Observation row, Value[]? changedOutcomes)
    {
        // Keep confirmed gains with their choice. A named option below already shows its relic.
        var outcomes = (row.Results ?? []).Where(v => changedOutcomes == null ||
            v.Grant != CardGrant.None || v.Id.StartsWith("RELIC.", StringComparison.Ordinal) ||
            changedOutcomes.Any(c => ReferenceEquals(c, v))).ToList();
        MenuOption Option(Value value)
        {
            // Event picks point into this exact menu. Equal labels or keys can occur more than once.
            var picked = row.Picks.Any(p => ReferenceEquals(p, value));
            Part[] parts = value.Parts?.ToArray() ?? [value.Inline];
            if (picked && row.Results != null && value.Id != RanwidOptions + "RELIC")
            {
                // Keep a revealed relic or removed card in its original option, with its recorded state.
                for (int i = 0; i < parts.Length; i++)
                {
                    if ((string?)parts[i].Item?["id"] is not { } id) continue;
                    var match = Array.Find(row.Results, v => v.Faces is [var face] && (string?)face["id"] == id &&
                        (id.StartsWith("RELIC.", StringComparison.Ordinal) || v.Removed));
                    if (match == null) continue;
                    parts[i] = match.Inline with { Suffix = parts[i].Suffix ?? match.Inline.Suffix };
                    outcomes.Remove(match);
                }
            }
            return new(value.Key, picked, parts);
        }
        var menu = row.Menu!.Select(Option).ToArray();
        if (row.RelicPayout != null) outcomes.AddRange(row.RelicPayout);
        var unresolved = !menu.Any(o => o.Picked);
        // An omitted matching transformation still has a selected original. Changed
        // mappings already show that exact card, including when several copies look alike.
        var targets = row.Choices.Where(p => !row.Menu!.Any(v => ReferenceEquals(v, p)) &&
            !outcomes.Any(o => ReferenceEquals(o.TransformTarget, p)))
            .Select(p => p.Inline).ToArray();
        return new(row.Room, row.Subject, Menus: [menu], Status: unresolved ? name("Unresolved") : null,
            Parts: unresolved || targets.Length == 0 ? null : targets, Outcomes: InlineParts(outcomes.ToArray()))
        { RepeatingEvent = row.RepeatingEvent };
    }

    private Detail Details(Observation row, string text,
        Value[]? shown = null, Value[]? changedOutcomes = null)
    {
        if (IsPotion(row.Section))
        {
            if (row.Potions != null) return new(row.Room, Potions: row.Potions);
            if (row.Subject == null || text == "—") return new(row.Room);
            return new(row.Room, Potions: [new(row.Subject, text, PotionParts(shown ?? row.Actions))]);
        }
        if (IsEvent(row.Section) && row.Menu != null) return EventDetails(row, changedOutcomes);
        if (row.RestMenu != null)
            return new(row.Room, Menus: [row.RestMenu],
                Parts: row.Picks is [_, { Faces: not null } target] ? [target.Inline] : null,
                Status: row.Unknown ? name("Unknown") : null, Outcomes: shown == null ? null : InlineParts(shown[1..]));
        if (row.Section == Section.Relics)
            return new(row.Room, Parts: InlineParts(row.Menu ?? row.Actions), Status: row.ClaimStatus)
            { RelicSource = row.RelicSource };
        if (row.Section == Section.Rewards && row.Menu is [var prize] && row.Picks is [var claim])
            return new(row.Room, Menus: [[new(prize.Key, claim.Id == "take", [prize.Inline])]], Status: row.ClaimStatus);
        if (row.Section != Section.Cards)
        {
            var values = shown ?? row.Actions;
            return new(row.Room, Parts: values.Length > 1 || values.Any(v => v.Faces != null || v.Parts != null)
                ? InlineParts(values) : null)
            { Shop = row.Shop };
        }
        var picks = row.Picks.ToList();
        var options = new List<CardOption>();
        foreach (var option in row.Menu!)
        {
            var index = picks.FindIndex(p => p.Key == option.Key);
            if (index >= 0) picks.RemoveAt(index);
            options.Add(new(option.Id, option.Key, option.Text, index >= 0, option.Faces));
        }
        // Older menus may omit alternatives. Keep an observed action visible.
        options.AddRange(picks.Select(p => new CardOption(p.Id, p.Key, p.Text, true, p.Faces)));
        var unopened = row.UnopenedSkip != null;
        return new(row.Room, Cards: options.ToArray(), Status: unopened ? null : row.Results?.Single().Text)
        { CardOffer = row.CardOffer, Unopened = unopened };
    }

    internal static bool SameFace(JsonNode? a, JsonNode? b)
    {
        if (JsonNode.DeepEquals(a, b)) return true;
        if (a is not JsonObject first || b is not JsonObject second) return false;
        var left = first.DeepClone().AsObject();
        var right = second.DeepClone().AsObject();
        RunComparisonInventory.RemoveCardProvenance(left);
        RunComparisonInventory.RemoveCardProvenance(right);
        return JsonNode.DeepEquals(left, right);
    }

    // A checkmark can cover different payments, card modifiers or purchase orders.
    // Share a display only when it preserves every icon, preview and action in order.
    internal static bool SharedActivity(Line line)
    {
        static bool SameParts(Part[]? a, Part[]? b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                var x = a[i];
                var y = b[i];
                if (x.Key != y.Key || x.Removed != y.Removed || x.Prefix != y.Prefix || x.Suffix != y.Suffix) return false;
                if (!SameFace(x.Item, y.Item)) return false;
            }
            return true;
        }
        // One relic can explain two different claims. The status labels stay per run.
        if (line.Section == Section.Relics) return SameParts(line.LeftDetail.Parts, line.RightDetail.Parts);
        if (IsEvent(line.Section)) return line.LeftDetail.Outcomes != null && SameParts(line.LeftDetail.Outcomes, line.RightDetail.Outcomes);
        if (line.Difference != Difference.Match || line.Shift != null) return false;
        if (line.Section == Section.Shops) return SameParts(line.LeftDetail.Parts, line.RightDetail.Parts);
        if (line.LeftDetail.Potions is not { } left || line.RightDetail.Potions is not { } right) return false;
        return left.Length == right.Length && left.Zip(right).All(pair =>
            pair.First.Automatic == pair.Second.Automatic && pair.First.Verb == pair.Second.Verb && pair.First.Early == pair.Second.Early &&
            pair.First.Parts != null && SameParts(pair.First.Parts, pair.Second.Parts) &&
            SameParts(pair.First.Replaced, pair.Second.Replaced));
    }

    internal readonly record struct MenuSlot(MenuOption? Left, MenuOption? Right)
    {
        // A selected option can reveal a different card snapshot, such as an upgraded removal.
        internal bool Shared => Left != null && Right != null && Left.Key == Right.Key &&
            Left.Parts.Select(Face).SequenceEqual(Right.Parts.Select(Face));

        private static (string?, bool, int) Face(Part part) =>
            (part.Key, part.Removed, (int?)part.Item?["current_upgrade_level"] ?? 0);
    }

    // Targets are chosen copies, not additional alternatives. Match each one once,
    // independently of selection order, just like the underlying choice comparison.
    internal static MenuSlot[] TargetSlots(Line line)
    {
        static MenuOption[] Targets(Detail side) => side.Menus == null || side.Parts == null ? [] :
            side.Parts.Select(p => new MenuOption(p.Key!, true, [p])).ToArray();
        return MenuSlots(Targets(line.LeftDetail), Targets(line.RightDetail));
    }

    internal static MenuSlot[] MenuSlots(MenuOption[] left, MenuOption[] right)
    {
        var remaining = right.ToList();
        var slots = left.Select(option =>
        {
            var i = remaining.FindIndex(other => new MenuSlot(option, other).Shared);
            if (i < 0) return new MenuSlot(option, null);
            var slot = new MenuSlot(option, remaining[i]);
            remaining.RemoveAt(i);
            return slot;
        }).ToArray();
        // Stack unmatched versions only after reserving all exact copies.
        var next = 0;
        for (int i = 0; i < slots.Length && next < remaining.Count; i++)
            if (slots[i].Right == null) slots[i] = slots[i] with { Right = remaining[next++] };
        return [.. slots, .. remaining.Skip(next).Select(option => new MenuSlot(null, option))];
    }

    // Keep the left menu's order and reserve exact copies before pairing changed versions or filling gaps.
    // Relic actions and Skip have fixed columns outside the card grid.
    internal static CardSlot[] CardSlots(Line line)
    {
        var slots = (line.LeftDetail.Cards ?? []).Where(o => o.InCardGrid).Select(o => new CardSlot(o, null)).ToList();
        var right = (line.RightDetail.Cards ?? []).Where(o => o.InCardGrid).ToList();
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
        var text = Join(row.Actions);
        if (text.Length == 0) text = IsPotion(row.Section) && !row.Unknown ? "—" : name(row.Unknown ? "Unknown" : "None");
        return row.Subject == null || IsPotion(row.Section) ? text : $"{row.Subject} · {text}";
    }

    private static Difference CardOfferChoice(Value[] left, Value[] right, Value[] leftOnly, Value[] rightOnly, bool shared)
    {
        // A bundle is one pick. Ignore the order of its cards, not their multiplicity.
        static IEnumerable<string> Bundles(Value[] picks) => picks.Select(p => string.Join("/",
            p.Faces!.Select(f => ItemState(f, baseCard: true).ToJsonString()).Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal);
        static bool AllChanged(Value[] picks, Value[] changed) =>
            picks.All(p => p.Faces != null) && Changes(picks, changed).Left.Length == 0;
        static IEnumerable<string> Ids(Value[] picks) =>
            picks.SelectMany(p => p.Faces ?? []).Select(f => (string)f["id"]!);

        // Picking different versions that were available in both menus still only partly agrees.
        if (AllChanged(left, leftOnly) && AllChanged(right, rightOnly) && Bundles(left).SequenceEqual(Bundles(right)))
            return Difference.Match;
        return shared || Ids(left).Intersect(Ids(right)).Any() ? Difference.Partial : Difference.Choice;
    }

    private static bool ComparableOffer(Observation row)
    {
        if (row.Forced || row.ResultOnly || row.Picks.Length == 0) return false;
        if (IsEvent(row.Section))
            return !PromptCardChange(row.Picks[0].Id).Chosen || row.Choices.Length > 1;
        // A closed reward can be unclaimed without a recorded decision to pass.
        return row.Section is Section.Relics or Section.Rewards && row.Picks is [{ Id: "take" }];
    }

    private void ComparePair(Action<Line> emit, Observation a, Observation b)
    {
        Value[]? leftOutcomes = null, rightOutcomes = null;
        void Add(Difference kind, string left, string right, Value[]? showLeft = null, Value[]? showRight = null,
            bool resultAfterMatch = false, Difference? offerChoice = null) =>
            emit(new(a.Section, kind, a.Floor, left, b.Floor, right,
                Details(a, left, showLeft, leftOutcomes), Details(b, right, showRight, rightOutcomes))
            { ResultAfterMatch = resultAfterMatch, OfferChoice = offerChoice });
        void Delta(Difference kind, Value[] left, Value[] right, bool resultAfterMatch = false) =>
            Add(kind, left.Length == 0 ? "—" : Join(left), right.Length == 0 ? "—" : Join(right), left, right, resultAfterMatch);
        var (m, n) = Changes(a.Menu ?? [], b.Menu ?? []);
        if (a.Discounts != null && b.Discounts != null)
        {
            var (left, right) = Changes(a.Discounts, b.Discounts);
            m = [.. left, .. m];
            n = [.. right, .. n];
        }
        var choicesA = a.Choices;
        var choicesB = b.Choices;
        var (x, y) = Changes(choicesA, choicesB);
        var shared = a.Picks.Any(l => b.Picks.Any(r =>
            r.Id == l.Id || l.ExchangeSide != null && r.ExchangeSide == l.ExchangeSide));
        if (a.Section == Section.Cards)
        {
            // Compare the original cards independently of the relic buttons. Keep each actual
            // action for display and for linking a reroll to its own replacement.
            static bool MatchesSkip(Value[] action, Value[] skip, bool hasCardRelic) =>
                action is [{ Id: var id }] && IsRelicAction(id) &&
                skip is [{ Id: SkipId }] && !hasCardRelic;
            var changedOffer = m.Any(o => !IsRelicAction(o.Id)) || n.Any(o => !IsRelicAction(o.Id));
            var sameChoice = x.Length + y.Length == 0 || MatchesSkip(choicesA, choicesB, b.HasCardRelic) ||
                MatchesSkip(choicesB, choicesA, a.HasCardRelic);
            // Other unclaimed menus establish only that no card was taken.
            static Difference AgainstUnclaimed(Value[] other) =>
                other.Any(p => p.Faces != null) ? Difference.Result : Difference.Unknown;
            var kind = a.Unknown || b.Unknown ? Difference.Unknown : changedOffer ? Difference.Offer :
                choicesA.Length == 0 ? AgainstUnclaimed(choicesB) : choicesB.Length == 0 ? AgainstUnclaimed(choicesA) :
                sameChoice ? Difference.Match : shared ? Difference.Partial : Difference.Choice;
            Difference? choice = kind != Difference.Offer || choicesA.Length == 0 || choicesB.Length == 0 ? null :
                sameChoice ? Difference.Match : CardOfferChoice(x, y, m, n, shared);
            Add(kind, Describe(a), Describe(b), offerChoice: choice);
            return;
        }
        if (a.Forced && b.Forced && m.Length + n.Length == 0) return;
        // Keep the prompt with its consequences, including when only the outcome differs.
        var changedOutcome = false;
        if (IsEvent(a.Section) && (a.Results != null || b.Results != null))
        {
            // A shared grant explains the choice but its draw can pair with an entirely different visit.
            static Value[] LocalResults(Observation row) =>
                row.Results?.Where(v => v.Grant != CardGrant.SharedDraw).ToArray() ?? [];
            (leftOutcomes, rightOutcomes) = Changes(LocalResults(a), LocalResults(b));
            changedOutcome = leftOutcomes.Length + rightOutcomes.Length > 0;
        }
        // Addressed relics are compared by draw elsewhere. Missing room evidence isn't an empty payout.
        if (a.RelicPayout != null && b.RelicPayout != null)
        {
            var (left, right) = Changes(a.RelicPayout, b.RelicPayout);
            changedOutcome |= left.Length + right.Length > 0;
        }
        // Missing stock or belt checkpoints alone aren't evidence of activity.
        if (a.Section == Section.PotionRewards && a.Actions.Length == 0 && b.Actions.Length == 0 &&
            (a.Address.StartsWith("shop/", StringComparison.Ordinal) || a.Address.StartsWith("capacity/", StringComparison.Ordinal))) return;
        if (a.Unknown || b.Unknown)
        {
            Add(Difference.Unknown, Describe(a), Describe(b));
            return;
        }
        // A confirmed Rest bonus replaces the checkmark, not the decision it explains.
        if (m.Length + n.Length == 0 && x.Length + y.Length == 0 && a.ShowMatch && b.ShowMatch)
        {
            if (a.Rest is { } restA && b.Rest is { } restB && restA.DiffersFrom(restB))
                Delta(Difference.Result, RestDetails(restA), RestDetails(restB), resultAfterMatch: true);
            else Add(changedOutcome ? Difference.Result : Difference.Match, Describe(a), Describe(b), resultAfterMatch: changedOutcome);
        }
        if (m.Length + n.Length > 0 && a.Section == Section.Shops)
        {
            Delta(Difference.Offer, m, n);
            if (x.Length + y.Length == 0 && a.Picks.Length > 0)
                Add(Difference.Match, Describe(a), Describe(b));
        }
        else if (m.Length + n.Length > 0)
        {
            Difference? choice = !ComparableOffer(a) || !ComparableOffer(b) ? null :
                x.Length + y.Length == 0 ? Difference.Match : shared ? Difference.Partial : Difference.Choice;
            Add(Difference.Offer, Describe(a), Describe(b), offerChoice: choice);
        }
        if (x.Length + y.Length > 0 && (m.Length + n.Length == 0 || a.Section == Section.Shops))
        {
            var costOnly = a.Section == Section.Shops &&
                x.Select(v => v.State).Order().SequenceEqual(y.Select(v => v.State).Order());
            var resultOnly = costOnly || a.ResultOnly || b.ResultOnly;
            var kind = resultOnly ? Difference.Result : shared ? Difference.Partial : Difference.Choice;
            if (a.Section == Section.Shops) Delta(kind, x, y, resultAfterMatch: costOnly);
            else Add(kind, Describe(a), Describe(b));
            if (IsPotion(a.Section)) return;
        }
        if (IsEvent(a.Section) || a.Section == Section.Campfires) return;
        var (u, v) = Changes(a.Results ?? [], b.Results ?? []);
        if (u.Length + v.Length > 0) Delta(Difference.Result, u, v);
    }

    private static bool Previewable(string id) => id.StartsWith("CARD.", StringComparison.Ordinal) ||
        id.StartsWith("RELIC.", StringComparison.Ordinal) || id.StartsWith("POTION.", StringComparison.Ordinal);

    private Value Label(string id) => new(id, name(id), Faces: Previewable(id) ? [new JsonObject { ["id"] = id }] : null);
    private Value ChangedCard(History run, Visit visit, string id, bool upgrade)
    {
        var downgrades = (visit.Stats["downgraded_cards"] as JsonArray)?.Count(card => (string?)card == id) ?? 0;
        var level = RunComparisonInventory.ChangedLevel(id, upgrade, run.Entries.GetValueOrDefault(visit.Floor), downgrades);
        // The preview shows the result. The decision still compares the selected card ID.
        return Item(new JsonObject { ["id"] = id, ["current_upgrade_level"] = level }) with { State = "" };
    }

    private static JsonObject ItemState(JsonNode value, bool baseCard = false)
    {
        var state = baseCard ? RewardCorrespondence.BaseCard(value) : value.DeepClone().AsObject();
        RunComparisonInventory.RemoveCardProvenance(state);
        state.Remove("slot_index");
        return state;
    }

    private Value Item(JsonNode value, bool shopCard = false)
    {
        var id = (string)value["id"]!;
        var state = ItemState(value);
        // Shop cards have no natural upgrades or enchantments. Eggs and Fresnel Lens
        // can also refresh unsold cards mid-visit. Keep the actual face for inspection.
        if (shopCard)
        {
            if ((int?)state["current_upgrade_level"] == 1) state.Remove("current_upgrade_level");
            if ((string?)state["enchantment"]?["id"] == "ENCHANTMENT.NIMBLE") state.Remove("enchantment");
        }
        var upgrades = (int?)value["current_upgrade_level"] ?? 0;
        var text = name(id) + (upgrades > 0 ? "+" + (upgrades > 1 ? upgrades.ToString() : "") : "");
        var suffix = value["enchantment"]?["id"] is JsonValue enchantment ? " · " + name((string)enchantment!) : null;
        return new(id, text, state.ToJsonString(), Faces: Previewable(id) ? [value] : null, Suffix: suffix);
    }

    private IEnumerable<Observation> Observations(History run, RewardCorrespondence links,
        Dictionary<Visit, string> campfires, HashSet<string> totalsOnly)
    {
        var hasCardRelic = false;
        foreach (var visit in run.Visits)
        {
            // A Driftwood replacement has no Reroll button, but its owner still has Driftwood.
            if (visit.Stats["relic_choices"] is JsonArray relics && relics.Any(r => (bool?)r!["was_picked"] == true &&
                (string?)r["choice"] is "RELIC.DRIFTWOOD" or "RELIC.PAELS_WING")) hasCardRelic = true;
            if (visit.Type == "rest_site")
                foreach (var row in RestActions(run, visit, campfires[visit])) yield return row;
            if (visit.Type == "shop" || visit.Recorded.Any(o => (string?)o["kind"] == "fake_merchant"))
                yield return Shop(visit, run.Entries.GetValueOrDefault(visit.Floor));
            foreach (var offer in visit.Recorded)
            {
                if ((string?)offer["kind"] != "reward" || RunComparisonOffer.IsReturnedCard(offer) ||
                    ComparisonEvidence.FirstType(offer) != "card" && !ComparisonEvidence.EmptyPicker(offer)) continue;
                yield return visit.Readable(offer) ? Cards(offer, visit, links, hasCardRelic) :
                    new(Section.Cards, (string)offer["address"]!, visit.Floor, [], [Label("Unknown")], Unknown: true);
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

    private sealed record RestEffect(int? Hp, bool? Pillow, bool Humidifier)
    {
        internal bool DiffersFrom(RestEffect other) => Humidifier != other.Humidifier ||
            Pillow != null && other.Pillow != null && Pillow != other.Pillow;
    }

    private Value[] RestDetails(RestEffect rest)
    {
        var heal = Label("rest/HEAL");
        var bonuses = new List<Value>();
        if (rest.Pillow == true) bonuses.Add(Label("RELIC.REGAL_PILLOW"));
        if (rest.Humidifier) bonuses.Add(Label("RELIC.STONE_HUMIDIFIER"));

        // A bonus explains the healing, not a separate reward.
        var parts = new List<Part>();
        var text = rest.Hp == null ? "" : $"+{rest.Hp} {name("HP")}";
        if (text.Length > 0) parts.Add(new(text));
        if (bonuses.Count > 0)
        {
            text = $"{text} ({string.Join(" ", bonuses.Select(b => b.Text))})".TrimStart();
            parts.Add(new("("));
            parts.AddRange(bonuses.Select(b => b.Inline));
            parts.Add(new(")"));
        }
        return parts.Count == 0 ? [heal] : [heal, new("rest/result", text) { Parts = parts.ToArray() }];
    }

    private static RestEffect? RestHealing(History run, Visit visit, JsonArray actions)
    {
        var stats = visit.Stats;
        if (run.Entries.GetValueOrDefault(visit.Floor) is not { } entry) return null;
        bool Held(string id) => entry.ActiveRelics.Any(r => (string?)r["id"] == id);
        var gained = (int?)stats["max_hp_gained"] ?? 0;
        var humidifier = gained > 0 && Held("RELIC.STONE_HUMIDIFIER");
        var dig = actions.Any(a => (string?)a == "DIG");
        var pillow = !run.NightTerrors && (dig || Held("RELIC.REGAL_PILLOW"));
        // A potion, Cook or a dug-up relic can mix other healing into the total.
        // Smith and Lift do not. A known absence of Pillow still rules out its bonus.
        if (dig || actions.Any(a => (string?)a == "COOK") ||
            (int?)stats["hp_healed"] is not int healed || (int?)stats["max_hp"] is not int max ||
            (stats["potion_used"] as JsonArray ?? []).Any(p => (string?)p is
                "POTION.BLOOD_POTION" or "POTION.AMBERGRIS" or "POTION.FRUIT_JUICE"))
            return new(null, pillow ? null : false, humidifier);

        // The floor total includes Eternal Feather on entry and the HP gained with
        // Stone Humidifier after Rest. Only the latter depends on choosing Rest.
        var feather = Held("RELIC.ETERNAL_FEATHER") ? entry.Deck.Length / 5 * 3 : 0;
        var rest = Math.Max(gained, healed - feather);
        // Night Terrors already heals to full. A capped Pillow only counts if
        // at least one point exceeded the ordinary (truncated) 30% heal.
        return new(rest, pillow && rest - gained > (max - gained) * 3 / 10, humidifier);
    }

    // RestSiteOption.Generate builds a single menu on entry. A second
    // action uses the remaining buttons, even if the first changed the inventory.
    private static IEnumerable<string> RestButtons(History run, int floor)
    {
        yield return "HEAL";
        if (!run.Midas) yield return "SMITH";
        if (!run.Entries.TryGetValue(floor, out var entry)) yield break;

        foreach (var card in entry.Deck)
        {
            if ((string?)card["id"] == "CARD.BYRDONIS_EGG") yield return "HATCH";
            if ((string?)card["enchantment"]?["id"] == "ENCHANTMENT.CLONE") yield return "CLONE";
        }
        foreach (var relic in entry.ActiveRelics)
        {
            int Counter(string key) => (int?)(relic["props"]?["ints"] as JsonArray)?
                .FirstOrDefault(p => (string?)p?["name"] == key)?["value"] ?? 0;
            var button = (string?)relic["id"] switch
            {
                "RELIC.SHOVEL" => "DIG",
                "RELIC.MEAT_CLEAVER" => "COOK",
                "RELIC.PUMPKIN_CANDLE" => "KINDLE",
                "RELIC.WUPPY" => "RESTORE",
                "RELIC.GIRYA" when Counter("TimesLifted") < 3 => "LIFT",
                "RELIC.BYRDPIP" when Counter("SwoopsPlayed") >= 6 => "EVOLVE",
                _ => null
            };
            if (button != null) yield return button;
        }
    }

    private IEnumerable<Observation> RestActions(History run, Visit visit, string key)
    {
        var actions = visit.Stats["rest_site_choices"] as JsonArray ?? [];
        // A later recorded pick is also evidence of its button in an older history.
        var buttons = RestButtons(run, visit.Floor).Union(actions.Select(a => (string)a!)).ToList();
        MenuOption[] Menu(string? picked) => buttons.Select(id =>
        {
            var option = Label("rest/" + id);
            return new MenuOption(option.Id, picked == id, [option.Inline]);
        }).ToArray();
        if (actions.Count == 0)
            yield return new Observation(Section.Campfires, key + "/0", visit.Floor, [], Unknown: true) { RestMenu = Menu(null) };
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
                {
                    if (action == "SMITH") picks.Add(ChangedCard(run, visit, (string)cards[0]!, upgrade: true));
                    else
                    {
                        var target = cards[0] is JsonObject card ? Item(card) : Label((string)cards[0]!);
                        picks.Add(target with { Removed = true });
                    }
                }
                else
                {
                    picks.Add(Label("Unknown"));
                    unknown = true;
                }
            }
            yield return new Observation(Section.Campfires, $"{key}/{i}", visit.Floor, picks.ToArray(), Unknown: unknown)
            {
                RestMenu = Menu(action),
                Rest = action == "HEAL" ? RestHealing(run, visit, actions) : null
            };
            buttons.Remove(action);
        }
    }

    private Observation Cards(JsonObject offer, Visit visit, RewardCorrespondence links, bool hasCardRelic)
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
                var option = new Value(string.Join("/", group.Select(v => v.Key)), Join(group),
                    Faces: group.SelectMany(v => v.Faces!).ToArray());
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
            "SACRIFICE" => "Sacrificed",
            _ => "alternative/" + id
        }));
        var readable = ComparisonEvidence.ReadableAlternatives(offer);
        if (readable && offer["alternatives"] is JsonArray alternatives)
            foreach (var alt in alternatives) menu.Add(Alternative((string)alt!));
        var state = (string?)offer["state"];
        if (state == "rerolled") picked = [Alternative("REROLL")];
        else if (state == "unresolved") picked.Clear();
        else if (picked.Count == 0)
        {
            var last = offer["actions"]!.AsArray().MaxBy(a => (int)a!["order"]!);
            if ((string?)last?["alternative"] is { } id) picked.Add(Alternative(id));
        }
        // Score an unopened reward as Skip without recording a pick. A separate
        // picker or a reroll already displayed its cards.
        var unopenedSkip = state == "closed" && offer["actions"] is JsonArray { Count: 0 } && offer["parent"] == null
            ? menu.FirstOrDefault(o => o.Id == SkipId) : null;
        Value[]? status = picked.Count == 0 ? [Label(state == "unresolved" ? "Unresolved" : "Unclaimed")] : null;
        var linked = links.CardOffer(offer);
        // Older relic pickers can be recorded as a lone grant. It cannot establish a choice.
        var unknown = !readable || state == "unresolved" || (linked == null
            ? (status != null && unopenedSkip == null) || !links.UniqueCardOffer(offer)
            : (string?)linked.Other.Record["kind"] != "reward");
        return new(Section.Cards, key, visit.Floor, picked.ToArray(), menu.ToArray(), Results: status, Unknown: unknown,
            Room: (int)offer["at"]![2]!)
        { CardOffer = offer, UnopenedSkip = unopenedSkip, HasCardRelic = hasCardRelic || menu.Any(o => IsRelicAction(o.Id)) };
    }

    private Value Deal(JsonNode item)
    {
        var value = item["value"]!;
        if (value["option_id"] is JsonValue option)
        {
            var choice = value["relic"] is JsonObject relic ? Item(relic) : Label((string)option!);
            return choice with
            {
                State = $"{option}/{choice.State}/{item["initial_price"]}",
                ExchangeSide = item["initial_price"] is { } cost ? $"{option}/{cost}" : null,
                Suffix = item["initial_price"] is { } price ? $" ({price})" : null
            };
        }
        var selected = Item(value);
        if (item["original"] is not { } original) return selected;
        var outgoing = Item(original);
        return Change(outgoing.Id, outgoing, selected, outgoing.State + selected.Key) with { ExchangeSide = selected.Id };
    }

    internal const string RanwidOptions = "RANWID_THE_ELDER.pages.INITIAL.options.";
    internal const string FuturePotionOption = "THE_FUTURE_OF_POTIONS.pages.INITIAL.options.POTION";

    internal static (JsonObject Item, bool KnownState)? RanwidPayment(string key, string id, CheckpointInventory? entry)
    {
        if (key is not (RanwidOptions + "POTION" or RanwidOptions + "RELIC")) return null;
        // Menus store IDs only. A unique copy at entry also identifies a wax relic and its preview.
        if (key == RanwidOptions + "RELIC" && entry?.UniqueActiveRelic(id) is { } relic) return (relic, true);
        return (new JsonObject { ["id"] = id }, false);
    }

    private IEnumerable<Observation> Events(Visit visit, CheckpointInventory? entry)
    {
        var section = visit.Ancient ? Section.Ancients : Section.Events;
        var subject = visit.Ancient ? null : name(visit.Source);
        foreach (var offer in visit.Recorded.Where(o => (string?)o["kind"] is "ancient" or "trade" ||
                     (string?)o["source"] == "EVENT.WELCOME_TO_WONGOS" && (string?)o["kind"] == "shop"))
        {
            if (!visit.Readable(offer))
            {
                yield return new(section, visit.Source, visit.Floor, [], Unknown: true, Subject: subject);
                continue;
            }
            var menu = offer["items"]!.AsArray().Select(i => Deal(i!)).ToArray();
            var picks = RunComparisonOffer.AcquiredItems(offer).Select(a => menu[a.Position]).ToArray();
            yield return new(section, visit.Source, visit.Floor, picks, menu,
                Unknown: picks.Length == 0 || (string?)offer["state"] == "unresolved", Subject: subject);
        }
        if (visit.Menus.Length == 0 && visit.Recorded.All(o => (string?)o["kind"] is not ("ancient" or "trade" or "shop" or "fake_merchant")))
            yield return new(section, visit.Source, visit.Floor, [Label((string)visit.Rooms[0]!["model_id"]!)], Unknown: true);
        var branch = visit.Source;
        var repeating = visit.Source is "EVENT.SLIPPERY_BRIDGE" or "EVENT.ENDLESS_CONVEYOR" or "EVENT.ABYSSAL_BATHS";
        foreach (var page in visit.Menus)
        {
            var options = page["options"]!.AsArray();
            if (options.Count < 2) continue;
            var locked = (page["locked"] as JsonArray ?? []).Select(i => (int)i!).ToHashSet();
            var menu = options.Select((option, i) =>
            {
                var parts = option is JsonArray pair ? pair.Select(p => (string)p!).ToArray() : [(string)option!];
                var suffix = locked.Contains(i) ? $" ({name("Locked")})" : null;
                var state = $"{option}/{locked.Contains(i)}";
                if (parts is [var key, var id] && RanwidPayment(key, id, entry) is { } payment)
                {
                    var title = paymentTitle?.Invoke(key, payment.Item) ?? name(id);
                    var cost = Item(payment.Item);
                    return new Value(key, title, state)
                    {
                        PaymentState = payment.KnownState ? cost.State : null,
                        Parts = [new(title), cost.Inline with { Suffix = suffix }]
                    };
                }
                // Events can record an item alone or on either side of an option label.
                var labels = parts.Select(Label).ToArray();
                labels[^1] = labels[^1] with { Suffix = suffix };
                // This menu stores the potion and offered card type instead of the option key.
                var choice = new Value(parts[0], Join(labels), state) { Parts = InlineParts(labels) };
                if (visit.Source != "EVENT.THE_FUTURE_OF_POTIONS" || labels is not [{ Faces: [JsonObject potion] } costLabel, var type])
                    return choice;
                choice = choice with { ExchangeSide = type.Id };
                return paymentTitle?.Invoke(FuturePotionOption, potion) is { Length: > 0 } insert
                    ? choice with { Caption = $"{insert} · {choice.Caption}", Parts = [new(insert), costLabel.Inline, new("·"), type.Inline] }
                    : choice;
            }).ToArray();
            int? index = (int?)page["chosen"];
            var picked = index is int n ? menu[n] : Label("Unresolved");
            var forced = options.Count - locked.Count <= 1;
            yield return new(section, branch, visit.Floor, [picked], menu, Unknown: index == null,
                Subject: subject, Forced: forced)
            { RepeatingEvent = repeating ? visit.Source : null };
            branch += "/" + picked.Key;
        }
    }

    private Observation Shop(Visit visit, CheckpointInventory? entry)
    {
        var receipt = new List<(int Order, Value Item)>();
        var stock = new List<Value>();
        var display = new List<ShopItem>();
        var shelves = visit.Offers.Where(RunComparisonOffer.IsStock).ToArray();
        // Only a regular merchant applies discounts. Buying Membership Card changes
        // later payments and restocks, never the terms of the initial offer.
        const string membership = "RELIC.MEMBERSHIP_CARD", courier = "RELIC.THE_COURIER";
        var discounts = visit.Type == "shop" ? entry?.ActiveRelics.Select(r => (string)r["id"]!)
            .Where(id => id is membership or courier).ToArray() : null;
        decimal? factor = discounts == null ? null :
            (discounts.Contains(membership) ? .5m : 1m) * (discounts.Contains(courier) ? .8m : 1m);
        var boughtCard = shelves.SelectMany(s => RunComparisonOffer.AcquiredItems(s)
            .Where(a => (string?)s["items"]![a.Position]!["value"]?["id"] == membership)
            .Select(a => (int?)a.Order)).FirstOrDefault();
        Value StockItem(JsonNode item) => Item(item["value"]!, (string?)item["type"] == "card");
        foreach (var shelf in shelves)
        {
            var items = shelf["items"]!.AsArray();
            var shelfFactor = factor;
            if (boughtCard != null && shelf["parent"] is { } parent && parent["item"] is JsonValue slot &&
                shelf.Parent![(int)parent["offer"]!] is JsonObject previous && shelves.Contains(previous) &&
                RunComparisonOffer.ForItem(previous, (int)slot).AcquisitionOrder >= boughtCard)
                shelfFactor *= .5m;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i]!;
                var outcome = RunComparisonOffer.ForItem(shelf, i);
                var type = (string)item["type"]!;
                var price = (int?)item["initial_price"];
                display.Add(new(type, (int?)item["slot"] ?? i, item["value"], price, outcome, RunComparisonOffer.IsRestock(shelf)));
                var removal = type == "removal";
                var value = removal ? Label("Removal") : StockItem(item);
                stock.Add(value with { State = $"{value.State}/{item["slot"]}", Price = price, PriceFactor = shelfFactor });
                if (outcome.AcquisitionOrder is not int order) continue;
                if (removal) value = StockItem(item);
                receipt.Add((order, value with
                {
                    Id = removal ? "Removal" : value.Id,
                    State = $"{item["type"]}/{value.Key}/{outcome.State}",
                    Price = outcome.Paid,
                    PriceFactor = boughtCard < order ? factor * .5m : factor,
                    Suffix = outcome.State == "combat_reward" ? $" ({name(outcome.Caption)})" : value.Suffix,
                    Removed = removal
                }));
            }
        }
        // Show services after merchandise without changing when discounts took effect.
        var purchases = receipt.OrderBy(p => p.Item.Removed).ThenBy(p => p.Order).Select(p => p.Item).ToArray();
        var incomplete = visit.DamagedStock || shelves.Length == 0 || shelves.Any(o => (string?)o["state"] != "closed");
        return new(Section.Shops, visit.Source, visit.Floor, purchases, stock.ToArray(), Unknown: incomplete)
        {
            Discounts = discounts?.Select(Label).ToArray(),
            Shop = new(display.ToArray(), discounts, Join(purchases), incomplete)
        };
    }
}
