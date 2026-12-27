using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Resolves Manifest candidates from immutable imported package metadata, with
/// the existing local configuration-plugin catalog retained as a fallback.
/// </summary>
public sealed class PluginManifestCatalog : IPluginManifestCatalog
{
    private readonly PluginPackageStore _packages;
    private readonly IConfigurationPluginCatalog _configurationPlugins;

    public PluginManifestCatalog(
        PluginPackageStore packages,
        IConfigurationPluginCatalog configurationPlugins)
    {
        _packages = packages;
        _configurationPlugins = configurationPlugins;
    }

    public async Task<IReadOnlyList<PluginManifest>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var manifests = new Dictionary<string, PluginManifest>(StringComparer.Ordinal);
        var packages = await _packages.ListAsync(null, null, null, cancellationToken);

        foreach (var group in packages.GroupBy(package => package.PluginId, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidates = group
                .Select(package =>
                {
                    if (package.Manifest is null ||
                        !SemanticVersion.TryParse(package.PackageVersion, out var version) ||
                        string.IsNullOrWhiteSpace(package.ContentDigest) ||
                        package.ContentDigest.Length != 64 ||
                        package.ContentDigest.Any(character => !Uri.IsHexDigit(character)) ||
                        !string.Equals(package.Manifest.Id, package.PluginId, StringComparison.Ordinal) ||
                        !string.Equals(package.Manifest.PackageId, package.PackageId, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(package.Manifest.Version, package.PackageVersion, StringComparison.Ordinal) ||
                        !string.Equals(package.Manifest.Group.ToString(), package.Group, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException(
                            $"Imported package metadata for Plugin '{package.PluginId}' is inconsistent.");
                    }

                    return (Package: package, Version: version!);
                })
                .OrderByDescending(candidate => candidate.Version)
                .ToArray();

            var latestVersion = candidates[0].Version;
            var latest = candidates
                .Where(candidate => candidate.Version.CompareTo(latestVersion) == 0)
                .ToArray();

            if (latest.Length != 1)
            {
                throw new InvalidDataException(
                    $"Plugin '{group.Key}' has multiple imported packages with the same version precedence; registration is ambiguous.");
            }

            var manifest = latest[0].Package.Manifest;
            manifest.PackageDigest = latest[0].Package.ContentDigest;
            manifests.Add(group.Key, manifest);
        }

        foreach (var manifest in _configurationPlugins.Manifests)
        {
            if (string.IsNullOrWhiteSpace(manifest.Id))
                continue;

            manifests.TryAdd(manifest.Id, manifest);
        }

        return manifests.Values
            .OrderBy(manifest => manifest.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<PluginManifest?> FindAsync(
        string pluginId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var manifests = await ListAsync(cancellationToken);
        return manifests.FirstOrDefault(manifest =>
            string.Equals(manifest.Id, pluginId, StringComparison.Ordinal));
    }
}
