namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Provides the currently applied immutable Execution Plan to the Runtime.
/// </summary>
/// <remarks>
/// <see cref="Current"/> is <see langword="null"/> when no valid plan has been
/// applied. That is deliberately distinct from a plan with an empty Route plan:
/// callers must fail closed on a missing plan rather than treating it as "no
/// Plugins". Applying and replacing the plan is a PE-05 responsibility; this
/// contract only exposes the applied result.
/// </remarks>
public interface IPluginExecutionPlanProvider
{
    /// <summary>The applied plan, or <see langword="null"/> when none is applied.</summary>
    PluginExecutionPlan? Current { get; }
}
