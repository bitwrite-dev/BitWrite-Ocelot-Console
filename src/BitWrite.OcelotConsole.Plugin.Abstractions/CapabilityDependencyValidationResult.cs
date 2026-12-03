using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The result of validating Capability dependencies and ordering constraints.
/// </summary>
/// <remarks>
/// <see cref="OrderedCapabilities"/> is deterministic. It is a valid activation
/// order only when <see cref="IsValid"/> is <see langword="true"/>. When the graph
/// contains a cycle, remaining nodes are appended in stable identity order so
/// diagnostics and inventory output remain deterministic.
/// </remarks>
public sealed record CapabilityDependencyValidationResult
{
    /// <summary>
    /// Initializes a validation result.
    /// </summary>
    /// <param name="diagnostics">The diagnostics produced by validation.</param>
    /// <param name="orderedCapabilities">The deterministic Capability order.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="diagnostics"/> or <paramref name="orderedCapabilities"/> is
    /// <see langword="null"/>.
    /// </exception>
    public CapabilityDependencyValidationResult(
        IReadOnlyList<PluginDiagnostic> diagnostics,
        IReadOnlyList<CapabilityDependencyNode> orderedCapabilities)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(orderedCapabilities);

        Diagnostics = diagnostics.ToArray();
        OrderedCapabilities = orderedCapabilities.ToArray();
    }

    /// <summary>
    /// Gets the diagnostics produced by validation.
    /// </summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Gets the deterministic Capability order.
    /// </summary>
    public IReadOnlyList<CapabilityDependencyNode> OrderedCapabilities { get; }

    /// <summary>
    /// Gets a value indicating whether validation has no error diagnostics.
    /// </summary>
    public bool IsValid => Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
}
