using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public sealed record PluginDiscoveryEntry(
    PluginManifest? Manifest,
    string? AssemblyPath,
    PluginDiscoveryState State,
    IReadOnlyList<PluginDiagnostic> Diagnostics)
{
    public string? PluginId => Manifest?.Id;

    public string? PluginName => Manifest?.Name;

    public string? PluginVersion => Manifest?.Version;

    public bool IsAvailable => State == PluginDiscoveryState.Available;
}
