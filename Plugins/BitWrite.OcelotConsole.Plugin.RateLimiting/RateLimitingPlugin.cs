using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Plugins;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Plugin.RateLimiting;

/// <summary>
/// Enforces a per-route request rate limit.
/// </summary>
/// <remarks>
/// When bound to a route, the plugin's configuration (or the route's per-route
/// override) becomes the source of truth for that route's rate limit, replacing
/// the route's own settings.
/// </remarks>
public sealed class RateLimitingPlugin : IOcelotPlugin
{
    public const string PluginId = "plugin-rate-limiting";
    public const string CapabilityKey = "plugin-rate-limiting";

    public PluginManifest Manifest { get; } = new(
        Id: PluginId,
        Name: "Rate Limiting",
        Version: "1.0.0",
        Description: "Enforces a per-route request rate limit.",
        Scope: PluginScope.Global,
        Capabilities: new[] { CapabilityKey },
        ConfigurationSchemaJson: ConfigurationSchema,
        DefaultConfiguration: DefaultConfigurationJson);

    public void ConfigureRoute(PluginRouteContext context)
    {
        var settings = RateLimitSettings.Parse(context.Configuration);

        // Without a usable limit and period the plugin contributes nothing, so
        // the route's own rate-limit settings stay in effect.
        if (settings is not { Limit: > 0 } || string.IsNullOrWhiteSpace(settings.Period))
            return;

        context.Contributions.RateLimitOptions = new OcelotRateLimitOptions
        {
            EnableRateLimiting = true,
            Period = settings.Period,
            Limit = settings.Limit.Value
        };
    }

    private sealed record RateLimitSettings(int? Limit, string? Period)
    {
        public static RateLimitSettings? Parse(string? configuration)
        {
            if (string.IsNullOrWhiteSpace(configuration)) return null;

            try
            {
                return JsonSerializer.Deserialize<RateLimitSettings>(
                    configuration,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch
            {
                return null;
            }
        }
    }

    private const string DefaultConfigurationJson = """{"limit":100,"period":"Minute"}""";

    private const string ConfigurationSchema = """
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
