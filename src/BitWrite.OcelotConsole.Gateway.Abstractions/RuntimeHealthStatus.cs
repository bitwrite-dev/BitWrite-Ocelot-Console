namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The health state reported by a Runtime Plugin.
/// </summary>
public enum RuntimeHealthStatus
{
    /// <summary>
    /// The health state is unknown.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The Plugin is healthy.
    /// </summary>
    Healthy = 1,

    /// <summary>
    /// The Plugin is operational but degraded.
    /// </summary>
    Degraded = 2,

    /// <summary>
    /// The Plugin is unhealthy and requires attention.
    /// </summary>
    Unhealthy = 3,
}
