using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    private IEnumerable<Observation> Rewards(History run, RewardCorrespondence links, Dictionary<Visit, string> campfires,
        HashSet<string> totalsOnly)
    {
        var belts = new Dictionary<(int Floor, string Phase), JsonArray>();
        JsonArray? slots = null;
        foreach (var row in (run.Records?["potion_belts"] as JsonArray ?? []).OfType<JsonArray>())
        {
            if (row.Count == 3) slots = row[2] as JsonArray;
            if (slots == null) continue;
            var floor = (int)row[0]!;
            var phase = (string)row[1]!;
            belts[(floor, phase)] = slots;
            if (phase == "entry") belts.TryAdd((floor, "first"), slots);
        }
        var checks = (run.Records?["potion_drops"] as JsonArray ?? []).OfType<JsonArray>()
            .ToLookup(c => ((int)c[0]![0]!, (int)c[0]![1]!));
        foreach (var visit in run.Visits)
        {
            var floor = visit.Floor;
            var source = campfires.GetValueOrDefault(visit, visit.Source);
            var drops = checks[(visit.Act, visit.Point)].ToArray();
            foreach (var check in drops)
            {
                var key = check[1] == null ? $"forced/{visit.Source}" : $"check/{check[1]}";
                var offer = RunComparisonOffer.PotionDropReward(visit.Offers, check);
                var dropped = (bool)check[2]!;
                var potion = offer == null ? Label(dropped ? "Dropped" : "No drop") : Item(offer["items"]![0]!["value"]!);
                // A check decides whether a potion drops. A different check can consume the same draw.
                yield return new(Section.Potions, key, floor, [], Results: [new(dropped ? "drop" : "miss", potion.Text)],
                    PairedOnly: true, Room: (int)check[0]![2]!);
            }

            var potions = visit.Offers.Where(o => (string?)o["kind"] == "reward" &&
                (string?)o["items"]?[0]?["type"] == "potion").ToArray();
            var totals = (visit.Stats["potion_used"] as JsonArray ?? []).Select(id => (string)id!).ToArray();
            var outside = totals.ToList();
            var compareTotals = totalsOnly.Contains(visit.Source);
            var battles = new List<string>();
            for (int room = 0; room < visit.Rooms.Count; room++)
            {
                var battle = visit.Rooms[room]!;
                if ((string?)battle["room_type"] is not ("monster" or "elite" or "boss")) continue;
                var key = $"{visit.Source}/{battles.Count}/{battle["model_id"]}";
                battles.Add(key);
                // Use the same evidence on both sides, including when isolating belt changes.
                if (compareTotals) continue;
                var fight = visit.Fights.FirstOrDefault(f => (int)f["at"]![2]! == room);
                if (fight?["potion_uses"] is not JsonArray uses) continue;
                foreach (var id in uses) outside.Remove((string)id!);
                var used = uses.Select((id, i) => new Value($"{i}/{id}", name((string)id!))).ToArray();
                yield return new(Section.Potions, $"combat/{key}", floor, used, Subject: name("In combat"), PairedOnly: true,
                    Room: room);
            }
            // Old records give floor totals only. Do not attribute them to a particular fight.
            IEnumerable<string> spending = compareTotals ? totals : outside;
            yield return new(Section.Potions, $"uses/{visit.Source}", floor,
                spending.Select((id, i) => new Value($"{i}/{id}", name(id))).ToArray(), Subject: name("Used"), PairedOnly: true);
            if (potions.Length > 0)
            {
                var before = belts.GetValueOrDefault((floor, battles.Count > 0 ? "victory" : "entry"));
                var after = belts.GetValueOrDefault((floor + 1, "first"));
                var menu = potions.Select(p => Item(p["items"]![0]!["value"]!)).ToArray();
                var room = (int)potions[0]["at"]![2]!;
                if (potions.Any(p => (int)p["at"]![2]! != room)) room = 0;
                var fixedOffers = potions.Where(p => Draw(p) == null).Select(p => Item(p["items"]![0]!["value"]!)).ToArray();
                if (drops.Length == 0 && fixedOffers.Length > 0)
                    yield return new(Section.Potions, $"offers/{visit.Source}", floor, [], Results: fixedOffers, PairedOnly: true,
                        Room: room);
                var unknown = before == null || after == null || battles.Count > 1 ||
                    potions.Any(p => (string?)p["state"] != "closed") || visit.Offers.Any(RunComparisonOffer.IsStock);
                // A missing copy could have been used or discarded. Without matching phase records,
                // compare the observed belt changes without assigning a floor use to either phase.
                var delta = BeltChange(before, after, compareTotals ? [] : outside);
                var steps = RoomSequenceStep.AtFloor(run.Records, floor);
                foreach (var potion in potions)
                    if (RoomSequenceStep.UnclaimedPotion(steps, visit.Offers, potion)?.Action == "blocked")
                        delta.Add(Label("Blocked"));
                var positions = new List<Value>();
                if (before != null && after != null)
                {
                    if (before.Count != after.Count)
                        positions.Add(new($"slots/{after.Count}", $"{name("Belt")} ×{after.Count}"));
                    for (var i = 0; i < after.Count; i++)
                        if (after[i] is JsonValue id && !JsonNode.DeepEquals(before.ElementAtOrDefault(i), id))
                            positions.Add(new($"{i}/{id}", $"{name("Slot")} {i + 1} · {name((string)id!)}"));
                }
                yield return new(Section.Potions, $"retain/{battles.FirstOrDefault() ?? visit.Source}", floor, delta.ToArray(), menu, positions.ToArray(),
                    Unknown: unknown, Subject: name("Belt"), PairedOnly: true, ResultOnly: compareTotals && totals.Length > 0,
                    Room: room);
            }

            var gains = new List<Value>();
            if (visit.HopperRoom >= 0 && Recovery(run, visit) is { } recovery) yield return recovery;
            foreach (var offer in visit.Offers)
            {
                var kind = (string?)offer["kind"];
                if (kind is not ("reward" or "grant" or "transform") ||
                    offer["items"] is not JsonArray { Count: > 0 } items || RunComparisonOffer.IsReturnedCard(offer)) continue;
                if (Draw(offer) is { } draw)
                {
                    var item = items[0]!;
                    if (item["in_combat"] != null || kind == "grant" && !RunComparisonOffer.ForItem(offer, 0).Taken) continue;
                    var result = Item(item["value"]!);
                    var key = $"draw/{draw}";
                    var ambiguous = !links.UniqueDraw(item.AsObject());
                    if ((string?)item["type"] == "relic")
                    {
                        var claim = Claim(visit, offer, key, result);
                        yield return claim with { ResultOnly = kind == "grant", Unknown = ambiguous || claim.Unknown };
                        continue;
                    }
                    var section = (string?)item["type"] == "potion" ? Section.Potions : Section.Rewards;
                    if (section == Section.Rewards && links.Item(item.AsObject()) == null)
                    {
                        if (kind == "transform") gains.Add(Transformation(item));
                        else gains.Add(result);
                        continue;
                    }
                    yield return new(section, key, floor, [], Results: [result], Unknown: ambiguous, PairedOnly: !ambiguous,
                        Room: (int)offer["at"]![2]!);
                    if (kind == "transform")
                    {
                        // A transformation target belongs to its source, even when a direct grant
                        // consumed the corresponding result in the other run.
                        var target = Item(item["original"]!);
                        gains.Add(new($"transform/{target.Key}/{draw}", $"{name("Transform")} · {target.Text}"));
                    }
                    continue;
                }
                if (kind == "transform")
                {
                    gains.Add(Transformation(items[0]!));
                    continue;
                }
                var type = (string?)items[0]!["type"];
                var address = (string)offer["address"]!;
                var purpose = RewardAddress.ReadPurpose(address, draw: false);
                if (type == "gold")
                {
                    var amount = (int)items[0]!["value"]!;
                    var key = purpose is "gold reward" or "chest gold" ? address : $"{visit.Source}/{offer["source"]}";
                    var gold = new Value(amount.ToString(), $"{amount} {name("Gold")}");
                    yield return kind == "grant"
                        ? new(Section.Rewards, $"gold/{key}", floor, [], Results: [gold], PairedOnly: true, Room: (int)offer["at"]![2]!)
                        : Claim(visit, offer, $"gold/{key}", gold);
                }
                else if (kind == "grant")
                {
                    foreach (var (i, _) in RunComparisonOffer.AcquiredItems(offer))
                        if (items[i]!["in_combat"] == null) gains.Add(Item(items[i]!["value"]!));
                }
                else if (type == "relic")
                {
                    var claim = Claim(visit, offer, $"claim/{source}/{offer["source"]}", Item(items[0]!["value"]!));
                    // Some older records only identify the room, not the generic relic draw.
                    yield return purpose == "chest" || ((string?)offer["source"])?.EndsWith("RelicReward.OnSelect", StringComparison.Ordinal) == true
                        ? claim with { Unknown = true } : claim;
                }
            }
            if (visit.Type == "event")
            {
                if (visit.Source != "EVENT.FIELD_OF_MAN_SIZED_HOLES")
                    foreach (var change in visit.Stats["cards_enchanted"] as JsonArray ?? [])
                        gains.Add(Item(change!["card"]!));
                foreach (var op in new[] { "upgraded_cards", "downgraded_cards" })
                    foreach (var card in visit.Stats[op] as JsonArray ?? [])
                        gains.Add(new(op + card, (op == "upgraded_cards" ? "↑ " : "↓ ") + name((string)card!)));
                foreach (var card in visit.Stats["cards_removed"] as JsonArray ?? [])
                    if (card is JsonObject value)
                    {
                        var removed = Item(value);
                        gains.Add(new("remove/" + removed.Key, "− " + removed.Text));
                    }
            }
            yield return new(Section.Rewards, "effects/" + source, floor, [], Results: gains.ToArray(), PairedOnly: true);
        }

        Value Transformation(JsonNode item)
        {
            var original = Item(item["original"]!);
            var replacement = Item(item["value"]!);
            return new(original.Key + replacement.Key, $"{original.Text} → {replacement.Text}");
        }

        static string? Draw(JsonObject offer)
        {
            if (offer["items"] is not JsonArray { Count: 1 } items ||
                items[0]?["entry"] is not JsonValue entry || !entry.TryGetValue<string>(out var address)) return null;
            return ((string?)items[0]!["type"], RewardAddress.ReadPurpose(address, draw: true)) switch
            {
                ("relic", "relic identity") or ("potion", "potion identity") or ("card", "permanent card identity") => address,
                _ => null
            };
        }
    }

    private Observation? Recovery(History run, Visit visit)
    {
        // An escape leaves stolen loot but no offer. A removal alone can be an expiring curse.
        var returns = visit.Offers.Where(RunComparisonOffer.IsReturnedCard).ToArray();
        if (returns.Length == 0 && (int?)visit.Stats["stolen_loot"] is not > 0) return null;
        var id = (string?)returns.FirstOrDefault()?["items"]?[0]?["value"]?["id"];
        var removed = (visit.Stats["cards_removed"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(c => id == null || (string?)c["id"] == id).ToArray();
        var before = removed.Length == 1 ? removed[0] : null;
        var stolen = before == null ? Label("Unknown") : Item(before);
        Observation Outcome(string key, string text, bool unknown = false) =>
            new(Section.Rewards, "hopper", visit.Floor, [], Results: [new(key, $"{stolen.Text} → {text}")],
                Unknown: unknown, Room: visit.HopperRoom);
        Observation Unknown() => Outcome("unknown", name("Unknown"), true);
        if (before == null) return Unknown();
        if (returns.Length == 0) return Outcome("lost/" + stolen.Key, name("Lost"));
        if (returns is not [var offer]) return Unknown();
        var claim = RunComparisonOffer.ForItem(offer, 0);
        if (claim.State == "skipped") return Outcome("pass/" + stolen.Key, name("Unclaimed"));
        if (!claim.Taken) return Unknown();

        // Both the special reward and CardsGained are saved before on-add modifiers such as Molten Egg.
        // Entry inventories omit occurrence IDs, so same-floor copies must agree on the return state.
        var entry = CheckpointInventories.ReadHistory(run.Records)
            .FirstOrDefault(row => row.Floor == visit.Floor + 1 && row.Kind == "entry");
        var copies = entry?.Deck.Where(c => (string?)c["id"] == stolen.Id && (int?)c["floor_added_to_deck"] == visit.Floor)
            .DistinctBy(c => Item(c).Key).ToArray();
        if (copies is not [var after]) return Unknown();
        var upgrade = ((int?)after["current_upgrade_level"] ?? 0) - ((int?)before["current_upgrade_level"] ?? 0);
        var enchantment = JsonNode.DeepEquals(before["enchantment"], after["enchantment"])
            ? "" : $"{before["enchantment"]}→{after["enchantment"]}";
        return Outcome($"return/{upgrade}/{enchantment}", Item(after).Text);
    }

    private Observation Claim(Visit visit, JsonObject offer, string key, Value value)
    {
        var state = RunComparisonOffer.ForItem(offer, 0);
        var label = state.Taken ? value.Text : $"{value.Text} · {name(state.State == "skipped" ? "Unclaimed" : state.State)}";
        return new(Section.Rewards, key, visit.Floor, [new(state.Taken ? "take" : "pass", label)], [value],
            Unknown: state.State is "failed" or "unresolved", PairedOnly: key.StartsWith("gold/", StringComparison.Ordinal),
            Room: (int)offer["at"]![2]!);
    }

    private List<Value> BeltChange(JsonArray? before, JsonArray? after, List<string> outside)
    {
        if (before == null || after == null) return [];
        var (removed, added) = Changes(before.OfType<JsonValue>().Select(v => Label((string)v!)).ToArray(),
            after.OfType<JsonValue>().Select(v => Label((string)v!)).ToArray());
        return removed.Where(v => !outside.Remove(v.Id)).Select(v => new Value("-" + v.Id, "− " + v.Text))
            .Concat(added.Select(v => new Value("+" + v.Id, "+ " + v.Text))).ToList();
    }
}
