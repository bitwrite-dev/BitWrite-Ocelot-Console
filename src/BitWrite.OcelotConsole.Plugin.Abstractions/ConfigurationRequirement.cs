namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies whether a Capability requires configuration.
/// </summary>
public enum ConfigurationRequirement
{
    /// <summary>
    /// The requirement is unknown or was not declared. This is not a valid value.
    /// </summary>
    Unspecified = 0,

    /// <summary>
    /// The Capability does not accept configuration.
    /// </summary>
    None = 1,

    /// <summary>
    /// The Capability accepts configuration but can operate without it.
    /// </summary>
    Optional = 2,

    /// <summary>
    /// The Capability cannot operate without configuration.
    /// </summary>
    Required = 3,
}
