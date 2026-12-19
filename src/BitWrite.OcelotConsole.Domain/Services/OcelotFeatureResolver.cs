using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Domain.Services;

/// <summary>
/// Resolves Ocelot capabilities based on version (§57).
/// Determines which features are available for a given Ocelot version.
/// </summary>
public class OcelotFeatureResolver
{
    private readonly Dictionary<string, OcelotFeatureDefinition> _capabilities;

    public OcelotFeatureResolver()
    {
        _capabilities = InitializeCapabilities();
    }

    /// <summary>
    /// Checks if a capability is supported for the given Ocelot version.
    /// </summary>
    public bool IsFeatureSupported(string featureKey, OcelotVersion ocelotVersion)
    {
        if (!_capabilities.TryGetValue(featureKey, out var capability))
            return false;

        return ocelotVersion.IsAtLeast(capability.MinimumVersion);
    }

    /// <summary>
    /// Gets all supported capabilities for the given Ocelot version.
    /// </summary>
    public IReadOnlyList<OcelotFeatureKey> GetSupportedFeatures(OcelotVersion ocelotVersion)
    {
        return _capabilities
            .Where(c => ocelotVersion.IsAtLeast(c.Value.MinimumVersion))
            .Select(c => OcelotFeatureKey.From(c.Key))
            .ToList()
            .AsReadOnly();
    }

    /// <summary>
    /// Gets capability definition for a specific capability key.
    /// </summary>
    public OcelotFeatureDefinition? GetOcelotFeatureDefinition(string featureKey)
    {
        return _capabilities.TryGetValue(featureKey, out var capability) ? capability : null;
    }

    /// <summary>
    /// Resolves the Ocelot features supported for a given Ocelot version.
    /// </summary>
    public IReadOnlyList<OcelotFeatureKey> ResolveEffectiveFeatures(OcelotVersion ocelotVersion)
    {
        return GetSupportedFeatures(ocelotVersion);
    }

    private Dictionary<string, OcelotFeatureDefinition> InitializeCapabilities()
    {
        return new Dictionary<string, OcelotFeatureDefinition>
        {
            // Core capabilities (v18.0+)
            ["http"] = new OcelotFeatureDefinition("http", "HTTP Routes", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["https"] = new OcelotFeatureDefinition("https", "HTTPS Routes", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["authentication"] = new OcelotFeatureDefinition("authentication", "Authentication", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["authorization"] = new OcelotFeatureDefinition("authorization", "Authorization", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["rate-limiting"] = new OcelotFeatureDefinition("rate-limiting", "Rate Limiting", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["qos"] = new OcelotFeatureDefinition("qos", "Quality of Service", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["caching"] = new OcelotFeatureDefinition("caching", "Response Caching", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["load-balancing"] = new OcelotFeatureDefinition("load-balancing", "Load Balancing", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["header-transformation"] = new OcelotFeatureDefinition("header-transformation", "Header Transformation", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["claim-transformation"] = new OcelotFeatureDefinition("claim-transformation", "Claim Transformation", OcelotVersion.V20_0, OcelotFeatureScope.Route),
            ["query-string-transformation"] = new OcelotFeatureDefinition("query-string-transformation", "Query String Transformation", OcelotVersion.V20_0, OcelotFeatureScope.Route),

            // Advanced capabilities (v19.0+)
            ["grpc"] = new OcelotFeatureDefinition("grpc", "gRPC Routes", OcelotVersion.V19_0, OcelotFeatureScope.Route),
            ["websocket"] = new OcelotFeatureDefinition("websocket", "WebSocket Support", OcelotVersion.V19_0, OcelotFeatureScope.Route),
            ["aggregation"] = new OcelotFeatureDefinition("aggregation", "Request Aggregation", OcelotVersion.V19_0, OcelotFeatureScope.Route),

            // Dynamic capabilities (v20.0+)
            ["dynamic-routes"] = new OcelotFeatureDefinition("dynamic-routes", "Dynamic Routes", OcelotVersion.V20_0, OcelotFeatureScope.Gateway),

            // Plugin capabilities (version varies)
        };
    }
}

public class OcelotFeatureDefinition
{
    public string Key { get; }
    public string Name { get; }
    public OcelotVersion MinimumVersion { get; }
    public OcelotFeatureScope Scope { get; }

    public OcelotFeatureDefinition(string key, string name, OcelotVersion minimumVersion, OcelotFeatureScope scope)
    {
        Key = key;
        Name = name;
        MinimumVersion = minimumVersion;
        Scope = scope;
    }
}

public enum OcelotFeatureScope
{
    Route,
    Gateway,
    Global
}
