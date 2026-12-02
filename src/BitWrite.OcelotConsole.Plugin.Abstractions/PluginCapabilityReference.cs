namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// A reference from a Plugin Manifest to one of the Plugin's Capabilities.
/// </summary>
/// <remarks>
/// The full Capability descriptor, including host and execution scope, is defined
/// by the Capability contract. The Manifest lists the stable Capability IDs so a
/// host can validate uniqueness and dependency availability before descriptors are
/// loaded.
/// </remarks>
public sealed record PluginCapabilityReference
{
    /// <summary>
    /// Gets or sets the stable Capability ID.
    /// </summary>
    public string? Id { get; set; }
}
