using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;

namespace Seedline.Foreseer;

using Preview = (Func<IReadOnlyList<PotionModel>, (PotionModel Potion, int Price)?> Restock,
    Func<IReadOnlyList<PotionModel>, PotionModel?> PickUniform,
    Func<IReadOnlyList<PotionModel>, PotionModel?> PickReward, Func<float, bool> RollDrop);

internal sealed class Potions(Preview preview) : RunDecisionProvider
{
    public static void Register(Func<IRunState, Preview?> create) =>
        PredictionApi.RegisterRunProvider(run => create(run) is { } picker ? new Potions(picker) : null);

    public override Decision<PotionRestockResult> RestockPotion(PotionRestockContext context) =>
        preview.Restock(context.Candidates) is { } offer
            ? Decision.Handled(new PotionRestockResult(offer.Potion, offer.Price))
            : Decision<PotionRestockResult>.Unsupported;

    public override Decision<PotionModel> PickUniformPotion(UniformPotionContext context) =>
        preview.PickUniform(context.Candidates) is { } potion
            ? Decision.Handled(potion) : Decision<PotionModel>.Unsupported;

    public override Decision<bool> RollPotionReward(PotionRewardRollContext context) =>
        Decision.Handled(preview.RollDrop(context.Chance));

    public override Decision<PotionModel> PickPotionReward(PotionRewardContext context) =>
        preview.PickReward(context.Candidates) is { } potion
            ? Decision.Handled(potion) : Decision<PotionModel>.Unsupported;
}
