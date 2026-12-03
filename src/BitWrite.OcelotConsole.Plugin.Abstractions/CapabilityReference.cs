namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// References a Capability by stable Plugin and Capability identity.
/// </summary>
/// <remarks>
/// References are declarative identifiers. They never contain assembly names,
/// CLR types, or other Plugin implementation details.
/// </remarks>
public sealed record CapabilityReference
{
    /// <summary>
    /// Gets or sets the stable Plugin ID that owns the Capability.
    /// </summary>
    public string? PluginId { get; set; }

    /// <summary>
    /// Gets or sets the stable Capability ID.
    /// </summary>
    public string? CapabilityId { get; set; }
}
