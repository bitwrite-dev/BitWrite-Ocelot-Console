namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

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
        var assemblyName = typeof(IConfigurationPlugin).Assembly.GetName();

        assemblyName.Name.Should().Be("BitWrite.OcelotConsole.Plugin.Configuration");
    }

    [Fact]
    public void PublicTypes_UseStableNamespace()
    {
        typeof(IConfigurationPlugin).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Configuration");
        typeof(IConfigurationCapability).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Configuration");
        typeof(ConfigurationTarget).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Configuration");
        typeof(ConfigurationDocument).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Configuration");
        typeof(ConfigurationValidationResult).Namespace.Should().Be("BitWrite.OcelotConsole.Plugin.Configuration");
    }

    [Fact]
    public void Package_DoesNotReferenceProductOrHostAssemblies()
    {
        var references = typeof(IConfigurationPlugin)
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
