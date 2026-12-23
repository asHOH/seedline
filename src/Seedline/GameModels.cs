using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;

namespace Seedline;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class ModelPatchAttribute(string type, string method) : Attribute
{
    public string Type { get; } = type;
    public string Method { get; } = method;
    public bool Async { get; set; }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class OptionalPatchAttribute(string feature) : Attribute
{
    public string Feature { get; } = feature;
}

internal static class GameModels
{
    private const string Root = "MegaCrit.Sts2.Core.Models.";
    private static readonly Assembly game = typeof(AbstractModel).Assembly;
    private static readonly HashSet<string> warned = [];
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> properties = new();
    private static readonly ConcurrentDictionary<(Type, string), FieldInfo?> fields = new();

    internal static bool IsStrict => ModEntry.GameBuild == "" || ModEntry.GameBuild == GameCompatibility.ValidatedBuild;

    internal static Type? ResolveType(string name, bool strict, Action<string> warn)
    {
        var full = name.StartsWith("MegaCrit.", StringComparison.Ordinal) ? name : Root + name;
        return game.GetType(full) ?? Missing<Type>(full, strict, warn);
    }

    internal static MethodInfo? ResolveMethod(string typeName, string methodName, bool strict, Action<string> warn, bool async = false)
    {
        if (ResolveType(typeName, strict, warn) is not { } type)
            return null;
        var method = AccessTools.DeclaredMethod(type, methodName);
        if (method == null)
            return Missing<MethodInfo>($"{type.FullName}.{methodName}", strict, warn);
        if (!async)
            return method;
        if (method.GetCustomAttribute<AsyncStateMachineAttribute>() is not { } machine)
            return Missing<MethodInfo>($"{type.FullName}.{methodName} (async state machine)", strict, warn);
        return AccessTools.DeclaredMethod(machine.StateMachineType, "MoveNext")
            ?? Missing<MethodInfo>($"{machine.StateMachineType.FullName}.MoveNext", strict, warn);
    }

    internal static Type? Type(string name) => ResolveType(name, IsStrict, WarnOnce);

    internal static MethodInfo? Method(string typeName, string methodName, bool async = false) =>
        ResolveMethod(typeName, methodName, IsStrict, WarnOnce, async);

    internal static IEnumerable<MethodBase> Methods(params (string Type, string Method)[] specs) =>
        specs.Select(s => Method(s.Type, s.Method)).OfType<MethodBase>();

    internal static IEnumerable<MethodBase> AsyncMethods(params (string Type, string Method)[] specs) =>
        specs.Select(s => Method(s.Type, s.Method, async: true)).OfType<MethodBase>();

    internal static IEnumerable<MethodBase> DeclaredAsyncMethods(params string[] typeNames) =>
        DeclaredAsyncMethods(typeNames.Select(Type).OfType<Type>());

    internal static IEnumerable<MethodBase> DeclaredAsyncMethods(IEnumerable<Type> types) =>
        types.SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<AsyncStateMachineAttribute>() != null);

    private static PropertyInfo PropertyInfo(object instance, string name) =>
        properties.GetOrAdd((instance.GetType(), name), static k => AccessTools.Property(k.Item1, k.Item2))
        ?? throw new InvalidOperationException($"Missing property {instance.GetType().FullName}.{name}.");

    internal static T Property<T>(object instance, string name) => (T)PropertyInfo(instance, name).GetValue(instance)!;
    internal static void SetProperty(object instance, string name, object? value) => PropertyInfo(instance, name).SetValue(instance, value);

    internal static T? StaticProperty<T>(string typeName, string name)
    {
        if (Type(typeName) is not { } type)
            return default;
        var prop = properties.GetOrAdd((type, name), static k => AccessTools.Property(k.Item1, k.Item2));
        if (prop == null)
        {
            Missing<PropertyInfo>($"{type.FullName}.{name}", IsStrict, WarnOnce);
            return default;
        }
        return (T?)prop.GetValue(null);
    }

    internal static FieldInfo? FindField(Type type, string name) =>
        fields.GetOrAdd((type, name), static k => AccessTools.Field(k.Item1, k.Item2));

