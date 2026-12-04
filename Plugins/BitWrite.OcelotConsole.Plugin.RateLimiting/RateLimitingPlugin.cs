using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Plugin.RateLimiting;

public sealed class RateLimitingPlugin : IConfigurationPlugin
{
    public const string PluginId = "plugin-rate-limiting";
    public const string CapabilityKey = "plugin-rate-limiting";
    public const string ContributionKey = "bitwrite.rate-limiting";

    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = PluginId,
        Name = "Rate Limiting",
        Version = "1.0.0",
        Description = "Enforces a per-route request rate limit.",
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
                Id = CapabilityKey,
                Name = "Rate Limiting",
                Description = "Contributes Ocelot rate limiting for a route.",
                Type = CapabilityType.ConfigurationContribution,
                Host = PluginHost.ControlPlane,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
                SupportedConfigurationScopes = new[] { ConfigurationScope.Route },
                ExecutionScope = ExecutionScope.Unspecified
            }
        }
    };

    public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
        new IConfigurationCapability[] { new RateLimitingCapability() };

    private sealed class RateLimitingCapability : IConfigurationCapability
    {
        public CapabilityId Id { get; } = CapabilityId.Create(CapabilityKey);

        public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
            scope == ConfigurationScope.Route
                ? new ConfigurationSchema
                {
                    Scope = ConfigurationScope.Route,
                    SchemaVersion = "1.0.0",
                    JsonSchema = ConfigurationSchemaJson,
                    DefaultConfiguration = DefaultConfigurationJson
                }
                : null;

        public ValueTask<ConfigurationContributionResult> ContributeAsync(
            ConfigurationContributionContext context,
            CancellationToken cancellationToken)
        {
            if (context.Configuration.IsEmpty)
            {
                return ValueTask.FromResult(ConfigurationContributionResult.NoOp);
            }

            RateLimitSettings? settings;
            try
            {
                settings = JsonSerializer.Deserialize<RateLimitSettings>(
                    context.Configuration.Json!,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException)
            {
                return ValueTask.FromResult(ConfigurationContributionResult.Failure(
                    new PluginDiagnostic(
                        PluginDiagnosticCodes.InvalidConfigurationContributionValue,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.ConfigurationValidation,
                        "Rate Limiting configuration must be valid JSON.",
                        context.PluginId,
                        context.CapabilityId,
                        "configuration")));
            }

            if (settings is not { Limit: > 0 } || string.IsNullOrWhiteSpace(settings.Period))
            {
                return ValueTask.FromResult(ConfigurationContributionResult.NoOp);
            }

            var payload = JsonSerializer.SerializeToElement(new
            {
                limit = settings.Limit,
                period = settings.Period
            });

            return ValueTask.FromResult(ConfigurationContributionResult.Success(
                new ConfigurationContribution(
                    ConfigurationContributionKey.Create(ContributionKey),
                    payload)));
        }
    }

    private sealed record RateLimitSettings(int? Limit, string? Period);

    private const string DefaultConfigurationJson = """{"limit":100,"period":"Minute"}""";

    private const string ConfigurationSchemaJson = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "properties": {
            "limit": { "type": "integer", "minimum": 1 },
            "period": { "type": "string", "enum": ["Second", "Minute", "Hour", "Day"] },
            "clientIdHeader": { "type": "string" },
            "whitelist": { "type": "array", "items": { "type": "string" } }
          },
          "required": ["limit", "period"],
          "additionalProperties": false
        }
        """;
}
