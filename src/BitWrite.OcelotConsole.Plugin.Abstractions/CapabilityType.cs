namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies the kind of responsibility a Capability provides.
/// </summary>
/// <remarks>
/// Capability type is a classification, not a trust boundary. The host still
/// validates the Capability's host, scope, configuration, and dependencies
/// independently.
/// </remarks>
public enum CapabilityType
{
    /// <summary>
    /// The type is unknown or was not declared. This is not a valid Capability type.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// Contributes to the generated Ocelot configuration.
    /// </summary>
    ConfigurationContribution = 1,

    /// <summary>
    /// Adds middleware at a supported host extension point.
    /// </summary>
    Middleware = 2,

    /// <summary>
    /// Registers or participates in authentication.
    /// </summary>
    Authentication = 3,

    /// <summary>
    /// Registers or participates in authorization.
    /// </summary>
    Authorization = 4,

    /// <summary>
    /// Registers a downstream delegating handler.
    /// </summary>
    DelegatingHandler = 5,

    /// <summary>
    /// Registers a hosted background service with an explicit lifecycle.
    /// </summary>
    HostedService = 6,

    /// <summary>
    /// Contributes health, diagnostics, or inventory information.
    /// </summary>
    Diagnostics = 7,
}
