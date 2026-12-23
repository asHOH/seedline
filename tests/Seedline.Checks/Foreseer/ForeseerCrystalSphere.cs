using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using RandomForeseer.Api;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerCrystalSphere()
    {
        const string clairvoyance = "CrystalSphereClairvoyanceEnabled";
        const string predictions = "SingleplayerPredictionEnabled";
        static object Binding(string name) => AccessTools.Property(ForeseerType("Settings.SettingsUiBindings"), name).GetValue(null)!;
        static bool Read(string name)
        {
            var binding = Binding(name);
            return (bool)AccessTools.Method(binding.GetType(), "Read").Invoke(binding, null)!;
        }

        static void Write(string name, bool enabled)
        {
            // Exercise RF's settings notification, not just the backing property.
            var binding = Binding(name);
            AccessTools.Method(binding.GetType(), "Write").Invoke(binding, [enabled]);
        }

        static string Board(CrystalSphereMinigame game) =>
            string.Join("|", game.Items.Select(i => $"{i.Position}/{i.ToSerializable().cardRarity}"));

        var originalClairvoyance = Read(clairvoyance);
        var originalPredictions = Read(predictions);
        var probe = new Harmony("Seedline.Checks.ForeseerSphere");
        probe.Patch(AccessTools.Method(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.PlayMinigame)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(CapturePaymentBoard)));
        var manager = RunManager.Instance;
        var saves = SaveManager.Instance;
        CrystalSphereObservations Saved() => RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere;
        var testMode = TestMode.IsOn;
        NCrystalSphereScreen? screen = null;
        try
        {
            foreach (var activate in new[] { "opening", predictions, clairvoyance })
            {
                Write(predictions, activate != predictions);
                Write(clairvoyance, activate != clairvoyance);
                var run = StartGoldRun(seed: "SPHERE44");
                run.CurrentActIndex = 1;
                run.Players[0].Gold = 200;
                run.AddVisitedMapCoord(new(3, 1));
                await saves.SaveRun(null, saveProgress: false);
                var game = await PayForSphere(run, 0);
                var displayed = Board(game);
                TestMode.IsOn = false;
                screen = OpenSphere(game);
                game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                if (activate != "opening")
                {
                    Assert(!PredictionApi.WasCrystalSphereClairvoyanceEnabled(game) && Saved() == CrystalSphereObservations.Empty,
                        $"{activate} off leaves this board free to change");
                    if (activate == clairvoyance)
                    {
                        await game.CellClicked(game.cells[9, 6]);
                        Assert(Saved() == new CrystalSphereObservations(8, 0) && displayed != Board(game),
                            "before exposure the first click reflects the board and assigns a banner");
                        displayed = Board(game);
                    }
                    Write(activate, true);
                }
                var frozen = Saved();
                Assert(PredictionApi.WasCrystalSphereClairvoyanceEnabled(game) && Board(game) == displayed &&
                    frozen.Orientations == (activate == clairvoyance ? 8 : 1) && frozen.SecondBanner != null,
                    $"{activate} immediately saves the exposed board without a further click");
                Write(clairvoyance, false);
                if (activate != "opening")
                {
                    var cell = activate == predictions ? game.cells[9, 6] : game.cells[6, 9];
                    await game.CellClicked(cell);
                    Assert(!cell.IsHidden && Board(game) == displayed && Saved() == frozen,
                        "turning clairvoyance off cannot change an exposed board");
                }
                screen.Free();
                screen = null;

                var save = saves.LoadRunSave().SaveData!;
                manager.CleanUp();
                run = RunState.FromSerializable(save);
                await manager.SetUpSavedSingleplayer(run, save);
                LocalContext.NetId = manager.NetService.NetId;
                TestMode.IsOn = true;
                var retry = await PayForSphere(run, 1);
                TestMode.IsOn = false;
                screen = OpenSphere(retry);
                Assert(!PredictionApi.WasCrystalSphereClairvoyanceEnabled(retry) && Board(retry) == displayed &&
                    retry.DivinationCount == 6, $"{activate} survives reload with different payment and RF clairvoyance off");
                retry.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                await retry.CellClicked(retry.cells[9, 6]);
                Assert(Board(retry) == displayed && Saved() == frozen && !retry.cells[9, 6].IsHidden,
                    "retry reveals cells without moving items or reassigning rarities");
                screen.Free();
                screen = null;
                TestMode.IsOn = testMode;
                manager.CleanUp();
            }
        }
        finally
        {
            screen?.Free();
            TestMode.IsOn = testMode;
            Write(clairvoyance, originalClairvoyance);
            Write(predictions, originalPredictions);
            paymentBoard = null;
            probe.UnpatchAll(probe.Id);
        }
    }
}
