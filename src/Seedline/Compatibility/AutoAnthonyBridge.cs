using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline.Compatibility;

[ModInitializer(nameof(Initialize))]
internal static class AutoAnthonyBridge
{
    private const string Id = "AutoAnthony";
    private const string Supported = "0.3.190";
    private static Type balance = null!;
    private static Func<bool> effectsEnabled = null!;

    public static void Initialize()
    {
        if (ModManager.Mods.Any(m => m.manifest?.id == Id && m.state is ModLoadState.None or ModLoadState.Loaded))
            ModManager.OnModDetected += OnLoaded;
    }

    private static void OnLoaded(Mod mod)
    {
        if (mod.manifest?.id is not (ModEntry.Id or Id) ||
            !ModManager.GetLoadedMods().Any(m => m.manifest?.id == ModEntry.Id) ||
            ModManager.GetLoadedMods().FirstOrDefault(m => m.manifest?.id == Id) is not { } anthony) return;

        ModManager.OnModDetected -= OnLoaded;
        if (ModEntry.GameBuild == "") return;
        if (anthony.manifest!.version != Supported)
        {
            Log.Warn($"Seedline: unsupported AutoAnthony {anthony.manifest.version}. Balance adjustments remain unsupported.");
            return;
        }

        var harmony = new Harmony(ModEntry.Id + "." + Id);
        try
        {
            var assembly = anthony.assemblies.Single(a => a.GetName().Name == Id);
            balance = assembly.GetType("AutoAnthony.BalanceAdjustmentModifier", true)!;
            effectsEnabled = AccessTools.PropertyGetter(assembly.GetType("AutoAnthony.ChaosModSettings", true)!, "Enabled")
                .CreateDelegate<Func<bool>>();
            var snapshot = assembly.GetType("AutoAnthony.ChaosPoolSnapshotModifier", true)!;
            var pandora = assembly.GetType("AutoAnthony.Patches.PandorasBoxChaosPatch", true)!;
            HarmonyMethod Method(string name) => new(typeof(AutoAnthonyBridge), name);
            harmony.Patch(AccessTools.Method(balance, "TryReplaceRewardCard"),
                prefix: Method(nameof(Remember)), postfix: Method(nameof(Transfer)));
            harmony.Patch(RewardPatches.AsyncMethod(pandora, "TransformAll"), transpiler: Method(nameof(Pandora)));
            harmony.Patch(AccessTools.Method(balance, "Configure"), prefix: Method(nameof(ReplaySetting)));
            HarmonyMethod BeforeSeedline(string name) => new(typeof(AutoAnthonyBridge), name) { before = [ModEntry.Id] };
            harmony.Patch(AccessTools.Method(typeof(RunManager), nameof(RunManager.SetUpNewSingleplayer)),
                prefix: BeforeSeedline(nameof(Admit)));
            harmony.Patch(AccessTools.Method(typeof(RunManager), nameof(RunManager.SetUpSavedSingleplayer)),
                prefix: BeforeSeedline(nameof(Restore)));

            RegisterHistory(assembly);
            RunModifiers.Register(ModelDb.GetId(snapshot), _ => null);
            RunModifiers.Register(ModelDb.GetId(balance), m => new() { Id = m.Id }, effectsEnabled);
            Log.Info($"Seedline: enabled AutoAnthony {Supported} bridge.");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Warn($"Seedline: AutoAnthony bridge unavailable. {error}");
        }
    }

