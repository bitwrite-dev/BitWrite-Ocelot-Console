namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The lifetime of a service registered by a Runtime Capability.
/// </summary>
/// <remarks>
/// The Gateway host maps these values to its service container. Registration
/// must not depend on the concrete container implementation.
/// </remarks>
public enum RuntimeServiceLifetime
{
    /// <summary>
    /// One instance for the lifetime of the Gateway process.
    /// </summary>
    Singleton = 0,

    /// <summary>
    /// One instance per request or scope.
    /// </summary>
    Scoped = 1,

    /// <summary>
    /// A new instance each time the service is resolved.
    /// </summary>
    Transient = 2,
}
