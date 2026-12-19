using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public static class PluginRegistrationMapper
{
    public static PluginRegistrationMetadata FromManifest(PluginManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        return new PluginRegistrationMetadata(
            manifest.ManifestVersion ?? string.Empty,
            manifest.Name ?? string.Empty,
            manifest.Version ?? string.Empty,
            manifest.Description,
            manifest.Publisher,
            manifest.License,
            manifest.DocumentationUrl,
            manifest.SourceRepository,
            manifest.PackageId,
            manifest.PackageDigest,
            manifest.Group == PluginGroup.Gateway
                ? PluginRegistrationGroup.Gateway
                : PluginRegistrationGroup.ServiceRoute,
            new PluginCompatibilityMetadata(
                manifest.Compatibility?.MinimumBitWriteVersion,
                manifest.Compatibility?.SupportedTargetFrameworks?.ToArray() ?? [],
                manifest.Compatibility?.SupportedOcelotVersions?.ToArray() ?? []),
            manifest.Provides?.ToArray() ?? [],
            manifest.Requires?.ToArray() ?? [],
            manifest.Dependencies?
                .Select(dependency => new PluginDependencyMetadata(
                    dependency.PluginId ?? string.Empty,
                    dependency.MinimumVersion,
                    dependency.IsOptional))
                .ToArray() ?? [],
            manifest.Deprecation is null
                ? null
                : new PluginDeprecationMetadata(
                    manifest.Deprecation.IsDeprecated,
                    manifest.Deprecation.Reason,
                    manifest.Deprecation.ReplacementPluginId,
                    manifest.Deprecation.RetireAfter));
    }
}
