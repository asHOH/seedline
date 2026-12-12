using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Seedline.Tests;

public sealed class TooltipPolicyTests
{
    [Fact]
    public void SeedlineDoesNotSupplyGodotTooltips()
    {
        using var stream = File.OpenRead(typeof(ModEntry).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var violations = new List<string>();
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (!metadata.StringComparer.Equals(type.Namespace, "Godot")) continue;
            var name = metadata.GetString(member.Name);
            if (name is "set_TooltipText" or "SetTooltipText" or "SetItemTooltip" or "SetMenuTooltip" or
                "SetTabTooltip" or "SetButtonTooltipText" or "SetTooltipRequestFunc" or "set_Tooltip" or "SetTooltip")
                violations.Add($"{metadata.GetString(type.Name)}.{name}");
        }
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            var name = metadata.GetString(method.Name);
            if (name is "_GetTooltip" or "_MakeCustomTooltip")
                violations.Add($"{metadata.GetString(metadata.GetTypeDefinition(method.GetDeclaringType()).Name)}.{name}");
        }
        Assert.Empty(violations);
    }
}
