using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

internal static class ReplayActs
{
    internal static bool HasValidAncient(int index, SerializableActModel act)
    {
        if (act.SerializableRooms.AncientId is { } ancient)
            return ModelDb.GetByIdOrNull<AbstractModel>(ancient) is AncientEventModel;

        // Act 4 Heart starts The Ending at a rest site and may roll no shared Ancient.
        if (index != 3 || act.Id is not { Category: "ACT", Entry: "THE_ENDING" } id ||
            ModelDb.GetByIdOrNull<AbstractModel>(id) is not ActModel)
            return false;

        // Earlier checkpoints have no fourth map. A saved map must not need the absent Ancient.
        return act.SavedMap is not { } map ||
            map.StartingPoint is { PointType: not MapPointType.Ancient } &&
            map.BossPoint is { PointType: not MapPointType.Ancient } &&
            map.SecondBossPoint?.PointType != MapPointType.Ancient &&
            map.Points?.All(p => p is { PointType: not MapPointType.Ancient }) == true;
    }
}
