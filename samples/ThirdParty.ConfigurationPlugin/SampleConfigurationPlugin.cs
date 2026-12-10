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
        Group = PluginGroup.ServiceRoute,
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
    };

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
                ConfigurationRequirement = ConfigurationRequirement.Required,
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
                    "This Plugin contributes only Route configuration.",
                    context.PluginId)));
        }

        using var payload = JsonDocument.Parse("""{"limit":100,"period":"1m"}""");
        var contribution = new ConfigurationContribution(
            ConfigurationContributionKey.Create("rate-limiting"),
            payload.RootElement.Clone(),
            ConfigurationMergeBehavior.Replace);

        return ValueTask.FromResult(ConfigurationContributionResult.Success(contribution));
    }
}
