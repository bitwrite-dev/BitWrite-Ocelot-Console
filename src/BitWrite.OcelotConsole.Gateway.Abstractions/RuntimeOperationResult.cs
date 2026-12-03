using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The explicit result of a Runtime registration, startup, or shutdown operation.
/// </summary>
/// <remarks>
/// A result is valid when a successful result has no error diagnostics and a
/// failed result has at least one error diagnostic. Use
/// <see cref="RuntimeOperationResultValidator"/> before accepting the result.
/// </remarks>
public sealed record RuntimeOperationResult
{
    /// <summary>
    /// Initializes an operation result.
    /// </summary>
    /// <param name="succeeded">Whether the operation succeeded.</param>
    /// <param name="diagnostics">The diagnostics produced by the operation.</param>
    public RuntimeOperationResult(
        bool succeeded,
        IReadOnlyList<PluginDiagnostic>? diagnostics = null)
    {
        Succeeded = succeeded;
        Diagnostics = diagnostics is null ? Array.Empty<PluginDiagnostic>() : diagnostics.ToArray();
    }

    /// <summary>
    /// A successful result with no diagnostics.
    /// </summary>
    public static RuntimeOperationResult NoOp { get; } = new(true);

    /// <summary>
    /// Gets a value indicating whether the operation succeeded.
    /// </summary>
    public bool Succeeded { get; }

    /// <summary>
    /// Gets the diagnostics produced by the operation.
    /// </summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Creates a successful result.
    /// </summary>
    /// <param name="diagnostics">The operation diagnostics.</param>
    /// <returns>A successful result.</returns>
    public static RuntimeOperationResult Success(params PluginDiagnostic[] diagnostics) =>
        new(true, diagnostics);

    /// <summary>
    /// Creates a successful result.
    /// </summary>
    /// <param name="diagnostics">The operation diagnostics.</param>
    /// <returns>A successful result.</returns>
    public static RuntimeOperationResult Success(IReadOnlyList<PluginDiagnostic> diagnostics) =>
        new(true, diagnostics);

    /// <summary>
    /// Creates a failed result.
    /// </summary>
    /// <param name="diagnostics">The failure diagnostics.</param>
    /// <returns>A failed result.</returns>
    public static RuntimeOperationResult Failure(params PluginDiagnostic[] diagnostics) =>
        new(false, diagnostics);

    /// <summary>
    /// Creates a failed result.
    /// </summary>
    /// <param name="diagnostics">The failure diagnostics.</param>
    /// <returns>A failed result.</returns>
    public static RuntimeOperationResult Failure(IReadOnlyList<PluginDiagnostic> diagnostics) =>
        new(false, diagnostics);
}
