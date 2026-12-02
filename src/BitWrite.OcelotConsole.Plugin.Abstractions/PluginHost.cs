namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies the host in which a Capability executes.
/// </summary>
/// <remarks>
/// A Plugin is not classified as a single host. Each Capability declares its own
/// host, so a Hybrid Plugin can expose Control Plane and Gateway Runtime
/// capabilities at the same time.
/// </remarks>
[Flags]
public enum PluginHost
{
    /// <summary>
    /// No host is selected. This is not a valid Capability host.
    /// </summary>
    None = 0,

    /// <summary>
    /// The BitWrite Ocelot Console Control Plane.
    /// </summary>
    ControlPlane = 1,

    /// <summary>
    /// A customer-owned Ocelot Gateway process.
    /// </summary>
    GatewayRuntime = 2,

    /// <summary>
    /// Both supported hosts.
    /// </summary>
    All = ControlPlane | GatewayRuntime,
}
