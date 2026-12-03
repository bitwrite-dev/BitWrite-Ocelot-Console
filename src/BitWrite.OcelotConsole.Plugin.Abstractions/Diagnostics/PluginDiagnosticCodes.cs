namespace BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

/// <summary>
/// Stable diagnostic codes produced by the Plugin abstractions.
/// </summary>
/// <remarks>
/// Codes are part of the public contract and must not be renamed without a
/// deprecation cycle. Human-readable messages may change; consumers should
/// branch on the code, not on the message text.
/// </remarks>
public static class PluginDiagnosticCodes
{
    /// <summary>
    /// A Plugin ID is missing, malformed, or outside the supported length.
    /// </summary>
    public const string InvalidPluginId = "plugin.id.invalid";

    /// <summary>
    /// A Capability ID is missing, malformed, or outside the supported length.
    /// </summary>
    public const string InvalidCapabilityId = "plugin.capability.id.invalid";

    /// <summary>
    /// A version value is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidSemanticVersion = "plugin.version.invalid";

    /// <summary>
    /// A Plugin Manifest is missing.
    /// </summary>
    public const string MissingManifest = "plugin.manifest.missing";

    /// <summary>
    /// The Manifest schema version is missing.
    /// </summary>
    public const string MissingManifestVersion = "plugin.manifest.schemaVersion.missing";

    /// <summary>
    /// The Manifest schema version is not in the required <c>major.minor</c> form.
    /// </summary>
    public const string InvalidManifestVersion = "plugin.manifest.schemaVersion.invalid";

    /// <summary>
    /// The Manifest schema version is valid but is not supported by this host.
    /// </summary>
    public const string UnsupportedManifestVersion = "plugin.manifest.schemaVersion.unsupported";

    /// <summary>
    /// The Plugin name is missing.
    /// </summary>
    public const string MissingPluginName = "plugin.manifest.name.missing";

    /// <summary>
    /// The Plugin package version is missing.
    /// </summary>
    public const string MissingPackageVersion = "plugin.manifest.packageVersion.missing";

    /// <summary>
    /// The Plugin package version is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidPackageVersion = "plugin.manifest.packageVersion.invalid";

    /// <summary>
    /// The Plugin publisher is missing.
    /// </summary>
    public const string MissingPublisher = "plugin.manifest.publisher.missing";

    /// <summary>
    /// The Plugin license metadata is present but empty.
    /// </summary>
    public const string InvalidLicense = "plugin.manifest.license.invalid";

    /// <summary>
    /// A Manifest URL is not an absolute HTTP or HTTPS URL.
    /// </summary>
    public const string InvalidManifestUrl = "plugin.manifest.url.invalid";

    /// <summary>
    /// The Plugin package ID is malformed.
    /// </summary>
    public const string InvalidPackageId = "plugin.manifest.packageId.invalid";

    /// <summary>
    /// The Plugin package digest is present but empty.
    /// </summary>
    public const string InvalidPackageDigest = "plugin.manifest.packageDigest.invalid";

    /// <summary>
    /// The Plugin compatibility declaration is missing.
    /// </summary>
    public const string MissingCompatibility = "plugin.manifest.compatibility.missing";

    /// <summary>
    /// The minimum BitWrite version is missing.
    /// </summary>
    public const string MissingBitWriteVersion = "plugin.manifest.compatibility.bitwrite.missing";

    /// <summary>
    /// The minimum BitWrite version is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidBitWriteVersion = "plugin.manifest.compatibility.bitwrite.invalid";

    /// <summary>
    /// No supported target frameworks are declared.
    /// </summary>
    public const string MissingTargetFrameworks = "plugin.manifest.compatibility.framework.missing";

    /// <summary>
    /// A supported target framework is malformed.
    /// </summary>
    public const string InvalidTargetFramework = "plugin.manifest.compatibility.framework.invalid";

    /// <summary>
    /// No supported Ocelot versions are declared.
    /// </summary>
    public const string MissingOcelotVersions = "plugin.manifest.compatibility.ocelot.missing";

    /// <summary>
    /// A supported Ocelot version is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidOcelotVersion = "plugin.manifest.compatibility.ocelot.invalid";

