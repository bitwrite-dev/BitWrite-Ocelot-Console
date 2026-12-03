namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The health state reported by a Runtime Capability.
/// </summary>
public enum RuntimeHealthStatus
{
    /// <summary>
    /// The health state is unknown.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The Capability is healthy.
    /// </summary>
    Healthy = 1,

    /// <summary>
    /// The Capability is operational but degraded.
    /// </summary>
    Degraded = 2,

    /// <summary>
    /// The Capability is unhealthy and requires attention.
    /// </summary>
    Unhealthy = 3,
}
