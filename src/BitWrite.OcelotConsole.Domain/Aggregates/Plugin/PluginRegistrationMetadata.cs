namespace BitWrite.OcelotConsole.Domain.Aggregates.Plugin;

/// <summary>
/// The Plugin group recorded with a Control Plane registration.
/// </summary>
public enum PluginRegistrationGroup
{
    Gateway = 1,
    ServiceRoute = 2,
}

public sealed record PluginCompatibilityMetadata(
    string? MinimumBitWriteVersion,
    IReadOnlyList<string> SupportedTargetFrameworks,
    IReadOnlyList<string> SupportedOcelotVersions);

public sealed record PluginDependencyMetadata(
    string PluginId,
    string? MinimumVersion,
    bool IsOptional);

public sealed record PluginDeprecationMetadata(
    bool IsDeprecated,
    string? Reason,
    string? ReplacementPluginId,
    string? RetireAfter);

/// <summary>
/// The validated Manifest metadata stored by the Control Plane registration.
/// </summary>
/// <remarks>
/// This snapshot is independent of the currently loaded discovery catalog. It
/// describes the registered Plugin; it says nothing about package presence on a
/// Gateway Node or Runtime state.
/// </remarks>
public sealed record PluginRegistrationMetadata(
    string ManifestVersion,
    string Name,
    string Version,
    string? Description,
    string? Publisher,
    string? License,
    string? DocumentationUrl,
    string? SourceRepository,
    string? PackageId,
    string? PackageDigest,
    PluginRegistrationGroup Group,
    PluginCompatibilityMetadata Compatibility,
    IReadOnlyList<string> Provides,
    IReadOnlyList<string> Requires,
    IReadOnlyList<PluginDependencyMetadata> Dependencies,
    PluginDeprecationMetadata? Deprecation);
