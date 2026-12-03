using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Identifies the Control Plane resource a Configuration Capability contributes to.
/// </summary>
/// <remarks>
/// The target is independent of <see cref="ConfigurationScope"/> validation rules
/// in the host. Use the factory methods instead of constructing a target directly
/// so that the scope and target identity remain consistent.
/// </remarks>
public sealed record ConfigurationTarget
{
    private ConfigurationTarget(ConfigurationScope scope, string? targetId)
    {
        Scope = scope;
        TargetId = targetId;
    }

    /// <summary>
    /// The global environment target. It has no resource identity.
    /// </summary>
    public static ConfigurationTarget Global { get; } = new(ConfigurationScope.Global, null);

    /// <summary>
    /// The configuration scope of the target.
    /// </summary>
    public ConfigurationScope Scope { get; }

    /// <summary>
    /// The Gateway, Service, or Route identity, or <see langword="null"/> for the
    /// global target.
    /// </summary>
    public string? TargetId { get; }

    /// <summary>
    /// Creates a Gateway configuration target.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <returns>The Gateway target.</returns>
    /// <exception cref="ArgumentException"><paramref name="gatewayId"/> is empty or whitespace.</exception>
    public static ConfigurationTarget ForGateway(string gatewayId) =>
        new(ConfigurationScope.Gateway, RequireTargetId(gatewayId, nameof(gatewayId)));

    /// <summary>
    /// Creates a Service configuration target.
    /// </summary>
    /// <param name="serviceId">The Service identity.</param>
    /// <returns>The Service target.</returns>
    /// <exception cref="ArgumentException"><paramref name="serviceId"/> is empty or whitespace.</exception>
    public static ConfigurationTarget ForService(string serviceId) =>
        new(ConfigurationScope.Service, RequireTargetId(serviceId, nameof(serviceId)));

    /// <summary>
    /// Creates a Route configuration target.
    /// </summary>
    /// <param name="routeId">The Route identity.</param>
    /// <returns>The Route target.</returns>
    /// <exception cref="ArgumentException"><paramref name="routeId"/> is empty or whitespace.</exception>
    public static ConfigurationTarget ForRoute(string routeId) =>
        new(ConfigurationScope.Route, RequireTargetId(routeId, nameof(routeId)));

    private static string RequireTargetId(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A configuration target identity is required.", parameterName);
        }

        return value;
    }
}
