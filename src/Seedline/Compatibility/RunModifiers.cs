using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Seedline;

// A bridge can admit a particular live instance without changing which saves require a checkpoint.
// History needs the starting settings, never a previous run's mutable state.
internal static class RunModifiers
{
    private static readonly ConditionalWeakTable<ModifierModel, object> admitted = new();
    private sealed record Rule(Func<SerializableModifier, SerializableModifier?> Project, Func<bool>? CanReplay);
    private static readonly Dictionary<ModelId, Rule> settings = [];

    internal static void Admit(ModifierModel modifier) => admitted.GetOrCreateValue(modifier);
    internal static bool SupportsLive(ModifierModel modifier) =>
        RunScope.Supports(modifier.Id) || admitted.TryGetValue(modifier, out _);

    internal static void Register(ModelId id, Func<SerializableModifier, SerializableModifier?> project, Func<bool>? canReplay = null) =>
        settings.Add(id, new(project, canReplay));

    internal static bool SupportsHistory(SerializableModifier modifier) =>
        RunScope.Supports(modifier.Id) || modifier.Id != null && settings.ContainsKey(modifier.Id);

    internal static bool CanReplay(SerializableModifier modifier) =>
        RunScope.Supports(modifier.Id) || modifier.Id != null && settings.TryGetValue(modifier.Id, out var rule) &&
        rule.CanReplay?.Invoke() != false;

    // FromSerializable accepts a missing CharacterCards target and defers its lookup until a reward or shop.
    internal static ModifierModel Restore(SerializableModifier modifier)
    {
        try
        {
            var model = ModifierModel.FromSerializable(modifier);
            if (model.Id != modifier.Id || model is CharacterCards cards &&
                ModelDb.GetByIdOrNull<CharacterModel>(cards.CharacterModel) == null)
                throw new InvalidDataException($"Missing model for replay modifier {modifier.Id}.");
            return model;
        }
        catch (Exception error) when (error is not InvalidDataException)
        {
            throw new InvalidDataException($"Invalid settings for replay modifier {modifier.Id}.", error);
        }
    }

    internal static List<SerializableModifier> Settings(List<SerializableModifier> source)
    {
        if (settings.Count == 0) return source;
        var result = new List<SerializableModifier>();
        foreach (var modifier in source)
        {
            if (modifier.Id == null || !settings.TryGetValue(modifier.Id, out var rule))
                result.Add(modifier);
            else if (rule.Project(modifier) is { } setting)
                result.Add(setting);
        }
        return result;
    }
}
