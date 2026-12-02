using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The result of validating a Plugin Manifest.
/// </summary>
/// <remarks>
/// A Manifest is valid when no diagnostic has <see cref="DiagnosticSeverity.Error"/>.
/// Consumers should display all diagnostics and branch on their stable codes rather
/// than parsing messages.
/// </remarks>
public sealed record PluginManifestValidationResult
{
    /// <summary>
    /// A result with no diagnostics.
    /// </summary>
    public static PluginManifestValidationResult Valid { get; } = new(Array.Empty<PluginDiagnostic>());

    /// <summary>
    /// Initializes a new validation result.
    /// </summary>
    /// <param name="diagnostics">The diagnostics produced by validation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is <see langword="null"/>.</exception>
    public PluginManifestValidationResult(IReadOnlyList<PluginDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        Diagnostics = diagnostics.ToArray();
    }

    /// <summary>
    /// The diagnostics produced by validation.
    /// </summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Gets a value indicating whether the Manifest has no error diagnostics.
    /// </summary>
    public bool IsValid => Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
}
