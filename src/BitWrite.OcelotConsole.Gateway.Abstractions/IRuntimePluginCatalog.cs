using System.Diagnostics.CodeAnalysis;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Read-only access to the Runtime Plugins and Capabilities active in the Gateway.
/// </summary>
/// <remarks>
/// The catalog is a host-owned snapshot. It must not expose mutable registration
/// state, and implementations must be safe for concurrent reads.
/// </remarks>
public interface IRuntimePluginCatalog
{
    /// <summary>
    /// Gets the active Plugin Manifests.
    /// </summary>
    IReadOnlyList<PluginManifest> Manifests { get; }

    /// <summary>
    /// Attempts to find an active Plugin Manifest.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="manifest">The Manifest when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the Plugin is active; otherwise <see langword="false"/>.</returns>
    bool TryGetManifest(
        PluginId pluginId,
        [NotNullWhen(true)] out PluginManifest? manifest);

    /// <summary>
    /// Attempts to find an active Runtime Capability.
    /// </summary>
    /// <param name="capabilityId">The Capability identity.</param>
    /// <param name="capability">The Capability when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the Capability is active; otherwise <see langword="false"/>.</returns>
    bool TryGetCapability(
        CapabilityId capabilityId,
        [NotNullWhen(true)] out IRuntimeCapability? capability);
}
