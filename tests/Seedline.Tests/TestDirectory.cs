using Xunit;

namespace Seedline.Tests;

internal sealed class TestDirectory : IDisposable
{
    public string FullName { get; }

    public TestDirectory()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Join(root.FullName, "Seedline.slnx")))
            root = root.Parent;
        var parent = root == null ? AppContext.BaseDirectory : Path.Join(root.FullName, ".cache");
        FullName = Directory.CreateDirectory(Path.Join(parent, "test-temp", Guid.NewGuid().ToString("N"))).FullName;
    }

    public void Dispose() => Directory.Delete(FullName, recursive: true);
}

public sealed class TestDirectoryTests
{
    [Fact]
    public void CleanupLeavesConcurrentTestsAlone()
    {
        using var other = new TestDirectory();
        Assert.Equal("test-temp", Directory.GetParent(other.FullName)!.Name);
        var marker = Path.Join(other.FullName, "decisions.jsonl");
        File.WriteAllText(marker, "keep");
        string owned;
        using (var current = new TestDirectory())
        {
            owned = current.FullName;
            File.WriteAllText(Path.Join(owned, "decisions.jsonl"), "remove");
        }
        Assert.False(Directory.Exists(owned));
        Assert.Equal("keep", File.ReadAllText(marker));
    }
}
