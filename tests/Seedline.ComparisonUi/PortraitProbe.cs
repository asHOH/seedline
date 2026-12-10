using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using Seedline;

public static partial class Probe
{
    private static SubViewport? failedCapture;

    private static void FailFirstSkinSetup(NCreatureVisuals __instance)
    {
        if (failedCapture != null || __instance.GetParent() is not SubViewport view) return;
        failedCapture = view;
        throw new InvalidOperationException("Injected monster skin failure");
    }

    private static async Task CheckPortraitRetry(RunComparisonScreen.SavedRun run)
    {
        var patch = new Harmony("Seedline.Checks.PortraitRetry");
        var skin = AccessTools.Method(typeof(NCreatureVisuals), nameof(NCreatureVisuals.SetUpSkin));
        patch.Patch(skin, prefix: new HarmonyMethod(typeof(Probe), nameof(FailFirstSkinSetup)));
        try
        {
            var first = RunComparisonScreen.RoomPanel(run, 0, 0, 1, 600);
            Tree.Root.AddChild(first);
            await Delay(.5);
            Check(failedCapture is not null && !GodotObject.IsInstanceValid(failedCapture),
                "a skin setup failure frees the attached portrait viewport");
            first.QueueFree();
            var retry = RunComparisonScreen.RoomPanel(run, 0, 0, 1, 600);
            Tree.Root.AddChild(retry);
            await Delay(.6);
            Check(Descendants(retry).OfType<TextureRect>().First(c => c.Name == "MonsterPortrait").Texture is ImageTexture,
                "opening the same room retries the failed portrait");
            retry.QueueFree();
        }
        finally { patch.Unpatch(skin, HarmonyPatchType.Prefix, patch.Id); }
    }
}
