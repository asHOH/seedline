using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using static Seedline.EnemyTargets;

namespace Seedline.Compatibility;

// One prediction attempt. Match simulated creatures by combat ID, never by model or display order.
internal sealed class EnemyTargetPreview
{
    private readonly string seed;
    private readonly RandomState random;
    private readonly Dictionary<string, RandomAddress> sequences = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, string> keys = [];

    internal EnemyTargetPreview(CombatState combat)
    {
        var scope = CombatStateScope.Require(combat);
        seed = scope.Seed;
        random = new(seed);
        foreach (var group in new[] { DamageGroup, LightningGroup, RelicGroup, OtherGroup })
        {
            var sequence = scope.For("targeting", group);
            sequences.Add(group, sequence);
            random.Commit(sequence, scope.Random);
        }
        foreach (var enemy in combat.Enemies)
            if (enemy.CombatId is { } id)
                keys.Add(id, EnemyOccurrences.Info(enemy).Address.Key);
    }

    internal Creature? Pick(AbstractModel source, IReadOnlyList<Creature> candidates)
    {
        if (candidates.Count == 1) return candidates[0];
        var group = source.Id.Entry switch
        {
            // Both skills roll their own targets rather than using automatic card targeting.
            "BEAT_DOWN" or "BOUNCING_FLASK" => DamageGroup,
            "CACOPHONY_POWER" or "HAUNT_POWER" or "VIOLENT_CHORD_POWER" or "JUGGERNAUT_POWER" or "SERPENT_FORM_POWER"
                or "TINGSHA" or "KUSARIGAMA" or "PARRYING_SHIELD" => DamageGroup,
            "LIGHTNING_ORB" => LightningGroup,
            "FORGOTTEN_SOUL" or "OBSIDIAN_VICE" => RelicGroup,
            "COUNTDOWN_POWER" => OtherGroup,
            _ when source is CardModel card => CardGroup(card),
            _ => null
        };
        if (group == null || candidates.Any(c => c.CombatId is not { } id || !keys.ContainsKey(id)))
            return null;
        return Roll(candidates, seed, random, sequences[group], c => keys[c.CombatId!.Value]);
    }
}
