namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Identifies whether a Plugin requires configuration.
/// </summary>
public enum ConfigurationRequirement
{
    /// <summary>
    /// The requirement is unknown or was not declared. This is not a valid value.
    /// </summary>
    Unspecified = 0,

    /// <summary>
    /// The Plugin does not accept configuration.
    /// </summary>
    None = 1,

    /// <summary>
    /// The Plugin accepts configuration but can operate without it.
    /// </summary>
    Optional = 2,

    /// <summary>
    /// The Plugin cannot operate without configuration.
    /// </summary>
    Required = 3,
}
