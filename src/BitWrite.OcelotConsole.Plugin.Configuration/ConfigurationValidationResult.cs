using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// The result of validating configuration schema or contribution contracts.
/// </summary>
/// <remarks>
/// A result is valid when no diagnostic has <see cref="DiagnosticSeverity.Error"/>.
/// Consumers should branch on stable diagnostic codes instead of message text.
/// </remarks>
public sealed record ConfigurationValidationResult
{
    /// <summary>
    /// A result with no diagnostics.
    /// </summary>
    public static ConfigurationValidationResult Valid { get; } = new(Array.Empty<PluginDiagnostic>());

    /// <summary>
    /// Initializes a validation result.
    /// </summary>
    /// <param name="diagnostics">The diagnostics produced by validation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostics"/> is <see langword="null"/>.</exception>
    public ConfigurationValidationResult(IReadOnlyList<PluginDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        Diagnostics = diagnostics.ToArray();
    }

    /// <summary>
    /// The diagnostics produced by validation.
    /// </summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Gets a value indicating whether validation found no errors.
    /// </summary>
    public bool IsValid => Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
}
