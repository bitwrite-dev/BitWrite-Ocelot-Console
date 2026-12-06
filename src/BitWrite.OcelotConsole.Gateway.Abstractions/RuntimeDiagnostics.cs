using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A thread-safe, in-memory Runtime diagnostics sink.
/// </summary>
/// <remarks>
/// Reports are appended under a lock and every read returns a snapshot copy, so
/// callers cannot mutate the sink through a returned reference. Diagnostic
/// messages are stored verbatim; producers are responsible for keeping them
/// secret-free as required by <see cref="PluginDiagnostic"/>.
/// </remarks>
public sealed class RuntimeDiagnostics : IRuntimeDiagnostics
{
    private readonly object _gate = new();
    private readonly List<PluginDiagnostic> _diagnostics = [];

    /// <inheritdoc />
    /// <remarks>Each access returns a new snapshot of the diagnostics reported so far.</remarks>
    public IReadOnlyList<PluginDiagnostic> Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return _diagnostics.ToArray();
            }
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="diagnostic"/> is <see langword="null"/>.</exception>
    public void Report(PluginDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);

        lock (_gate)
        {
            _diagnostics.Add(diagnostic);
        }
    }
}
