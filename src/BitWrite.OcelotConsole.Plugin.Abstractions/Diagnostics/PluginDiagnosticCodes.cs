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
    /// A Configuration Plugin Capability does not declare a configuration schema.
    /// </summary>
    public const string MissingConfigurationSchema = "plugin.configuration.schema.missing";

    /// <summary>
    /// A configuration schema scope is missing or not supported.
    /// </summary>
    public const string InvalidConfigurationSchemaScope = "plugin.configuration.schema.scope.invalid";

    /// <summary>
    /// A configuration schema scope does not match the requested scope.
    /// </summary>
    public const string ConfigurationSchemaScopeMismatch = "plugin.configuration.schema.scope.mismatch";

    /// <summary>
    /// A configuration schema version is missing.
    /// </summary>
    public const string MissingConfigurationSchemaVersion = "plugin.configuration.schema.version.missing";

    /// <summary>
    /// A configuration schema is not valid JSON or has an unsupported root shape.
    /// </summary>
    public const string InvalidConfigurationSchema = "plugin.configuration.schema.invalid";

    /// <summary>
    /// A configuration default value is not valid JSON or is not a JSON object.
    /// </summary>
    public const string InvalidConfigurationDefault = "plugin.configuration.default.invalid";

    /// <summary>
    /// A configuration value does not satisfy the Plugin configuration schema.
    /// </summary>
    public const string InvalidConfigurationValue = "plugin.configuration.value.invalid";

    /// <summary>
    /// A Configuration Plugin returned no contribution result.
    /// </summary>
    public const string MissingConfigurationContributionResult = "plugin.configuration.contribution.result.missing";

    /// <summary>
    /// A failed contribution result does not contain an error diagnostic.
    /// </summary>
    public const string MissingContributionFailureDiagnostic = "plugin.configuration.contribution.failure.diagnostic.missing";

    /// <summary>
    /// A successful contribution result contains an error diagnostic.
    /// </summary>
    public const string ContributionSuccessWithErrors = "plugin.configuration.contribution.success.error";

    /// <summary>
    /// A failed contribution result contains contributions that must not be applied.
    /// </summary>
    public const string ContributionFailureWithContributions = "plugin.configuration.contribution.failure.contributions";

    /// <summary>
    /// A contribution result contains a null contribution.
    /// </summary>
    public const string MissingConfigurationContribution = "plugin.configuration.contribution.missing";

    /// <summary>
    /// A configuration contribution key is missing or malformed.
    /// </summary>
    public const string InvalidConfigurationContributionKey = "plugin.configuration.contribution.key.invalid";

    /// <summary>
    /// A configuration contribution value is undefined.
    /// </summary>
    public const string InvalidConfigurationContributionValue = "plugin.configuration.contribution.value.invalid";

    /// <summary>
    /// A configuration contribution merge behavior is missing or not supported.
    /// </summary>
    public const string InvalidConfigurationMergeBehavior = "plugin.configuration.contribution.merge.invalid";

    /// <summary>
    /// A configuration contribution key is declared more than once.
    /// </summary>
    public const string DuplicateConfigurationContribution = "plugin.configuration.contribution.duplicate";

    /// <summary>
    /// Multiple Configuration Plugins contributed incompatible values for the same key.
    /// </summary>
    public const string ConfigurationContributionConflict = "plugin.configuration.contribution.conflict";

    /// <summary>
    /// A Runtime operation returned no result.
    /// </summary>
    public const string MissingRuntimeOperationResult = "plugin.runtime.operation.result.missing";

    /// <summary>
    /// A failed Runtime operation does not contain an error diagnostic.
    /// </summary>
    public const string MissingRuntimeOperationFailureDiagnostic = "plugin.runtime.operation.failure.diagnostic.missing";

    /// <summary>
    /// A successful Runtime operation contains an error diagnostic.
    /// </summary>
    public const string RuntimeOperationSuccessWithErrors = "plugin.runtime.operation.success.error";

    /// <summary>
    /// Runtime Capability registration failed.
    /// </summary>
    public const string RuntimeCapabilityRegistrationFailed = "plugin.runtime.capability.registration.failed";

    /// <summary>
    /// Runtime Capability startup failed.
    /// </summary>
    public const string RuntimeLifecycleStartFailed = "plugin.runtime.lifecycle.start.failed";

    /// <summary>
    /// Runtime Capability shutdown failed.
    /// </summary>
    public const string RuntimeLifecycleStopFailed = "plugin.runtime.lifecycle.stop.failed";

    /// <summary>
    /// A Runtime Capability reported an unhealthy state.
    /// </summary>
    public const string RuntimeHealthUnhealthy = "plugin.runtime.health.unhealthy";

    /// <summary>
    /// On-demand Runtime Capability health evaluation threw or produced no
    /// usable result. The Capability health is reported as Unknown.
    /// </summary>
    public const string RuntimeHealthEvaluationFailed = "plugin.runtime.health.evaluation.failed";

    /// <summary>
    /// On-demand Runtime Capability health evaluation exceeded its bounded
    /// timeout. The Capability health is reported as Unknown.
    /// </summary>
    public const string RuntimeHealthEvaluationTimedOut = "plugin.runtime.health.evaluation.timedout";

    /// <summary>
    /// Gateway inventory collection failed as a whole. No Plugin entries were
    /// produced by the attempt.
    /// </summary>
    public const string RuntimeInventoryCollectionFailed = "plugin.inventory.collection.failed";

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
    /// A Capability dependency reference is missing or malformed.
    /// </summary>
    public const string InvalidCapabilityDependencyReference = "plugin.capability.dependency.reference.invalid";

    /// <summary>
    /// A Capability dependency references the same provider more than once.
    /// </summary>
    public const string DuplicateCapabilityDependency = "plugin.capability.dependency.duplicate";

    /// <summary>
    /// A Capability declares a dependency on itself.
    /// </summary>
    public const string SelfCapabilityDependency = "plugin.capability.dependency.self";

    /// <summary>
    /// A Capability dependency minimum contract version is invalid.
    /// </summary>
    public const string InvalidCapabilityDependencyVersion = "plugin.capability.dependency.version.invalid";

    /// <summary>
    /// A required Capability dependency provider is unavailable.
    /// </summary>
    public const string MissingCapabilityDependency = "plugin.capability.dependency.missing";

    /// <summary>
    /// An optional Capability dependency provider is unavailable.
    /// </summary>
    public const string OptionalCapabilityDependencyMissing = "plugin.capability.dependency.optional.missing";

    /// <summary>
    /// A Capability dependency provider does not satisfy the minimum contract version.
    /// </summary>
    public const string CapabilityDependencyVersionMismatch = "plugin.capability.dependency.version.mismatch";

    /// <summary>
    /// More than one Plugin declares the same Capability identity.
    /// </summary>
    public const string DuplicateCapabilityProvider = "plugin.capability.provider.duplicate";

    /// <summary>
    /// A Capability ordering reference is missing or malformed.
    /// </summary>
    public const string InvalidCapabilityOrderingReference = "plugin.capability.ordering.reference.invalid";

    /// <summary>
    /// A Capability ordering reference is declared more than once.
    /// </summary>
    public const string DuplicateCapabilityOrdering = "plugin.capability.ordering.duplicate";

    /// <summary>
    /// A Capability declares an ordering constraint against itself.
    /// </summary>
    public const string SelfCapabilityOrdering = "plugin.capability.ordering.self";

    /// <summary>
    /// A Capability declares contradictory before and after ordering constraints.
    /// </summary>
    public const string ConflictingCapabilityOrdering = "plugin.capability.ordering.conflict";

    /// <summary>
    /// A Capability ordering target is unavailable.
    /// </summary>
    public const string MissingCapabilityOrderingTarget = "plugin.capability.ordering.target.missing";

    /// <summary>
    /// Capability dependencies and ordering constraints form a cycle.
    /// </summary>
    public const string CapabilityCompositionCycle = "plugin.capability.composition.cycle";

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

    /// <summary>
    /// A Runtime Plugin registration is null or otherwise unusable.
    /// </summary>
    public const string InvalidRuntimePluginRegistration = "plugin.runtime.registration.invalid";

    /// <summary>
    /// The same Plugin ID is registered more than once.
    /// </summary>
    public const string DuplicatePluginId = "plugin.id.duplicate";

    /// <summary>
    /// A required Plugin dependency is not registered with the host.
    /// </summary>
    public const string MissingPluginDependency = "plugin.manifest.dependency.missing";

    /// <summary>
    /// A registered Plugin dependency does not satisfy the declared minimum version.
    /// </summary>
    public const string PluginDependencyVersionMismatch = "plugin.manifest.dependency.version.mismatch";

    /// <summary>
    /// A Runtime Capability implementation is not declared in the Manifest as a
    /// Gateway Runtime Capability.
    /// </summary>
    public const string UndeclaredRuntimeCapability = "plugin.runtime.capability.undeclared";

    /// <summary>
    /// A Manifest declares a Gateway Runtime Capability that has no Runtime
    /// Capability implementation.
    /// </summary>
    public const string MissingRuntimeCapabilityImplementation = "plugin.runtime.capability.implementation.missing";

    /// <summary>
    /// A Runtime Capability registered the same service type more than once.
    /// </summary>
    public const string DuplicateRuntimeService = "plugin.runtime.service.duplicate";

    /// <summary>
    /// A Runtime service registration is unsupported or malformed.
    /// </summary>
    public const string InvalidRuntimeService = "plugin.runtime.service.invalid";

    /// <summary>
    /// A Runtime Capability failed during the configuration phase.
    /// </summary>
    public const string RuntimeConfigureFailed = "plugin.lifecycle.configure.failed";

    /// <summary>
    /// A Runtime Capability failed during the startup phase.
    /// </summary>
    public const string RuntimeStartupFailed = "plugin.lifecycle.start.failed";

    /// <summary>
    /// A Runtime Capability failed during the shutdown phase.
    /// </summary>
    public const string RuntimeShutdownFailed = "plugin.lifecycle.stop.failed";

    /// <summary>
    /// A middleware registration targets a pipeline stage the Gateway host
    /// adapter does not support.
    /// </summary>
    public const string UnsupportedPipelineStage = "plugin.pipeline.stage.unsupported";

    /// <summary>
    /// A registered middleware type does not expose a supported invocation
    /// method for the Gateway host adapter.
    /// </summary>
    public const string InvalidPipelineMiddleware = "plugin.pipeline.middleware.invalid";

    /// <summary>
    /// The same middleware type is declared more than once at the same
    /// pipeline stage.
    /// </summary>
    public const string DuplicatePipelineMiddleware = "plugin.pipeline.middleware.conflict";

    /// <summary>
    /// The Gateway host failed to compose the Runtime middleware pipeline.
    /// </summary>
    public const string PipelineCompositionFailed = "plugin.pipeline.composition.failed";

    /// <summary>
    /// A Runtime Authentication scheme name is declared more than once, or
    /// collides with an already registered native or Runtime scheme.
    /// </summary>
    public const string DuplicateAuthenticationScheme = "plugin.pipeline.scheme.duplicate";

    /// <summary>
    /// A Runtime Authentication handler type does not implement ASP.NET Core's
    /// authentication handler contract.
    /// </summary>
    public const string InvalidAuthenticationHandler = "plugin.pipeline.scheme.handler.invalid";

    /// <summary>
    /// A Runtime Authentication options type is not compatible with ASP.NET
    /// Core's authentication scheme options contract.
    /// </summary>
    public const string InvalidAuthenticationOptions = "plugin.pipeline.scheme.options.invalid";

    /// <summary>
    /// A Delegating Handler declaration is null or otherwise invalid.
    /// </summary>
    public const string InvalidDelegatingHandler = "plugin.pipeline.handler.invalid";

    /// <summary>
    /// A Delegating Handler was contributed during the Runtime Plugin
    /// configuration phase but was never registered with Ocelot, so it has no
    /// runtime effect. Delegating Handlers must be declared through the
    /// pre-Build Gateway registration overload.
    /// </summary>
    public const string UnregisteredDelegatingHandlerContribution = "plugin.pipeline.handler.unregistered";

    /// <summary>
    /// Two Delegating Handler registrations share a type name, which makes
    /// Ocelot's name-based route selection ambiguous.
    /// </summary>
    public const string DuplicateDelegatingHandlerName = "plugin.pipeline.handler.duplicate";

    /// <summary>
    /// A Route-scoped Delegating Handler declaration references a Route that
    /// does not exist in the effective Ocelot configuration.
    /// </summary>
    public const string UnknownDelegatingHandlerRoute = "plugin.pipeline.handler.route.unknown";

    /// <summary>
    /// A Route's configured handler names and the BitWrite-owned handler
    /// declarations do not agree.
    /// </summary>
    public const string DelegatingHandlerRouteMismatch = "plugin.pipeline.handler.route.mismatch";

    /// <summary>
    /// A Gateway-reported inventory payload was structurally invalid and was
    /// not applied. The heartbeat itself may still be accepted.
    /// </summary>
    public const string GatewayInventoryInvalid = "plugin.inventory.invalid";
}
