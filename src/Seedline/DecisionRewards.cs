using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    private IEnumerable<Observation> Rewards(History run, RewardCorrespondence links, Dictionary<Visit, string> campfires,
        HashSet<string> totalsOnly)
    {
        var belts = RunComparisonData.BeltsByFloor(run.Records);
        var combatsSincePael = 0;
        var sozu = false;
        var ectoplasm = false;
        foreach (var visit in run.Visits)
        {
            var floor = visit.Floor;
            if (visit.Ancient && (string?)visit.Rooms[0]!["model_id"] == "EVENT.PAEL") combatsSincePael = 0;
            var source = campfires.GetValueOrDefault(visit, visit.Source);
            var potions = visit.Offers.Where(o => (string?)o["kind"] == "reward" &&
                (string?)o["items"]?[0]?["type"] == "potion").ToArray();
            // The native list orders uses across the whole visit. A combat use is recorded
            // before its effect, so a last use can be missing from the completed actions.
            var totals = (visit.Stats["potion_used"] as JsonArray ?? []).Select(id => (string)id!).ToList();
            var outside = totals.ToList();
            var battles = new List<string>();
            var fightRoom = 0;
            for (int room = 0; room < visit.Rooms.Count; room++)
            {
                var battle = visit.Rooms[room]!;
                if ((string?)battle["room_type"] is not ("monster" or "elite" or "boss")) continue;
                var key = $"{visit.Source}/{battles.Count}/{battle["model_id"]}";
                battles.Add(key);
                fightRoom = room;
                var fight = visit.Fights.FirstOrDefault(f => (int)f["at"]![2]! == room);
                if (fight?["potion_uses"] is not JsonArray uses) continue;
                foreach (var id in uses)
                    if (!outside.Remove((string)id!)) totals.Add((string)id!);
            }
            var totalsOnlyHere = totalsOnly.Contains(visit.Source);
            yield return new(Section.PotionUse, $"uses/{source}", floor,
                totals.Select((id, i) => Label(id) with { Id = $"{i}/{id}" }).ToArray(), Subject: "Used",
                Room: !totalsOnlyHere && battles.Count == 1 && outside.Count == 0 ? fightRoom : 0);
            // These events lock manual discards and record their payment as a discard.
            List<string> discards = visit.Source is "EVENT.RANWID_THE_ELDER" or "EVENT.STONE_OF_ALL_TIME" or "EVENT.THE_FUTURE_OF_POTIONS"
                ? [] : (visit.Stats["potion_discarded"] as JsonArray ?? []).Select(id => (string)id!).ToList();
            var (_, entry, victory) = belts.GetValueOrDefault(floor);
            var after = belts.GetValueOrDefault(floor + 1).FirstEntry;
            if (run.Complete)
                run.Potions.Observe(visit, entry, victory, after, totals, discards, visit == run.Visits[^1]);
            Value[] purchases = [];
            if (visit.Type == "shop" || visit.Offers.Any(RunComparisonOffer.IsStock))
            {
                // A reward on the same visit has its own belt comparison.
                var shop = ShopPotions(visit, visit.Type == "shop" && potions.Length == 0 ? discards : [], totals.Count > 0, entry, after);
                purchases = shop.Bought;
                yield return shop.Row;
            }
            var before = battles.Count > 0 ? victory : entry;
            var phase = battles.FirstOrDefault() ?? source;
            // A fatal fight has uses but no post-victory reward phase to compare.
            var lostFight = victory == null && battles.Count == 1 && visit == run.Visits[^1] &&
                run.FatalEncounter != null && (string?)visit.Rooms[fightRoom]!["model_id"] == run.FatalEncounter;
            if (!lostFight)
            {
                var capacityKnown = before != null && after != null && battles.Count <= 1;
                Value[] capacity = capacityKnown && before!.Count != after!.Count ? [new($"capacity/{after.Count}", $"×{after.Count}")] : [];
                yield return new(Section.PotionRewards, $"capacity/{phase}", floor, [], Results: capacity,
                    Unknown: !capacityKnown, Subject: "Capacity", Room: fightRoom);
            }
            Observation Discards(Value[] items) => new(Section.PotionRewards, $"retain/{phase}", floor,
                items, Subject: "Discarded");
            if (potions.Length == 0 && visit.Type != "shop") yield return Discards(discards.Select(Label).ToArray());
            BeltChange? perDraw = null;
            if (potions.Length > 0)
            {
                var menu = potions.Select(p => Item(p["items"]![0]!["value"]!)).ToArray();
                var room = (int)potions[0]["at"]![2]!;
                if (potions.Any(p => (int)p["at"]![2]! != room)) room = 0;
                var unknown = before == null || after == null || battles.Count > 1 ||
                    potions.Any(p => (string?)p["state"] != "closed") || visit.Offers.Any(RunComparisonOffer.IsStock);
                // A missing copy could have been used or discarded. Without matching phase records,
                // compare the observed belt changes without assigning a floor use to either phase.
                var steps = RoomSequenceStep.AtFloor(run.Records, floor);
                var uncertainUses = totalsOnlyHere && totals.Count > 0;
                var remaining = discards.ToList();
                var belt = Pickup(run, visit, potions, purchases, before, after, totalsOnlyHere ? [] : outside,
                    remaining, steps, unknown, uncertainUses, sozu);
                if (belt.Independent) belt = AssignPotionDraws(run, links, potions, belt);
                var independent = Discards(remaining.Select(Label).ToArray());
                // A loss may stand for a discard only when this belt row is actually displayed.
                var standalone = uncertainUses ? Discards(discards.Select(Label).ToArray()) :
                    Discards([.. independent.Picks, .. belt.StandaloneDiscards]);
                var fixedOffers = potions.Where(p => Draw(p) == null).ToArray();
                if (fixedOffers.Length > 0)
                {
                    var key = $"offers/{source}";
                    yield return new(Section.PotionRewards, key, floor, [],
                        Results: fixedOffers.Select(p => Item(p["items"]![0]!["value"]!)).ToArray(),
                        Standalone: fixedOffers.Select(p => PotionReward(p, key)).ToArray(), Subject: "Offered", Room: room);
                }
                var singleItem = potions.Length == 1 ? potions[0]["items"]![0]!.AsObject() : null;
                yield return new(Section.PotionRewards, $"retain/{phase}", floor, belt.Delta, menu,
                    Unknown: unknown, Subject: "Change", Standalone: [standalone], ResultOnly: uncertainUses,
                    Room: room, Potions: belt.Actions, PickupResolved: belt.Claim != null,
                    PotionItem: belt.OnlyOffer ? singleItem : null, BeltItems: belt.Shown)
                { IndependentDiscards = independent };
                if (!unknown && (singleItem != null ? belt.Claim != null : belt.Independent))
                    perDraw = belt;
            }

            var gains = new List<Value>();
            var events = visit.Type == "event" ? new EventAttribution(this, run, visit) : null;
            var relicGrants = new List<(int Room, string Source, Value Relic)>();
            List<JsonObject>? toyBox = null;
            var potionGrants = new List<Value>();
            if (visit.HopperRoom >= 0 && Recovery(run, visit, visit != run.Visits[^1] || victory != null) is { } recovery)
                yield return recovery;
            foreach (var offer in visit.Offers)
            {
                var kind = (string?)offer["kind"];
                if (kind is not ("reward" or "grant" or "transform") ||
                    offer["items"] is not JsonArray { Count: > 0 } items || RunComparisonOffer.IsReturnedCard(offer)) continue;
                var type = (string?)items[0]!["type"];
                if (RunComparisonOffer.IsToothReturn(offer))
                {
                    // Each combat returns one stored card. Count fights, not grants, so a gap cannot shift later pairs.
                    var room = (int)offer["at"]![2]!;
                    var ordinal = combatsSincePael + visit.Rooms.Take(room).Count(r =>
                        (string?)r!["room_type"] is "monster" or "elite" or "boss");
                    yield return new(Section.Rewards, $"tooth/{ordinal}", floor, [], Room: room,
                        Results: [Item(items[0]!["value"]!)], Unknown: !RunComparisonOffer.ForItem(offer, 0).Taken);
                    continue;
                }
                if (kind == "reward" && type == "relic" && (string?)offer["source"] == "RELIC.TOY_BOX")
                {
                    (toyBox ??= []).Add(offer);
                    continue;
                }
                var address = (string)offer["address"]!;
                var owner = events?.Owns(offer) == true ? events : null;
                var results = owner?.Outcomes ?? gains;
                void RecordCard(Value card)
                {
                    if (owner == null) gains.Add(card);
                    else owner.RecordCard(offer, card);
                }
                Value Transformation(JsonNode item, string? pairedDraw = null)
                {
                    var original = Item(item["original"]!);
                    var target = owner?.TransformTarget(original);
                    // A shared draw already compares its result, even against a direct grant.
                    if (pairedDraw != null)
                        return new($"transform/{original.Key}/{pairedDraw}", original.Caption, Faces: original.Faces,
                            Prefix: $"{name("Transform")} ·", Suffix: original.Suffix)
                        { TransformTarget = target };
                    var replacement = Item(item["value"]!);
                    return Change(original.Key + replacement.Key, original, replacement) with { TransformTarget = target };
                }
                if (Draw(offer) is { } draw)
                {
                    var item = items[0]!;
                    if (kind == "grant" && !RunComparisonOffer.ForItem(offer, 0).Taken) continue;
                    var result = Item(item["value"]!);
                    var key = $"draw/{draw}";
                    var ambiguous = !links.UniqueDraw(item.AsObject());
                    if ((string?)item["type"] == "relic")
                    {
                        if (kind == "grant" && owner?.NamesRelic(result.Id) == true)
                        {
                            owner.Outcomes.Add(result);
                            continue;
                        }
                        var claim = Claim(visit, offer, key, result);
                        yield return claim with { Unknown = ambiguous || claim.Unknown };
                        continue;
                    }
                    var section = (string?)item["type"] == "potion" ? Section.PotionRewards : Section.Rewards;
                    var paired = links.Item(item.AsObject());
                    if (section == Section.Rewards && paired == null)
                    {
                        if (kind == "transform") RecordCard(Transformation(item));
                        else RecordCard(kind == "grant" ? result with { Grant = CardGrant.Direct } : result);
                        continue;
                    }
                    // A changed draw already shows both cards under Other rewards.
                    if (section == Section.Rewards && kind == "grant" && owner != null && paired != null &&
                        result.Matches(Item(paired.Other.Item["value"]!)))
                        owner.RecordCard(offer, result with { Grant = CardGrant.SharedDraw });
                    // The runs can reach the same floor count with different numbers of fights.
                    // A draw without a partner still has a recorded pickup or refusal.
                    if (section == Section.PotionRewards && !ambiguous && paired == null)
                    {
                        yield return kind == "reward" ? PotionReward(offer, key) :
                            new(section, key, floor, [], Results: [result], Subject: "Gained", Room: (int)offer["at"]![2]!);
                        continue;
                    }
                    // A shared identity can be a choice on one side and an automatic grant on the other.
                    if (section == Section.PotionRewards && paired is { Other: var other } &&
                        (string?)other.Item["value"]!["id"] == result.Id &&
                        (kind == "reward" || (string?)other.Offer.Record["kind"] == "reward"))
                    {
                        var automatic = kind == "grant";
                        var action = automatic ? new PotionAction("Gained", result.Text, PotionParts([result]), Automatic: true)
                            : run.PotionActions[item.AsObject()];
                        var known = automatic || perDraw != null;
                        Value[] picks = !known ? [result] : action.Replaced != null ? perDraw!.Delta :
                            [new(action.Verb == "Gained" ? "+" + result.Id : "pass", result.Text)];
                        yield return new(section, key, floor, picks, Unknown: !known,
                            PairedOnly: true, Room: (int)offer["at"]![2]!, Potions: [action], PotionItem: item.AsObject());
                        continue;
                    }
                    yield return new(section, key, floor, [], Results: [result], Unknown: ambiguous, PairedOnly: !ambiguous,
                        Room: (int)offer["at"]![2]!, Subject: section == Section.PotionRewards ? kind == "grant" ? "Gained" : "Offered" : null);
                    if (kind == "transform") RecordCard(Transformation(item, draw));
                    continue;
                }
                if (kind == "transform")
                {
                    var mapping = Transformation(items[0]!);
                    // Dowsing completes on entry to the fourth ? room, independently of its contents.
                    if ((string?)offer["source"] == "CARD.DOWSING")
                        yield return new(Section.Rewards, "transform/CARD.DOWSING", floor, [], Results: [mapping],
                            Unknown: !RunComparisonOffer.ForItem(offer, 0).Taken);
                    else RecordCard(mapping);
                    continue;
                }
                if (type == "gold")
                {
                    // Collected gold is already in the room details. Keep it for comparisons with another reward.
                    var amount = (int)items[0]!["value"]!;
                    var key = RewardAddress.ReadPurpose(address, draw: false) is "gold reward" or "chest gold"
                        ? "gold/" + address : $"gold/{visit.Source}/{offer["source"]}";
                    var gold = new Value(amount.ToString(), $"{amount} {name("Gold")}");
                    if (kind == "grant")
                    {
                        var taken = RunComparisonOffer.ForItem(offer, 0).Taken;
                        yield return new(Section.Rewards, key, floor, [], Results: [gold],
                            Unknown: !taken, GoldTaken: taken, Room: (int)offer["at"]![2]!);
                    }
                    else yield return Claim(visit, offer, key, gold, ectoplasm);
                }
                else if (kind == "grant")
                {
                    foreach (var (i, _) in RunComparisonOffer.AcquiredItems(offer))
                    {
                        var value = Item(items[i]!["value"]!);
                        switch ((string?)items[i]!["type"])
                        {
                            case "potion": potionGrants.Add(value); break;
                            case "card" when owner != null: owner.RecordCard(offer, value with { Grant = CardGrant.Direct }); break;
                            case "relic" when owner == null:
                                relicGrants.Add(((int)offer["at"]![2]!, RelicSource(offer)!, value));
                                break;
                            default: results.Add(value); break;
                        }
                    }
                }
                else if (type == "relic")
                {
                    var reward = Item(items[0]!["value"]!);
                    if (owner?.MandatoryRelic(offer) == true)
                    {
                        owner.Outcomes.Add(reward);
                        continue;
                    }
                    var claim = Claim(visit, offer, $"claim/{source}/{offer["source"]}", reward);
                    // Some older records only identify the room, not the generic relic draw.
                    yield return RewardAddress.ReadPurpose(address, draw: false) == "chest" ||
                        ((string?)offer["source"])?.EndsWith("RelicReward.OnSelect", StringComparison.Ordinal) == true
                        ? claim with { Unknown = true } : claim;
                }
            }
            combatsSincePael += battles.Count;
            // Darv's Ancient relics cannot be traded. Native picks also cover histories without inventories.
            sozu |= visit.PickedRelics.Contains("RELIC.SOZU");
            ectoplasm |= visit.PickedRelics.Contains("RELIC.ECTOPLASM");
            var pickups = UnrepresentedRelics(visit);
            if (events != null)
            {
                pickups = events.AttachEffects(gains, pickups);
                foreach (var prompt in events.Prompts) yield return prompt;
            }
            yield return new(Section.PotionRewards, "grants/" + source, floor, [], Results: potionGrants.ToArray(),
                Subject: "Gained");
            if (toyBox != null) yield return ToyBox(visit, toyBox);
            foreach (var group in relicGrants.GroupBy(g => (g.Room, g.Source)))
                yield return new(Section.Relics, $"grants/{source}/{group.Key.Room}/{group.Key.Source}", floor,
                    group.Select(g => g.Relic).ToArray(), ResultOnly: true, Room: group.Key.Room)
                { RelicSource = name(group.Key.Source) };
            if (pickups.Length > 0)
                yield return new(Section.Relics, "room relics/" + source, floor, pickups, Unknown: true);
            yield return new(Section.Rewards, "effects/" + source, floor, [], Results: gains.ToArray());

            Observation PotionReward(JsonObject offer, string key)
            {
                var item = offer["items"]![0]!.AsObject();
                return new(Section.PotionRewards, key, floor, [], Results: [Item(item["value"]!)],
                    Unknown: (string?)offer["state"] != "closed" && !RunComparisonOffer.ForItem(offer, 0).Taken,
                    Room: (int)offer["at"]![2]!, PotionItem: item, Potions: [run.PotionActions[item]]);
            }
        }

        static string? Draw(JsonObject offer)
        {
            if (DrawEntry(offer) is not { } address) return null;
            return ((string?)offer["items"]![0]!["type"], RewardAddress.ReadPurpose(address, draw: true)) switch
            {
                ("relic", "relic identity") or ("potion", "potion identity") or ("card", "permanent card identity") => address,
                _ => null
            };
        }
    }

    private static string? DrawEntry(JsonObject offer) =>
        offer["items"] is JsonArray { Count: 1 } items && items[0]?["entry"] is JsonValue entry &&
        entry.TryGetValue<string>(out var address) ? address : null;

    private Observation? Recovery(History run, Visit visit, bool won)
    {
        var outstanding = (int?)visit.Stats["stolen_loot"] > 0;
        var escaped = RunComparisonOffer.HopperEscaped(visit.Offers, outstanding, won, run.Complete);
        var returns = visit.Offers.Where(RunComparisonOffer.IsReturnedCard).ToArray();
        if (!escaped && returns.Length == 0) return null;
        Observation Outcome(Value result, bool unknown = false) =>
            new(Section.Rewards, "hopper", visit.Floor, [], Results: [result],
                Unknown: unknown, Room: visit.HopperRoom);
        // A removal alone can be an expiring curse.
        if (escaped && !outstanding) return Outcome(Label(RunComparisonOffer.HopperEscape));
        var id = (string?)returns.FirstOrDefault()?["items"]?[0]?["value"]?["id"];
        var removed = (visit.Stats["cards_removed"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(c => id == null || (string?)c["id"] == id).ToArray();
        var before = removed.Length == 1 ? removed[0] : null;
        var stolen = before == null ? Label("Unknown") : Item(before);
        Value Status(string key, string status) => new(key, stolen.Caption, Faces: stolen.Faces,
            Suffix: $"{stolen.Suffix} ({name(status)})");
        Observation Unknown() => Outcome(Status("unknown", "Unknown"), true);
        if (escaped)
        {
            var note = name(RunComparisonOffer.HopperEscape);
            var lost = Status("lost/" + stolen.Key, "Lost");
            return Outcome(new(lost.Id, $"{note} · {lost.Text}") { Parts = [new(note), lost.Inline] }, before == null);
        }
        if (before == null) return Outcome(stolen, true);
        if (returns is not [var offer]) return Unknown();
        var claim = RunComparisonOffer.ForItem(offer, 0);
        if (claim.State == "skipped") return Outcome(Status("pass/" + stolen.Key, "Unclaimed"));
        if (!claim.Taken) return Unknown();

        // Both the special reward and CardsGained are saved before on-add modifiers such as Molten Egg.
        // Entry inventories omit occurrence IDs, so same-floor copies must agree on the return state.
        var entry = run.Entries.GetValueOrDefault(visit.Floor + 1);
        var copies = entry?.Deck.Where(c => (string?)c["id"] == stolen.Id && (int?)c["floor_added_to_deck"] == visit.Floor)
            .DistinctBy(c => Item(c).Key).ToArray();
        if (copies is not [var after]) return Unknown();
        var upgrade = ((int?)after["current_upgrade_level"] ?? 0) - ((int?)before["current_upgrade_level"] ?? 0);
        var enchantment = JsonNode.DeepEquals(before["enchantment"], after["enchantment"])
            ? "" : $"{before["enchantment"]}→{after["enchantment"]}";
        return Outcome(Change($"return/{upgrade}/{enchantment}", stolen, Item(after)));
    }

    // Subtract recorded acquisitions once per copy before considering room-only evidence.
    private Value[] UnrepresentedRelics(Visit visit)
    {
        if (visit.PickedRelics.Length == 0) return [];
        var picked = visit.PickedRelics.ToList();
        foreach (var offer in visit.Offers)
            foreach (var (i, _) in RunComparisonOffer.AcquiredItems(offer))
            {
                var item = offer["items"]![i]!;
                var relic = (string?)item["type"] switch
                {
                    "relic" => item["value"],
                    "option" => item["value"]?["relic"],
                    _ => null
                };
                if ((string?)relic?["id"] is { } id) picked.Remove(id);
            }
        return picked.Select(Label).ToArray();
    }

    private static string? RelicSource(JsonObject offer)
    {
        if ((string?)offer["source"] is { } id && (id.StartsWith("RELIC.", StringComparison.Ordinal) ||
            id.StartsWith("EVENT.", StringComparison.Ordinal))) return id;
        return (string?)offer["kind"] == "grant" ? "Auto" : null;
    }

    private string? ClaimStatus(RunComparisonOffer.ItemOutcome state) =>
        state.Taken ? null : name(state.State == "skipped" ? "Unclaimed" : state.State);

    // Wax relics melt in pickup order. Compare the whole sequence as one choice,
    // independently of the order in which the rewards were offered.
    private Observation ToyBox(Visit visit, List<JsonObject> offers)
    {
        var claims = offers.Select(o => (Relic: Item(o["items"]![0]!["value"]!), Outcome: RunComparisonOffer.ForItem(o, 0)))
            .OrderBy(c => c.Outcome.AcquisitionOrder ?? int.MaxValue).ToArray();
        var menu = claims.Select(c => ClaimStatus(c.Outcome) is { } status
            ? c.Relic with { Suffix = $" · {status}" } : c.Relic).ToArray();
        var sequence = string.Join("/", claims.Where(c => c.Outcome.Taken).Select(c => c.Relic.Key));
        return new(Section.Relics, $"toy box/{visit.Source}", visit.Floor, [new(sequence, Join(menu))], menu,
            Unknown: claims.Any(c => c.Outcome.State is "failed" or "unresolved"), Room: (int)offers[0]["at"]![2]!)
        { RelicSource = name("RELIC.TOY_BOX") };
    }

    private Observation Claim(Visit visit, JsonObject offer, string key, Value value, bool ectoplasm = false)
    {
        var state = RunComparisonOffer.ForItem(offer, 0);
        var taken = state.Taken && !ectoplasm;
        var status = state.Taken && ectoplasm ? name("Blocked") : ClaimStatus(state);
        var suffix = status == null ? null : $" · {status}";
        var choice = new Value(taken ? "take" : "pass", value.Text, Faces: value.Faces, Suffix: suffix);
        var gold = (string?)offer["items"]![0]!["type"] == "gold";
        return new(gold ? Section.Rewards : Section.Relics, key, visit.Floor, [choice], [value],
            Unknown: state.State is "failed" or "unresolved",
            ResultOnly: (string?)offer["kind"] == "grant",
            GoldTaken: gold ? taken : null,
            Room: (int)offer["at"]![2]!)
        { ClaimStatus = status, RelicSource = !gold && RelicSource(offer) is { } source ? name(source) : null };
    }

    private (Observation Row, Value[] Bought) ShopPotions(Visit visit, List<string> discards, bool used,
        JsonArray? before, JsonArray? after)
    {
        // The receipt proves what was bought even when we cannot link a discard to it.
        var shelves = visit.Offers.Where(RunComparisonOffer.IsStock).ToArray();
        var bought = shelves.SelectMany(o => RunComparisonOffer.AcquiredItems(o).Select(a => (a.Order, Item: o["items"]![a.Position]!)))
            .Where(a => (string?)a.Item["type"] == "potion").OrderBy(a => a.Order)
            .Select(a => Label((string)a.Item["value"]!["id"]!)).ToArray();
        var discarded = discards.Select(Label).ToArray();
        var possible = !used && bought.Length > 0 && bought.Length == discarded.Length;
        var unknown = shelves.Length == 0 || shelves.Any(o => (string?)o["state"] != "closed") ||
            possible && (before == null || after == null);
        // Only link the whole exchange when every purchase needed space and
        // the receipt and discards account for the next belt.
        var replacement = false;
        if (possible && !unknown && before!.Count == after!.Count && before.All(slot => slot != null))
        {
            var carried = before.Select(slot => (string)slot!).ToList();
            replacement = discards.All(carried.Remove) &&
                carried.Concat(bought.Select(v => v.Id)).Order().SequenceEqual(after.Select(slot => (string?)slot).Order());
        }
        var actions = new List<PotionAction>();
        if (bought.Length > 0)
            actions.Add(new("Gained", Join(bought), PotionParts(bought), replacement ? PotionParts(discarded) : null));
        if (!replacement && discarded.Length > 0)
            actions.Add(new("Discarded", Join(discarded), PotionParts(discarded)));
        return (new(Section.PotionRewards, $"shop/{visit.Source}", visit.Floor,
            [.. bought.Select(v => v with { Id = "+" + v.Id }), .. discarded],
            Unknown: unknown, Potions: actions.Count == 0 ? null : actions.ToArray()), bought);
    }

    private sealed record BeltChange(Value[] Delta, PotionAction[]? Actions, string? Claim, bool OnlyOffer, JsonObject[] Shown,
        Value[] StandaloneDiscards, bool Independent = false);

    private static BeltChange AssignPotionDraws(History run, RewardCorrespondence links, JsonObject[] offers, BeltChange belt)
    {
        // Fixed, ambiguous and changed draws may show just the offer. Keep their discards separate.
        var draws = from offer in offers
                    let key = offer["items"]![0]!.AsObject()
                    let draw = RewardAddress.Parse(DrawEntry(offer), draw: true)
                    where draw?.Purpose == "potion identity" && links.UniqueDraw(key)
                    let id = (string)key["value"]!["id"]!
                    where links.Item(key) is not { } pair || (string?)pair.Other.Item["value"]!["id"] == id
                    orderby (long)draw.Parts[^1]!
                    group key by (Room: (int)offer["at"]![2]!, id);
        foreach (var copies in draws)
        {
            // Identical rewards offered together are interchangeable. Compare
            // pickups before skips without changing the recorded draw or click.
            var actions = copies.Select(k => run.PotionActions[k]).OrderByDescending(a => a.Verb == "Gained").ToArray();
            foreach (var (key, action) in copies.Zip(actions))
            {
                run.PotionActions[key] = action;
                if (action.Verb != "Gained" || belt.StandaloneDiscards.Length == 0) continue;
                run.PotionActions[key] = action with { Replaced = PotionParts(belt.StandaloneDiscards) };
                belt = belt with { StandaloneDiscards = [] };
            }
        }
        return belt;
    }

    private BeltChange Pickup(History run, Visit visit, JsonObject[] offers, Value[] purchases,
        JsonArray? before, JsonArray? after, List<string> outside, List<string> discards, RoomSequenceStep[] steps,
        bool unknown, bool uncertainUses, bool sozu)
    {
        // A refusal can be confirmed even without a later belt checkpoint.
        string Outcome(JsonObject offer)
        {
            var outcome = RunComparisonOffer.ForItem(offer, 0);
            if (outcome.Taken) return "Gained";
            var step = RoomSequenceStep.UnclaimedPotion(steps, visit.Offers, offer)?.Action;
            // Sozu vetoes procurement before the belt capacity check, even for potions without effect steps.
            if (step == "blocked" || sozu && outcome.State == "failed") return "Blocked";
            if (step == "skip" || RunComparisonOffer.RefusedPotion(offer, visit.Offers,
                visit.Stats["potion_choices"] as JsonArray, visit.Type == "shop", run.Complete)) return "Skip";
            return outcome.State switch { "skipped" => "Left", "failed" => "Failed", _ => "Unknown" };
        }
        var choices = offers.Select(offer =>
        {
            var key = offer["items"]![0]!.AsObject();
            var item = Item(key["value"]!);
            var verb = Outcome(offer);
            run.PotionActions[key] = new(verb, item.Text, PotionParts([item]));
            return (key, item, verb);
        }).ToArray();
        if (before == null || after == null)
            return new([], choices.Select(c => run.PotionActions[c.key]).ToArray(), null, true,
                choices.Select(c => c.key).ToArray(), []);
        // Grants and purchases already have their own rows. Count them as carried
        // copies when comparing free rewards such as Cauldron's. Frond's copies
        // are already in the victory snapshot.
        var grants = visit.Offers.Where(o => (string?)o["kind"] == "grant" && (string?)o["source"] != "RELIC.DELICATE_FROND" &&
            (string?)o["items"]?[0]?["type"] == "potion" && o["items"]![0]!["in_combat"] == null && RunComparisonOffer.ForItem(o, 0).Taken)
            .Select(o => (string)o["items"]![0]!["value"]!["id"]!).ToArray();
        // Drinking and replacing the same type is still a pickup.
        var fullBelt = before.Count == after.Count && before.All(slot => slot != null) && outside.Count == 0 && grants.Length == 0;
        // A group still compares as one belt when the phases pair. Otherwise a
        // draw can stand alone only if the belt accounts for every accepted copy.
        var simple = choices.Length > 1 && run.Complete && !unknown && !uncertainUses &&
            outside.Count == 0 && grants.Length == 0 &&
            choices.All(c => c.verb is "Gained" or "Skip" or "Blocked");
        var carried = before.OfType<JsonValue>().Select(v => (string)v!).Concat(grants)
            .Concat(purchases.Select(v => v.Id)).Where(id => !outside.Remove(id));
        var (removed, added) = Changes(carried.Select(Label).ToArray(),
            after.OfType<JsonValue>().Select(v => Label((string)v!)).ToArray());
        var accepted = choices.Where(c => c.verb == "Gained").Select(c => c.item.Id).ToArray();
        // A full belt forces the discard before the pickup, even when the two copies look identical.
        if (!unknown && !uncertainUses && fullBelt && removed.Length == 0 && added.Length == 0 &&
            discards is [var discardedId] && before.Any(slot => (string?)slot == discardedId) &&
            accepted is [var taken] && taken == discardedId)
            removed = added = [Label(discardedId)];
        var independent = simple && accepted.Order().SequenceEqual(added.Select(v => v.Id).Order()) &&
            (discards.Count == 0 && removed.Length == 0 ||
             fullBelt && accepted.Length == 1 && discards is [var spent] && removed is [var lostCopy] && lostCopy.Id == spent);
        var delta = new List<Value>();
        var actions = new List<(string Verb, Value Item)>();
        var discarded = new List<Value>();
        var lost = new List<Value>();
        foreach (var item in removed)
            (discards.Remove(item.Id) && !uncertainUses ? discarded : lost).Add(item);
        var gained = added.ToList();

        string? claim = null;
        var shown = new List<JsonObject>();
        var retained = added.Select(item => item.Id).ToList();
        foreach (var (key, item, verb) in choices)
        {
            if (verb == "Gained")
            {
                if (retained.Remove(item.Id)) claim = "Gained";
                else if (!outside.Remove(item.Id) && !uncertainUses && discards.Remove(item.Id))
                {
                    claim = "Discarded";
                    run.PotionActions[key] = run.PotionActions[key] with { Verb = claim };
                    actions.Add((claim, item));
                }
                else
                {
                    // A recorded pickup can be drunk before the next checkpoint.
                    claim = "Gained";
                    gained.Add(item);
                }
                shown.Add(key);
                continue;
            }
            if (verb is "Skip" or "Blocked" or "Left") claim = verb;
            if (verb == "Unknown") continue;
            shown.Add(key);
            actions.Add((verb, item));
        }
        // A potion taken and drunk straight away has no retained replacement.
        if (added.Length == 0 && gained.Count > 0)
        {
            discards.AddRange(discarded.Select(item => item.Id));
            discarded.Clear();
        }
        foreach (var item in lost.Concat(discarded)) delta.Add(new("-" + item.Id, item.Text));
        foreach (var item in gained) delta.Add(new("+" + item.Id, item.Text));
        // Link only confirmed discards of carried copies to rewards taken and kept.
        // A loss or an offer taken and then discarded cannot establish a replacement.
        var replacement = !unknown && discarded.Count > 0 && added.Length > 0 && retained.Count == 0;
        var lines = new List<PotionAction>();
        void Add(string verb, Value[] items, Part[]? replaced = null)
        {
            if (items.Length != 0) lines.Add(new(verb, Join(items), PotionParts(items), replaced));
        }
        Add("Lost", lost.ToArray());
        if (!replacement) Add("Discarded", discarded.ToArray());
        if (replacement)
        {
            Add("Gained", added, PotionParts(discarded.ToArray()));
            Add("Gained", gained.Skip(added.Length).ToArray());
        }
        else Add("Gained", gained.ToArray());
        // Leave only discards that are not accounted for by an individual reward action.
        var singleExchange = replacement && choices.Length == 1;
        if (singleExchange) run.PotionActions[choices[0].key] = lines[^1];
        foreach (var group in actions.GroupBy(a => a.Verb)) Add(group.Key, group.Select(a => a.Item).ToArray());
        // A failed attempt remains useful in a belt difference but cannot confirm a matching choice.
        var onlyOffer = lost.Count == 0 && retained.Count == 0 && (discarded.Count == 0 || replacement);
        return new(delta.ToArray(), lines.Count == 0 ? null : lines.ToArray(), actions.Any(a => a.Verb == "Failed") ? null : claim,
            onlyOffer, shown.ToArray(), singleExchange ? [] : discarded.ToArray(), independent);
    }
}
