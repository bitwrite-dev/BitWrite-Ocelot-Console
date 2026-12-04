using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using Microsoft.Extensions.Logging;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed class ConfigurationPluginCatalog : IConfigurationPluginCatalog
{
    private readonly Dictionary<string, IConfigurationPlugin> _plugins;
    private readonly IReadOnlyList<PluginManifest> _manifests;

    public ConfigurationPluginCatalog(
        IEnumerable<IConfigurationPlugin> plugins,
        ILogger<ConfigurationPluginCatalog>? logger = null)
    {
        _plugins = new Dictionary<string, IConfigurationPlugin>(StringComparer.Ordinal);

        foreach (var plugin in plugins)
        {
            var validation = PluginManifestValidator.Validate(plugin.Manifest);
            if (!validation.IsValid)
            {
                logger?.LogWarning(
                    "Skipping invalid configuration plugin manifest: {Diagnostics}",
                    string.Join("; ", validation.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")));
                continue;
            }

            var pluginId = plugin.Manifest.Id!;
            if (!_plugins.TryAdd(pluginId, plugin))
            {
                logger?.LogWarning("Skipping duplicate configuration plugin {PluginId}.", pluginId);
            }
        }

        _manifests = _plugins.Values
            .Select(plugin => plugin.Manifest)
            .OrderBy(manifest => manifest.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<PluginManifest> Manifests => _manifests;

    public IConfigurationPlugin? Find(string pluginId) =>
        _plugins.TryGetValue(pluginId, out var plugin) ? plugin : null;

    public static ConfigurationPluginCatalog FromDirectory(
        string directory,
        string contentRoot,
        ILogger<ConfigurationPluginCatalog>? logger = null)
    {
        var resolved = Path.IsPathRooted(directory)
            ? directory
            : Path.Combine(contentRoot, directory);

        var loader = new ConfigurationPluginAssemblyLoader();
        var plugins = loader.LoadFromDirectory(
            resolved,
            (path, exception) => logger?.LogWarning(exception, "Failed to load plugin assembly {Path}", path));

        logger?.LogInformation(
            "Discovered {Count} configuration plugin(s) in {Directory}",
            plugins.Count,
            resolved);

        return new ConfigurationPluginCatalog(plugins, logger);
    }
}
