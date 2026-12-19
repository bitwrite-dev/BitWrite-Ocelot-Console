namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The stable identity and environment of the Gateway host.
/// </summary>
/// <remarks>
/// The Gateway identity is supplied by the host and is safe to expose to Runtime
/// Plugins. It contains no secrets or Control Plane persistence identifiers.
/// </remarks>
public sealed record GatewayIdentity
{
    /// <summary>
    /// Initializes a Gateway identity.
    /// </summary>
    /// <param name="gatewayId">The stable Gateway identity.</param>
    /// <param name="environment">The deployment environment name.</param>
    /// <param name="gatewayVersion">The optional Gateway application version.</param>
    /// <param name="ocelotVersion">The optional Ocelot version.</param>
    /// <param name="gatewayNodeId">The stable provisioned Gateway Node identity, when known.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="gatewayId"/> or <paramref name="environment"/> is empty or whitespace.
    /// </exception>
    public GatewayIdentity(
        string gatewayId,
        string environment,
        string? gatewayVersion = null,
        string? ocelotVersion = null,
        string? gatewayNodeId = null)
    {
        if (string.IsNullOrWhiteSpace(gatewayId))
        {
            throw new ArgumentException("A Gateway identity is required.", nameof(gatewayId));
        }

        if (string.IsNullOrWhiteSpace(environment))
        {
            throw new ArgumentException("A Gateway environment is required.", nameof(environment));
        }

        GatewayId = gatewayId;
        Environment = environment;
        GatewayVersion = gatewayVersion;
        OcelotVersion = ocelotVersion;
        GatewayNodeId = gatewayNodeId;
    }

    /// <summary>
    /// The stable Gateway identity.
    /// </summary>
    public string GatewayId { get; }

    /// <summary>
    /// The deployment environment name.
    /// </summary>
    public string Environment { get; }

    /// <summary>
    /// The optional Gateway application version.
    /// </summary>
    public string? GatewayVersion { get; }

    /// <summary>
    /// The optional Ocelot version.
    /// </summary>
    public string? OcelotVersion { get; }

    /// <summary>
    /// The stable provisioned Gateway Node identity, when supplied by the host.
    /// </summary>
    public string? GatewayNodeId { get; }
}
