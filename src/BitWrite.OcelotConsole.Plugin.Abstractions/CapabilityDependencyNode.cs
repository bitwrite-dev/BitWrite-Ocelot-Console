namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// A validated Capability node in a dependency and ordering graph.
/// </summary>
public sealed record CapabilityDependencyNode
{
    /// <summary>
    /// Initializes a dependency graph node.
    /// </summary>
    /// <param name="pluginId">The owning Plugin identity.</param>
    /// <param name="capabilityId">The Capability identity.</param>
    /// <param name="contractVersion">The Capability contract version.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="pluginId"/>, <paramref name="capabilityId"/>, or
    /// <paramref name="contractVersion"/> is <see langword="null"/>.
    /// </exception>
    public CapabilityDependencyNode(
        PluginId pluginId,
        CapabilityId capabilityId,
        SemanticVersion contractVersion)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(capabilityId);
        ArgumentNullException.ThrowIfNull(contractVersion);

        PluginId = pluginId;
        CapabilityId = capabilityId;
        ContractVersion = contractVersion;
    }

    /// <summary>
    /// Gets the owning Plugin identity.
    /// </summary>
    public PluginId PluginId { get; }

    /// <summary>
    /// Gets the Capability identity.
    /// </summary>
    public CapabilityId CapabilityId { get; }

    /// <summary>
    /// Gets the Capability contract version.
    /// </summary>
    public SemanticVersion ContractVersion { get; }

    /// <inheritdoc />
    public override string ToString() => $"{PluginId}/{CapabilityId}@{ContractVersion}";
}
