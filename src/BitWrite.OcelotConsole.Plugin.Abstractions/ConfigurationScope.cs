namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies where a Plugin's configuration can be attached.
/// </summary>
/// <remarks>
/// Configuration scope is independent of the Plugin group. The host validates
/// that a requested scope is actually supported for the Plugin and the selected
/// Ocelot version. <c>GlobalConfiguration</c> is an Ocelot contribution target,
/// not an activation scope.
/// </remarks>
public enum ConfigurationScope
{
    /// <summary>
    /// No scope is selected. This is not a valid configuration scope.
    /// </summary>
    Unspecified = 0,

    /// <summary>
    /// A value shared by the whole Control Plane environment.
    /// </summary>
    Global = 1,

    /// <summary>
    /// A value attached to a Gateway.
    /// </summary>
    Gateway = 2,

    /// <summary>
    /// A value attached to a Service.
    /// </summary>
    Service = 3,

    /// <summary>
    /// A value attached to a Route.
    /// </summary>
    Route = 4,
}
