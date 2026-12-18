using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Runs;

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

    // Only the generation crosses threads. The lobby and loading label belong to the main thread.
    private static int request;
    private static Label? loading;

    internal static void CancelLookup()
    {
        Interlocked.Increment(ref request);
        ClearLoading();
    }

    private static void ClearLoading()
    {
        if (GodotObject.IsInstanceValid(loading)) loading!.QueueFree();
        loading = null;
    }

    // Editing and then restoring the same values must not revive an earlier Start.
    [HarmonyPatch]
    private static class SetupEdited
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(NCustomRunScreen), nameof(NCustomRunScreen.SeedChanged)),
            AccessTools.Method(typeof(NCustomRunScreen), nameof(NCustomRunScreen.PlayerChanged)),
            AccessTools.Method(typeof(NCustomRunScreen), nameof(NCustomRunScreen.GameModeChanged)),
            AccessTools.Method(typeof(NCustomRunScreen), nameof(NCustomRunScreen.AscensionChanged)),
            AccessTools.Method(typeof(NCustomRunScreen), nameof(NCustomRunScreen.ModifiersChanged))
        ];

        private static void Postfix() => CancelLookup();
    }

    private sealed class StartRequest(NCustomRunScreen setup, NConfirmButton button, StartRunLobby lobby, string seed)
    {
        private readonly int current = request;
        private readonly (CharacterModel, GameMode, int) selection = (lobby.LocalPlayer.character, lobby.GameMode, lobby.Ascension);
        private readonly ModifierModel[] modifiers = lobby.Modifiers.ToArray();

        internal bool Superseded() => current != Volatile.Read(ref request);

        internal bool CanProceed() => !Superseded() && CanStart(setup, button, lobby, seed) &&
            selection == (lobby.LocalPlayer.character, lobby.GameMode, lobby.Ascension) && modifiers.SequenceEqual(lobby.Modifiers);

        internal void ConfirmOptOut(Action? confirmed = null)
        {
            var popup = NGenericPopup.Create()!;
            NModalContainer.Instance!.Add(popup);
            var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
            panel.SetText(NoticeText.Get("DiagnosticsModName"), NoticeText.Get("InactiveRun"));
            panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
            panel.InitYesButton(new LocString("main_menu_ui", "GENERIC_POPUP.confirm"), _ => Callable.From(() =>
            {
                if (!CanProceed()) return;
                confirmed?.Invoke();
                marked.GetOrCreateValue(lobby);
                button.EmitSignal(NClickableControl.SignalName.Released, button);
            }).CallDeferred());
            PopupNavigation.Link(panel);
            PopupNavigation.Bind(popup, panel);
        }
    }

    internal static bool CheckHistory(NCustomRunScreen setup, StartRunLobby lobby, string seed, Action proceed)
    {
        var storage = ModStorage.For(ModEntry.Id);
        var preference = PromptPreferences.Current.VanillaSeed;
        if (storage.ReadText(preference) == "true") return false;
        var button = setup.GetNode<NConfirmButton>("ConfirmButton");
        var start = new StartRequest(setup, button, lobby, seed);
        TaskHelper.RunSafely(Check());
        return true;

        void Remember(bool hide)
        {
            if (hide) storage.WriteText(preference, "true");
        }

        async Task Check()
        {
            var lookup = VanillaSeedHistory.Matches(seed, start.Superseded);
            bool match;
            try
            {
                if (await Task.WhenAny(lookup, Task.Delay(300)) != lookup && start.CanProceed())
                {
                    var input = setup.GetNode<LineEdit>("%SeedInput");
                    loading = RunComparisonScreen.Text(new LocString("main_menu_ui", "LOADING_OVERLAY.label").GetFormattedText(), 22, Colors.White);
                    loading.Name = "SeedlineHistoryLookup";
                    setup.AddChild(loading);
                    loading.GlobalPosition = input.GlobalPosition + new Vector2(0, input.Size.Y + 6);
                }
                match = await lookup;
            }
            finally
            {
                if (!start.Superseded()) ClearLoading();
            }
            if (!start.CanProceed()) return;
            if (!match)
            {
                proceed();
                return;
            }

            var play = NoticeText.Get("PlayWithSeedline");
            var notice = new RunNotice(NoticeText.Get("VanillaSeedTitle"), NoticeText.Get("VanillaSeedBody", play),
                hide => Callable.From(() =>
                {
                    if (!start.CanProceed()) return;
                    Remember(hide);
                    proceed();
                }).CallDeferred());
            notice.Panel.YesButton.SetText(play);
            notice.Panel.NoButton.SetText(NoticeText.Get("Cancel"));
            BindRightClick(notice.Panel.YesButton, () =>
            {
                var hide = notice.HideNotice.IsTicked;
                NModalContainer.Instance!.ClearIfOpen(notice.Panel);
                if (start.CanProceed()) start.ConfirmOptOut(() => Remember(hide));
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
            __instance.SubmenuClosed += CancelLookup;
            BindRightClick(____confirmButton, () =>
            {
                if (__instance.Lobby is { Seed: { } seed } lobby && CanStart(__instance, ____confirmButton, lobby, seed))
                {
                    CancelLookup();
                    new StartRequest(__instance, ____confirmButton, lobby, seed).ConfirmOptOut();
                }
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

    internal static void SetMarker(object save, bool value)
    {
        if (value) marked.GetOrCreateValue(save);
        else marked.Remove(save);
    }
}
