using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Validates a Configuration Capability contribution result before it is applied.
/// </summary>
/// <remarks>
/// The validator checks result consistency, contribution keys, contribution
/// payloads, merge behavior, and duplicate keys. It does not map keys to Ocelot
/// output; the Control Plane adapter performs that version-specific step.
/// </remarks>
public static class ConfigurationContributionResultValidator
{
    /// <summary>
    /// Validates a contribution result.
    /// </summary>
    /// <param name="result">The result to validate.</param>
    /// <param name="context">The contribution context when known.</param>
    /// <returns>The validation result.</returns>
    public static ConfigurationValidationResult Validate(
        ConfigurationContributionResult? result,
        ConfigurationContributionContext? context = null)
    {
        var diagnostics = new List<PluginDiagnostic>();
        var pluginId = context?.PluginId;
        var capabilityId = context?.CapabilityId;

        if (result is null)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingConfigurationContributionResult,
                "A contribution result is required.",
                pluginId,
                capabilityId,
                "contribution");

            return new ConfigurationValidationResult(diagnostics);
        }

        var hasErrorDiagnostic = result.Diagnostics.Any(
            diagnostic => diagnostic is not null && diagnostic.Severity == DiagnosticSeverity.Error);

        if (!result.Succeeded)
        {
            if (!hasErrorDiagnostic)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.MissingContributionFailureDiagnostic,
                    "A failed contribution result must include at least one error diagnostic.",
                    pluginId,
                    capabilityId,
                    "contribution.diagnostics");
            }

            if (result.Contributions.Count > 0)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.ContributionFailureWithContributions,
                    "A failed contribution result must not include contributions.",
                    pluginId,
                    capabilityId,
                    "contribution.contributions");
            }
        }
        else if (hasErrorDiagnostic)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.ContributionSuccessWithErrors,
                "A successful contribution result must not include error diagnostics.",
                pluginId,
                capabilityId,
                "contribution.diagnostics");
        }

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < result.Contributions.Count; index++)
        {
            var contribution = result.Contributions[index];
            var basePath = $"contribution.contributions[{index}]";

            if (contribution is null)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.MissingConfigurationContribution,
                    "A contribution entry is required.",
                    pluginId,
                    capabilityId,
                    basePath);

                continue;
            }

            if (contribution.Key is null)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidConfigurationContributionKey,
                    "A valid contribution key is required.",
                    pluginId,
                    capabilityId,
                    $"{basePath}.key");
            }
            else if (!seenKeys.Add(contribution.Key.Value))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateConfigurationContribution,
                    $"Contribution key '{contribution.Key}' is declared more than once.",
                    pluginId,
                    capabilityId,
                    $"{basePath}.key");
            }

            if (contribution.Value.ValueKind == JsonValueKind.Undefined)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidConfigurationContributionValue,
                    "A contribution value is required.",
                    pluginId,
                    capabilityId,
                    $"{basePath}.value");
            }

            if (!Enum.IsDefined(typeof(ConfigurationMergeBehavior), contribution.MergeBehavior))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidConfigurationMergeBehavior,
                    "A supported contribution merge behavior is required.",
                    pluginId,
                    capabilityId,
                    $"{basePath}.mergeBehavior");
            }
        }

        return new ConfigurationValidationResult(diagnostics);
    }

    private static void Add(
        List<PluginDiagnostic> diagnostics,
        string code,
        string message,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        string path)
    {
        diagnostics.Add(new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.ConfigurationValidation,
            message,
            pluginId,
            capabilityId,
            path));
    }
}
