using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    internal sealed record Report(Line[] Lines, Agreement Agreement);
    internal readonly record struct Rate(int Matches, int Total)
    {
        internal Rate Count(bool match) => new(Matches + (match ? 1 : 0), Total + 1);
    }

    internal record struct RewardBreakdown(int UpgradesOnly = 0, int EnchantmentsOnly = 0,
        int DifferentCards = 0, int RelicState = 0, int GoldAmount = 0);

    internal readonly record struct RewardDetails(Rate CardOffers, double? OptionOverlap,
        int UnpairedCards = 0, int UnpairedDraws = 0, bool Incomplete = false);

    internal readonly record struct DecisionDetails(Rate TakeOrSkip, Rate SamePick, Rate Prompts);

    internal sealed record Agreement(RouteAgreement Route, Rate Rewards, Rate Decisions, int Unexplained,
        RewardBreakdown Breakdown = default, RewardDetails Details = default, DecisionDetails Choices = default)
    {
        internal Rate RewardCoverage => Details.Incomplete ? default :
            new(Rewards.Total, Rewards.Total + Details.UnpairedCards + Details.UnpairedDraws);
        internal Rate CardCoverage => Details.Incomplete ? default :
            new(Details.CardOffers.Total, Details.CardOffers.Total + Details.UnpairedCards);
        internal Rate ItemsAndGold => new(Rewards.Matches - Details.CardOffers.Matches, Rewards.Total - Details.CardOffers.Total);
        internal int Unchecked => Rewards.Total - Rewards.Matches - Unexplained;
        internal int Other => Unchecked - Breakdown.UpgradesOnly - Breakdown.EnchantmentsOnly -
            Breakdown.DifferentCards - Breakdown.RelicState - Breakdown.GoldAmount;
    }

    // Count unique paired observations before suppressing or grouping rows. A single
    // opportunity can have a known reward but no comparable decision, or vice versa.
    private sealed class AgreementTally(History left, History right, RewardCorrespondence links)
    {
        private Rate rewards, decisions, cardOffers;
        private Rate takeOrSkip, samePick, prompts;
        private readonly List<double> overlaps = [];
        private int unpairedCards, unpairedDraws;
        private int unexplained;
        private RewardBreakdown breakdown;
        private readonly bool coverageKnown = HasCoverage(left) && HasCoverage(right);
        private readonly bool checkIdentities = left.Complete && right.Complete &&
            left.Records?["environments"] is JsonArray and [JsonObject a] &&
            right.Records?["environments"] is JsonArray and [JsonObject b] &&
            JsonNode.DeepEquals(a, b);

        // Sum in a stable order even if swapping runs changes the order of visits.
        internal Agreement Summary(RouteAgreement route) => new(route, rewards, decisions, unexplained, breakdown,
            new(cardOffers, overlaps.Count == 0 ? null : overlaps.Order().Average(),
                unpairedCards, unpairedDraws, !coverageKnown), new(takeOrSkip, samePick, prompts));

        // Older histories can be marked complete even though declining a relic picker left no offer or grant.
        private static bool HasCoverage(History run) => run.Complete && !run.Visits.Any(visit =>
            visit.Stats["relic_choices"] is JsonArray relics && relics.Any(choice =>
                (bool?)choice!["was_picked"] == true && (string?)choice["choice"] is { } id &&
                RunComparisonOffer.Picker(id) == CardPickerKind.ImplicitSkip &&
                !visit.Offers.Any(o => (string?)o["source"] == id && (string?)o["kind"] == "reward")));

        internal void Unpaired(Observation row)
        {
            if (!coverageKnown) return;
            if (row.BaseGold != null) unpairedDraws++;
            if (row.CardOffer is { } offer && links.UnpairedCardOffer(offer)) unpairedCards++;
        }

        // A Toy Box pickup sequence or a trader menu is one decision but contains several draws.
        internal void CountDraws()
        {
            var first = Candidates(left).ToArray();
            var second = Candidates(right).ToArray();
            if (coverageKnown) unpairedDraws += Extras(first, right) + Extras(second, left);
            var eligible = second.Select(o => o.Item).ToHashSet();
            foreach (var (item, _) in first)
            {
                if (links.Item(item) is not { Other: var other } || !eligible.Contains(other.Item)) continue;
                var a = item["value"]!;
                var b = other.Item["value"]!;
                var match = JsonNode.DeepEquals(ItemState(a), ItemState(b));
                rewards = rewards.Count(match);
                if (match) continue;
                var sameId = (string?)a["id"] == (string?)b["id"];
                if (checkIdentities && !sameId) unexplained++;
                else if ((string?)item["type"] == "card") CardDifference([[a]], [[b]]);
                else if (sameId && (string?)item["type"] == "relic") breakdown.RelicState++;
            }

            int Extras((JsonObject Item, int Floor)[] draws, History other)
            {
                var end = other.Visits.LastOrDefault()?.Floor;
                return draws.Count(o => o.Floor <= end && links.UnpairedDraw(o.Item));
            }

            static IEnumerable<(JsonObject Item, int Floor)> Candidates(History run)
            {
                foreach (var visit in run.Visits)
                foreach (var offer in visit.Offers)
                {
                    var kind = (string?)offer["kind"];
                    if (kind is not ("reward" or "grant" or "transform" or "trade") ||
                        offer["items"] is not JsonArray items || kind == "grant" && FeaturedPurchase(offer)) continue;
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i] is not JsonObject item || item["entry"] == null ||
                            kind == "reward" && (string?)item["type"] == "card" ||
                            kind == "grant" && !RunComparisonOffer.ForItem(offer, i).Taken) continue;
                        if (IsRewardDraw(item, (string)item["entry"]!)) yield return (item, visit.Floor);
                    }
                }
            }

            // Wongos records both purchases as grants. Only the featured relic was shown as stock.
            static bool FeaturedPurchase(JsonObject grant) =>
                (string?)grant["source"] == "EVENT.WELCOME_TO_WONGOS" && grant["parent"] is { } parent &&
                parent["item"] is JsonValue index && index.TryGetValue<int>(out var slot) &&
                grant.Parent![(int)parent["offer"]!]?["items"] is JsonArray options &&
                options.ElementAtOrDefault(slot)?["value"] is JsonObject option && option["relic"] != null;
        }

        internal void Gold(int a, int b)
        {
            rewards = rewards.Count(a == b);
            if (a != b) breakdown.GoldAmount++;
        }

        private void CardDifference(JsonNode[][] a, JsonNode[][] b, bool changedAlternative = false)
        {
            static IEnumerable<string> Ids(JsonNode[][] menu) =>
                menu.SelectMany(group => group).Select(card => (string)card["id"]!).Order(StringComparer.Ordinal);
            if (!Ids(a).SequenceEqual(Ids(b)))
            {
                breakdown.DifferentCards++;
                return;
            }
            if (changedAlternative) return;

            bool EqualWithout(string field)
            {
                string Key(JsonNode card)
                {
                    var state = ItemState(card);
                    state.Remove(field);
                    return state.ToJsonString();
                }
                return BundleKeys(a, Key).SequenceEqual(BundleKeys(b, Key));
            }

            // With duplicates, either omission can hide a change in which copy is enchanted.
            var upgrades = EqualWithout("current_upgrade_level");
            var enchantments = EqualWithout("enchantment");
            if (upgrades == enchantments) return;
            if (upgrades) breakdown.UpgradesOnly++;
            else breakdown.EnchantmentsOnly++;
        }

        private static double OptionOverlap(Value[] a, Value[] b)
        {
            var remaining = BaseCardOptions(a).ToList();
            var other = BaseCardOptions(b).ToArray();
            var size = Math.Max(remaining.Count, other.Length);
            return (double)other.Count(remaining.Remove) / size;
        }

        internal void Cards(Observation a, Observation b, bool changedOffer, bool sameChoice,
            Value[] leftOnly, Value[] rightOnly)
        {
            var first = a.CardOffer!;
            var second = b.CardOffer!;
            if (links.CardOffer(first)?.Other.Record != second) return;
            rewards = rewards.Count(!changedOffer);
            cardOffers = cardOffers.Count(!changedOffer);
            overlaps.Add(changedOffer ? OptionOverlap(a.Menu!, b.Menu!) : 1);
            if (changedOffer)
            {
                // Check shared sequence entries, not event-generated slots or Rug
                // replacements whose eligible pool can change within the offer.
                if (checkIdentities && first["items"]!.AsArray().OfType<JsonObject>().Any(item =>
                    links.Item(item) is { Other: var other } && other.Offer.Record == second &&
                    RewardCorrespondence.ReadCardDraw(item) is { Rug: false, Kind: "card triple" or "card identity" } &&
                    (string?)item["value"]!["id"] != (string?)other.Item["value"]!["id"])) unexplained++;
                else
                {
                    static JsonNode[][] Groups(Value[] options) => options.Select(o => o.Faces).OfType<JsonNode[]>().ToArray();
                    static bool Alternative(Value option) => option.Faces == null && !IsRelicAction(option.Id);
                    CardDifference(Groups(leftOnly), Groups(rightOnly), leftOnly.Any(Alternative) || rightOnly.Any(Alternative));
                }
                return;
            }
            if (a.Unknown || b.Unknown || a.Choices.Length == 0 || b.Choices.Length == 0) return;
            var picker = RunComparisonOffer.Picker((string?)first["source"]);
            if (picker != RunComparisonOffer.Picker((string?)second["source"]) ||
                picker == CardPickerKind.Standard && (a.Menu!.Length < 2 || b.Menu!.Length < 2)) return;
            decisions = decisions.Count(sameChoice);

            // A third action or a multi-pick is not a binary take/skip opportunity.
            // Keep it in Decisions even when its action grades like a skip.
            if (OrdinaryPick(a, picker) is not bool tookA || OrdinaryPick(b, picker) is not bool tookB) return;
            takeOrSkip = takeOrSkip.Count(tookA == tookB);
            if (tookA && tookB) samePick = samePick.Count(sameChoice);
        }

        private static bool? OrdinaryPick(Observation row, CardPickerKind picker)
        {
            var menu = row.Menu!;
            if (picker == CardPickerKind.Multiple || menu.Any(v => v.Faces == null && v.Id != SkipId) ||
                picker == CardPickerKind.Standard && !menu.Any(v => v.Id == SkipId)) return null;
            return row.Choices switch
            {
                [{ Id: SkipId }] => false,
                [{ Faces: not null }] => true,
                _ => null
            };
        }

        internal void Prompt(Observation a, Observation b, bool sameChoice)
        {
            // A recorded target doesn't establish which other cards were selectable.
            // Exclude the whole prompt, independent of which option either player took.
            static bool Resolved(Observation row) => !row.Unknown && !row.Forced && row.Menu is { Length: > 1 } &&
                !row.Menu.Any(v => PromptCardChange(v.Id).Chosen || v.Id == RanwidOptions + "RELIC" && v.PaymentState == null);
            if (!Resolved(a) || !Resolved(b)) return;
            if (a.RepeatingEvent == "EVENT.SLIPPERY_BRIDGE" &&
                (BridgeCard(left, a) is not { } card || !JsonNode.DeepEquals(card, BridgeCard(right, b)))) return;
            decisions = decisions.Count(sameChoice);
            prompts = prompts.Count(sameChoice);
        }

        private static JsonObject? BridgeCard(History run, Observation row)
        {
            if (row.BridgeCardId is not { } id) return null;
            // Only the terminal Overcome owns the removal. Earlier prompts can show another copy.
            if (row.Results?.Where(v => v.Removed).ToArray() is [{ Faces: [var removed] }]) return ItemState(removed);
            if (!run.Entries.TryGetValue(row.Floor, out var entry)) return null;
            var copies = entry.Deck.Where(c => (string?)c["id"] == id).Select(c => ItemState(c)).ToArray();
            return copies.Length > 0 && copies.Skip(1).All(c => JsonNode.DeepEquals(copies[0], c)) ? copies[0] : null;
        }
    }
}
