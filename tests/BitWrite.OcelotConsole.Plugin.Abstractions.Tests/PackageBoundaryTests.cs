using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class PackageBoundaryTests
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "BitWrite.OcelotConsole.Domain",
        "BitWrite.OcelotConsole.Application",
        "BitWrite.OcelotConsole.Infrastructure",
        "BitWrite.OcelotConsole.Api",
        "BitWrite.OcelotConsole.Runtime",
        "BitWrite.OcelotConsole.SDK",
        "Ocelot",
        "Microsoft.AspNetCore",
        "StackExchange.Redis",
    ];

    [Fact]
    public void Package_HasStableAssemblyIdentity()
    {
        var assemblyName = typeof(PluginId).Assembly.GetName();

        assemblyName.Name.Should().Be("BitWrite.OcelotConsole.Plugin.Abstractions");
    }

    [Fact]
    public void PublicTypes_UseStableNamespaces()
    {
        typeof(PluginId).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Abstractions");
        typeof(PluginDiagnostic).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics");
    }

    [Fact]
    public void Package_DoesNotReferenceProductOrHostAssemblies()
    {
        var references = typeof(PluginId)
            .Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null)
            .ToArray();

        foreach (var prefix in ForbiddenAssemblyPrefixes)
        {
            Assert.DoesNotContain(
                references,
                reference => reference!.StartsWith(prefix, StringComparison.Ordinal));
        }
    }
}
