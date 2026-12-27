using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Resolves declarative Plugin Manifests from the configuration catalog and
/// independently imported immutable Runtime packages.
/// </summary>
public interface IPluginManifestCatalog
{
    Task<PluginDiscoveryResult> GetDiscoveryAsync(CancellationToken cancellationToken = default);

    Task<PluginManifest?> FindAsync(string pluginId, CancellationToken cancellationToken = default);
}
