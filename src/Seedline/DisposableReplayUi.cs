using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.sts2.Core.Nodes.TopBar;
using static Seedline.NoticeText;

namespace Seedline;

internal static class DisposableReplayUi
{
    [HarmonyPatch(typeof(NTopBar), nameof(NTopBar.Initialize))]
    private static class Badge
    {
        private static void Postfix(NTopBar __instance, MegaLabel ____ascensionLabel)
        {
            if (!DisposableReplay.Active) return;
            var badge = (MegaLabel)____ascensionLabel.Duplicate((int)Node.DuplicateFlags.Scripts);
            badge.Name = "DisposableReplay";
            badge.Visible = true;
            badge.MouseFilter = Control.MouseFilterEnum.Ignore;
            badge.AutoSizeEnabled = false;
            badge.Text = Comparison("Tmp");
            badge.AddThemeFontSizeOverride("font_size", 18);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            __instance.Portrait.AddChild(badge);
            badge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
            badge.Position = new(-9, __instance.Portrait.Size.Y - 20);
        }
    }

    [HarmonyPatch(typeof(NTopBarPortraitTip), nameof(NTopBarPortraitTip.Initialize))]
    private static class PortraitTip
    {
        private static void Postfix(IHoverTip ____hoverTip)
        {
            if (!DisposableReplay.Active || ____hoverTip is not HoverTip tip) return;
            // Keep the original boxed tip, including the game's title, mode and Ascension text.
            AccessTools.Property(typeof(HoverTip), nameof(HoverTip.Description)).SetValue(____hoverTip,
                Comparison("Temporary replay (not saved)") + "\n" + tip.Description);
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
