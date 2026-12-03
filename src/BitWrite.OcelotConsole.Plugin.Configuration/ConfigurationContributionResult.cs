using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// The explicit result of a Configuration Capability contribution.
/// </summary>
/// <remarks>
/// A result is valid when a successful result has no error diagnostics and a
/// failed result has at least one error diagnostic and no contributions. Use
/// <see cref="ConfigurationContributionResultValidator"/> to validate a result
/// before applying it.
/// </remarks>
public sealed record ConfigurationContributionResult
{
    /// <summary>
    /// Initializes a contribution result.
    /// </summary>
    /// <param name="succeeded">Whether the contribution succeeded.</param>
    /// <param name="contributions">The contributions to apply.</param>
    /// <param name="diagnostics">The diagnostics produced by the contribution.</param>
    public ConfigurationContributionResult(
        bool succeeded,
        IReadOnlyList<ConfigurationContribution>? contributions = null,
        IReadOnlyList<PluginDiagnostic>? diagnostics = null)
    {
        Succeeded = succeeded;
        Contributions = contributions is null ? Array.Empty<ConfigurationContribution>() : contributions.ToArray();
        Diagnostics = diagnostics is null ? Array.Empty<PluginDiagnostic>() : diagnostics.ToArray();
    }

    /// <summary>
    /// A successful result that contributes nothing.
    /// </summary>
    public static ConfigurationContributionResult NoOp { get; } = new(true);

    /// <summary>
    /// Gets a value indicating whether the contribution succeeded.
    /// </summary>
    public bool Succeeded { get; }

    /// <summary>
    /// Gets the contributions to apply.
    /// </summary>
    public IReadOnlyList<ConfigurationContribution> Contributions { get; }

    /// <summary>
    /// Gets the diagnostics produced by the contribution.
    /// </summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Creates a successful result.
    /// </summary>
    /// <param name="contributions">The contributions to apply.</param>
    /// <returns>A successful result.</returns>
    public static ConfigurationContributionResult Success(params ConfigurationContribution[] contributions) =>
        new(true, contributions);

    /// <summary>
    /// Creates a successful result.
    /// </summary>
    /// <param name="contributions">The contributions to apply.</param>
    /// <returns>A successful result.</returns>
    public static ConfigurationContributionResult Success(IReadOnlyList<ConfigurationContribution> contributions) =>
        new(true, contributions);

    /// <summary>
    /// Creates a failed result.
    /// </summary>
    /// <param name="diagnostics">The failure diagnostics.</param>
    /// <returns>A failed result.</returns>
    public static ConfigurationContributionResult Failure(params PluginDiagnostic[] diagnostics) =>
        new(false, diagnostics: diagnostics);

    /// <summary>
    /// Creates a failed result.
    /// </summary>
    /// <param name="diagnostics">The failure diagnostics.</param>
    /// <returns>A failed result.</returns>
    public static ConfigurationContributionResult Failure(IReadOnlyList<PluginDiagnostic> diagnostics) =>
        new(false, diagnostics: diagnostics);
}
