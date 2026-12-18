using System.Text.Json;
using Xunit;
using static Seedline.ReplayProfiles;

namespace Seedline.Tests;

public sealed class ReplayProfileTests
{
    private static readonly Slot Source = new(1, "source", 300, true);
    private static readonly Slot Target = new(2, "destination", 600, false);
    private static readonly Preference Saved = new("source", 2, "destination");

    [Fact]
    public void PreferenceIsBoundToBothProfileIdentities()
    {
        var saved = JsonSerializer.Deserialize<Preference>(JsonSerializer.Serialize(Saved))!;
        Assert.Null(saved.Resolve(Source with { Id = "other" }, [Source, Target]));
        Assert.Null(saved.Resolve(Source, [Source, Target with { Id = null }]));
        Assert.Null(saved.Resolve(Source, [Source, Target with { Id = "new" }]));
        Assert.Null(saved.Resolve(Source, [Source, Target with { Number = 3 }]));
        Assert.Null((saved with { DestinationId = "" }).Resolve(Source, [Source, Target with { Id = "" }]));
    }

    [Fact]
    public void BusyProfileRemainsTheDefaultUntilItsRunEnds()
    {
        var occupied = Target with { Busy = true, Playtime = 900 };
        Assert.Same(occupied, Saved.Resolve(Source, [Source, occupied]));
        Assert.False(occupied.CanStart);
        Assert.Same(Target, Saved.Resolve(Source, [Source, Target]));
        Assert.True(Target.CanStart);
    }
}
