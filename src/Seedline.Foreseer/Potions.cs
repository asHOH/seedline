using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;

namespace Seedline.Foreseer;

using Preview = (Func<IReadOnlyList<PotionModel>, (PotionModel Potion, int Price)?> Restock,
    Func<IReadOnlyList<PotionModel>, PotionModel?> PickUniform,
    Func<IReadOnlyList<PotionModel>, PotionModel?> PickReward, Func<float, bool> RollDrop,
    Func<Player, IReadOnlyList<PotionModel>, bool, PotionModel?> DrawEffect,
    Action<IReadOnlyList<PotionModel>, int, Func<PotionModel, bool>> ProcureBatch);

internal sealed class Potions(Preview preview, Func<Potions> fork) : RunDecisionProvider
{
    public static void Register<T>(Func<IRunState, T?> create, Func<T, T> copy, Func<T, Preview> bind) where T : class
    {
        Potions Provider(T state) => new(bind(state), () => Provider(copy(state)));
        PredictionApi.RegisterRunProvider(run => create(run) is { } state ? Provider(state) : null);
    }

    public override RunDecisionProvider Fork() => fork();

    public override Decision<PotionModel> PickRandomPotion(RandomPotionContext context) =>
        preview.DrawEffect(context.Player, context.Candidates, false) is { } potion
            ? Decision.Handled(potion) : Decision<PotionModel>.Unsupported;

    public override void OnRandomPotionProcured(RandomPotionContext context, PotionModel potion) =>
        preview.DrawEffect(context.Player, context.Candidates, true);

    public override Decision<RandomPotionBatchHandler> ProcureRandomPotions(RandomPotionBatchContext context) =>
        Decision<RandomPotionBatchHandler>.Handled(batch =>
            preview.ProcureBatch(context.Candidates, context.Count, batch.TryProcure));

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
