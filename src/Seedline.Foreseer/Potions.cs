using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;

namespace Seedline.Foreseer;

internal sealed class Potions(Func<IReadOnlyList<PotionModel>, (PotionModel Potion, int Price)?> restock) : RunDecisionProvider
{
    public static void Register(Func<IRunState, Func<IReadOnlyList<PotionModel>, (PotionModel Potion, int Price)?>?> create) =>
        PredictionApi.RegisterRunProvider(run => create(run) is { } preview ? new Potions(preview) : null);

    public override Decision<PotionRestockResult> RestockPotion(PotionRestockContext context) =>
        restock(context.Candidates) is { } offer
            ? Decision.Handled(new PotionRestockResult(offer.Potion, offer.Price))
            : Decision<PotionRestockResult>.Unsupported;
}