    /// <summary>
    /// No Capabilities are declared.
    /// </summary>
    public const string MissingCapabilities = "plugin.manifest.capabilities.missing";

    /// <summary>
    /// A Capability ID is declared more than once in the Manifest.
    /// </summary>
    public const string DuplicateCapabilityId = "plugin.manifest.capability.duplicate";

    /// <summary>
    /// A Capability name is missing.
    /// </summary>
    public const string MissingCapabilityName = "plugin.capability.name.missing";

    /// <summary>
    /// A Capability type is missing or not supported.
    /// </summary>
    public const string InvalidCapabilityType = "plugin.capability.type.invalid";

    /// <summary>
    /// A Capability host is missing or contains unsupported host flags.
    /// </summary>
    public const string InvalidCapabilityHost = "plugin.capability.host.invalid";

    /// <summary>
    /// A Capability type is not supported by its declared host.
    /// </summary>
    public const string UnsupportedCapabilityHost = "plugin.capability.host.unsupported";

    /// <summary>
    /// A Capability contract version is missing.
    /// </summary>
    public const string MissingCapabilityContractVersion = "plugin.capability.contractVersion.missing";

    /// <summary>
    /// A Capability contract version is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidCapabilityContractVersion = "plugin.capability.contractVersion.invalid";

    /// <summary>
    /// A Capability configuration requirement is missing or not supported.
    /// </summary>
    public const string InvalidConfigurationRequirement = "plugin.capability.configuration.requirement.invalid";

    /// <summary>
    /// A Capability that accepts configuration does not declare a supported scope.
    /// </summary>
    public const string MissingConfigurationScopes = "plugin.capability.configuration.scopes.missing";

    /// <summary>
    /// A Capability that does not accept configuration declares supported scopes.
    /// </summary>
    public const string UnexpectedConfigurationScopes = "plugin.capability.configuration.scopes.unexpected";

    /// <summary>
    /// A Capability configuration scope is missing or not supported.
    /// </summary>
    public const string InvalidConfigurationScope = "plugin.capability.configuration.scope.invalid";

    /// <summary>
    /// A Capability configuration scope is declared more than once.
    /// </summary>
    public const string DuplicateConfigurationScope = "plugin.capability.configuration.scope.duplicate";

    /// <summary>
    /// A Capability configuration scope is not supported by its declared host.
    /// </summary>
    public const string UnsupportedConfigurationScope = "plugin.capability.configuration.scope.unsupported";

    /// <summary>
    /// A Capability execution scope is missing or not supported.
    /// </summary>
    public const string InvalidExecutionScope = "plugin.capability.executionScope.invalid";

    /// <summary>
    /// A Capability execution scope is not supported by its type.
    /// </summary>
    public const string UnsupportedExecutionScope = "plugin.capability.executionScope.unsupported";

    /// <summary>
    /// A dependency Plugin ID is missing or malformed.
    /// </summary>
    public const string InvalidDependencyPluginId = "plugin.manifest.dependency.id.invalid";

    /// <summary>
    /// A dependency Plugin ID is declared more than once in the Manifest.
    /// </summary>
    public const string DuplicateDependencyId = "plugin.manifest.dependency.duplicate";

    /// <summary>
    /// A Plugin declares a dependency on itself.
    /// </summary>
    public const string SelfDependency = "plugin.manifest.dependency.self";

    /// <summary>
    /// A dependency minimum version is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidDependencyVersion = "plugin.manifest.dependency.version.invalid";

    /// <summary>
    /// A deprecated Plugin does not declare a deprecation reason.
    /// </summary>
    public const string MissingDeprecationReason = "plugin.manifest.deprecation.reason.missing";

    /// <summary>
    /// A replacement Plugin ID is malformed.
    /// </summary>
    public const string InvalidReplacementPluginId = "plugin.manifest.deprecation.replacement.invalid";

    /// <summary>
    /// A retirement timestamp is not a valid ISO 8601 date and time.
    /// </summary>
    public const string InvalidRetirementDate = "plugin.manifest.deprecation.retireAfter.invalid";
}
