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

    public ConfigurationSchema? GetSchema(ConfigurationScope scope) => null;

    public ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(ConfigurationContributionResult.NoOp);
}

internal sealed class NoParameterlessCtorPlugin : IConfigurationPlugin
{
    public NoParameterlessCtorPlugin(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public PluginManifest Manifest { get; } = TestPluginManifest.Create("plugin-no-default-constructor");

    public ConfigurationSchema? GetSchema(ConfigurationScope scope) => null;

    public ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(ConfigurationContributionResult.NoOp);
}

internal sealed class ThrowingConstructorPlugin : IConfigurationPlugin
{
    public ThrowingConstructorPlugin()
    {
        throw new InvalidOperationException("Constructor failure.");
    }

    public PluginManifest Manifest { get; } = TestPluginManifest.Create("plugin-throwing-constructor");

    public ConfigurationSchema? GetSchema(ConfigurationScope scope) => null;

    public ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(ConfigurationContributionResult.NoOp);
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
            Group = PluginGroup.ServiceRoute,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = new[] { "net10.0" },
                SupportedOcelotVersions = new[] { "20.0.0" }
            },
            Dependencies = dependencies
        };
}
