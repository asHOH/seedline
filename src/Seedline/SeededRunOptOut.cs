using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

internal static class SeededRunOptOut
{
    internal const string SavedName = "seedline_inactive";
    // The choice follows this lobby's player and save snapshots, never the seed or profile.
    private static readonly ConditionalWeakTable<object, object> marked = new();
    internal static bool IsMarked(object instance) => marked.TryGetValue(instance, out _);
    internal static void Carry(object source, object destination)
    {
        if (IsMarked(source)) marked.GetOrCreateValue(destination);
    }

    private static bool CanOptOut(StartRunLobby lobby) => lobby.Seed != null && RunContent.Covers(lobby);

    [HarmonyPatch(typeof(NCustomRunScreen), nameof(NCustomRunScreen._Ready))]
    private static class StartButton
    {
        private static void Postfix(NCustomRunScreen __instance, NConfirmButton ____confirmButton)
        {
            var button = ____confirmButton;
            bool pressedOnStart = false;
            void RightClick(InputEvent input)
            {
                if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse) return;
                var inside = new Rect2(Vector2.Zero, button.Size).HasPoint(mouse.Position);
                var clicked = !mouse.Pressed && pressedOnStart && inside;
                pressedOnStart = mouse.Pressed && inside;
                if (clicked && __instance.Lobby is { } lobby && CanOptOut(lobby) && NModalContainer.Instance!.OpenModal == null)
                    Confirm(__instance, button, lobby);
            }
            button.MousePressed += RightClick;
            button.MouseReleased += RightClick;
        }
    }

    private static void Confirm(NCustomRunScreen setup, NConfirmButton button, StartRunLobby lobby)
    {
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        panel.SetText(NoticeText.Get("DiagnosticsModName"), NoticeText.Get("InactiveRun"));
        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        panel.InitYesButton(new LocString("main_menu_ui", "GENERIC_POPUP.confirm"), _ => Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(button) || !button.IsVisibleInTree() || !button.IsEnabled ||
                setup.Lobby != lobby || !CanOptOut(lobby)) return;
            marked.GetOrCreateValue(lobby);
            button.EmitSignal(NClickableControl.SignalName.Released, button);
        }).CallDeferred());
        panel.YesButton.FocusMode = panel.NoButton.FocusMode = Control.FocusModeEnum.All;
        panel.YesButton.GrabFocus();
    }

    [HarmonyPatch]
    private static class SaveMarker
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(JsonSerializationUtility.DefaultResolver.GetType(), "Create_SerializableRun");

        private static void Postfix(JsonTypeInfo<SerializableRun> __result)
        {
            var property = __result.CreateJsonPropertyInfo(typeof(bool), SavedName);
            property.Get = save => IsMarked(save);
            property.Set = (save, value) =>
            {
                if (value is true) marked.GetOrCreateValue(save);
                else marked.Remove(save);
            };
            property.ShouldSerialize = (_, value) => value is true;
            __result.Properties.Add(property);
        }
    }
}
