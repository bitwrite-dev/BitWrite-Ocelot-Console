using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public interface IConfigurationPluginCatalog
{
    IReadOnlyList<PluginManifest> Manifests { get; }

    PluginDiscoveryResult Discovery { get; }

    IConfigurationPlugin? Find(string pluginId);
}
