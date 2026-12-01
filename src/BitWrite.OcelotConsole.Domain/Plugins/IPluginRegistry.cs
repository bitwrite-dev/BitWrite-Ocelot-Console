namespace BitWrite.OcelotConsole.Domain.Plugins;

/// <summary>
/// Resolves the plugin implementation installed under a given manifest id.
/// </summary>
/// <remarks>
/// The Domain layer depends on this abstraction, not on the loader: the host
/// supplies the catalog of deployed plugin implementations.
/// </remarks>
public interface IPluginRegistry
{
    /// <summary>
    /// The manifests of the plugin implementations deployed on this host.
    /// </summary>
    IReadOnlyCollection<PluginManifest> Manifests { get; }

    IOcelotPlugin? Find(string pluginId);
}
