using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    internal const string RanwidOptions = "RANWID_THE_ELDER.pages.INITIAL.options.";
    internal const string FuturePotionOption = "THE_FUTURE_OF_POTIONS.pages.INITIAL.options.POTION";
    private const string BridgeOvercome = "SLIPPERY_BRIDGE.pages.INITIAL.options.OVERCOME";

    internal static (JsonObject Item, bool KnownState)? RanwidPayment(string key, string id, CheckpointInventory? entry)
    {
        if (key is not (RanwidOptions + "POTION" or RanwidOptions + "RELIC")) return null;
        // Menus store IDs only. A unique copy at entry also identifies a wax relic and its preview.
        if (key == RanwidOptions + "RELIC" && entry?.UniqueActiveRelic(id) is { } relic) return (relic, true);
        return (new JsonObject { ["id"] = id }, false);
    }

    // An ordinary option is a key, a visible item, or a pair. Future of Potions
    // records the potion and card type instead of a localization key.
    private readonly record struct EventOption(string Id, string? Argument, bool Locked, string State,
        (JsonObject Item, bool KnownState)? Payment, string? ExchangeSide);

    private static EventOption ReadOption(JsonNode option, bool locked, string source, CheckpointInventory? entry)
    {
        var (key, argument) = option is JsonArray pair ? ((string)pair[0]!, (string?)pair[1]) : ((string)option!, null);
        var payment = argument == null ? null : RanwidPayment(key, argument, entry);
        return new(key, argument, locked, $"{option}/{locked}", payment,
            source == "EVENT.THE_FUTURE_OF_POTIONS" ? argument : null);
    }

    private IEnumerable<Observation> Events(Visit visit, CheckpointInventory? entry)
    {
        var section = visit.Ancient ? Section.Ancients : Section.Events;
        var subject = visit.Ancient ? null : name(visit.Source);
        foreach (var offer in visit.Offers.Where(o => (string?)o["kind"] is "ancient" or "trade" ||
                     (string?)o["source"] == "EVENT.WELCOME_TO_WONGOS" && (string?)o["kind"] == "shop"))
        {
            var menu = offer["items"]!.AsArray().Select(i => Deal(i!)).ToArray();
            var picks = RunComparisonOffer.AcquiredItems(offer).Select(a => menu[a.Position]).ToArray();
            yield return new(section, visit.Source, visit.Floor, picks, menu,
                Unknown: picks.Length == 0 || (string?)offer["state"] == "unresolved", Subject: subject);
        }
        if (visit.Menus.Length == 0 && visit.Offers.All(o => (string?)o["kind"] is not ("ancient" or "trade" or "shop" or "fake_merchant")))
            yield return new(section, visit.Source, visit.Floor, [Label((string)visit.Rooms[0]!["model_id"]!)], Unknown: true);
        var branch = visit.Source;
        var repeating = visit.Source is "EVENT.SLIPPERY_BRIDGE" or "EVENT.ENDLESS_CONVEYOR" or "EVENT.ABYSSAL_BATHS";
        foreach (var page in visit.Menus)
        {
            var options = page["options"]!.AsArray();
            if (options.Count < 2) continue;
            var locked = (page["locked"] as JsonArray ?? []).Select(i => (int)i!).ToHashSet();
            var choices = options.Select((option, i) => ReadOption(option!, locked.Contains(i), visit.Source, entry)).ToArray();
            var menu = choices.Select(FormatOption).ToArray();
            int? index = (int?)page["chosen"];
            var picked = index is int n ? menu[n] : Label("Unresolved");
            yield return new(section, branch, visit.Floor, [picked], menu, Unknown: index == null,
                Subject: subject, Forced: options.Count - locked.Count <= 1)
            {
                RepeatingEvent = repeating ? visit.Source : null,
                BridgeCardId = visit.Source == "EVENT.SLIPPERY_BRIDGE" ?
                    choices.FirstOrDefault(c => c.Id == BridgeOvercome).Argument : null,
                OptionArgument = index is int chosen ? choices[chosen].Argument : null
            };
            branch += "/" + picked.Key;
        }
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

    private const string Dish = "ENDLESS_CONVEYOR.pages.ALL.options.";
    private const string WongosLeave = "WELCOME_TO_WONGOS.pages.INITIAL.options.LEAVE";

    // The Ticket offers relics. The draw and the decision to claim each one still belong to the later combat.
    private TicketPayout? TicketOffers(History run, int purchase)
    {
        var offers = (from visit in run.Visits
                      where visit.Floor > purchase
                      from offer in visit.Offers
                      where (string?)offer["source"] == "RELIC.WONGOS_MYSTERY_TICKET" && (string?)offer["kind"] == "reward"
                          && (string?)offer["items"]?[0]?["type"] == "relic"
                      select (visit.Floor, Room: (int)offer["at"]![2]!, Item: offer["items"]![0]!["value"]!)).ToArray();
        if (offers.Length is 0 or > 3 || offers.Any(o => o.Floor != offers[0].Floor || o.Room != offers[0].Room)) return null;
        return new(offers[0].Floor, offers[0].Room, offers.Select(o => Item(o.Item).Inline).ToArray());
    }

    // Most events resolve on their last prompt. Conveyor dishes resolve before
    // the next prompt opens. Rewards pairs draws independently in either case.
    private sealed class EventAttribution
    {
        private readonly DecisionComparison comparison;
        private readonly History run;
        private readonly Visit visit;
        private readonly Observation? choice;
        private readonly (string? Operation, int Limit, bool Chosen) effect;
        private readonly Dictionary<JsonObject, int>? dishes;

        internal Observation[] Prompts { get; }
        internal List<Value> Outcomes { get; } = [];
        private bool SelectsTransform => effect.Operation == "transform";
        private string? Option => choice?.Picks[0].Id;
        private string? AncientRelic => choice is { Section: Section.Ancients, Picks.Length: 1 } ? Option : null;
        private string Source => AncientRelic ?? visit.Source;

        internal EventAttribution(DecisionComparison comparison, History run, Visit visit)
        {
            this.comparison = comparison;
            this.run = run;
            this.visit = visit;
            Prompts = comparison.Events(visit, run.Entries.GetValueOrDefault(visit.Floor)).ToArray();
            if (visit.Source == "EVENT.ENDLESS_CONVEYOR")
            {
                dishes = [];
                if (visit.Rooms.Count == 1)
                {
                    PairDishes("transform", Dish + "JELLY_LIVER");
                    PairDishes("grant", Dish + "FRIED_EEL", Dish + "SEAPUNK_SALAD");
                }
                return;
            }
            // A single prompt or a known terminal step can own a direct event grant.
            // Even a locked-out alternative can leave a real card picker.
            choice = visit.Rooms.Count == 1 && Prompts is [.., { Unknown: false, Picks: [var pick, ..] } last] &&
                (Prompts.Length == 1 || visit.Source == "EVENT.DOLL_ROOM" ||
                    pick.Id.StartsWith("TINKER_TIME.pages.CHOOSE_RIDER.options.", StringComparison.Ordinal) ||
                    pick.Id is BridgeOvercome
                    or "COLOSSAL_FLOWER.pages.REACH_DEEPER_2.options.POLLINOUS_CORE"
                    or "TRIAL.pages.MERCHANT.options.INNOCENT" or "TRIAL.pages.MERCHANT.options.GUILTY"
                    or "TRIAL.pages.NOBLE.options.INNOCENT"
                    or "TRIAL.pages.NONDESCRIPT.options.INNOCENT" or "TRIAL.pages.NONDESCRIPT.options.GUILTY") &&
                (!last.Forced || PromptCardChange(pick.Id).Chosen) ? last : null;
            effect = PromptCardChange(Option);
        }

        private int[] ChosenSteps(params string[] options) => Enumerable.Range(0, Prompts.Length)
            .Where(i => options.Contains(Prompts[i].Picks[0].Id)).ToArray();

        private void PairDishes(string kind, params string[] options)
        {
            var steps = ChosenSteps(options);
            if (steps.Length == 0) return;
            var offers = visit.Offers.Where(o => (string?)o["source"] == visit.Source && (string?)o["kind"] == kind &&
                (string?)o["items"]?[0]?["type"] == "card" && RunComparisonOffer.ForItem(o, 0).Taken).ToArray();
            // A picker can have no eligible card. Don't shift later targets onto earlier dishes.
            if (steps.Length != offers.Length)
            {
                if (kind == "transform")
                    foreach (int step in steps) Prompts[step] = Prompts[step] with { Unknown = true };
                return;
            }
            for (int i = 0; i < steps.Length; i++) dishes!.Add(offers[i], steps[i]);
        }

        internal Value? TransformTarget(Value original) => SelectsTransform || dishes != null ? original : null;

        internal void RecordCard(JsonObject offer, Value result)
        {
            if (dishes == null) Outcomes.Add(result);
            else
            {
                int step = dishes[offer];
                Prompts[step] = Prompts[step] with
                {
                    TransformTargets = result.TransformTarget is { } target ? [target] : null,
                    Results = [result]
                };
            }
        }

        internal bool Owns(JsonObject offer)
        {
            if (dishes != null) return dishes.ContainsKey(offer);
            if (choice == null) return false;
            // Ancient pickup effects record the chosen relic as their source, not the room.
            if ((string?)offer["source"] == Source) return true;
            var item = offer["items"]![0]!;
            return (string?)offer["kind"] switch
            {
                "grant" => (string?)item["type"] == "card" && GrantedByChoiceRelic(offer),
                "transform" => SelectsTransform && visit.Source == "EVENT.WOOD_CARVINGS" &&
                    (string?)offer["source"] == "CardCmd.Transform" && RewardAddress.Parse((string?)item["entry"], draw: false) is
                    { Purpose: "card occurrence", Parts: [_, var origin, _, _] } && (string?)origin == "WOOD_CARVINGS",
                _ => false
            };
        }

        // A featured Wongo's purchase already names the relic in the picked option.
        internal bool NamesRelic(string id) => Option == id;

        // Neow's Bones presents its mandatory gains as separate rewards on one screen.
        internal bool MandatoryRelic(JsonObject offer) =>
            AncientRelic == "RELIC.NEOWS_BONES" && RunComparisonOffer.ForItem(offer, 0).Taken;

        // A relic received from the choice can grant a card under its own source ID.
        // Rewards may be offered together and taken in a different order.
        private bool GrantedByChoiceRelic(JsonObject grant)
        {
            if ((string?)grant["source"] is not { } sourceId || !sourceId.StartsWith("RELIC.", StringComparison.Ordinal) ||
                RunComparisonOffer.ForItem(grant, 0).AcquisitionOrder is not int order) return false;
            return visit.Offers.Any(o => (string?)o["source"] == Source && (string?)o["kind"] is "reward" or "grant" &&
                RunComparisonOffer.AcquiredItems(o).Any(a => a.Order < order &&
                    (string?)o["items"]![a.Position]!["type"] == "relic" &&
                    (string?)o["items"]![a.Position]!["value"]!["id"] == sourceId));
        }

        // Deck upgrades are logged in order. Each Decipher upgrades one card until
        // none remain, except the fifth upgrades all remaining cards.
        private void AttachDeciphers(Value[] upgrades, List<Value> gains)
        {
            for (int step = 0; step < upgrades.Length; step++)
            {
                var option = step == 0 ? "TABLET_OF_TRUTH.pages.INITIAL.options.DECIPHER_1" :
                    $"TABLET_OF_TRUTH.pages.DECIPHER_{step}.options.DECIPHER";
                if (step >= Prompts.Length || Prompts[step].Picks is not [var pick] || pick.Id != option)
                {
                    gains.AddRange(upgrades[step..]);
                    return;
                }
                Prompts[step] = Prompts[step] with { Results = step == 4 ? upgrades[step..] : [upgrades[step]] };
                if (step == 4) return;
            }
        }

        internal Value[] AttachEffects(List<Value> gains, Value[] pickups)
        {
            // Native card changes have no source. Attribute only the operation of a known option.
            var affected = new List<Value>();
            void Record(string? operation, Value card, bool fromEvent = false)
            {
                if (operation != null && operation == effect.Operation) affected.Add(card);
                else (fromEvent ? Outcomes : gains).Add(card);
            }
            foreach (var change in visit.Stats["cards_enchanted"] as JsonArray ?? [])
                Record((string?)change!["card"]!["enchantment"]?["id"], comparison.Item(change["card"]!));
            foreach (var op in new[] { "upgraded_cards", "downgraded_cards" })
            {
                if (visit.Stats[op] is not JsonArray { Count: > 0 } cards) continue;
                var upgrade = op == "upgraded_cards";
                var ids = cards.Select(card => (string)card!);
                var gainedDaggers = (visit.Stats["cards_gained"] as JsonArray)?.Count(c => (string?)c!["id"] == "CARD.DINGY_DAGGER") ?? 0;
                var changes = ids.Select((card, index) => comparison.ChangedCard(run, visit, card, upgrade,
                    new(visit.Source, ids, index, gainedDaggers)) with
                { Id = op + card, Prefix = upgrade ? "↑" : "↓" }).ToArray();
                if (upgrade && visit.Source == "EVENT.TABLET_OF_TRUTH" && visit.Rooms.Count == 1)
                {
                    AttachDeciphers(changes, gains);
                    continue;
                }
                if (upgrade && dishes != null && visit.Rooms.Count == 1)
                {
                    // A dish can add an eligible card after an earlier Snappy found none.
                    var steps = ChosenSteps(Dish + "SPICY_SNAPPY", "ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF");
                    if (steps.Length == cards.Count)
                    {
                        foreach (var (step, change) in steps.Zip(changes))
                            Prompts[step] = Prompts[step] with { Results = [change] };
                        continue;
                    }
                }
                foreach (var change in changes)
                    Record(op, change, Option == "REFLECTIONS.pages.INITIAL.options.TOUCH_A_MIRROR");
            }
            foreach (var card in visit.Stats["cards_removed"] as JsonArray ?? [])
                if (card is JsonObject value)
                {
                    var removed = comparison.Item(value);
                    var payment = Option == BridgeOvercome &&
                        choice?.OptionArgument == removed.Id ||
                        visit.Source == "EVENT.WAR_HISTORIAN_REPY" && choice != null && removed.Id == "CARD.LANTERN_KEY";
                    Record("cards_removed", new("remove/" + removed.Key, removed.Caption, Faces: removed.Faces,
                        Removed: true, Suffix: removed.Suffix), payment);
                }
            // A floor log does not identify which of several possible targets was chosen.
            if (affected.Count > effect.Limit) gains.AddRange(affected);
            else if (!effect.Chosen) Outcomes.AddRange(affected);
            if (choice is not { } row) return pickups;
            var originals = Outcomes.Select(v => v.TransformTarget).OfType<Value>().ToArray();
            var result = originals.Length == 0 ? row : row with { TransformTargets = originals, Forced = false };
            if (Option == "WELCOME_TO_WONGOS.pages.INITIAL.options.MYSTERY_BOX")
                result = row with { Ticket = comparison.TicketOffers(run, visit.Floor) };
            if (effect.Chosen && affected.Count > 0 && affected.Count <= effect.Limit)
                result = row with { Forced = false, Picks = [.. row.Picks, .. affected.Select(v => v with { Id = $"{Option}/{v.Id}" })] };
            else if (effect.Chosen && affected.Count > effect.Limit)
                result = row with { Unknown = true };
            if (run.Complete && result.Picks.Length == 1 &&
                (RanwidExchange(visit, result, pickups.Length) || CapsulePayout(visit, AncientRelic, pickups.Length)))
            {
                result = result with { RelicPayout = pickups };
                pickups = [];
            }
            Prompts[^1] = Outcomes.Count > 0 ? result with { Results = Outcomes.ToArray() } : result;
            return pickups;
        }
    }

    // Some histories lack the grant records. A confirmed payment and the entire payout
    // identify Ranwid's trade result, never the individual draw positions.
    private static bool RanwidExchange(Visit visit, Observation choice, int count)
    {
        if (visit.Source != "EVENT.RANWID_THE_ELDER" || visit.Offers.Length != 0) return false;
        bool Paid(string field) => visit.Stats[field] is JsonArray { Count: 1 } spent &&
            choice.OptionArgument is { } id && (string?)spent[0] == id;
        return choice.Picks[0].Id switch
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
        ancientRelic == "RELIC.LARGE_CAPSULE" && count == 2 && visit.Offers.Length == 3 &&
        visit.Stats["relic_choices"]!.AsArray().Any(c => (bool?)c!["was_picked"] == true && (string?)c["choice"] == ancientRelic) &&
        visit.Offers.Count(o => (string?)o["kind"] == "grant" && (string?)o["source"] == ancientRelic &&
            (string?)o["items"]?[0]?["type"] == "card" && RunComparisonOffer.ForItem(o, 0).Taken) == 2;

    // Only immediate deck changes from the chosen option belong to this prompt.
    // Selected cards are part of the decision. Random and blanket effects are results.
    private static (string? Operation, int Limit, bool Chosen) PromptCardChange(string? option) => option switch
    {
        WongosLeave => ("downgraded_cards", 1, false),
        Dish + "JELLY_LIVER" or "RELIC.CLAWS" or "RELIC.NEW_LEAF" or "RELIC.ASTROLABE" or "AROMA_OF_CHAOS.pages.INITIAL.options.LET_GO"
            or "MORPHIC_GROVE.pages.INITIAL.options.GROUP" or "SYMBIOTE.pages.INITIAL.options.KILL_WITH_FIRE"
            or "WHISPERING_HOLLOW.pages.INITIAL.options.HUG" or "WOOD_CARVINGS.pages.INITIAL.options.BIRD"
            or "WOOD_CARVINGS.pages.INITIAL.options.TORUS" or "TRIAL.pages.NONDESCRIPT.options.INNOCENT" => ("transform", 0, true),
        "TRIAL.pages.MERCHANT.options.INNOCENT" => ("upgraded_cards", 2, true),
        "HUNGRY_FOR_MUSHROOMS.pages.INITIAL.options.FRAGRANT_MUSHROOM" => ("upgraded_cards", 2, false),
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
}
