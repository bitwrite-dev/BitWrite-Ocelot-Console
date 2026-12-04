using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

internal sealed class TestPlugin : IConfigurationPlugin
{
    public TestPlugin()
    {
    }

    public TestPlugin(PluginManifest manifest)
    {
        Manifest = manifest;
    }

    public PluginManifest Manifest { get; set; } = TestPluginManifest.Create("plugin-default");

    public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
        Array.Empty<IConfigurationCapability>();
}

internal sealed class NoParameterlessCtorPlugin : IConfigurationPlugin
{
    public NoParameterlessCtorPlugin(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public PluginManifest Manifest { get; } = TestPluginManifest.Create("plugin-no-default-constructor");

    public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
        Array.Empty<IConfigurationCapability>();
}

internal sealed class ThrowingConstructorPlugin : IConfigurationPlugin
{
    public ThrowingConstructorPlugin()
    {
        throw new InvalidOperationException("Constructor failure.");
    }

    public PluginManifest Manifest { get; } = TestPluginManifest.Create("plugin-throwing-constructor");

    public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
        Array.Empty<IConfigurationCapability>();
}

internal static class TestPluginManifest
{
    public static PluginManifest Create(
        string pluginId,
        string? capabilityId = null,
        IReadOnlyList<PluginDependency>? dependencies = null) =>
        new()
        {
            ManifestVersion = "1.0",
            Id = pluginId,
            Name = pluginId,
            Version = "1.0.0",
            Publisher = "BitWrite",
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = new[] { "net10.0" },
                SupportedOcelotVersions = new[] { "18.0.0" }
            },
            Capabilities = new[]
            {
                new PluginCapabilityDescriptor
                {
                    Id = capabilityId ?? pluginId,
                    Name = pluginId,
                    Type = CapabilityType.ConfigurationContribution,
                    Host = PluginHost.ControlPlane,
                    ContractVersion = "1.0.0",
                    ConfigurationRequirement = ConfigurationRequirement.Optional,
                    SupportedConfigurationScopes = new[] { ConfigurationScope.Route },
                    ExecutionScope = ExecutionScope.Unspecified
                }
            },
            Dependencies = dependencies
        };
}
