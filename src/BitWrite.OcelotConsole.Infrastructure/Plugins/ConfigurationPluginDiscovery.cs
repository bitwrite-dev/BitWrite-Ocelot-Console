using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed record ConfigurationPluginDiscovery(
    IReadOnlyList<DiscoveredConfigurationPlugin> Plugins,
    IReadOnlyList<PluginDiagnostic> Diagnostics)
{
    public static ConfigurationPluginDiscovery Empty { get; } = new(
        Array.Empty<DiscoveredConfigurationPlugin>(),
        Array.Empty<PluginDiagnostic>());
}
