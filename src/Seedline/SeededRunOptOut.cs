using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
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

    // A second Start or a direct right-click supersedes any unfinished history lookup.
    private static int request;

    internal static bool CheckHistory(NCustomRunScreen setup, StartRunLobby lobby, string seed, Action proceed)
    {
        var storage = ModStorage.For(ModEntry.Id);
        var preference = $"{UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId)}/hide-vanilla-seed-notice.json";
        if (storage.ReadText(preference) == "true") return false;
        var current = ++request;
        var button = setup.GetNode<NConfirmButton>("ConfirmButton");
        // The lobby remains editable during the lookup. Start only the setup the player chose.
        var selection = (lobby.LocalPlayer.character, lobby.GameMode, lobby.Ascension);
        var modifiers = lobby.Modifiers.ToArray();
        TaskHelper.RunSafely(Check());
        return true;

        bool CanProceed() => current == request && CanStart(setup, button, lobby, seed) &&
            selection == (lobby.LocalPlayer.character, lobby.GameMode, lobby.Ascension) && modifiers.SequenceEqual(lobby.Modifiers);
        void Remember(bool hide)
        {
            if (hide) storage.WriteText(preference, "true");
        }

        async Task Check()
        {
            var match = await VanillaSeedHistory.Matches(seed);
            if (!CanProceed()) return;
            if (!match)
            {
                proceed();
                return;
            }

            var play = NoticeText.Get("PlayWithSeedline");
            var notice = new RunNotice(NoticeText.Get("VanillaSeedTitle"), NoticeText.Get("VanillaSeedBody", play),
                hide => Callable.From(() =>
                {
                    if (!CanProceed()) return;
                    Remember(hide);
                    proceed();
                }).CallDeferred());
            notice.Panel.YesButton.SetText(play);
            notice.Panel.NoButton.SetText(NoticeText.Get("Cancel"));
            BindRightClick(notice.Panel.YesButton, () =>
            {
                var hide = notice.HideNotice.IsTicked;
                NModalContainer.Instance!.ClearIfOpen(notice.Panel);
                if (CanProceed()) Confirm(setup, button, lobby, seed, () => Remember(hide));
            });
        }
    }

    private static bool CanStart(NCustomRunScreen setup, NConfirmButton button, StartRunLobby lobby, string seed) =>
        GodotObject.IsInstanceValid(button) && button.IsVisibleInTree() && button.IsEnabled &&
        setup.Lobby == lobby && lobby.Seed == seed && RunContent.Covers(lobby) && NModalContainer.Instance!.OpenModal == null;

    [HarmonyPatch(typeof(NCustomRunScreen), nameof(NCustomRunScreen._Ready))]
    private static class StartButton
    {
        private static void Postfix(NCustomRunScreen __instance, NConfirmButton ____confirmButton)
        {
            BindRightClick(____confirmButton, () =>
            {
                if (__instance.Lobby is { Seed: { } seed } lobby && CanStart(__instance, ____confirmButton, lobby, seed))
                    Confirm(__instance, ____confirmButton, lobby, seed);
            });
        }
    }

    private static void BindRightClick(NClickableControl button, Action click)
    {
        bool pressedInside = false;
        void RightClick(InputEvent input)
        {
            if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse) return;
            var inside = new Rect2(Vector2.Zero, button.Size).HasPoint(mouse.Position);
            var clicked = !mouse.Pressed && pressedInside && inside;
            pressedInside = mouse.Pressed && inside;
            if (clicked) click();
        }
        button.MousePressed += RightClick;
        button.MouseReleased += RightClick;
    }

    private static void Confirm(NCustomRunScreen setup, NConfirmButton button, StartRunLobby lobby, string seed, Action? confirmed = null)
    {
        request++;
        var popup = NGenericPopup.Create()!;
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        panel.SetText(NoticeText.Get("DiagnosticsModName"), NoticeText.Get("InactiveRun"));
        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        panel.InitYesButton(new LocString("main_menu_ui", "GENERIC_POPUP.confirm"), _ => Callable.From(() =>
        {
            if (!CanStart(setup, button, lobby, seed)) return;
            confirmed?.Invoke();
            marked.GetOrCreateValue(lobby);
            button.EmitSignal(NClickableControl.SignalName.Released, button);
        }).CallDeferred());
        panel.YesButton.FocusMode = panel.NoButton.FocusMode = Control.FocusModeEnum.All;
        panel.YesButton.GrabFocus();
    }

    internal static void SetMarker(object save, bool value)
    {
        if (value) marked.GetOrCreateValue(save);
        else marked.Remove(save);
    }
}
