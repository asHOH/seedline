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
        foreach (var visit in run.Visits)
        {
            var floor = visit.Floor;
            var source = campfires.GetValueOrDefault(visit, visit.Source);
            var potions = visit.Offers.Where(o => (string?)o["kind"] == "reward" &&
                ComparisonEvidence.FirstType(o) == "potion").ToArray();
            var missingPotion = visit.Unreadable.Any(o => !RunComparisonOffer.PotionPreview(o) &&
                o["items"]!.AsArray().Any(i => (string?)i!["type"] == "potion"));
            Observation Missing(Section section, string key) => new(section, key, floor, [Label("Unknown")], Unknown: true);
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
            var after = belts.GetValueOrDefault((floor + 1, "first"));
            if (run.Complete && !missingPotion)
                run.Potions.Observe(visit, belts.GetValueOrDefault((floor, "entry")), belts.GetValueOrDefault((floor, "victory")),
                    after, totals, discards, visit == run.Visits[^1]);
            Value[] purchases = [];
            if (visit.Type == "shop" || visit.Recorded.Any(RunComparisonOffer.IsStock))
            {
                // A reward on the same visit has its own belt comparison.
                var shop = ShopPotions(visit, visit.Type == "shop" && potions.Length == 0 ? discards : [], totals.Count > 0,
                    belts.GetValueOrDefault((floor, "entry")), after);
                purchases = shop.Bought;
                yield return shop.Row;
            }
            var before = belts.GetValueOrDefault((floor, battles.Count > 0 ? "victory" : "entry"));
            var phase = battles.FirstOrDefault() ?? source;
            var capacityKnown = before != null && after != null && battles.Count <= 1;
            Value[] capacity = capacityKnown && before!.Count != after!.Count ? [new($"capacity/{after.Count}", $"×{after.Count}")] : [];
            yield return new(Section.PotionRewards, $"capacity/{phase}", floor, [], Results: capacity,
                Unknown: !capacityKnown, Subject: "Capacity", Room: fightRoom);
            Observation Discards(Value[] items) => new(Section.PotionRewards, $"retain/{phase}", floor,
                items, Subject: "Discarded");
            if (potions.Length == 0 && visit.Type != "shop") yield return Discards(discards.Select(Label).ToArray());
            Value[]? pickup = null;
            if (potions.Length > 0)
            {
                var menu = potions.Select(p => Item(p["items"]![0]!["value"]!)).ToArray();
                var room = (int)potions[0]["at"]![2]!;
                if (potions.Any(p => (int)p["at"]![2]! != room)) room = 0;
                var unknown = missingPotion || before == null || after == null || battles.Count > 1 ||
                    potions.Any(p => (string?)p["state"] != "closed") || visit.Offers.Any(RunComparisonOffer.IsStock);
                // A missing copy could have been used or discarded. Without matching phase records,
                // compare the observed belt changes without assigning a floor use to either phase.
                var steps = RoomSequenceStep.AtFloor(run.Records, floor);
                var uncertainUses = totalsOnlyHere && totals.Count > 0;
                var remaining = discards.ToList();
                var belt = Pickup(run, visit, potions, purchases, before, after, totalsOnlyHere ? [] : outside,
                    remaining, steps, unknown, uncertainUses);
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
                if (!unknown && singleItem != null && belt.Claim is { } claim)
                    pickup = belt.Actions is [{ Replaced: not null }] ? belt.Delta :
                        [new(claim == "Gained" ? "+" + menu[0].Id : "pass", menu[0].Text)];
            }

            var gains = new List<Value>();
            var outcomes = new List<Value>();
            var events = visit.Type == "event" ? Events(visit, run.Entries.GetValueOrDefault(floor)).ToArray() : [];
            // A single prompt or a known terminal step can own a direct event grant.
            // Even a locked-out alternative can leave a real card picker.
            var eventChoice = visit.Rooms.Count == 1 && events is [.., { Unknown: false, Picks: [var pick, ..] } last] &&
                (events.Length == 1 || visit.Source == "EVENT.DOLL_ROOM" ||
                    pick.Id.StartsWith("TINKER_TIME.pages.CHOOSE_RIDER.options.", StringComparison.Ordinal) ||
                    pick.Id is "SLIPPERY_BRIDGE.pages.INITIAL.options.OVERCOME"
                    or "TRIAL.pages.MERCHANT.options.INNOCENT" or "TRIAL.pages.NONDESCRIPT.options.INNOCENT") &&
                (!last.Forced || PromptCardChange(pick.Id).Chosen) ? last : null;
            var ancientRelic = eventChoice is { Section: Section.Ancients, Picks: [var relic] } ? relic.Id : null;
            var choiceSource = ancientRelic ?? visit.Source;
            var option = ancientRelic ?? eventChoice?.Picks[0].Id;
            var effect = PromptCardChange(option);
            var relicGrants = new List<(int Room, string Source, Value Relic)>();
            List<JsonObject>? toyBox = null;
            var potionGrants = new List<Value>();
            if (visit.HopperRoom >= 0 && Recovery(run, visit, visit != run.Visits[^1] || belts.ContainsKey((floor, "victory"))) is { } recovery)
                yield return recovery;
            var missingEffect = false;
            var missingOutcome = false;
            var missingPotionGrant = false;
            foreach (var offer in visit.Recorded)
            {
                var kind = (string?)offer["kind"];
                if (kind is not ("reward" or "grant" or "transform") ||
                    offer["items"] is not JsonArray { Count: > 0 } items || RunComparisonOffer.IsReturnedCard(offer)) continue;
                var type = (string?)items[0]!["type"];
                if (kind == "reward" && type == "relic" && (string?)offer["source"] == "RELIC.TOY_BOX")
                {
                    (toyBox ??= []).Add(offer);
                    continue;
                }
                var address = (string)offer["address"]!;
                string ClaimKey() => $"claim/{source}/{offer["source"]}";
                // Ancient pickup effects record the chosen relic as their source, not the room.
                var tiedToChoice = eventChoice != null && ((string?)offer["source"] == choiceSource ||
                    kind == "grant" && type == "card" && GrantedByChoiceRelic(offer) ||
                    kind == "transform" && (string?)offer["source"] == "CardCmd.Transform" &&
                    visit.Source == "EVENT.WOOD_CARVINGS" && effect.Operation == "transform" &&
                    items[0]!["entry"] is JsonValue entry && entry.TryGetValue<string>(out var keyAddress) &&
                    RewardAddress.Parse(keyAddress, draw: false) is
                    { Purpose: "card occurrence", Parts: [_, var origin, _, _] } && (string?)origin == "WOOD_CARVINGS");
                // Reserve the same comparison key even if the value itself cannot be shown.
                if (!visit.Readable(offer))
                {
                    if (RunComparisonOffer.PotionPreview(offer)) continue;
                    var position = Draw(offer);
                    if (type == "potion")
                    {
                        if (position != null) yield return Missing(Section.PotionRewards, "draw/" + position);
                        else if (kind == "reward") yield return Missing(Section.PotionRewards, "offers/" + source);
                        else missingPotionGrant = true;
                    }
                    else if (type == "relic" && (kind == "reward" || position != null))
                    {
                        var key = position == null ? ClaimKey() : "draw/" + position;
                        yield return Claim(visit, offer, key, Label((string)items[0]!["value"]!["id"]!)) with { Unknown = true };
                    }
                    else if (kind is "grant" or "transform")
                    {
                        if (tiedToChoice || kind == "transform" && effect.Operation == "transform") missingOutcome = true;
                        else if (type == "relic")
                            yield return Missing(Section.Relics, $"grants/{source}/{offer["at"]![2]}/{RelicSource(offer)}");
                        else missingEffect = true;
                    }
                    continue;
                }
                var results = tiedToChoice ? outcomes : gains;
                Value Transformation(JsonNode item, string? pairedDraw = null)
                {
                    var original = Item(item["original"]!);
                    var target = tiedToChoice && effect.Operation == "transform" ? original : null;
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
                        // A featured Wongo's purchase already names the relic in the picked option.
                        if (kind == "grant" && tiedToChoice && option == result.Id)
                        {
                            outcomes.Add(result);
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
                        if (kind == "transform") results.Add(Transformation(item));
                        else results.Add(kind == "grant" ? result with { Grant = CardGrant.Direct } : result);
                        continue;
                    }
                    // A changed draw already shows both cards under Other rewards.
                    if (section == Section.Rewards && kind == "grant" && tiedToChoice && paired != null &&
                        result.Matches(Item(paired.Other.Item["value"]!)))
                        outcomes.Add(result with { Grant = CardGrant.SharedDraw });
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
                        Value[] picks = automatic ? [new("+" + result.Id, result.Text)] : pickup ?? [result];
                        yield return new(section, key, floor, picks, Unknown: !automatic && pickup == null,
                            PairedOnly: true, Room: (int)offer["at"]![2]!, Potions: [action], PotionItem: item.AsObject());
                        continue;
                    }
                    yield return new(section, key, floor, [], Results: [result], Unknown: ambiguous, PairedOnly: !ambiguous,
                        Room: (int)offer["at"]![2]!, Subject: section == Section.PotionRewards ? kind == "grant" ? "Gained" : "Offered" : null);
                    if (kind == "transform") results.Add(Transformation(item, draw));
                    continue;
                }
                if (kind == "transform")
                {
                    results.Add(Transformation(items[0]!));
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
                    else yield return Claim(visit, offer, key, gold);
                }
                else if (kind == "grant")
                {
                    foreach (var (i, _) in RunComparisonOffer.AcquiredItems(offer))
                    {
                        var value = Item(items[i]!["value"]!);
                        switch ((string?)items[i]!["type"])
                        {
                            case "potion": potionGrants.Add(value); break;
                            case "card" when tiedToChoice: outcomes.Add(value with { Grant = CardGrant.Direct }); break;
                            case "relic" when !tiedToChoice:
                                relicGrants.Add(((int)offer["at"]![2]!, RelicSource(offer)!, value));
                                break;
                            default: results.Add(value); break;
                        }
                    }
                }
                else if (type == "relic")
                {
                    var reward = Item(items[0]!["value"]!);
                    // Neow's Bones presents its mandatory gains as separate rewards on one screen.
                    if (tiedToChoice && ancientRelic == "RELIC.NEOWS_BONES" && RunComparisonOffer.ForItem(offer, 0).Taken)
                    {
                        outcomes.Add(reward);
                        continue;
                    }
                    var claim = Claim(visit, offer, ClaimKey(), reward);
                    // Some older records only identify the room, not the generic relic draw.
                    yield return RewardAddress.ReadPurpose(address, draw: false) == "chest" ||
                        ((string?)offer["source"])?.EndsWith("RelicReward.OnSelect", StringComparison.Ordinal) == true
                        ? claim with { Unknown = true } : claim;
                }
            }
            var pickups = UnrepresentedRelics(visit);
            if (visit.Type == "event")
            {
                // Native card changes have no source. Attribute only the operation of a known option.
                var affected = new List<Value>();
                void Record(string? operation, Value card, bool fromEvent = false)
                {
                    if (operation != null && operation == effect.Operation) affected.Add(card);
                    else (fromEvent ? outcomes : gains).Add(card);
                }
                foreach (var change in visit.Stats["cards_enchanted"] as JsonArray ?? [])
                    Record((string?)change!["card"]!["enchantment"]?["id"], Item(change["card"]!));
                foreach (var op in new[] { "upgraded_cards", "downgraded_cards" })
                    foreach (var card in visit.Stats[op] as JsonArray ?? [])
                    {
                        var upgrade = op == "upgraded_cards";
                        var target = ChangedCard(run, visit, (string)card!, upgrade);
                        Record(op, target with { Id = op + card, Prefix = upgrade ? "↑" : "↓" },
                            option == "REFLECTIONS.pages.INITIAL.options.TOUCH_A_MIRROR");
                    }
                foreach (var card in visit.Stats["cards_removed"] as JsonArray ?? [])
                    if (card is JsonObject value)
                    {
                        var removed = Item(value);
                        var chosenRemoval = option == "SLIPPERY_BRIDGE.pages.INITIAL.options.OVERCOME" &&
                            eventChoice!.Picks[0].Parts?.Any(p => (string?)p.Item?["id"] == removed.Id) == true;
                        Record("cards_removed", new("remove/" + removed.Key, removed.Caption, Faces: removed.Faces,
                            Removed: true, Suffix: removed.Suffix), chosenRemoval);
                    }
                // A floor log does not identify which of several possible targets was chosen.
                if (affected.Count > effect.Limit) gains.AddRange(affected);
                else if (!effect.Chosen) outcomes.AddRange(affected);
                foreach (var row in events)
                {
                    if (row != eventChoice) { yield return row; continue; }
                    var originals = outcomes.Select(v => v.TransformTarget).OfType<Value>().ToArray();
                    var choice = originals.Length == 0 ? row : row with { TransformTargets = originals, Forced = false };
                    if (effect.Chosen && affected.Count > 0 && affected.Count <= effect.Limit)
                        choice = row with { Forced = false, Picks = [.. row.Picks, .. affected.Select(v => v with { Id = $"{option}/{v.Id}" })] };
                    else if (effect.Chosen && affected.Count > effect.Limit)
                        choice = row with { Unknown = true };
                    if (run.Complete && choice is { Picks: [var action] } &&
                        (RanwidExchange(visit, action, pickups.Length) || CapsulePayout(visit, ancientRelic, pickups.Length)))
                    {
                        choice = choice with { RelicPayout = pickups };
                        pickups = [];
                    }
                    if (missingOutcome) choice = choice with { Unknown = true };
                    yield return outcomes.Count > 0 ? choice with { Results = outcomes.ToArray() } : choice;
                }
            }
            yield return new(Section.PotionRewards, "grants/" + source, floor, [], Results: potionGrants.ToArray(),
                Subject: "Gained", Unknown: missingPotionGrant);
            if (toyBox != null)
                yield return toyBox.All(visit.Readable) ? ToyBox(visit, toyBox) : Missing(Section.Relics, $"toy box/{visit.Source}");
            foreach (var group in relicGrants.GroupBy(g => (g.Room, g.Source)))
                yield return new(Section.Relics, $"grants/{source}/{group.Key.Room}/{group.Key.Source}", floor,
                    group.Select(g => g.Relic).ToArray(), ResultOnly: true, Room: group.Key.Room)
                { RelicSource = name(group.Key.Source) };
            if (pickups.Length > 0)
                yield return new(Section.Relics, "room relics/" + source, floor, pickups, Unknown: true);
            yield return new(Section.Rewards, "effects/" + source, floor, [], Results: gains.ToArray(), Unknown: missingEffect);

            // A relic received from the choice can grant a card under its own source ID.
            // Rewards may be offered together and taken in a different order.
            bool GrantedByChoiceRelic(JsonObject grant)
            {
                if ((string?)grant["source"] is not { } sourceId || !sourceId.StartsWith("RELIC.", StringComparison.Ordinal) ||
                    RunComparisonOffer.ForItem(grant, 0).AcquisitionOrder is not int order) return false;
                return visit.Offers.Any(o => (string?)o["source"] == choiceSource && (string?)o["kind"] is "reward" or "grant" &&
                    RunComparisonOffer.AcquiredItems(o).Any(a => a.Order < order &&
                        (string?)o["items"]![a.Position]!["type"] == "relic" &&
                        (string?)o["items"]![a.Position]!["value"]!["id"] == sourceId));
            }

            Observation PotionReward(JsonObject offer, string key)
            {
                var item = offer["items"]![0]!.AsObject();
                return new(Section.PotionRewards, key, floor, [], Results: [Item(item["value"]!)],
                    Unknown: (string?)offer["state"] != "closed" && !RunComparisonOffer.ForItem(offer, 0).Taken,
                    Room: (int)offer["at"]![2]!, PotionItem: item, Potions: [run.PotionActions[item]]);
            }
        }

        static string? Draw(JsonObject offer) => offer["items"] is JsonArray items && items is [JsonObject item] &&
            RewardAddress.TryReadDraw(item, out var draw) ? draw : null;
    }

    // Only immediate deck changes from the chosen option belong to this prompt.
    // Selected cards are part of the decision. Random and blanket effects are results.
    private static (string? Operation, int Limit, bool Chosen) PromptCardChange(string? option) => option switch
    {
        "RELIC.CLAWS" or "RELIC.NEW_LEAF" or "RELIC.ASTROLABE" or "AROMA_OF_CHAOS.pages.INITIAL.options.LET_GO"
            or "MORPHIC_GROVE.pages.INITIAL.options.GROUP" or "SYMBIOTE.pages.INITIAL.options.KILL_WITH_FIRE"
            or "WHISPERING_HOLLOW.pages.INITIAL.options.HUG" or "WOOD_CARVINGS.pages.INITIAL.options.BIRD"
            or "WOOD_CARVINGS.pages.INITIAL.options.TORUS" or "TRIAL.pages.NONDESCRIPT.options.INNOCENT" => ("transform", 0, true),
        "TRIAL.pages.MERCHANT.options.INNOCENT" => ("upgraded_cards", 2, true),
        "AROMA_OF_CHAOS.pages.INITIAL.options.MAINTAIN_CONTROL" or "DOORS_OF_LIGHT_AND_DARK.pages.INITIAL.options.LIGHT"
            or "SAPPHIRE_SEED.pages.INITIAL.options.EAT" or "SPIRIT_GRAFTER.pages.INITIAL.options.REJECTION" => ("upgraded_cards", 1, true),
        "DOORS_OF_LIGHT_AND_DARK.pages.INITIAL.options.DARK" or "WELLSPRING.pages.INITIAL.options.BATHE"
            or "ZEN_WEAVER.pages.INITIAL.options.EMOTIONAL_AWARENESS" => ("cards_removed", 1, true),
        "FIELD_OF_MAN_SIZED_HOLES.pages.INITIAL.options.RESIST" or "LUMINOUS_CHOIR.pages.INITIAL.options.REACH_INTO_THE_FLESH"
            or "ZEN_WEAVER.pages.INITIAL.options.ARACHNID_ACUPUNCTURE" or "AMALGAMATOR.pages.INITIAL.options.COMBINE_STRIKES"
            or "AMALGAMATOR.pages.INITIAL.options.COMBINE_DEFENDS" => ("cards_removed", 2, true),
        "FIELD_OF_MAN_SIZED_HOLES.pages.INITIAL.options.ENTER_YOUR_HOLE" => ("ENCHANTMENT.PERFECT_FIT", 1, true),
        "GRAVE_OF_THE_FORGOTTEN.pages.INITIAL.options.CONFRONT" => ("ENCHANTMENT.SOULS_POWER", 1, true),
        "SAPPHIRE_SEED.pages.INITIAL.options.PLANT" => ("ENCHANTMENT.SOWN", 1, true),
        "SPIRALING_WHIRLPOOL.pages.INITIAL.options.OBSERVE" => ("ENCHANTMENT.SPIRAL", 1, true),
        "SYMBIOTE.pages.INITIAL.options.APPROACH" => ("ENCHANTMENT.CORRUPTED", 1, true),
        "WOOD_CARVINGS.pages.INITIAL.options.SNAKE" => ("ENCHANTMENT.SLITHER", 1, true),
        "STONE_OF_ALL_TIME.pages.INITIAL.options.PUSH" => ("ENCHANTMENT.VIGOROUS", 1, true),
        "WATERLOGGED_SCRIPTORIUM.pages.INITIAL.options.PRICKLY_SPONGE" => ("ENCHANTMENT.STEADY", 2, true),
        "WATERLOGGED_SCRIPTORIUM.pages.INITIAL.options.TENTACLE_QUILL" => ("ENCHANTMENT.STEADY", 1, true),
        "SELF_HELP_BOOK.pages.INITIAL.options.READ_THE_BACK" => ("ENCHANTMENT.SHARP", 1, true),
        "SELF_HELP_BOOK.pages.INITIAL.options.READ_PASSAGE" => ("ENCHANTMENT.NIMBLE", 1, true),
        "SELF_HELP_BOOK.pages.INITIAL.options.READ_ENTIRE_BOOK" => ("ENCHANTMENT.SWIFT", 1, true),
        "RELIC.ELECTRIC_SHRYMP" => ("ENCHANTMENT.IMBUED", 1, true),
        "RELIC.PAELS_GROWTH" => ("ENCHANTMENT.CLONE", 1, true),
        "RELIC.TRI_BOOMERANG" => ("ENCHANTMENT.INSTINCT", 3, true),
        "RELIC.BEAUTIFUL_BRACELET" => ("ENCHANTMENT.SWIFT", 4, false),
        "RELIC.PAELS_CLAW" => ("ENCHANTMENT.GOOPY", int.MaxValue, false),
        "RELIC.NUTRITIOUS_SOUP" => ("ENCHANTMENT.TEZCATARAS_EMBER", int.MaxValue, false),
        "RELIC.POMANDER" => ("upgraded_cards", 1, true),
        "RELIC.YUMMY_COOKIE" => ("upgraded_cards", 4, true),
        "RELIC.NEOWS_TALISMAN" => ("upgraded_cards", 2, false),
        "RELIC.SAND_CASTLE" => ("upgraded_cards", 6, false),
        "RELIC.PRECISE_SCISSORS" => ("cards_removed", 1, true),
        "RELIC.EMPTY_CAGE" or "RELIC.PRECARIOUS_SHEARS" => ("cards_removed", 2, true),
        "RELIC.PRESERVED_FOG" => ("cards_removed", 3, true),
        "RELIC.BIIIG_HUG" => ("cards_removed", 4, true),
        "RELIC.PAELS_TOOTH" => ("cards_removed", 5, true),
        _ => default
    };

    private Observation? Recovery(History run, Visit visit, bool won)
    {
        var outstanding = (int?)visit.Stats["stolen_loot"] > 0;
        var escaped = RunComparisonOffer.HopperEscaped(visit.Recorded, outstanding, won, run.Complete);
        var returns = visit.Offers.Where(RunComparisonOffer.IsReturnedCard).ToArray();
        Observation Outcome(Value result, bool unknown = false) =>
            new(Section.Rewards, "hopper", visit.Floor, [], Results: [result],
                Unknown: unknown, Room: visit.HopperRoom);
        if (visit.Unreadable.Any(RunComparisonOffer.IsReturnedCard)) return Outcome(Label("Unknown"), true);
        if (!escaped && returns.Length == 0) return null;
        // A removal alone can be an expiring curse.
        if (escaped && !outstanding) return Outcome(Label(RunComparisonOffer.HopperEscape));
        var id = returns.FirstOrDefault()?["items"] is JsonArray { Count: > 0 } items && items[0]?["value"] is JsonObject value
            ? (string?)value["id"] : null;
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

    // Some histories lack the grant records. A confirmed payment and the entire payout
    // identify Ranwid's trade result, never the individual draw positions.
    private static bool RanwidExchange(Visit visit, Value payment, int count)
    {
        if (visit.Source != "EVENT.RANWID_THE_ELDER" || visit.Recorded.Length != 0) return false;
        bool Paid(string field) => visit.Stats[field] is JsonArray { Count: 1 } spent &&
            payment.Parts is [_, { Item: { } item }] && (string?)spent[0] == (string?)item["id"];
        return payment.Id switch
        {
            RanwidOptions + "RELIC" => count == 2 && Paid("relics_removed"),
            RanwidOptions + "POTION" => count == 1 && Paid("potion_discarded"),
            RanwidOptions + "GOLD" => count == 1 && (int?)visit.Stats["gold_spent"] == 100,
            _ => false
        };
    }

    // Large Capsule grants both relics before giving the two starter cards. In older
    // records those card grants can confirm the completed effect without identifying draws.
    private static bool CapsulePayout(Visit visit, string? ancientRelic, int count) =>
        ancientRelic == "RELIC.LARGE_CAPSULE" && count == 2 && visit.Recorded.Length == 3 &&
        visit.Stats["relic_choices"]!.AsArray().Any(c => (bool?)c!["was_picked"] == true && (string?)c["choice"] == ancientRelic) &&
        visit.Offers.Count(o => (string?)o["kind"] == "grant" && (string?)o["source"] == ancientRelic &&
            ComparisonEvidence.FirstType(o) == "card" && RunComparisonOffer.ForItem(o, 0).Taken) == 2;

    // Subtract recorded acquisitions once per copy before considering room-only evidence.
    private Value[] UnrepresentedRelics(Visit visit)
    {
        if (visit.Stats["relic_choices"] is not JsonArray choices) return [];
        var picked = choices.Where(c => (bool?)c!["was_picked"] == true).Select(c => (string)c!["choice"]!).ToList();
        foreach (var offer in visit.Recorded)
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

    private Observation Claim(Visit visit, JsonObject offer, string key, Value value)
    {
        var state = RunComparisonOffer.ForItem(offer, 0);
        var status = ClaimStatus(state);
        var suffix = status == null ? null : $" · {status}";
        var choice = new Value(state.Taken ? "take" : "pass", value.Text, Faces: value.Faces, Suffix: suffix);
        var gold = (string?)offer["items"]![0]!["type"] == "gold";
        return new(gold ? Section.Rewards : Section.Relics, key, visit.Floor, [choice], [value],
            Unknown: state.State is "failed" or "unresolved",
            ResultOnly: (string?)offer["kind"] == "grant",
            GoldTaken: gold ? state.Taken : null,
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
        var unknown = visit.DamagedStock || shelves.Length == 0 || shelves.Any(o => (string?)o["state"] != "closed") ||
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
        Value[] StandaloneDiscards);

    private BeltChange Pickup(History run, Visit visit, JsonObject[] offers, Value[] purchases,
        JsonArray? before, JsonArray? after, List<string> outside, List<string> discards, RoomSequenceStep[] steps, bool unknown, bool uncertainUses)
    {
        // An offer can record a pickup or refusal even without a later belt checkpoint.
        string Outcome(JsonObject offer, Value item)
        {
            var outcome = RunComparisonOffer.ForItem(offer, 0);
            if (outcome.Taken) return "Gained";
            var step = RoomSequenceStep.UnclaimedPotion(steps, visit.Recorded, offer)?.Action;
            if (step == "blocked") return "Blocked";
            // A closed reward alone doesn't identify a skip. Native choices also include shop stock.
            // A full belt can leave a failed attempt on the offer before the player skips it.
            if (step == "skip" || !visit.Offers.Any(RunComparisonOffer.IsStock) &&
                offers.Count(o => (string?)o["items"]![0]!["value"]!["id"] == item.Id) == 1 &&
                (visit.Stats["potion_choices"] as JsonArray ?? []).Any(c =>
                    (string?)c!["choice"] == item.Id && (bool?)c["was_picked"] == false)) return "Skip";
            return outcome.State switch { "skipped" => "Left", "failed" => "Failed", _ => "Unknown" };
        }
        var choices = offers.Select(offer =>
        {
            var key = offer["items"]![0]!.AsObject();
            var item = Item(key["value"]!);
            var verb = Outcome(offer, item);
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
            ComparisonEvidence.FirstType(o) == "potion" && o["items"]![0]!["in_combat"] == null && RunComparisonOffer.ForItem(o, 0).Taken)
            .Select(o => (string)o["items"]![0]!["value"]!["id"]!).ToArray();
        // Drinking and replacing the same type is still a pickup.
        var fullBelt = before.Count == after.Count && before.All(slot => slot != null) && outside.Count == 0 && grants.Length == 0;
        var carried = before.OfType<JsonValue>().Select(v => (string)v!).Concat(grants)
            .Concat(purchases.Select(v => v.Id)).Where(id => !outside.Remove(id));
        var (removed, added) = Changes(carried.Select(Label).ToArray(),
            after.OfType<JsonValue>().Select(v => Label((string)v!)).ToArray());
        // A full belt forces the discard before the pickup, even when the two copies look identical.
        if (!unknown && !uncertainUses && fullBelt && removed.Length == 0 && added.Length == 0 &&
            discards is [var discardedId] && before.Any(slot => (string?)slot == discardedId) &&
            choices.Where(c => c.verb == "Gained").ToArray() is [var taken] && taken.item.Id == discardedId)
            removed = added = [Label(discardedId)];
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
            if (verb == "Blocked") delta.Add(new("blocked/" + item.Id, item.Text));
            if (verb is "Skip" or "Left") claim = verb;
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
            onlyOffer, shown.ToArray(), singleExchange ? [] : discarded.ToArray());
    }
}
