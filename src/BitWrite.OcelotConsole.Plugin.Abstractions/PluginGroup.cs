namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies where a Plugin is configured and activated.
/// </summary>
/// <remarks>
/// Every Plugin belongs to exactly one group. Group membership is defined at the
/// Plugin level and does not depend on any internal component the Plugin contains.
/// </remarks>
public enum PluginGroup
{
    /// <summary>
    /// The group was not declared. This is not a valid Plugin group.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// Configured and activated only in Gateway-wide settings. Does not participate
    /// in Service/Route inheritance.
    /// </summary>
    Gateway = 1,

    /// <summary>
    /// Configured in Service or Route settings, with Service-to-Route inheritance.
    /// </summary>
    ServiceRoute = 2,
}
