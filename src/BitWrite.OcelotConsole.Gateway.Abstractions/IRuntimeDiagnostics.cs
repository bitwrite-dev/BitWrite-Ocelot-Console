using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A structured diagnostics sink for Runtime Plugins.
/// </summary>
/// <remarks>
/// Implementations must be thread-safe. Reports must be safe to surface to
/// operators and must not contain secrets or raw configuration values.
/// </remarks>
public interface IRuntimeDiagnostics
{
    /// <summary>
    /// Gets a snapshot of diagnostics reported so far.
    /// </summary>
    IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Reports a diagnostic.
    /// </summary>
    /// <param name="diagnostic">The diagnostic to report.</param>
    void Report(PluginDiagnostic diagnostic);
}
