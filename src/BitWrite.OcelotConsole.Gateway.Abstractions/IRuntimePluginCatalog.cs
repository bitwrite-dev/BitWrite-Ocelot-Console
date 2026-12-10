using System.Diagnostics.CodeAnalysis;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Read-only access to the Runtime Plugins active in the Gateway.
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
    /// Gets the declared package metadata for every active Plugin, ordered by
    /// Plugin ID.
    /// </summary>
    /// <remarks>
    /// Package identifiers and digests are author-declared Manifest metadata.
    /// A digest is reported as declared; this catalog does not verify package
    /// integrity, signatures, or authenticity.
    /// </remarks>
    IReadOnlyList<RuntimePluginPackageInfo> Packages { get; }

    /// <summary>
    /// Gets the active Runtime Plugin implementations in deterministic activation
    /// order.
    /// </summary>
    /// <remarks>
    /// The order is ordinal Plugin ID order. Declared Plugin dependencies are
    /// validated but do not determine execution order; the effective order is
    /// published by the Control Plane in PE-04.06.
    /// </remarks>
    IReadOnlyList<IRuntimePlugin> Plugins { get; }

    /// <summary>
    /// Attempts to find the declared package metadata for an active Plugin.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="package">The declared package metadata when found.</param>
    /// <returns><see langword="true"/> when the Plugin is active.</returns>
    bool TryGetPackage(
        PluginId pluginId,
        [NotNullWhen(true)] out RuntimePluginPackageInfo? package);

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
    /// Attempts to find an active Runtime Plugin implementation.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="plugin">The Plugin when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the Plugin is active; otherwise <see langword="false"/>.</returns>
    bool TryGetPlugin(
        PluginId pluginId,
        [NotNullWhen(true)] out IRuntimePlugin? plugin);
}
