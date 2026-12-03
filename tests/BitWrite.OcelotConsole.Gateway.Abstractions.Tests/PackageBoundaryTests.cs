namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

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
        "BitWrite.OcelotConsole.Plugin.Configuration",
        "Ocelot",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions",
        "StackExchange.Redis",
    ];

    [Fact]
    public void Package_HasStableAssemblyIdentity()
    {
        var assemblyName = typeof(IRuntimePlugin).Assembly.GetName();

        assemblyName.Name.Should().Be("BitWrite.OcelotConsole.Gateway.Abstractions");
    }

    [Fact]
    public void PublicTypes_UseStableNamespace()
    {
        typeof(IRuntimePlugin).Namespace.Should().Be("BitWrite.OcelotConsole.Gateway.Abstractions");
        typeof(IRuntimeCapability).Namespace.Should().Be("BitWrite.OcelotConsole.Gateway.Abstractions");
        typeof(GatewayIdentity).Namespace.Should().Be("BitWrite.OcelotConsole.Gateway.Abstractions");
        typeof(RuntimeConfiguration).Namespace.Should().Be("BitWrite.OcelotConsole.Gateway.Abstractions");
        typeof(RuntimeValidationResult).Namespace.Should().Be("BitWrite.OcelotConsole.Gateway.Abstractions");
    }

    [Fact]
    public void Package_DoesNotReferenceProductHostOrFrameworkAssemblies()
    {
        var references = typeof(IRuntimePlugin)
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
