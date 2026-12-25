using System.Text.Json;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Seedline;

internal sealed class ReplayProfiles
{
    internal sealed record Slot(int Number, string? Id, long Playtime, bool Busy, bool Unavailable = false)
    {
        internal bool CanStart => !Busy && !Unavailable;
        internal bool SameProfile(Slot other) => Number == other.Number && Id == other.Id;
    }

    // A slot can be deleted and reused. A preference belongs to the two profiles, not just their numbers.
    internal sealed record Preference(string OriginId, int Destination, string DestinationId)
    {
        internal Slot? Resolve(Slot origin, IEnumerable<Slot> slots) =>
            OriginId == origin.Id && !string.IsNullOrEmpty(DestinationId)
                ? slots.FirstOrDefault(s => s.Number == Destination && s.Id == DestinationId) : null;
    }

    internal Slot[] Slots { get; }
    internal Slot Origin { get; }
    internal Slot? Default { get; }
    internal bool DefaultAwaitsRestart { get; }

    internal ReplayProfiles()
    {
        var saves = SaveManager.Instance;
        var store = ProfileReadStore.For(saves);
        var profiles = ProfileSlots.ForReplay(store);
        Origin = new(profiles.Active, saves.Progress.UniqueId, saves.Progress.TotalPlaytime, saves.HasRunSave);
        // The active slot can be outside the range downloaded at startup. Saves still write to the cloud.
        if (profiles.Active > profiles.Count && !Origin.Busy)
        {
            try
            {
                var path = RunSaveManager.GetRunSavePath(profiles.Active, RunSaveManager.runSaveFileName);
                Origin = Origin with { Busy = store?.CloudFileExists(path) == true, Unavailable = store == null };
            }
            catch (Exception error)
            {
                Log.Warn($"Seedline: could not check cloud run for profile {profiles.Active}: {error.Message}");
                Origin = Origin with { Unavailable = true };
            }
        }
        Slots = profiles.Numbers
            .Select(n => n == Origin.Number ? Origin : Inspect(store, n)).ToArray();
        try
        {
            var storage = ModStorage.For(ModEntry.Id);
            var name = new PromptPreferences(Origin.Number).ReplayProfile;
            if (storage.Exists(name) && storage.ReadText(name) is { } json &&
                JsonSerializer.Deserialize<Preference>(json) is { } preference)
            {
                Default = preference.Resolve(Origin, Slots);
                DefaultAwaitsRestart = preference.OriginId == Origin.Id && profiles.AwaitsRestart(preference.Destination);
            }
        }
        catch (Exception error) { Log.Warn($"Seedline: could not read replay profile: {error.Message}"); }
    }

    private static Slot Inspect(ProfileReadStore? store, int number)
    {
        var unavailable = new Slot(number, null, 0, false, Unavailable: true);
        if (store == null) return unavailable;
        try
        {
            bool Exists(string path) => store.FileExists(path) || store.FileExists(path + ".backup");
            var busy = Exists(RunSaveManager.GetRunSavePath(number, RunSaveManager.runSaveFileName));
            // Native initialization replaces unreadable progress or prefs with defaults. Don't offer
            // that as an empty slot, or invoke initialization while the player is still deciding.
            var prefs = PrefsSaveManager.GetPrefsPath(number);
            if (Exists(prefs) && !Usable(store.Migrations.LoadSave<PrefsSave>(prefs).Status)) return unavailable;
            var path = ProgressSaveManager.GetProgressPathForProfile(number);
            if (!Exists(path)) return new(number, null, 0, busy);
            var result = store.Migrations.LoadSave<SerializableProgress>(path);
            if (!Usable(result.Status) || result.SaveData is not { } progress || string.IsNullOrEmpty(progress.UniqueId))
                return unavailable;
            // Deserializing the save schema is only half of native loading. Reject profiles that
            // cannot be converted to playable progress before changing the active profile.
            var state = ProgressState.FromSerializable(progress, new());
            return new(number, state.UniqueId, state.TotalPlaytime, busy);
        }
        catch (Exception error)
        {
            Log.Warn($"Seedline: could not inspect profile {number}: {error.Message}");
            return unavailable;
        }
    }

    private static bool Usable(ReadSaveStatus status) =>
        status is ReadSaveStatus.Success or ReadSaveStatus.MigrationRequired or ReadSaveStatus.JsonRepaired;

    internal enum PreferenceChange { Keep, Remember, Forget }

    internal sealed record Choice(Slot Origin, Slot Destination, PreferenceChange Change = PreferenceChange.Keep)
    {
        internal bool Matches(ReplayProfiles latest) => Origin.SameProfile(latest.Origin) &&
            latest.Slots.Any(s => s.CanStart && s.SameProfile(Destination));

        internal RunComparisonScreen.SavedRun Activate(RunComparisonScreen.SavedRun source)
        {
            if (Destination.Number == Origin.Number) return source;
            // Personal history names are relative to the active profile. Pin the original before switching.
            var file = source.HistoryId.File;
            var owner = file.Profile == 0 ? Origin.Number : file.Profile;
            var original = new RunComparisonScreen.SavedRun(source.History, file with { Profile = owner == Destination.Number ? 0 : owner });
            Activate();
            return original;
        }

        internal void Activate()
        {
            var saves = SaveManager.Instance;
            saves.SwitchProfileId(Destination.Number);
            if (saves.CurrentProfileId != Destination.Number)
                throw new InvalidOperationException("The selected replay profile could not be activated.");
            // Both initializers can write defaults. Reject a newly occupied slot before either runs.
            if (saves.HasRunSave) throw new InvalidOperationException("The selected replay profile has an unfinished run.");
            var prefs = saves.InitPrefsData();
            var progress = saves.InitProgressData();
            if ((!Usable(prefs.Status) && prefs.Status != ReadSaveStatus.FileNotFound) ||
                (!Usable(progress.Status) && progress.Status != ReadSaveStatus.FileNotFound) ||
                (Destination.Id != null && saves.Progress.UniqueId != Destination.Id) || saves.HasRunSave)
                throw new InvalidOperationException("The selected replay profile could not be loaded.");
        }

        internal void ApplyPreferenceAfterStart()
        {
            if (Change == PreferenceChange.Keep) return;
            try
            {
                var storage = ModStorage.For(ModEntry.Id);
                var name = new PromptPreferences(Origin.Number).ReplayProfile;
                if (Change == PreferenceChange.Forget)
                {
                    storage.Delete(name);
                    return;
                }
                var value = new Preference(Origin.Id!, Destination.Number, SaveManager.Instance.Progress.UniqueId);
                storage.WriteText(name, JsonSerializer.Serialize(value));
            }
            catch (Exception error) { Log.Warn($"Seedline: could not update replay profile: {error.Message}"); }
        }
    }
}
