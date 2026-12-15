using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using Seedline;

public static partial class Probe
{
    private static string? comparisonZip;

    private static bool CaptureReportPath(string __0)
    {
        comparisonZip = __0;
        return false;
    }

    private static async Task CheckComparisonExport(Node screen, JsonObject[] pair)
    {
        var button = (Button)screen.FindChild("ExportComparison", true, false);
        var patch = new Harmony("Seedline.Checks.ComparisonReport");
        var reveal = AccessTools.Method(typeof(DiagnosticExport), "Reveal");
        patch.Patch(reveal, prefix: new HarmonyMethod(typeof(Probe), nameof(CaptureReportPath)));
        try
        {
            Click(button.GetGlobalRect().GetCenter());
            var timer = Stopwatch.StartNew();
            while (NModalContainer.Instance!.OpenModal == null && timer.Elapsed.TotalSeconds < 10) await Delay(.1);
            Check(comparisonZip != null && !button.Disabled, "comparison export completes and re-enables the button");
            var panel = ((Node)NModalContainer.Instance!.OpenModal!).GetNode<NVerticalPopup>("VerticalPopup");
            panel.YesButton.ForceClick();
            await Delay(.4);
            using var zip = ZipFile.OpenRead(comparisonZip!);
            JsonObject Read(string name)
            {
                using var stream = zip.GetEntry(name)!.Open();
                return JsonNode.Parse(stream)!.AsObject();
            }
            var manifest = Read("comparison.json");
            foreach (var (side, index, pinned) in new[] { ("left", 0, 19), ("right", 1, 23) })
            {
                var meta = manifest[side]!;
                var history = Read(side + ".run");
                Check((long)history["start_time"]! == (long)pair[index]["start_time"]! &&
                    (string?)meta["run_id"] == (string?)pair[index]["seedline_comparison"]!["run_id"] &&
                    (string?)history["seedline_comparison"]!["run_id"] == (string?)meta["run_id"] &&
                    (int)meta["selected_floor"]! == 8 && (int)meta["pinned_floor"]! == pinned,
                    $"export matches the {side} history, independent pin and selected inventory floor");
            }
            Check(zip.GetEntry("screenshot.png")!.Length > 10000 && zip.GetEntry("decisions.jsonl") != null &&
                zip.Entries.Count == 5, "comparison export includes the screenshot and only scoped files");
        }
        finally { patch.Unpatch(reveal, HarmonyPatchType.Prefix, patch.Id); }
    }
}
