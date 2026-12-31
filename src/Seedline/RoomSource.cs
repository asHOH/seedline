using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed record RoomSource(string Path, string Title)
{
    internal const int Size = 26;

    internal TextureRect Icon(string name = "DecisionRoom")
    {
        var icon = ComparisonUi.Icon(GD.Load<Texture2D>(Path), Title, Size);
        icon.Name = name;
        icon.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        icon.MouseFilter = Control.MouseFilterEnum.Ignore;
        return icon;
    }

    internal static RoomSource? From(MapPointHistoryEntry? point, int roomIndex)
    {
        if (point?.Rooms.ElementAtOrDefault(roomIndex) is not { } room) return null;
        // Keep the route's ? variant for a resolved node. Later rooms are reached inside it.
        var type = roomIndex == 0 ? point.MapPointType : room.RoomType switch
        {
            RoomType.Monster => MapPointType.Monster,
            RoomType.Elite => MapPointType.Elite,
            RoomType.Treasure => MapPointType.Treasure,
            _ => point.MapPointType
        };
        var special = type is MapPointType.Ancient or MapPointType.Boss;
        if (ImageHelper.GetRoomIconPath(type, room.RoomType, special ? room.ModelId : null) is not { } path) return null;
        var title = type == MapPointType.Ancient && room.ModelId != null
            ? SaveUtil.EventOrDeprecated(room.ModelId).Title.GetFormattedText() : RoomTypeLabel(room.RoomType.ToString());
        return new(path, title);
    }

    private static string RoomTypeLabel(string type) =>
        ComparisonLabel(type, type == nameof(RoomType.RestSite) ? "Rest Site" : type);

    internal static string VisitName(MapPointHistoryEntry point) =>
        point.Rooms.FirstOrDefault() is { } room ? RoomName(room) : RoomTypeLabel(point.MapPointType.ToString());

    internal static string RoomName(MapPointRoomHistoryEntry room) => room.RoomType switch
    {
        RoomType.Event when room.ModelId != null => SaveUtil.EventOrDeprecated(room.ModelId).Title.GetFormattedText(),
        _ when room.RoomType.IsCombatRoom() && room.ModelId != null => SaveUtil.EncounterOrDeprecated(room.ModelId).Title.GetFormattedText(),
        _ => RoomTypeLabel(room.RoomType.ToString())
    };
}
