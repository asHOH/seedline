using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    private IEnumerable<Observation> Rewards(History run, Dictionary<Visit, string> campfires, HashSet<string> totalsOnly)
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
                yield return new(Section.Potions, key, floor, [], Results: [potion], PairedOnly: true);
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
                yield return new(Section.Potions, $"combat/{key}", floor, used, Subject: name("In combat"), PairedOnly: true);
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
                if (drops.Length == 0)
                    yield return new(Section.Potions, $"offers/{visit.Source}", floor, [], Results: menu, PairedOnly: true);
                var unknown = before == null || after == null || battles.Count > 1 ||
                    potions.Any(p => (string?)p["state"] != "closed") || visit.Offers.Any(RunComparisonOffer.IsStock);
                var delta = BeltChange(before, after, outside);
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
                    Unknown: unknown, Subject: name("Belt"), PairedOnly: true);
            }

            var gains = new List<Value>();
            foreach (var offer in visit.Offers)
            {
                var kind = (string?)offer["kind"];
                if (kind is not ("reward" or "grant" or "transform") ||
                    offer["items"] is not JsonArray { Count: > 0 } items) continue;
                if (kind == "transform")
                {
                    var original = Item(items[0]!["original"]!);
                    var replacement = Item(items[0]!["value"]!);
                    gains.Add(new(original.Key + replacement.Key, $"{original.Text} → {replacement.Text}"));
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
                        ? new(Section.Rewards, $"gold/{key}", floor, [], Results: [gold], PairedOnly: true)
                        : Claim(visit, offer, $"gold/{key}", gold);
                }
                else if (kind == "grant")
                {
                    foreach (var (i, _) in RunComparisonOffer.AcquiredItems(offer))
                        if (items[i]!["in_combat"] == null) gains.Add(Item(items[i]!["value"]!));
                }
                else if (RunComparisonOffer.IsReturnedCard(offer) || type == "relic")
                {
                    var key = purpose == "chest" ? address : $"{source}/{offer["source"]}";
                    yield return Claim(visit, offer, $"claim/{key}", Item(items[0]!["value"]!));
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
    }

    private Observation Claim(Visit visit, JsonObject offer, string key, Value value)
    {
        var state = RunComparisonOffer.ForItem(offer, 0);
        var label = state.Taken ? value.Text : $"{value.Text} · {name(state.State == "skipped" ? "Unclaimed" : state.State)}";
        return new(Section.Rewards, key, visit.Floor, [new(state.Taken ? "take" : "pass", label)], [value],
            Unknown: state.State is "failed" or "unresolved", PairedOnly: key.StartsWith("gold/", StringComparison.Ordinal));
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
