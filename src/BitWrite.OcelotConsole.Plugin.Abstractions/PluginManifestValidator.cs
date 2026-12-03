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
        ValidateCapabilities(manifest.Capabilities, pluginId, diagnostics);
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
        List<PluginDiagnostic> diagnostics,
        CapabilityId? capabilityId = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(diagnostics, code, message, pluginId, path, capabilityId);
        }
    }

    private static void ValidateOptionalText(
        string? value,
        string code,
        string message,
        PluginId? pluginId,
        string path,
        List<PluginDiagnostic> diagnostics,
        CapabilityId? capabilityId = null)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
        {
            Add(diagnostics, code, message, pluginId, path, capabilityId);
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

    private static void ValidateCapabilities(
        IReadOnlyList<PluginCapabilityDescriptor>? capabilities,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (capabilities is null || capabilities.Count == 0)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingCapabilities,
                "At least one Capability is required.",
                pluginId,
                "capabilities");

            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < capabilities.Count; index++)
        {
            var capability = capabilities[index];
            var basePath = $"capabilities[{index}]";
            var capabilityId = ValidateCapabilityId(capability, basePath, pluginId, diagnostics);

            if (capabilityId is not null && !seen.Add(capabilityId.Value))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateCapabilityId,
                    $"Capability ID '{capabilityId}' is declared more than once.",
                    pluginId,
                    $"{basePath}.id",
                    capabilityId);
            }

            if (capability is not null)
            {
                ValidateCapabilityDescriptor(capability, capabilityId, basePath, pluginId, diagnostics);
            }
        }
    }

    private static CapabilityId? ValidateCapabilityId(
        PluginCapabilityDescriptor? capability,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (capability is null || !CapabilityId.TryCreate(capability.Id, out var capabilityId))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidCapabilityId,
                "A valid Capability ID is required.",
                pluginId,
                $"{basePath}.id");

            return null;
        }

        return capabilityId;
    }

    private static void ValidateCapabilityDescriptor(
        PluginCapabilityDescriptor capability,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        ValidateRequiredText(
            capability.Name,
            PluginDiagnosticCodes.MissingCapabilityName,
            "A Capability name is required.",
            pluginId,
            $"{basePath}.name",
            diagnostics,
            capabilityId);

        ValidateCapabilityType(capability.Type, capabilityId, basePath, pluginId, diagnostics);
        var host = ValidateCapabilityHost(capability.Host, capabilityId, basePath, pluginId, diagnostics);
        ValidateCapabilityContractVersion(capability.ContractVersion, capabilityId, basePath, pluginId, diagnostics);
        ValidateConfigurationRequirement(
            capability.ConfigurationRequirement,
            capability.SupportedConfigurationScopes,
            capabilityId,
            basePath,
            pluginId,
            diagnostics);
        ValidateConfigurationScopes(
            capability.SupportedConfigurationScopes,
            host,
            capabilityId,
            basePath,
            pluginId,
            diagnostics);
        ValidateExecutionScope(capability, capabilityId, basePath, pluginId, diagnostics);
        ValidateHostTypeCombination(capability.Type, host, capabilityId, basePath, pluginId, diagnostics);
        ValidateCapabilityDependencies(
            capability.Dependencies,
            capabilityId,
            basePath,
            pluginId,
            diagnostics);
        ValidateCapabilityOrdering(
            capability.Ordering,
            capabilityId,
            basePath,
            pluginId,
            diagnostics);
    }

    private static void ValidateCapabilityDependencies(
        IReadOnlyList<CapabilityDependency>? dependencies,
        CapabilityId? capabilityId,
        string basePath,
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
            var path = $"{basePath}.dependencies[{index}]";

            if (dependency is null ||
                !TryCreateCapabilityReferenceKey(
                    dependency.Capability,
                    out var providerPluginId,
                    out var providerCapabilityId,
                    out var key))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidCapabilityDependencyReference,
                    "A valid provider Plugin ID and Capability ID are required.",
                    pluginId,
                    $"{path}.capability",
                    capabilityId);

                continue;
            }

            var reference = $"{providerPluginId}/{providerCapabilityId}";

            if (!seen.Add(key))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateCapabilityDependency,
                    $"Capability dependency '{reference}' is declared more than once.",
                    pluginId,
                    $"{path}.capability",
                    capabilityId);
            }

            if (pluginId is not null &&
                capabilityId is not null &&
                string.Equals(providerPluginId.Value, pluginId.Value, StringComparison.Ordinal) &&
                string.Equals(providerCapabilityId.Value, capabilityId.Value, StringComparison.Ordinal))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.SelfCapabilityDependency,
                    "A Capability must not declare a dependency on itself.",
                    pluginId,
                    $"{path}.capability",
                    capabilityId);
            }

            if (!string.IsNullOrWhiteSpace(dependency.MinimumContractVersion) &&
                !SemanticVersion.TryParse(dependency.MinimumContractVersion, out _))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidCapabilityDependencyVersion,
                    "A Capability dependency minimum contract version must be a valid " +
                    "Semantic Versioning 2.0.0 value.",
                    pluginId,
                    $"{path}.minimumContractVersion",
                    capabilityId);
            }
        }
    }

    private static void ValidateCapabilityOrdering(
        CapabilityOrdering? ordering,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (ordering is null)
        {
            return;
        }

        var before = new HashSet<string>(StringComparer.Ordinal);
        var after = new HashSet<string>(StringComparer.Ordinal);

        ValidateCapabilityOrderingReferences(
            ordering.Before,
            "before",
            before,
            after,
            capabilityId,
            basePath,
            pluginId,
            diagnostics);
        ValidateCapabilityOrderingReferences(
            ordering.After,
            "after",
            after,
            before,
            capabilityId,
            basePath,
            pluginId,
            diagnostics);
    }

    private static void ValidateCapabilityOrderingReferences(
        IReadOnlyList<CapabilityReference>? references,
        string listName,
        HashSet<string> current,
        HashSet<string> opposite,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (references is null)
        {
            return;
        }

        for (var index = 0; index < references.Count; index++)
        {
            var path = $"{basePath}.ordering.{listName}[{index}]";

            if (references[index] is null ||
                !TryCreateCapabilityReferenceKey(
                    references[index],
                    out var targetPluginId,
                    out var targetCapabilityId,
                    out var key))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidCapabilityOrderingReference,
                    "A valid target Plugin ID and Capability ID are required.",
                    pluginId,
                    path,
                    capabilityId);

                continue;
            }

            var reference = $"{targetPluginId}/{targetCapabilityId}";

            if (!current.Add(key))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateCapabilityOrdering,
                    $"Capability ordering reference '{reference}' is declared more than once.",
                    pluginId,
                    path,
                    capabilityId);
            }

            if (pluginId is not null &&
                capabilityId is not null &&
                string.Equals(targetPluginId.Value, pluginId.Value, StringComparison.Ordinal) &&
                string.Equals(targetCapabilityId.Value, capabilityId.Value, StringComparison.Ordinal))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.SelfCapabilityOrdering,
                    "A Capability must not declare an ordering constraint against itself.",
                    pluginId,
                    path,
                    capabilityId);
            }

            if (opposite.Contains(key))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.ConflictingCapabilityOrdering,
                    $"Capability ordering references '{reference}' in both before and after constraints.",
                    pluginId,
                    path,
                    capabilityId);
            }
        }
    }

    private static bool TryCreateCapabilityReferenceKey(
        CapabilityReference? reference,
        out PluginId providerPluginId,
        out CapabilityId providerCapabilityId,
        out string key)
    {
        providerPluginId = null!;
        providerCapabilityId = null!;
        key = string.Empty;

        if (reference is null ||
            !PluginId.TryCreate(reference.PluginId, out var pluginId) ||
            !CapabilityId.TryCreate(reference.CapabilityId, out var capabilityId))
        {
            return false;
        }

        providerPluginId = pluginId;
        providerCapabilityId = capabilityId;
        key = CreateCapabilityKey(pluginId, capabilityId);
        return true;
    }

    private static string CreateCapabilityKey(PluginId pluginId, CapabilityId capabilityId) =>
        string.Concat(pluginId.Value, "\u001f", capabilityId.Value);

    private static void ValidateCapabilityType(
        CapabilityType type,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (type == CapabilityType.Unknown || !Enum.IsDefined(typeof(CapabilityType), type))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidCapabilityType,
                "A supported Capability type is required.",
                pluginId,
                $"{basePath}.type",
                capabilityId);
        }
    }

    private static PluginHost? ValidateCapabilityHost(
        PluginHost host,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        var invalidHostBits = (int)host & ~(int)PluginHost.All;

        if (host == PluginHost.None || invalidHostBits != 0)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidCapabilityHost,
                "A Capability must target ControlPlane, GatewayRuntime, or both.",
                pluginId,
                $"{basePath}.host",
                capabilityId);

            return null;
        }

        return host;
    }

    private static void ValidateCapabilityContractVersion(
        string? value,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingCapabilityContractVersion,
                "A Capability contract version is required.",
                pluginId,
                $"{basePath}.contractVersion",
                capabilityId);

            return;
        }

        if (!SemanticVersion.TryParse(value, out _))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidCapabilityContractVersion,
                "The Capability contract version must be a valid Semantic Versioning 2.0.0 value.",
                pluginId,
                $"{basePath}.contractVersion",
                capabilityId);
        }
    }

    private static void ValidateConfigurationRequirement(
        ConfigurationRequirement requirement,
        IReadOnlyList<ConfigurationScope>? scopes,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (requirement == ConfigurationRequirement.Unspecified ||
            !Enum.IsDefined(typeof(ConfigurationRequirement), requirement))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationRequirement,
                "A Capability must declare whether configuration is none, optional, or required.",
                pluginId,
                $"{basePath}.configurationRequirement",
                capabilityId);

            return;
        }

        if (requirement == ConfigurationRequirement.None)
        {
            if (scopes is { Count: > 0 })
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.UnexpectedConfigurationScopes,
                    "A Capability that does not accept configuration must not declare supported scopes.",
                    pluginId,
                    $"{basePath}.supportedConfigurationScopes",
                    capabilityId);
            }

            return;
        }

        if (scopes is null || scopes.Count == 0)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingConfigurationScopes,
                "A Capability that accepts configuration must declare at least one supported scope.",
                pluginId,
                $"{basePath}.supportedConfigurationScopes",
                capabilityId);
        }
    }

    private static void ValidateConfigurationScopes(
        IReadOnlyList<ConfigurationScope>? scopes,
        PluginHost? host,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (scopes is null)
        {
            return;
        }

        var seen = new HashSet<ConfigurationScope>();

        for (var index = 0; index < scopes.Count; index++)
        {
            var scope = scopes[index];
            var path = $"{basePath}.supportedConfigurationScopes[{index}]";

            if (scope == ConfigurationScope.Unspecified ||
                !Enum.IsDefined(typeof(ConfigurationScope), scope))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.InvalidConfigurationScope,
                    "A supported configuration scope is required.",
                    pluginId,
                    path,
                    capabilityId);

                continue;
            }

            if (!seen.Add(scope))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateConfigurationScope,
                    $"Configuration scope '{scope}' is declared more than once.",
                    pluginId,
                    path,
                    capabilityId);
            }

            if (host is not null && !IsConfigurationScopeSupported(scope, host.Value))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.UnsupportedConfigurationScope,
                    $"Configuration scope '{scope}' is not supported by host '{host}'.",
                    pluginId,
                    path,
                    capabilityId);
            }
        }
    }

    private static void ValidateExecutionScope(
        PluginCapabilityDescriptor capability,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        var executionScope = capability.ExecutionScope;

        if (!Enum.IsDefined(typeof(ExecutionScope), executionScope))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidExecutionScope,
                "A supported Capability execution scope is required.",
                pluginId,
                $"{basePath}.executionScope",
                capabilityId);

            return;
        }

        if (capability.Type == CapabilityType.ConfigurationContribution)
        {
            if (executionScope != ExecutionScope.Unspecified)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.UnsupportedExecutionScope,
                    "A ConfigurationContribution Capability must not declare a runtime execution scope.",
                    pluginId,
                    $"{basePath}.executionScope",
                    capabilityId);
            }

            return;
        }

        if (executionScope == ExecutionScope.Unspecified)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidExecutionScope,
                "A runtime Capability must declare an execution scope.",
                pluginId,
                $"{basePath}.executionScope",
                capabilityId);

            return;
        }

        if (capability.Type == CapabilityType.HostedService &&
            executionScope != ExecutionScope.Background)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.UnsupportedExecutionScope,
                "A HostedService Capability must use the Background execution scope.",
                pluginId,
                $"{basePath}.executionScope",
                capabilityId);
        }
    }

    private static void ValidateHostTypeCombination(
        CapabilityType type,
        PluginHost? host,
        CapabilityId? capabilityId,
        string basePath,
        PluginId? pluginId,
        List<PluginDiagnostic> diagnostics)
    {
        if (host is null ||
            type == CapabilityType.Unknown ||
            !Enum.IsDefined(typeof(CapabilityType), type))
        {
            return;
        }

        if (!IsHostSupportedForType(type, host.Value))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.UnsupportedCapabilityHost,
                $"Capability type '{type}' is not supported by host '{host}'.",
                pluginId,
                $"{basePath}.host",
                capabilityId);
        }
    }

    private static bool IsHostSupportedForType(CapabilityType type, PluginHost host) => type switch
    {
        CapabilityType.ConfigurationContribution => host == PluginHost.ControlPlane,
        CapabilityType.Middleware => host == PluginHost.GatewayRuntime,
        CapabilityType.Authentication => host == PluginHost.GatewayRuntime,
        CapabilityType.Authorization => host == PluginHost.GatewayRuntime,
        CapabilityType.DelegatingHandler => host == PluginHost.GatewayRuntime,
        CapabilityType.HostedService => host == PluginHost.GatewayRuntime,
        CapabilityType.Diagnostics => host is PluginHost.ControlPlane or PluginHost.GatewayRuntime or PluginHost.All,
        _ => false,
    };

    private static bool IsConfigurationScopeSupported(ConfigurationScope scope, PluginHost host)
    {
        if (scope == ConfigurationScope.Global)
        {
            return host == PluginHost.ControlPlane;
        }

        return scope is ConfigurationScope.Gateway or ConfigurationScope.Service or ConfigurationScope.Route;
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
        string? path = null,
        CapabilityId? capabilityId = null)
    {
        diagnostics.Add(new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.ManifestValidation,
            message,
            pluginId,
            capabilityId,
            path));
    }
}
