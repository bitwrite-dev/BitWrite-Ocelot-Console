using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Lists the plugin implementations discovered on this host.
/// </summary>
public class ListAvailablePluginsQueryHandler
{
    private readonly IConfigurationPluginCatalog _catalog;

    public ListAvailablePluginsQueryHandler(IConfigurationPluginCatalog catalog)
    {
        _catalog = catalog;
    }

    public Task<IReadOnlyList<AvailablePluginResponse>> HandleAsync(
        ListAvailablePluginsQuery query,
        CancellationToken cancellationToken = default)
    {
        var plugins = _catalog.Manifests
            .Select(manifest =>
            {
                var plugin = _catalog.Find(manifest.Id!);
                var schema = ResolveSchema(plugin);

                return new AvailablePluginResponse(
                    manifest.Id!,
                    manifest.Name!,
                    manifest.Version!,
                    manifest.Description,
                    ResolveScope(manifest),
                    manifest.Capabilities?
                        .Where(capability => capability.Id is not null)
                        .Select(capability => capability.Id!)
                        .ToList() ?? new List<string>(),
                    schema?.JsonSchema,
                    schema?.DefaultConfiguration);
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<AvailablePluginResponse>>(plugins);
    }

    private static ConfigurationSchema? ResolveSchema(IConfigurationPlugin? plugin)
    {
        return plugin?.ConfigurationCapabilities
            .Select(capability =>
                capability.GetSchema(ConfigurationScope.Global) ??
                capability.GetSchema(ConfigurationScope.Route))
            .FirstOrDefault(schema => schema is not null);
    }

    private static PluginScope ResolveScope(PluginManifest manifest)
    {
        var scopes = manifest.Capabilities?
            .SelectMany(capability =>
                capability.SupportedConfigurationScopes ?? Array.Empty<ConfigurationScope>())
            .ToArray() ?? Array.Empty<ConfigurationScope>();

        return scopes.Contains(ConfigurationScope.Global)
            ? PluginScope.Global
            : PluginScope.Route;
    }
}
