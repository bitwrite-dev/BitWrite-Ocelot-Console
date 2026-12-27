using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Reads configuration metadata from the exact immutable package captured by a Plugin registration.
/// Implementations must not load or execute Plugin assemblies.
/// </summary>
public interface IPluginConfigurationSchemaProvider
{
    Task<ConfigurationSchema?> GetSchemaAsync(
        string pluginId,
        string packageId,
        string packageVersion,
        string packageDigest,
        ConfigurationScope scope,
        CancellationToken cancellationToken = default);
}
