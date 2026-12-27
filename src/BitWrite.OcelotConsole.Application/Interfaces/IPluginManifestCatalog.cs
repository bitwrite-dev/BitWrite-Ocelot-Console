using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Resolves exact Plugin Manifest metadata from imported packages and the
/// existing configuration-plugin catalog.
/// </summary>
public interface IPluginManifestCatalog
{
    Task<IReadOnlyList<PluginManifest>> ListAsync(CancellationToken cancellationToken = default);

    Task<PluginManifest?> FindAsync(string pluginId, CancellationToken cancellationToken = default);
}
