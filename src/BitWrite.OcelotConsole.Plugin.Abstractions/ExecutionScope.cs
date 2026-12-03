namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies the lifetime over which a Capability executes.
/// </summary>
/// <remarks>
/// Execution scope is intentionally separate from
/// <see cref="ConfigurationScope"/>. A request-scoped Capability may read
/// route-scoped configuration, and a Gateway-lifetime Capability may consume
/// global configuration. The host uses this value to validate lifetime and
/// thread-safety expectations.
/// </remarks>
public enum ExecutionScope
{
    /// <summary>
    /// No runtime execution scope is selected. This is valid only for a
    /// ConfigurationContribution Capability; runtime Capabilities must select a scope.
    /// </summary>
    Unspecified = 0,

    /// <summary>
    /// Execution is confined to a single HTTP request.
    /// </summary>
    Request = 1,

    /// <summary>
    /// Execution is associated with a matched Route.
    /// </summary>
    Route = 2,

    /// <summary>
    /// Execution is shared for the lifetime of the Gateway process.
    /// </summary>
    Gateway = 3,

    /// <summary>
    /// Execution follows a background lifecycle with explicit startup and shutdown.
    /// </summary>
    Background = 4,
}