    private static void RegisterHistory(Assembly assembly)
    {
        var cards = assembly.GetType("AutoAnthony.ChaosCardModel", true)!;
        var history = assembly.GetType("AutoAnthony.Patches.RunHistoryCards", true)!;
        var readPage = AccessTools.Method(history, "ReadPage").CreateDelegate<Func<RunHistory, object>>();
        var currentPage = AccessTools.Field(history, "CurrentPage");
        var pools = assembly.GetType("AutoAnthony.ChaosPoolSnapshot", true)!;
        var write = AccessTools.Method(pools, "ToHistorySerializableModifier");
        var read = AccessTools.Method(pools, "TryRestoreForHistory");
        var character = AccessTools.Property(cards, "Character");
        var definition = AccessTools.Property(cards, "Definition");
        var single = AccessTools.Method(typeof(AutoAnthonyBridge), nameof(SingleCard))
            .MakeGenericMethod(character.PropertyType, definition.PropertyType).CreateDelegate<Func<object, object, object>>();
        var empty = Array.CreateInstance(character.PropertyType, 0);
        var page = currentPage.FieldType.GetConstructors().Single();

        // The native history only keeps final deck slots. Freeze a one-card page for each distinct
        // definition in offers and checkpoints, including skipped cards and pre-adjustment values.
        // These pages have no run identity and never install or generate a gameplay pool.
        var definitions = new ConditionalWeakTable<object, string>();
        string? Capture(CardModel card)
        {
            var key = definition.GetValue(card)!;
            if (definitions.TryGetValue(key, out var cached)) return cached;
            var pool = single(character.GetValue(card)!, key);
            var marker = (SerializableModifier?)write.Invoke(null, [empty, "", pool, new[] { card.Id }, null]);
            var payload = marker?.Props?.strings?.Single().value;
            if (payload != null) definitions.AddOrUpdate(key, payload);
            return payload;
        }

        IDisposable? Enter(RunHistory? run, string? payload)
        {
            if (payload != null)
            {
                object?[] args = [payload, empty, "", null, null];
                if ((bool)read.Invoke(null, args)!) return new PageScope(currentPage, page.Invoke([args[3]]));
            }
            return run == null ? null : new PageScope(currentPage, pages.GetValue(run, h => readPage(h)));
        }
        HistoryCards.Register(cards, Capture, Enter);
    }

    // Reuse the mod's native deck-history binding, including its fallback for missing definitions.
    // Keep both sides of a comparison independent, even while another run's pool is active.
    private static readonly ConditionalWeakTable<RunHistory, object> pages = new();

    private static object SingleCard<TCharacter, TDefinition>(object character, object definition) where TCharacter : notnull =>
        new Dictionary<TCharacter, IReadOnlyList<TDefinition>> { [(TCharacter)character] = [(TDefinition)definition] };

    private sealed class PageScope : IDisposable
    {
        private readonly FieldInfo current;
        private readonly object? previous;

        internal PageScope(FieldInfo current, object page)
        {
            this.current = current;
            previous = current.GetValue(null);
            current.SetValue(null, page);
        }

        public void Dispose() => current.SetValue(null, previous);
    }

    private static void Admit(RunState state)
    {
        foreach (var modifier in state.Modifiers)
            if (modifier.GetType() == balance) RunModifiers.Admit(modifier);
    }

    private static void Restore(RunState state, SerializableRun save)
    {
        // Older balance runs never started Seedline. Continue those runs without adopting them.
        if (RunCheckpoints.Find(save) != null) Admit(state);
    }

    private static void ReplaySetting(IReadOnlyList<ModifierModel> modifiers, ref bool enabled)
    {
        // Configure creates a fresh modifier. Restore the recorded switch without changing the profile.
        if (HistoryReplay.Launching) enabled = effectsEnabled() && modifiers.Any(m => m.GetType() == balance);
    }

    private static IEnumerable<CodeInstruction> Pandora(IEnumerable<CodeInstruction> instructions) =>
        RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Enumerable) && m.Name == nameof(Enumerable.Select),
            AccessTools.Method(typeof(AutoAnthonyBridge), nameof(Defer)));

    private static IEnumerable<CardTransformation> Defer(IEnumerable<CardModel> cards, Func<CardModel, CardTransformation> transform)
    {
        if (RunScope.IsBypassed || CharacterCompatibility.IsModdedRun) return cards.Select(transform);
        // A removal leaves a temporary status whose only pool member is itself. It has no legal transform.
        // Keep all other AutoAnthony targets and let CardCmd.Transform resolve them as one permanent batch.
        return cards.Where(c => c.Id.Entry != "DEPRECATED_CARD").Select(c => new CardTransformation(c));
    }

    private static void Remember(CardCreationResult result, out CardModel __state) => __state = result.Card;

    private static void Transfer(CardCreationResult result, CardModel __state, bool __result)
    {
        if (__result) CardOccurrences.Recreate(__state, result.Card);
    }
}
