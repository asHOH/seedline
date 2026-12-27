using System.Text.Json.Nodes;

namespace Seedline;

internal sealed partial class DecisionComparison
{
    internal sealed record Report(Line[] Lines, Agreement Agreement);
    internal readonly record struct Rate(int Matches, int Total)
    {
        internal Rate Count(bool match) => new(Matches + (match ? 1 : 0), Total + 1);
    }

    internal sealed record Agreement(Rate Route, Rate Rewards, Rate Decisions, int Unexplained)
    {
        internal int Unchecked => Rewards.Total - Rewards.Matches - Unexplained;
    }

    // Count unique paired observations before suppressing or grouping rows. A single
    // opportunity can have a known reward but no comparable decision, or vice versa.
    private sealed class AgreementTally(History left, History right, RewardCorrespondence links)
    {
        private Rate rewards, decisions;
        private int unexplained;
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
            return new(route, rewards, decisions, unexplained);
        }

        internal void Draw(Value a, Value b)
        {
            rewards = rewards.Count(a.Matches(b));
            // Gold has an amount but no item identity. Its range can depend on the encounter.
            if (checkIdentities && a.Faces != null && b.Faces != null && a.Id != b.Id) unexplained++;
        }

        internal void Cards(Observation a, Observation b, bool changedOffer, bool sameChoice)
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
                return;
            }
            if (a.Unknown || b.Unknown || a.Choices.Length == 0 || b.Choices.Length == 0) return;
            // Sea Glass is a multi-pick. The two relic pickers offer Skip outside the menu.
            static PickerKind Picker(JsonObject offer) => (string?)offer["source"] switch
            {
                "RELIC.SEA_GLASS" => PickerKind.Multiple,
                "RELIC.HEFTY_TABLET" or "RELIC.LEAD_PAPERWEIGHT" => PickerKind.ImplicitSkip,
                _ => PickerKind.Standard
            };
            var picker = Picker(first);
            if (picker != Picker(second) || picker == PickerKind.Standard && (a.Menu!.Length < 2 || b.Menu!.Length < 2)) return;
            decisions = decisions.Count(sameChoice);
        }

        private enum PickerKind { Standard, Multiple, ImplicitSkip }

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
