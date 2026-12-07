using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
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

    internal static bool HasSeed(StartRunLobby lobby) => lobby.Seed != null || NGame.Instance?.DebugSeedOverride != null;

    [HarmonyPatch]
    private static class StartButton
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            new[] { typeof(NCharacterSelectScreen), typeof(NDreadScreen), typeof(NCustomRunScreen) }
                .Select(type => AccessTools.Method(type, "_Ready"));

        private static void Postfix(Control __instance)
        {
            var setup = (ICharacterSelectButtonDelegate)__instance;
            var button = __instance.GetNode<NConfirmButton>(__instance is NDreadScreen ? "%ConfirmButton" : "ConfirmButton");
            Connect(button, () => setup.Lobby);
        }
    }

    private static void Connect(NConfirmButton button, Func<StartRunLobby?> currentLobby)
    {
        button.MouseReleased += input =>
        {
            if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse ||
                !button.IsEnabled || !button.IsVisibleInTree() || !new Rect2(Vector2.Zero, button.Size).HasPoint(mouse.Position) ||
                currentLobby() is not { } lobby || !HasSeed(lobby) || !RunContent.Covers(lobby) ||
                NModalContainer.Instance!.OpenModal != null) return;

            var popup = NGenericPopup.Create()!;
            NModalContainer.Instance.Add(popup);
            var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
            panel.SetText(NoticeText.Get("DiagnosticsModName"), NoticeText.Get("InactiveRun"));
            panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
            panel.InitYesButton(new LocString("main_menu_ui", "GENERIC_POPUP.confirm"), _ => Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(button) || !button.IsVisibleInTree() || !button.IsEnabled ||
                    currentLobby() != lobby) return;
                marked.GetOrCreateValue(lobby);
                button.EmitSignal(NClickableControl.SignalName.Released, button);
            }).CallDeferred());
            panel.YesButton.GrabFocus();
        };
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
