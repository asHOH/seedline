using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using static Seedline.NoticeText;

namespace Seedline;

internal static class DisposableReplayUi
{
    [HarmonyPatch(typeof(NTopBar), nameof(NTopBar._Ready))]
    private static class Badge
    {
        private static void Postfix(NTopBar __instance)
        {
            if (!DisposableReplay.Active) return;
            var badge = RunComparisonScreen.Text(Comparison("Disposable"), 21, RunComparisonScreen.Gold);
            badge.Name = "DisposableReplay";
            badge.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            __instance.RightContainer.AddChild(badge);
            __instance.RightContainer.MoveChild(badge, 0);
        }
    }

    [HarmonyPatch(typeof(NPauseMenu), nameof(NPauseMenu.Initialize))]
    private static class Pause
    {
        private static void Postfix(NPauseMenuButton ____giveUpButton, NPauseMenuButton ____saveAndQuitButton,
            NPauseMenuButton ____settingsButton, NPauseMenuButton ____compendiumButton)
        {
            if (!DisposableReplay.Active) return;
            ____giveUpButton.Hide();
            var above = ____compendiumButton.Visible ? ____compendiumButton : ____settingsButton;
            above.FocusNeighborBottom = ____saveAndQuitButton.GetPath();
            ____saveAndQuitButton.FocusNeighborTop = above.GetPath();
            ____saveAndQuitButton.GetNode<MegaLabel>("Label").SetTextAutoSize(Comparison("Exit replay"));
        }
    }
}