    internal static T Field<T>(object instance, string name) =>
        (T)(FindField(instance.GetType(), name)
            ?? throw new InvalidOperationException($"Missing field {instance.GetType().FullName}.{name}."))
            .GetValue(instance)!;

    internal static void Patch(Harmony harmony, Type patchType) =>
        Patch(harmony, patchType, IsStrict, WarnOnce);

    internal static void Patch(Harmony harmony, Type patchType, bool strict, Action<string> warn)
    {
        if (patchType.GetCustomAttribute<ModelPatchAttribute>(false) is { } attr)
        {
            if (ResolveMethod(attr.Type, attr.Method, strict, warn, attr.Async) is { } target)
                Apply(harmony, patchType, [target]);
            return;
        }
        if (!strict && AccessTools.DeclaredMethod(patchType, "TargetMethods") is { } list)
        {
            var targets = ((IEnumerable<MethodBase>)list.Invoke(null, null)!).ToArray();
            if (targets.Length > 0)
                Apply(harmony, patchType, targets);
            return;
        }
        harmony.CreateClassProcessor(patchType).Patch();
    }

    internal static Dictionary<string, Harmony> PatchOptional(string ownerPrefix, IEnumerable<Type> patchTypes, bool strict, Action<string> warn)
    {
        var installed = new Dictionary<string, Harmony>(StringComparer.Ordinal);
        try
        {
            foreach (var group in patchTypes.GroupBy(t => t.GetCustomAttribute<OptionalPatchAttribute>(false)!.Feature, StringComparer.Ordinal))
            {
                var featureHarmony = new Harmony($"{ownerPrefix}.{group.Key}");
                installed.Add(group.Key, featureHarmony);
                try
                {
                    foreach (var patchType in group)
                        Patch(featureHarmony, patchType, strict: true, warn);
                }
                catch (Exception error) when (!strict)
                {
                    featureHarmony.UnpatchAll(featureHarmony.Id);
                    installed.Remove(group.Key);
                    warn($"Seedline: skipping optional UI feature '{group.Key}' on unvalidated build: {error.GetBaseException().Message}");
                }
            }
            return installed;
        }
        catch
        {
            foreach (var featureHarmony in installed.Values)
                featureHarmony.UnpatchAll(featureHarmony.Id);
            throw;
        }
    }

    private static void Apply(Harmony harmony, Type patchType, MethodBase[] targets)
    {
        var typeAttributes = HarmonyMethodExtensions.GetMergedFromType(patchType);
        HarmonyMethod? Wrap(string name)
        {
            if (AccessTools.DeclaredMethod(patchType, name) is not { } method) return null;
            // Merge copies Harmony attributes, but excludes the patch method itself.
            var patch = HarmonyMethod.Merge([typeAttributes, HarmonyMethodExtensions.GetMergedFromMethod(method)]);
            patch.method = method;
            return patch;
        }
        var prefix = Wrap("Prefix");
        var postfix = Wrap("Postfix");
        var transpiler = Wrap("Transpiler");
        var finalizer = Wrap("Finalizer");
        if (prefix == null && postfix == null && transpiler == null && finalizer == null)
            throw new InvalidOperationException($"No patch methods found on {patchType.FullName}.");
        foreach (var target in targets)
        {
            var processor = harmony.CreateProcessor(target);
            if (prefix != null) processor.AddPrefix(prefix);
            if (postfix != null) processor.AddPostfix(postfix);
            if (transpiler != null) processor.AddTranspiler(transpiler);
            if (finalizer != null) processor.AddFinalizer(finalizer);
            processor.Patch();
        }
    }

    private static T? Missing<T>(string item, bool strict, Action<string> warn) where T : class
    {
        if (strict)
            throw new InvalidOperationException($"Missing expected game model target: {item}.");
        warn($"Seedline: skipping missing game model target on unvalidated build: {item}.");
        return null;
    }

    private static void WarnOnce(string message)
    {
        lock (warned)
            if (warned.Add(message))
                Log.Warn(message);
    }
}
