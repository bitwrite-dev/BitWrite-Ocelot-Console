using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Validates a Runtime registration, startup, or shutdown result.
/// </summary>
/// <remarks>
/// The validator checks result consistency and preserves Plugin/Capability
/// identity in the returned diagnostics. It does not execute the operation.
/// </remarks>
public static class RuntimeOperationResultValidator
{
    /// <summary>
    /// Validates an operation result.
    /// </summary>
    /// <param name="result">The result to validate.</param>
    /// <param name="pluginId">The Plugin identity when known.</param>
    /// <param name="capabilityId">The Capability identity when known.</param>
    /// <param name="stage">The lifecycle stage that produced the result.</param>
    /// <returns>The validation result.</returns>
    public static RuntimeValidationResult Validate(
        RuntimeOperationResult? result,
        PluginId? pluginId = null,
        CapabilityId? capabilityId = null,
        DiagnosticStage stage = DiagnosticStage.Runtime)
    {
        var diagnostics = new List<PluginDiagnostic>();

        if (result is null)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingRuntimeOperationResult,
                "A Runtime operation result is required.",
                pluginId,
                capabilityId,
                stage,
                "operation");

            return new RuntimeValidationResult(diagnostics);
        }

        var hasErrorDiagnostic = result.Diagnostics.Any(
            diagnostic => diagnostic is not null && diagnostic.Severity == DiagnosticSeverity.Error);

        if (!result.Succeeded && !hasErrorDiagnostic)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingRuntimeOperationFailureDiagnostic,
                "A failed Runtime operation must include at least one error diagnostic.",
                pluginId,
                capabilityId,
                stage,
                "operation.diagnostics");
        }

        if (result.Succeeded && hasErrorDiagnostic)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.RuntimeOperationSuccessWithErrors,
                "A successful Runtime operation must not include error diagnostics.",
                pluginId,
                capabilityId,
                stage,
                "operation.diagnostics");
        }

        return new RuntimeValidationResult(diagnostics);
    }

    private static void Add(
        List<PluginDiagnostic> diagnostics,
        string code,
        string message,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        DiagnosticStage stage,
        string path)
    {
        diagnostics.Add(new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            stage,
            message,
            pluginId,
            capabilityId,
            path));
    }
}
