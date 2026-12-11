using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HarmonyLib;

namespace Seedline.Checks;

public static partial class Checks
{
    [ModelPatch("Powers.RemovedBetaPower", "AfterCardPlayed")]
    private static class MissingModelPatchProbe
    {
        private static void Prefix() { }
    }

    [HarmonyPatch]
    private static class EmptyTargetMethodsProbe
    {
        private static IEnumerable<MethodBase> TargetMethods() => [];
        private static void Prefix() { }
    }

    [ModelPatch("Relics.WingCharm", "TryModifyCardRewardOptionsLate")]
    private static class PresentModelPatchProbe
    {
        private static void Prefix() { }
    }

    private static class OptionalPatchTarget
    {
        public static int A() => 1;
        public static int B() => 2;
    }

    [OptionalPatch("Good")]
    [HarmonyPatch(typeof(OptionalPatchTarget), nameof(OptionalPatchTarget.A))]
    private static class GoodOptionalProbe
    {
        private static void Prefix() { }
    }

    [OptionalPatch("Broken")]
    [HarmonyPatch(typeof(OptionalPatchTarget), nameof(OptionalPatchTarget.B))]
    private static class BrokenOptionalFirstProbe
    {
        private static void Prefix() { }
    }

    [OptionalPatch("Broken")]
    [HarmonyPatch(typeof(OptionalPatchTarget), "MissingMethod")]
    private static class BrokenOptionalSecondProbe
    {
        private static void Prefix() { }
    }

    private static void CheckGameCompatibility()
    {
        var warnings = new List<string>();
        Assert(GameCompatibility.Check("v0.115.0", "5b7e59a8", warnings.Add) == GameCompatibility.ValidatedBuild &&
            warnings.Count == 0, "validated game build starts without a compatibility warning");
        Assert(GameCompatibility.Check("0.115.0", "5b7e59a8", warnings.Add) == GameCompatibility.ValidatedBuild &&
            warnings.Count == 0, "optional version prefix preserves checkpoint build identity");
        foreach (var (version, commit) in new[]
        {
            ("v0.115.0", "another-commit"), ("v0.115.1", "patch"),
            ("v0.116.0", "next"), ("v0.116.0-beta.1", "preview"), ("v1.0.0", "release")
        })
        {
            warnings.Clear();
            var build = GameCompatibility.Check(version, commit, warnings.Add);
            Assert(build == $"{version}/{commit}" && warnings.Count == 1 && warnings[0].Contains(build),
                $"unvalidated game build {build} is allowed with a warning and its own checkpoint identity");
        }
        foreach (var (version, commit) in new (string?, string?)[]
        {
            ("v0.114.0", "a7b9a9c0"), ("v0.115.0-beta.1", "preview"),
            (null, "commit"), ("invalid", "commit"), ("v0.115.0", null), ("v0.115.0", " ")
        })
        {
            warnings.Clear();
            var rejected = false;
            try { GameCompatibility.Check(version, commit, warnings.Add); }
            catch (InvalidOperationException) { rejected = true; }
            Assert(rejected && warnings.Count == 0,
                $"older or unidentified game build {version}/{commit} is rejected");
        }

        CheckConcreteModelDecoupling();
        CheckOptionalPatchIsolation();
    }

