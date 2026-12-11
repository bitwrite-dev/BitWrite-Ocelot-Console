using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Holds the currently applied Execution Plan for the Gateway process.
/// </summary>
/// <remarks>
/// The reference is swapped atomically, so a request either sees the complete old
/// plan or the complete new plan. Applying a plan from a Snapshot is a PE-05
/// responsibility; this holder only provides the process-local read model.
/// </remarks>
public sealed class PluginExecutionPlanHolder : IPluginExecutionPlanProvider
{
    private PluginExecutionPlan? _current;

    /// <inheritdoc />
    public PluginExecutionPlan? Current => Volatile.Read(ref _current);

    /// <summary>
    /// Replaces the applied plan atomically.
    /// </summary>
    /// <param name="plan">The new plan, or <see langword="null"/> to clear it.</param>
    public void Replace(PluginExecutionPlan? plan) => Interlocked.Exchange(ref _current, plan);
}
