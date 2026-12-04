using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public sealed record PluginDiscoveryResult(
    IReadOnlyList<PluginDiscoveryEntry> Entries,
    IReadOnlyList<PluginDiagnostic> Diagnostics)
{
    public static PluginDiscoveryResult Empty { get; } = new(
        Array.Empty<PluginDiscoveryEntry>(),
        Array.Empty<PluginDiagnostic>());

    public IReadOnlyList<PluginDiscoveryEntry> Available => Entries
        .Where(entry => entry.State == PluginDiscoveryState.Available)
        .ToArray();

    public IReadOnlyList<PluginDiscoveryEntry> Rejected => Entries
        .Where(entry => entry.State == PluginDiscoveryState.Rejected)
        .ToArray();

    public IReadOnlyList<PluginDiscoveryEntry> LoadFailed => Entries
        .Where(entry => entry.State == PluginDiscoveryState.LoadFailed)
        .ToArray();

    public IEnumerable<PluginDiagnostic> AllDiagnostics =>
        Diagnostics.Concat(Entries.SelectMany(entry => entry.Diagnostics));
}
