using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Seedline.Tests;

public sealed class ConcreteModelDecouplingTests
{
    [Fact]
    public void SeedlineAssemblyHasNoCompileTimeConcreteModelReferences()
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
        Assert.Empty(concreteRefs);
    }
}
