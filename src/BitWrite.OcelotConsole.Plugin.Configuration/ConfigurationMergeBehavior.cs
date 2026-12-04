namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Defines how a contribution is combined with an existing value.
/// </summary>
/// <remarks>
/// <see cref="Replace"/> replaces the existing value and conflicts when another
/// source supplies a different value. <see cref="Merge"/> recursively merges
/// JSON objects; overlapping arrays and scalar values must be equal or the
/// contribution conflicts. The host applies contributions in ascending ordinal
/// key order and then by Plugin and Capability identity, so output is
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
