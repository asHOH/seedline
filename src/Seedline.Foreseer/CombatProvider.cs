using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using RandomForeseer.Api;

namespace Seedline.Foreseer;

using Preview = (Func<AbstractModel, IReadOnlyList<Creature>, Creature?> PickTarget, Func<int, ModelId> OrbAt);

internal sealed class CombatProvider(Preview preview) : CombatDecisionProvider
{
    private int channeled;

    public static void Register(Func<CombatState, Preview?> create) =>
        PredictionApi.RegisterCombatProvider(combat => create(combat) is { } picker ? new CombatProvider(picker) : null);

    public override Decision<Creature> PickTarget(RandomTargetContext context)
    {
        if (!context.Candidates[0].IsEnemy) return Decision<Creature>.NotHandled;
        return preview.PickTarget(context.Source, context.Candidates) is { } target
            ? Decision.Handled(target) : Decision<Creature>.Unsupported;
    }

    public override Decision<OrbModel> PickOrb(RandomOrbContext context)
    {
        var id = preview.OrbAt(channeled);
        return context.Candidates.FirstOrDefault(orb => orb.Id == id) is { } orb
            ? Decision.Handled(orb) : Decision<OrbModel>.Unsupported;
    }

    // A failed channel consumes nothing. A nested channel can finish before its parent.
    public override void OnRandomOrbChanneled(RandomOrbContext context, OrbModel orb) => channeled++;
}
