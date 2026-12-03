using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace ThirdParty.ConfigurationPlugin;

public sealed class SampleConfigurationPlugin : IConfigurationPlugin
{
    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = "com.example.configuration-plugin",
        Name = "Example Configuration Plugin",
        Version = "1.0.0",
        Publisher = "Example",
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["18.0.0"],
        },
        Capabilities =
        [
            new PluginCapabilityDescriptor
            {
                Id = "com.example.configuration-plugin.rate-limiting",
                Name = "Route rate limiting",
                Type = CapabilityType.ConfigurationContribution,
                Host = PluginHost.ControlPlane,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.Required,
                SupportedConfigurationScopes = [ConfigurationScope.Route],
                ExecutionScope = ExecutionScope.Unspecified,
            },
        ],
    };

    public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
        [new RateLimitingConfigurationCapability()];
}

internal sealed class RateLimitingConfigurationCapability : IConfigurationCapability
{
    public CapabilityId Id { get; } = CapabilityId.Create("com.example.configuration-plugin.rate-limiting");

    public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
        scope == ConfigurationScope.Route
            ? new ConfigurationSchema
            {
                Scope = ConfigurationScope.Route,
                SchemaVersion = "1.0.0",
                JsonSchema = """
                    {
                      "type": "object",
                      "properties": {
                        "limit": { "type": "integer", "minimum": 1 },
                        "period": { "type": "string" }
                      },
                      "required": ["limit", "period"],
                      "additionalProperties": false
                    }
                    """,
                DefaultConfiguration = """{"limit":100,"period":"1m"}""",
            }
            : null;

    public ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken)
    {
        if (context.Scope != ConfigurationScope.Route)
        {
            return ValueTask.FromResult(ConfigurationContributionResult.Failure(
                new PluginDiagnostic(
                    "com.example.configuration-plugin.route.required",
                    DiagnosticSeverity.Error,
                    DiagnosticStage.ConfigurationValidation,
                    "This Capability contributes only Route configuration.",
                    context.PluginId,
                    context.CapabilityId)));
        }

        using var payload = JsonDocument.Parse("""{"limit":100,"period":"1m"}""");
        var contribution = new ConfigurationContribution(
            ConfigurationContributionKey.Create("rate-limiting"),
            payload.RootElement.Clone(),
            ConfigurationMergeBehavior.Replace);

        return ValueTask.FromResult(ConfigurationContributionResult.Success(contribution));
    }
}
