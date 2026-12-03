namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Declares deterministic before/after ordering constraints for a Capability.
/// </summary>
/// <remarks>
/// Ordering constraints are separate from required dependencies. A missing
/// ordering target produces a warning because the constraint cannot be applied,
/// while a missing required dependency produces an error.
/// </remarks>
public sealed record CapabilityOrdering
{
    /// <summary>
    /// Gets or sets the Capabilities that must run after this Capability.
    /// </summary>
    public IReadOnlyList<CapabilityReference>? Before { get; set; }

    /// <summary>
    /// Gets or sets the Capabilities that must run before this Capability.
    /// </summary>
    public IReadOnlyList<CapabilityReference>? After { get; set; }
}
