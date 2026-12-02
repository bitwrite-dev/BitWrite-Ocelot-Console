namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies where a Capability's configuration can be attached.
/// </summary>
/// <remarks>
/// Configuration scope is independent of <see cref="PluginHost"/> and
/// <see cref="ExecutionScope"/>. The host validates that a requested scope is
/// actually supported for the Capability and the selected Ocelot version.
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
