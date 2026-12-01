using BitWrite.OcelotConsole.Domain.Plugins;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Lists the plugin implementations discovered on this host.
/// </summary>
public class ListAvailablePluginsQueryHandler
{
    private readonly IPluginRegistry _pluginRegistry;

    public ListAvailablePluginsQueryHandler(IPluginRegistry pluginRegistry)
    {
        _pluginRegistry = pluginRegistry;
    }

    public Task<IReadOnlyList<AvailablePluginResponse>> HandleAsync(
        ListAvailablePluginsQuery query,
        CancellationToken cancellationToken = default)
    {
        var plugins = _pluginRegistry.Manifests
            .Select(manifest => new AvailablePluginResponse(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.Description,
                manifest.Scope,
                manifest.Capabilities,
                manifest.ConfigurationSchemaJson,
                manifest.DefaultConfiguration))
            .ToList();

        return Task.FromResult<IReadOnlyList<AvailablePluginResponse>>(plugins);
    }
}
