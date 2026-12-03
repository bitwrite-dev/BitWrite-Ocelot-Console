namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Defines how a contribution is combined with an existing value.
/// </summary>
/// <remarks>
/// <see cref="Replace"/> replaces the existing value. <see cref="Merge"/>
/// recursively merges JSON objects; arrays and scalar values are replaced. The
/// host applies contributions in ascending ordinal key order, so output is
/// deterministic regardless of the order returned by a Capability.
/// </remarks>
public enum ConfigurationMergeBehavior
{
    /// <summary>
    /// Replace the existing value.
    /// </summary>
    Replace = 0,

    /// <summary>
    /// Recursively merge JSON objects; arrays and scalars are replaced.
    /// </summary>
    Merge = 1,
}
