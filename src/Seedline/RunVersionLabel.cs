using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace Seedline;

[OptionalPatch("VersionLabel")]
[HarmonyPatch(typeof(NDebugInfoLabelManager), nameof(NDebugInfoLabelManager._Ready))]
internal static class RunVersionLabel
{
    private static void Postfix(NDebugInfoLabelManager __instance)
    {
        if (__instance.isMainMenu || RunScope.IsBypassed) return;
        var warning = __instance.GetNode<MegaLabel>("%ModdedWarning");
        var version = (MegaLabel)warning.Duplicate((int)Node.DuplicateFlags.Scripts);
        version.Name = "SeedlineVersion";
        version.UniqueNameInOwner = false;
        version.MouseFilter = Control.MouseFilterEnum.Ignore;
        warning.AddSibling(version);
        if (warning.GetParent() is not Container)
        {
            version.OffsetTop += warning.Size.Y;
            version.OffsetBottom += warning.Size.Y;
        }
        version.Text = $"Seedline v{ModEntry.Version}";
        warning.VisibilityChanged += () => version.Visible = warning.Visible;
    }
}
