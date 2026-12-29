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

    internal sealed record Agreement(Rate Route, Rate Rewards, Rate Decisions, int Unexplained,
        RewardBreakdown Breakdown = default)
    {
        internal int Unchecked => Rewards.Total - Rewards.Matches - Unexplained;
        internal int Other => Unchecked - Breakdown.UpgradesOnly - Breakdown.EnchantmentsOnly -
            Breakdown.DifferentCards - Breakdown.RelicState - Breakdown.GoldAmount;
    }

    // Count unique paired observations before suppressing or grouping rows. A single
    // opportunity can have a known reward but no comparable decision, or vice versa.
    private sealed class AgreementTally(History left, History right, RewardCorrespondence links)
    {
        private Rate rewards, decisions;
        private int unexplained;
        private RewardBreakdown breakdown;
        private readonly bool checkIdentities = left.Complete && right.Complete &&
            left.Records?["environments"] is JsonArray and [JsonObject a] &&
            right.Records?["environments"] is JsonArray and [JsonObject b] &&
            JsonNode.DeepEquals(a, b);

        internal Agreement Summary(RunComparisonData.RouteColumn[][] columns)
        {
            Rate route = default;
            foreach (var act in columns)
                foreach (var column in act)
                    if (column.BothLocated) route = route.Count(column.Shared || column.DifferentResolution);
            return new(route, rewards, decisions, unexplained, breakdown);
        }

        // A Toy Box pickup sequence or a trader menu is one decision but contains several draws.
        internal void CountDraws()
        {
            var eligible = Candidates(right).ToHashSet();
            foreach (var item in Candidates(left))
            {
                if (links.Item(item) is not { Other: var other } || !eligible.Contains(other.Item) ||
                    !IsRewardDraw(item, (string)item["entry"]!)) continue;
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

            static IEnumerable<JsonObject> Candidates(History run)
            {
                foreach (var offer in run.Visits.SelectMany(v => v.Offers))
                {
                    var kind = (string?)offer["kind"];
                    if (kind is not ("reward" or "grant" or "transform" or "trade") ||
                        offer["items"] is not JsonArray items || kind == "grant" && FeaturedPurchase(offer)) continue;
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i] is not JsonObject item || item["entry"] == null ||
                            kind == "reward" && (string?)item["type"] == "card" ||
                            kind == "grant" && !RunComparisonOffer.ForItem(offer, i).Taken) continue;
                        yield return item;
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

        internal void Cards(Observation a, Observation b, bool changedOffer, bool sameChoice,
            Value[] leftOnly, Value[] rightOnly)
        {
            var first = a.CardOffer!;
            var second = b.CardOffer!;
            if (links.CardOffer(first)?.Other.Record != second) return;
            rewards = rewards.Count(!changedOffer);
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
        }

        internal void Prompt(Observation a, Observation b, bool sameChoice)
        {
            // A recorded target doesn't establish which other cards were selectable.
            // Exclude the whole prompt, independent of which option either player took.
            static bool Resolved(Observation row) => !row.Unknown && !row.Forced && row.Menu is { Length: > 1 } &&
                !row.Menu.Any(v => PromptCardChange(v.Id).Chosen || v.Id == RanwidOptions + "RELIC" && v.PaymentState == null);
            if (Resolved(a) && Resolved(b)) decisions = decisions.Count(sameChoice);
        }
    }
}
