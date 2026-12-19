using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using RandomForeseer.Api;

namespace Seedline.Foreseer;

// This assembly is loaded only after both mods initialize. Keep RF types on this side of the boundary.
internal sealed class Targets(Func<AbstractModel, IReadOnlyList<Creature>, Creature?> pick) : CombatDecisionProvider
{
    public static void Register(Func<CombatState, Func<AbstractModel, IReadOnlyList<Creature>, Creature?>?> create) =>
        PredictionApi.RegisterCombatProvider(combat => create(combat) is { } picker ? new Targets(picker) : null);

    public override Decision<Creature> PickTarget(RandomTargetContext context)
    {
        if (!context.Candidates[0].IsEnemy) return Decision<Creature>.NotHandled;
        return pick(context.Source, context.Candidates) is { } target
            ? Decision.Handled(target) : Decision<Creature>.Unsupported;
    }
}
