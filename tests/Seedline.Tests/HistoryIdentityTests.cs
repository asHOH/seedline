using System.Text.Json;
using Xunit;

namespace Seedline.Tests;

public sealed class HistoryIdentityTests
{
    [Fact]
    public void SwitchingProfilesKeepsTheOwnerOfEachHistorySource()
    {
        var personal = HistoryFile.Personal("same.run");
        var imported = new HistoryFile(HistorySource.Imported, personal.Name);
        var pinned = personal.Rebase(1, 2);

        Assert.Equal(personal with { Profile = 1 }, pinned);
        Assert.Equal(pinned, pinned.Rebase(2, 3));
        Assert.Equal(personal, pinned.Rebase(2, 1));
        Assert.Equal(imported, imported.Rebase(1, 2));
    }

    [Fact]
    public void LegacyPreferencesKeepPersonalAliasesAndReplaySource()
    {
        const string legacy = """
            {"RunId":"00000000-0000-0000-0000-000000000001","ShowAhead":true,
             "Partner":{"StartTime":17,"Alias":"000-friend.run"},
             "ReplaySource":{"StartTime":18,"Alias":null}}
            """;
        var preference = JsonSerializer.Deserialize<LiveMapPreference>(legacy)!;
        Assert.True(preference.Enabled);
        Assert.Equal(HistoryFile.Personal("000-friend.run"), preference.Partner!.File);
        Assert.Equal(HistoryFile.Personal("18.run"), preference.ReplaySource!.File);
        Assert.Equal(HistoryId.From(18), HistoryId.From(18, HistoryFile.Personal("18.run")));
        Assert.DoesNotContain("\"Source\"", JsonSerializer.Serialize(preference));
        Assert.DoesNotContain("\"Profile\"", JsonSerializer.Serialize(preference));
    }

    [Theory]
    [InlineData("17.run")]
    [InlineData("renamed.run")]
    public void PartnerKeepsItsProfileWhenFileAndStartMatchTheReplaySource(string name)
    {
        var local = HistoryId.From(17, HistoryFile.Personal(name));
        var other = HistoryId.From(17, new HistoryFile(HistorySource.Personal, name, 2));
        var preference = new LiveMapPreference(Guid.NewGuid(), other, local, true);
        var restored = JsonSerializer.Deserialize<LiveMapPreference>(JsonSerializer.Serialize(preference))!;
        Assert.Equal(preference, restored);
        Assert.Equal(2, restored.Partner!.File.Profile);
        Assert.NotEqual(restored.ReplaySource!.File, restored.Partner.File);
    }

    [Theory]
    [InlineData("17.run")]
    [InlineData("renamed.run")]
    public void CollidingNamesRemainDistinctAcrossContinue(string name)
    {
        var local = HistoryId.From(17, HistoryFile.Personal(name));
        var imported = HistoryId.From(17, new HistoryFile(HistorySource.Imported, name));
        var preference = new LiveMapPreference(Guid.NewGuid(), imported, local, true, false);
        var restored = JsonSerializer.Deserialize<LiveMapPreference>(JsonSerializer.Serialize(preference))!;
        Assert.Equal(preference, restored);
        Assert.NotEqual(restored.Partner, restored.ReplaySource);
        var keys = new HashSet<HistoryFile> { restored.Partner!.File, restored.ReplaySource!.File };
        Assert.Equal(2, keys.Count);
        Assert.Equal(new HistoryFile(HistorySource.Imported, name), restored.Partner.File);
    }
}
