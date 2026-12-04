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

    private static readonly HashSet<string> SupportedPeriods = new(StringComparer.Ordinal)
    {
        "Second",
        "Minute",
        "Hour",
        "Day"
    };

    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = PluginId,
        Name = "Rate Limiting",
        Version = "1.0.0",
        Description = "Contributes Ocelot 18 rate limiting options for a route.",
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
                Description = "Configuration-only capability that contributes Ocelot RateLimitOptions. It does not run in the gateway or provide Consumer-aware partitioning.",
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
                return ValueTask.FromResult(Failure(
                    context,
                    "Rate Limiting configuration must be valid JSON.",
                    "configuration"));
            }

            if (settings is null)
            {
                return ValueTask.FromResult(Failure(
                    context,
                    "Rate Limiting configuration must be a JSON object.",
                    "configuration"));
            }

            if (settings.Limit is not > 0)
            {
                return ValueTask.FromResult(Failure(
                    context,
                    "Rate Limiting configuration requires a positive integer 'limit'.",
                    "configuration/limit"));
            }

            var period = settings.Period;
            if (string.IsNullOrWhiteSpace(period) || !SupportedPeriods.Contains(period))
            {
                return ValueTask.FromResult(Failure(
                    context,
                    "Rate Limiting configuration requires 'period' to be one of: Second, Minute, Hour, Day.",
                    "configuration/period"));
            }

            var payload = JsonSerializer.SerializeToElement(new
            {
                limit = settings.Limit,
                period
            });

            return ValueTask.FromResult(ConfigurationContributionResult.Success(
                new ConfigurationContribution(
                    ConfigurationContributionKey.Create(ContributionKey),
                    payload)));
        }

        private static ConfigurationContributionResult Failure(
            ConfigurationContributionContext context,
            string message,
            string path) =>
            ConfigurationContributionResult.Failure(
                new PluginDiagnostic(
                    PluginDiagnosticCodes.InvalidConfigurationContributionValue,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.ConfigurationValidation,
                    message,
                    context.PluginId,
                    context.CapabilityId,
                    path));
    }

    private sealed record RateLimitSettings(int? Limit, string? Period);

    private const string DefaultConfigurationJson = """{"limit":100,"period":"Minute"}""";

    private const string ConfigurationSchemaJson = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "properties": {
            "limit": { "type": "integer", "minimum": 1 },
            "period": { "type": "string", "enum": ["Second", "Minute", "Hour", "Day"] }
          },
          "required": ["limit", "period"],
          "additionalProperties": false
        }
        """;
}
