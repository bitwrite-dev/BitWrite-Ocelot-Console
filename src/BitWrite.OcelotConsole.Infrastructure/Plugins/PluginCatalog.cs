using BitWrite.OcelotConsole.Domain.Plugins;
using Microsoft.Extensions.Logging;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Discovers plugin assemblies from a directory and keeps the resulting
/// implementations for the lifetime of the host.
/// </summary>
public sealed class PluginCatalog : IPluginCatalog
{
    private readonly Dictionary<string, IOcelotPlugin> _plugins;
    private readonly IReadOnlyList<PluginManifest> _manifests;

    public PluginCatalog(IEnumerable<IOcelotPlugin> plugins)
    {
        _plugins = new Dictionary<string, IOcelotPlugin>(StringComparer.Ordinal);
        foreach (var plugin in plugins)
            _plugins[plugin.Manifest.Id] = plugin;

        _manifests = _plugins.Values
            .Select(plugin => plugin.Manifest)
            .OrderBy(manifest => manifest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyCollection<IOcelotPlugin> Plugins => _plugins.Values;

    public IReadOnlyCollection<PluginManifest> Manifests => _manifests;

    public IOcelotPlugin? Find(string pluginId) =>
        _plugins.TryGetValue(pluginId, out var plugin) ? plugin : null;

    /// <summary>
    /// Scans <paramref name="directory"/> and builds a catalog from the plugins
    /// found there. Missing directories produce an empty catalog.
    /// </summary>
    public static PluginCatalog FromDirectory(
        string directory,
        string contentRoot,
        ILogger? logger = null)
    {
        var resolved = Path.IsPathRooted(directory)
            ? directory
            : Path.Combine(contentRoot, directory);

        var loader = new PluginAssemblyLoader();
        var plugins = loader.LoadFromDirectory(
            resolved,
            (path, ex) => logger?.LogWarning(ex, "Failed to load plugin assembly {Path}", path));

        logger?.LogInformation(
            "Discovered {Count} plugin(s) in {Directory}",
            plugins.Count,
            resolved);

        return new PluginCatalog(plugins);
    }
}
