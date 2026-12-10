using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The observed result of a Plugin's configuration phase.
/// </summary>
public enum RuntimeConfigurePhase
{
    /// <summary>Configuration has not run for this Plugin.</summary>
    NotRun = 0,

    /// <summary>Configuration completed successfully.</summary>
    Succeeded = 1,

    /// <summary>Configuration threw or returned an error result.</summary>
    Failed = 2,
}

/// <summary>
/// The observed result of a Plugin's start phase.
/// </summary>
/// <remarks>
/// A Plugin that does not implement <see cref="IRuntimeLifecycle"/> has no
/// independent start phase and is reported as <see cref="NotApplicable"/>.
/// </remarks>
public enum RuntimeStartPhase
{
    /// <summary>The Plugin has no independent start phase.</summary>
    NotApplicable = 0,

    /// <summary>The start phase has not run for this Plugin.</summary>
    NotRun = 1,

    /// <summary>The Plugin started successfully and has not been stopped.</summary>
    Started = 2,

    /// <summary>The Plugin's start phase threw or returned an error result.</summary>
    Failed = 3,

    /// <summary>The Plugin was stopped during rollback or shutdown.</summary>
    RolledBack = 4,
}

/// <summary>
/// An immutable, read-only observation of one Plugin's lifecycle execution.
/// </summary>
public sealed record RuntimePluginLifecycleState
{
    /// <summary>
    /// Initializes the observation with a defensive copy of its diagnostics.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="configure">The observed configuration phase result.</param>
    /// <param name="start">The observed start phase result.</param>
    /// <param name="diagnostics">Diagnostics correlated to this Plugin.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pluginId"/> is <see langword="null"/>.</exception>
    public RuntimePluginLifecycleState(
        PluginId pluginId,
        RuntimeConfigurePhase configure,
        RuntimeStartPhase start,
        IReadOnlyList<PluginDiagnostic>? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        PluginId = pluginId;
        Configure = configure;
        Start = start;
        Diagnostics = Array.AsReadOnly(diagnostics?.ToArray() ?? []);
    }

    /// <summary>The Plugin identity.</summary>
    public PluginId PluginId { get; }

    /// <summary>The observed configuration phase result.</summary>
    public RuntimeConfigurePhase Configure { get; }

    /// <summary>The observed start phase result.</summary>
    public RuntimeStartPhase Start { get; }

    /// <summary>A snapshot of diagnostics correlated to this Plugin.</summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }
}
