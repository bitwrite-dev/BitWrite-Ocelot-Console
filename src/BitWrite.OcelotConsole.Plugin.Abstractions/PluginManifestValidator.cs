using System.Globalization;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Validates Plugin Manifest metadata and returns stable diagnostics.
/// </summary>
/// <remarks>
/// Validation never throws for malformed Manifest values. This lets discovery,
/// publication, and activation surfaces report every problem to an operator
/// instead of failing on the first invalid field.
/// </remarks>
public static class PluginManifestValidator
{
    /// <summary>
    /// Validates a Plugin Manifest.
    /// </summary>
    /// <param name="manifest">The Manifest to validate.</param>
    /// <returns>The validation result, including all discovered diagnostics.</returns>
    public static PluginManifestValidationResult Validate(PluginManifest? manifest)
    {
        var diagnostics = new List<PluginDiagnostic>();

        if (manifest is null)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingManifest,
                "A Plugin Manifest is required.",
                path: "manifest");

            return new PluginManifestValidationResult(diagnostics);
        }

        var pluginId = ValidatePluginId(manifest.Id, diagnostics);
        ValidateManifestVersion(manifest.ManifestVersion, pluginId, diagnostics);
        ValidateRequiredText(
            manifest.Name,
            PluginDiagnosticCodes.MissingPluginName,
            "A Plugin name is required.",
            pluginId,
            "name",
            diagnostics);
        ValidatePackageVersion(manifest.Version, pluginId, diagnostics);
        ValidateOptionalIcon(manifest.Icon, pluginId, diagnostics);
        ValidateRequiredText(
            manifest.Publisher,
            PluginDiagnosticCodes.MissingPublisher,
            "A Plugin publisher is required.",
            pluginId,
            "publisher",
            diagnostics);
        ValidateOptionalText(
            manifest.License,
            PluginDiagnosticCodes.InvalidLicense,
            "The Plugin license metadata must not be empty.",
            pluginId,
            "license",
            diagnostics);
        ValidateOptionalUrl(manifest.DocumentationUrl, "documentationUrl", pluginId, diagnostics);
        ValidateOptionalUrl(manifest.SourceRepository, "sourceRepository", pluginId, diagnostics);
        ValidateOptionalPackageId(manifest.PackageId, pluginId, diagnostics);
        ValidateOptionalText(
            manifest.PackageDigest,
            PluginDiagnosticCodes.InvalidPackageDigest,
            "The Plugin package digest must not be empty.",
            pluginId,
            "packageDigest",
            diagnostics);
        ValidateCompatibility(manifest.Compatibility, pluginId, diagnostics);
        ValidateGroup(manifest.Group, pluginId, diagnostics);
        ValidateProvidesRequires(manifest.Provides, "provides", pluginId, diagnostics);
        ValidateProvidesRequires(manifest.Requires, "requires", pluginId, diagnostics);
        ValidateDependencies(manifest.Dependencies, pluginId, diagnostics);
        ValidateDeprecation(manifest.Deprecation, pluginId, diagnostics);

        return new PluginManifestValidationResult(diagnostics);
    }

    private static PluginId? ValidatePluginId(string? value, List<PluginDiagnostic> diagnostics)
    {
        if (PluginId.TryCreate(value, out var pluginId))
        {
            return pluginId;
        }

        Add(
            diagnostics,
            PluginDiagnosticCodes.InvalidPluginId,
            "A valid Plugin ID is required.",
            path: "id");

        return null;
    }

    private static void ValidateManifestVersion(
        string? value,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingManifestVersion,
                "A Manifest schema version is required.",
                pluginId,
                "manifestVersion");

            return;
        }

        if (!PluginManifestSchemaVersion.TryParse(value, out var version))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidManifestVersion,
                "The Manifest schema version must use the '<major>.<minor>' format.",
                pluginId,
                "manifestVersion");

            return;
        }

        if (!version.IsSupported)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.UnsupportedManifestVersion,
                $"Manifest schema version '{version}' is not supported. " +
                $"Supported version: '{PluginManifestSchemaVersion.Current}'.",
                pluginId,
                "manifestVersion");
        }
    }

    private static void ValidatePackageVersion(
        string? value,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingPackageVersion,
                "A Plugin package version is required.",
                pluginId,
                "version");

            return;
        }

        if (!SemanticVersion.TryParse(value, out _))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidPackageVersion,
                "The Plugin package version must be a valid Semantic Versioning 2.0.0 value.",
                pluginId,
                "version");
        }
    }

    private static void ValidateRequiredText(
        string? value,
        string code,
        string message,
        PluginId? pluginId,
        string path,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(diagnostics, code, message, pluginId, path);
        }
    }

    private static void ValidateOptionalText(
        string? value,
        string code,
        string message,
        PluginId? pluginId,
        string path,
        List<PluginDiagnostic> diagnostics)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
        {
            Add(diagnostics, code, message, pluginId, path);
        }
    }

    private static void ValidateOptionalUrl(
        string? value,
        string path,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidManifestUrl,
                $"The Manifest value at '{path}' must be an absolute HTTP or HTTPS URL.",
                pluginId,
                path);
        }
    }

    private static void ValidateOptionalIcon(
        string? value,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (value is null)
        {
            return;
        }

        var valid = value.Length is > 0 and <= 64 &&
                    value[0] is >= 'a' and <= 'z' &&
                    value[^1] is >= 'a' and <= 'z' or >= '0' and <= '9' &&
                    value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') &&
                    !value.Contains("--", StringComparison.Ordinal);

        if (!valid)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidPluginIcon,
                "The Plugin icon must be a lowercase kebab-case Lucide icon name.",
                pluginId,
                "icon");
        }
    }

    private static void ValidateOptionalPackageId(
        string? value,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!ContractIdentifier.IsValid(value))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidPackageId,
                "The Plugin package ID is malformed.",
                pluginId,
                "packageId");
        }
    }

    private static void ValidateCompatibility(
        PluginCompatibility? compatibility,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (compatibility is null)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingCompatibility,
                "A Plugin compatibility declaration is required.",
                pluginId,
                "compatibility");

            return;
        }

        ValidateBitWriteVersion(compatibility.MinimumBitWriteVersion, pluginId, diagnostics);
        ValidateTargetFrameworks(compatibility.SupportedTargetFrameworks, pluginId, diagnostics);
        ValidateOcelotVersions(compatibility.SupportedOcelotVersions, pluginId, diagnostics);
    }

    private static void ValidateBitWriteVersion(
        string? value,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingBitWriteVersion,
                "A minimum BitWrite version is required.",
                pluginId,
                "compatibility.minimumBitWriteVersion");

            return;
        }

        if (!SemanticVersion.TryParse(value, out _))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidBitWriteVersion,
                "The minimum BitWrite version must be a valid Semantic Versioning 2.0.0 value.",
                pluginId,
                "compatibility.minimumBitWriteVersion");
        }
    }

    private static void ValidateTargetFrameworks(
        IReadOnlyList<string>? frameworks,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (frameworks is null || frameworks.Count == 0)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingTargetFrameworks,
                "At least one supported target framework is required.",
                pluginId,
                "compatibility.supportedTargetFrameworks");

            return;
        }

        for (var index = 0; index < frameworks.Count; index++)
        {
            if (!IsTargetFramework(frameworks[index]))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidTargetFramework,
                    "A supported target framework must use the 'net<version>' form.",
                    pluginId,
                    $"compatibility.supportedTargetFrameworks[{index}]");
            }
        }
    }

    private static void ValidateOcelotVersions(
        IReadOnlyList<string>? versions,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (versions is null || versions.Count == 0)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingOcelotVersions,
                "At least one supported Ocelot version is required.",
                pluginId,
                "compatibility.supportedOcelotVersions");

            return;
        }

        for (var index = 0; index < versions.Count; index++)
        {
            if (!SemanticVersion.TryParse(versions[index], out _))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidOcelotVersion,
                    "A supported Ocelot version must be a valid Semantic Versioning 2.0.0 value.",
                    pluginId,
                    $"compatibility.supportedOcelotVersions[{index}]");
            }
        }
    }

    private static void ValidateGroup(
        PluginGroup group,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (group is not (PluginGroup.Gateway or PluginGroup.ServiceRoute))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidPluginGroup,
                "The Plugin group must be either 'Gateway' or 'ServiceRoute'.",
                pluginId,
                "group");
        }
    }

    private static void ValidateProvidesRequires(
        IReadOnlyList<string>? values,
        string path,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (values is null)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];

            if (string.IsNullOrWhiteSpace(value))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidRuntimeDeclaration,
                    $"A '{path}' declaration must not be empty.",
                    pluginId,
                    $"{path}[{index}]");
            }
            else if (!seen.Add(value))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateRuntimeDeclaration,
                    $"The '{path}' declaration '{value}' is listed more than once.",
                    pluginId,
                    $"{path}[{index}]");
            }
        }
    }

    private static void ValidateDependencies(
        IReadOnlyList<PluginDependency>? dependencies,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (dependencies is null)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < dependencies.Count; index++)
        {
            var dependency = dependencies[index];
            var path = $"dependencies[{index}].pluginId";

            PluginId? dependencyId = null;

            if (dependency is null || !PluginId.TryCreate(dependency.PluginId, out dependencyId))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidDependencyPluginId,
                    "A valid dependency Plugin ID is required.",
                    pluginId,
                    path);
            }
            else
            {
                if (!seen.Add(dependencyId.Value))
                {
                    Add(
                        diagnostics,
                        PluginDiagnosticCodes.DuplicateDependencyId,
                        $"Dependency Plugin ID '{dependencyId}' is declared more than once.",
                        pluginId,
                        path);
                }

                if (pluginId is not null &&
                    string.Equals(dependencyId.Value, pluginId.Value, StringComparison.Ordinal))
                {
                    Add(
                        diagnostics,
                        PluginDiagnosticCodes.SelfDependency,
                        "A Plugin must not declare a dependency on itself.",
                        pluginId,
                        path);
                }
            }

            if (dependency is not null &&
                !string.IsNullOrWhiteSpace(dependency.MinimumVersion) &&
                !SemanticVersion.TryParse(dependency.MinimumVersion, out _))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidDependencyVersion,
                    "A dependency minimum version must be a valid Semantic Versioning 2.0.0 value.",
                    pluginId,
                    $"dependencies[{index}].minimumVersion");
            }
        }
    }

    private static void ValidateDeprecation(
        PluginDeprecation? deprecation,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (deprecation is null)
        {
            return;
        }

        if (deprecation.IsDeprecated && string.IsNullOrWhiteSpace(deprecation.Reason))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingDeprecationReason,
                "A deprecated Plugin must declare a deprecation reason.",
                pluginId,
                "deprecation.reason");
        }

        if (!string.IsNullOrWhiteSpace(deprecation.ReplacementPluginId) &&
            !PluginId.TryCreate(deprecation.ReplacementPluginId, out _))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidReplacementPluginId,
                "A replacement Plugin ID must be a valid Plugin ID.",
                pluginId,
                "deprecation.replacementPluginId");
        }

        if (!string.IsNullOrWhiteSpace(deprecation.RetireAfter) &&
            !DateTimeOffset.TryParse(
                deprecation.RetireAfter,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out _))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidRetirementDate,
                "A retirement timestamp must be a valid ISO 8601 date and time.",
                pluginId,
                "deprecation.retireAfter");
        }
    }

    private static bool IsTargetFramework(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !value.StartsWith("net", StringComparison.Ordinal) ||
            value.Length < 4)
        {
            return false;
        }

        return char.IsAsciiDigit(value[3]);
    }

    private static void Add(
        List<PluginDiagnostic> diagnostics,
        string code,
        string message,
        PluginId? pluginId = null,
        string? path = null)
    {
        diagnostics.Add(new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.ManifestValidation,
            message,
            pluginId,
            path));
    }
}
