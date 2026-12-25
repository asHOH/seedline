using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    // Use the end screen's button behavior without taking its default Continue shortcut.
    private sealed partial class CompareResultButton : NGameOverContinueButton
    {
        protected override string[] Hotkeys => [];
    }

    [OptionalPatch("RunEndComparison")]
    [HarmonyPatch(typeof(NGameOverScreen), nameof(NGameOverScreen._Ready))]
    private static class RunEndEntry
    {
        private static void Postfix(NGameOverScreen __instance, RunHistory ____history, NReturnToMainMenuButton ____mainMenuButton)
        {
            if (LiveMapComparison.ActivePartner is not { } partner || !SavedRun.CanInspect(____history)) return;
            var back = ____mainMenuButton;
            var button = new CompareResultButton
            {
                Name = "CompareSeedlineRuns",
                AccessibilityName = NoticeText.Comparison("Compare"),
                AnchorLeft = back.AnchorLeft,
                AnchorRight = back.AnchorRight,
                AnchorTop = back.AnchorTop,
                AnchorBottom = back.AnchorBottom,
                OffsetLeft = back.OffsetRight + 16,
                OffsetRight = back.OffsetRight + 16 + back.Size.X,
                OffsetTop = back.OffsetTop,
                OffsetBottom = back.OffsetBottom,
                PivotOffset = back.PivotOffset,
                FocusMode = Control.FocusModeEnum.All
            };
            var image = (TextureRect)back.GetNode<TextureRect>("Image").Duplicate();
            // Feedback and Modding use this green hue and outline on the same button art.
            // The game-over button animates saturation and brightness from 1 on hover.
            var material = (ShaderMaterial)image.Material.Duplicate();
            material.SetShaderParameter("h", .82f);
            material.SetShaderParameter("s", 1f);
            material.SetShaderParameter("v", 1f);
            image.Material = material;
            button.AddChild(image);
            var label = (MegaLabel)back.GetNode<MegaLabel>("Label").Duplicate();
            label.AddThemeColorOverride("font_outline_color", new Color(.1274f, .26f, .14066f));
            button.AddChild(label);
            back.AddSibling(button);
            label.SetTextAutoSize(button.AccessibilityName);
            button.SetEnabled(back.Visible);
            back.VisibilityChanged += () => button.SetEnabled(back.IsVisibleInTree());
            back.FocusNeighborRight = button.GetPath();
            button.FocusNeighborLeft = back.GetPath();

            var catalog = new Catalog();
            var finished = catalog.Remember(new SavedRun(____history));
            var compared = catalog.Remember(partner);
            button.Released += _ =>
            {
                if (__instance.HasNode("SeedlineComparison")) return;
                var comparison = new RunComparisonScreen(__instance, button, catalog);
                comparison.Build(finished, compared);
                var hud = NRun.Instance!.GlobalUi;
                foreach (var control in new Control[] { hud.TopBar, hud.RelicInventory, hud.DebugInfo })
                {
                    if (!control.Visible) continue;
                    control.Hide();
                    comparison.root.TreeExiting += () =>
                    {
                        if (GodotObject.IsInstanceValid(control)) control.Show();
                    };
                }
            };
        }
    }
}
