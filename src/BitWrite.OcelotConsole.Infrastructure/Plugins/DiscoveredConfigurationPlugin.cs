using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed record DiscoveredConfigurationPlugin(
    IConfigurationPlugin? Plugin,
    string? AssemblyPath,
    IReadOnlyList<PluginDiagnostic> Diagnostics)
{
    public PluginManifest? Manifest => Plugin?.Manifest;
}
