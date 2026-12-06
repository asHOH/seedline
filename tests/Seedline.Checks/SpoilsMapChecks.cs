using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;

namespace Seedline.Checks;

public static partial class Checks
{
    private static readonly List<(string Edges, int Rests, int Unknowns, int Elites)> rawMapStarts = [];

    private static void CaptureMapStart(ActMap __instance, MapPointTypeCounts ____pointTypeCounts)
    {
        var edges = __instance.GetAllMapPoints().Append(__instance.StartingMapPoint).Where(p => p.coord.row < 5)
            .SelectMany(p => p.Children.Select(c => $"{p.coord}>{c.coord}")).Order(StringComparer.Ordinal);
        rawMapStarts.Add((string.Join(';', edges), ____pointTypeCounts.NumOfRests,
            ____pointTypeCounts.NumOfUnknowns, ____pointTypeCounts.NumOfElites));
    }

    private static async Task CheckSpoilsMap()
    {
        var run = StartGoldRun(seed: "HIVEPAIR1");
        var observer = new Harmony("Seedline.Checks.SpoilsMap");
        try
        {
            foreach (var type in new[] { typeof(StandardActMap), typeof(SpoilsActMap) })
                observer.Patch(AccessTools.Method(type, "AssignPointTypes"),
                    prefix: new HarmonyMethod(typeof(Checks), nameof(CaptureMapStart)));
            run.CurrentActIndex = 1;
            var manager = RunManager.Instance;
            await manager.GenerateMap();
            // Complete node types, coordinates and edges from unmodified v0.114.0, single-player A7.
            Assert(MapDigest(run.Map) == "302E7997D88D99DB513DADCBF921145B83C876DF67D0F963A4616C22DBB99169",
                "normal Act 2 map matches vanilla for the same seed");
            var player = run.Players[0];
            var card = run.CreateCard<SpoilsMap>(player);
            player.Deck.AddInternal(card);
            rawMapStarts.Clear();
            await manager.GenerateMap();
            var spoils = run.Map;
            Assert(spoils is SpoilsActMap && spoils.GetPointsInRow(8).Single() is { coord.col: 3, PointType: MapPointType.Treasure } chest
                && chest.Quests.Contains(card), "Spoils replaces the map and marks its hourglass chest");
            Assert(rawMapStarts.Count == 3 && rawMapStarts.Distinct().Count() == 1,
                "normal, reference and Spoils use identical initial targets and raw edges through row five");
            // Independently generated with the reference order, uniform interleaving and addressed cleanup.
            Assert(MapDigest(spoils) == "A76DB26D02C09FA7CD4BB16D476967F1F9F485B8AA17C5B434427266DC4236F6",
                "finished Spoils map matches the reference-order policy fixture");
            await manager.GenerateMap();
            Assert(MapDigest(run.Map) == MapDigest(spoils), "regenerating Spoils reproduces the complete map");

            rawMapStarts.Clear();
            var rebuilt = ModelDb.Modifier<BigGameHunter>().ModifyGeneratedMap(run, spoils, 1);
            var counts = new MapPointTypeCounts(spoils);
            Assert(rebuilt is SpoilsActMap && rawMapStarts.Count == 2 && rawMapStarts[0] == rawMapStarts[1] &&
                rawMapStarts[0].Rests == counts.NumOfRests && rawMapStarts[0].Unknowns == counts.NumOfUnknowns &&
                rawMapStarts[0].Elites == (int)Math.Round(spoils.GetAllMapPoints().Count(p => p.PointType == MapPointType.Elite) * 2.5f),
                "Big Game Hunter reference uses the actual Spoils rebuild targets and start graph");

            var candidates = Enumerable.Range(0, 6).Select(c => new MapPoint(c, 3)).ToList();
            MapCoord[] reference = [candidates[4].coord, new MapCoord(6, 3), candidates[0].coord, candidates[2].coord];
            var ordered = candidates.ToList();
            SpoilsMaps.OrderPass(ordered, reference, run.Rng.StringSeed, 0);
            Assert(ordered.Count == candidates.Count && ordered.ToHashSet().SetEquals(candidates) &&
                ordered.Where(p => reference.Contains(p.coord)).Select(p => p.coord.col).SequenceEqual([4, 0, 2]),
                "interleaving retains all nodes and matching reference order");
            var reversed = candidates.AsEnumerable().Reverse().ToList();
            SpoilsMaps.OrderPass(candidates, [], run.Rng.StringSeed, 1);
            SpoilsMaps.OrderPass(reversed, [], run.Rng.StringSeed, 1);
            Assert(candidates.SequenceEqual(reversed), "a pass absent from Normal shuffles all extras independently of input order");

            RunScope.Multiplayer(run);
            Assert(MapDigest(new SpoilsActMap(run)) == "CF2792531C8E1A2B63BB9DC7C3A864582294805E39865E294130A44586706291",
                "one-player multiplayer lobby retains vanilla Spoils generation");
        }
        finally
        {
            observer.UnpatchAll(observer.Id);
            rawMapStarts.Clear();
            RunManager.Instance.CleanUp();
        }
    }

    private static string MapDigest(ActMap map)
    {
        var nodes = map.GetAllMapPoints().Append(map.StartingMapPoint).Append(map.BossMapPoint)
            .OrderBy(p => p.coord.row).ThenBy(p => p.coord.col)
            .Select(p => $"{p.coord.row},{p.coord.col},{p.PointType}>{string.Join(',', p.Children.Select(c => c.coord.col).Order())}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';', nodes))));
    }
}
