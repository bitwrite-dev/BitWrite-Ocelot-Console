using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

namespace BitWrite.OcelotConsole.Plugin.RateLimiting;

/// <summary>
/// Test-only contribution fixture. The production RateLimiting Plugin project
/// was retired; these tests retain coverage of generic Ocelot rate-limit
/// contribution mapping without depending on that deleted implementation.
/// </summary>
public sealed class RateLimitingPlugin : IConfigurationPlugin
{
    public const string PluginId = "plugin-rate-limiting";
    public const string ContributionKey = "bitwrite.rate-limiting";

    public PluginManifest Manifest { get; } = TestPluginManifest.Create(PluginId);

    public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
        scope == ConfigurationScope.Route
            ? new ConfigurationSchema
            {
                Scope = scope,
                SchemaVersion = "1.0",
                JsonSchema = """{"type":"object"}""",
                ConfigurationRequirement = ConfigurationRequirement.Optional
            }
            : null;

    public ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken)
    {
        if (context.Configuration.IsEmpty)
            return ValueTask.FromResult(ConfigurationContributionResult.Success(Array.Empty<ConfigurationContribution>()));

        using var document = JsonDocument.Parse(context.Configuration.Json!);
        var contribution = new ConfigurationContribution(
            ConfigurationContributionKey.Create(ContributionKey),
            document.RootElement.Clone(),
            ConfigurationMergeBehavior.Replace);

        return ValueTask.FromResult(ConfigurationContributionResult.Success(new[] { contribution }));
    }
}
