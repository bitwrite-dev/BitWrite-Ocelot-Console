using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using NuGet.Versioning;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Combines source-discovered configuration Plugins with imported Runtime
/// package Manifests. Package discovery reads metadata only; it never loads
/// package assemblies into the Control Plane process.
/// </summary>
public sealed class PluginManifestCatalog(
    IConfigurationPluginCatalog configurationCatalog,
    PluginPackageStore packages) : IPluginManifestCatalog
{
    public async Task<PluginDiscoveryResult> GetDiscoveryAsync(CancellationToken cancellationToken = default)
    {
        var packageMetadata = await packages.ListAsync(cancellationToken);
        var packageEntries = packageMetadata
            .GroupBy(item => item.PluginId, StringComparer.Ordinal)
            .Select(group => group
                .OrderBy(item => NuGetVersion.Parse(item.PackageVersion), VersionComparer.VersionRelease)
                .Last())
            .Select(item => new PluginDiscoveryEntry(
                item.Manifest with { PackageDigest = item.ContentDigest },
                null,
                PluginDiscoveryState.Available,
                Array.Empty<BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics.PluginDiagnostic>()))
            .ToArray();

        var packageIds = packageEntries
            .Select(entry => entry.PluginId)
            .Where(id => id is not null)
            .ToHashSet(StringComparer.Ordinal);

        var configurationEntries = configurationCatalog.Discovery.Entries
            .Where(entry => entry.State != PluginDiscoveryState.Available ||
                !packageIds.Contains(entry.PluginId))
            .ToArray();

        return new PluginDiscoveryResult(
            configurationEntries.Concat(packageEntries)
                .OrderBy(entry => entry.PluginId ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(entry => entry.State)
                .ToArray(),
            configurationCatalog.Discovery.Diagnostics);
    }

    public async Task<PluginManifest?> FindAsync(
        string pluginId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var package = (await packages.ListAsync(pluginId, null, null, cancellationToken))
            .Select(item => item.Manifest with { PackageDigest = item.ContentDigest })
            .OrderBy(item => NuGetVersion.Parse(item.Version!), VersionComparer.VersionRelease)
            .LastOrDefault();

        return package ?? configurationCatalog.Find(pluginId)?.Manifest;
    }
}