    private static void CheckConcreteModelDecoupling()
    {
        using var stream = File.OpenRead(typeof(ModEntry).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var concreteRefs = new List<string>();
        foreach (var handle in metadata.TypeReferences)
        {
            var typeRef = metadata.GetTypeReference(handle);
            var ns = metadata.GetString(typeRef.Namespace);
            if (ns.StartsWith("MegaCrit.Sts2.Core.Models.", StringComparison.Ordinal) ||
                ns.StartsWith("MegaCrit.Sts2.Core.Timeline.Epochs", StringComparison.Ordinal))
                concreteRefs.Add($"{ns}.{metadata.GetString(typeRef.Name)}");
        }
        Assert(concreteRefs.Count == 0,
            $"Seedline.dll has no compile-time concrete model references (found: {string.Join(", ", concreteRefs)})");

        Assert(GameModels.IsStrict, "validated game build keeps strict model resolution enabled");
        var warnings = new List<string>();
        foreach (var (label, resolve) in new (string, Func<bool, Action<string>, object?>)[]
        {
            ("missing model type", (strict, warn) => GameModels.ResolveType("Powers.RemovedBetaPower", strict, warn)),
            ("missing model method", (strict, warn) => GameModels.ResolveMethod("Relics.WingCharm", "RemovedMethod", strict, warn)),
            ("inherited non-overridden model method", (strict, warn) => GameModels.ResolveMethod("Relics.WingCharm", "AfterObtained", strict, warn)),
            ("non-async model method with async=true", (strict, warn) => GameModels.ResolveMethod("Relics.WingCharm", "TryModifyCardRewardOptionsLate", strict, warn, async: true))
        })
        {
            warnings.Clear();
            Assert(resolve(false, warnings.Add) == null && warnings.Count == 1,
                $"unvalidated builds skip {label} with a warning");
            var threw = false;
            try { resolve(true, _ => { }); }
            catch (InvalidOperationException) { threw = true; }
            Assert(threw, $"strict model resolution fails fast on {label}");
        }

        var probeId = "Seedline.ModelPatchProbe." + Guid.NewGuid().ToString("N");
        var harmony = new Harmony(probeId);
        try
        {
            warnings.Clear();
            GameModels.Patch(harmony, typeof(MissingModelPatchProbe), strict: false, warnings.Add);
            Assert(warnings.Count == 1, "unvalidated builds skip missing ModelPatch targets with a warning");

            var strictFailed = false;
            try { GameModels.Patch(harmony, typeof(MissingModelPatchProbe), strict: true, _ => { }); }
            catch (InvalidOperationException) { strictFailed = true; }
            Assert(strictFailed, "strict patching fails fast on missing ModelPatch targets");

            GameModels.Patch(harmony, typeof(EmptyTargetMethodsProbe), strict: false, _ => { });
            Assert(!harmony.GetPatchedMethods().Any(), "unvalidated builds skip empty TargetMethods without patching or throwing");

            GameModels.Patch(harmony, typeof(PresentModelPatchProbe), strict: true, _ => { });
            var target = GameModels.Method("Relics.WingCharm", "TryModifyCardRewardOptionsLate")!;
            Assert(Harmony.GetPatchInfo(target)?.Owners.Contains(probeId) == true,
                "ModelPatch installs patches on resolved model methods");
        }
        finally
        {
            harmony.UnpatchAll(probeId);
        }
    }

    private static void CheckOptionalPatchIsolation()
    {
        var probePrefix = "Seedline.OptionalPatchProbe." + Guid.NewGuid().ToString("N");
        Type[] probes = [typeof(GoodOptionalProbe), typeof(BrokenOptionalFirstProbe), typeof(BrokenOptionalSecondProbe)];
        var targetA = AccessTools.Method(typeof(OptionalPatchTarget), nameof(OptionalPatchTarget.A));
        var targetB = AccessTools.Method(typeof(OptionalPatchTarget), nameof(OptionalPatchTarget.B));
        var warnings = new List<string>();
        var installed = GameModels.PatchOptional(probePrefix, probes, strict: false, warnings.Add);
        try
        {
            Assert(installed.Count == 1 && installed.ContainsKey("Good") && warnings.Count == 1 && warnings[0].Contains("Broken"),
                "unvalidated builds warn and isolate a failing optional UI feature");
            Assert(Harmony.GetPatchInfo(targetA)?.Owners.Contains($"{probePrefix}.Good") == true,
                "unaffected optional UI features remain installed");
            Assert(Harmony.GetPatchInfo(targetB)?.Owners.Contains($"{probePrefix}.Broken") != true,
                "a failing optional UI feature rolls back its earlier patches");
        }
        finally
        {
            foreach (var h in installed.Values)
                h.UnpatchAll(h.Id);
        }

        warnings.Clear();
        var strictFailed = false;
        try { GameModels.PatchOptional(probePrefix, probes, strict: true, warnings.Add); }
        catch (Exception) { strictFailed = true; }
        Assert(strictFailed && warnings.Count == 0 &&
            Harmony.GetPatchInfo(targetA)?.Owners.Contains($"{probePrefix}.Good") != true &&
            Harmony.GetPatchInfo(targetB)?.Owners.Contains($"{probePrefix}.Broken") != true,
            "strict optional UI patching fails fast and rolls back all optional groups");
    }
}
