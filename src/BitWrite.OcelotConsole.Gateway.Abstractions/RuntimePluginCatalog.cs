using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// An immutable catalog of explicitly registered Runtime Plugins.
/// </summary>
/// <remarks>
/// <para>
/// The catalog is built only from compile-time registrations supplied by the
/// host. It never scans directories, enumerates files, or loads assemblies.
/// Plugins are ordered deterministically by ordinal Plugin ID. Plugin
/// dependencies are validated separately and never determine execution order.
/// </para>
/// <para>
/// Construction validates Manifest metadata, duplicate identities, Plugin
/// dependencies, and dependency cycles. Invalid registrations fail with
/// <see cref="RuntimePluginRegistrationException"/> before any catalog is
/// returned.
/// </para>
/// <para>
/// Manifests are defensively snapshotted when the catalog is constructed and
/// copied again on every read. Mutating a plugin-owned Manifest, its nested
/// collections, or a Manifest returned by this catalog cannot change
/// subsequent catalog reads. After construction the catalog is immutable and
/// safe for concurrent reads.
/// </para>
/// </remarks>
public sealed class RuntimePluginCatalog : IRuntimePluginCatalog
{
    private readonly IReadOnlyList<PluginManifest> _manifestSnapshots;
    private readonly IReadOnlyDictionary<string, PluginManifest> _manifestsById;
    private readonly IReadOnlyDictionary<string, IRuntimePlugin> _pluginsById;
    private readonly IReadOnlyDictionary<string, RuntimePluginPackageInfo> _packagesById;

    private RuntimePluginCatalog(
        IReadOnlyList<PluginManifest> manifestSnapshots,
        IReadOnlyList<RuntimePluginPackageInfo> packages,
        IReadOnlyList<IRuntimePlugin> plugins,
        IReadOnlyDictionary<string, PluginManifest> manifestsById,
        IReadOnlyDictionary<string, IRuntimePlugin> pluginsById,
        IReadOnlyDictionary<string, RuntimePluginPackageInfo> packagesById)
    {
        _manifestSnapshots = manifestSnapshots;
        Packages = packages;
        Plugins = plugins;
        _manifestsById = manifestsById;
        _pluginsById = pluginsById;
        _packagesById = packagesById;
    }

    /// <summary>
    /// Gets the active Plugin Manifests ordered by Plugin ID.
    /// </summary>
    /// <remarks>
    /// Each access returns fresh deep copies of the internal Manifest
    /// snapshots, so callers cannot mutate catalog state through the returned
    /// references.
    /// </remarks>
    public IReadOnlyList<PluginManifest> Manifests =>
        Array.AsReadOnly(_manifestSnapshots.Select(SnapshotManifest).ToArray());

    /// <summary>
    /// Gets the package identity and digest metadata for every active Plugin,
    /// ordered by Plugin ID.
    /// </summary>
    public IReadOnlyList<RuntimePluginPackageInfo> Packages { get; }

    /// <summary>
    /// Gets the active Runtime Plugin implementations in deterministic activation
    /// order.
    /// </summary>
    public IReadOnlyList<IRuntimePlugin> Plugins { get; }

    /// <summary>
    /// Builds an immutable catalog from explicit Runtime Plugin registrations.
    /// </summary>
    /// <param name="plugins">The explicitly registered Runtime Plugins.</param>
    /// <returns>The validated, deterministic catalog.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plugins"/> is null.</exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// One or more registrations are invalid, duplicated, incomplete, or do not
    /// satisfy their declared dependencies.
    /// </exception>
    public static RuntimePluginCatalog Create(IEnumerable<IRuntimePlugin> plugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);

        var diagnostics = new List<PluginDiagnostic>();
        var candidates = new List<RuntimePluginCandidate>();

        foreach (var plugin in plugins)
        {
            CollectRegistration(plugin, candidates, diagnostics);
        }

        EnsureNoErrors(diagnostics);

        ValidateUniquePluginIds(candidates, diagnostics);
        EnsureNoErrors(diagnostics);

        ValidatePluginDependencies(candidates, diagnostics);
        ValidateDependencyCycles(candidates, diagnostics);
        EnsureNoErrors(diagnostics);

        // Execution order is ordinal Plugin ID order. Package dependencies are
        // validated above but never determine execution order; the Control Plane
        // will publish the effective order in PE-04.06.
        var ordered = candidates
            .OrderBy(candidate => candidate.PluginId.Value, StringComparer.Ordinal)
            .ToArray();

        return Build(candidates, ordered);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The returned Manifest is a deep copy of the internal snapshot; mutating
    /// it does not affect subsequent reads.
    /// </remarks>
    public bool TryGetManifest(
        PluginId pluginId,
        [NotNullWhen(true)] out PluginManifest? manifest)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        if (_manifestsById.TryGetValue(pluginId.Value, out var snapshot))
        {
            manifest = SnapshotManifest(snapshot);
            return true;
        }

        manifest = null;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetPlugin(
        PluginId pluginId,
        [NotNullWhen(true)] out IRuntimePlugin? plugin)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        return _pluginsById.TryGetValue(pluginId.Value, out plugin);
    }

    /// <summary>
    /// Attempts to find the package metadata for an active Plugin.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="package">The package metadata when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the Plugin is active; otherwise <see langword="false"/>.</returns>
    public bool TryGetPackage(
        PluginId pluginId,
        [NotNullWhen(true)] out RuntimePluginPackageInfo? package)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        return _packagesById.TryGetValue(pluginId.Value, out package);
    }

    private static void CollectRegistration(
        IRuntimePlugin? plugin,
        List<RuntimePluginCandidate> candidates,
        List<PluginDiagnostic> diagnostics)
    {
        if (plugin is null)
        {
            diagnostics.Add(CreateDiagnostic(
                PluginDiagnosticCodes.InvalidRuntimePluginRegistration,
                "A Runtime Plugin registration must not be null."));

            return;
        }

        var manifest = plugin.Manifest;
        var validation = PluginManifestValidator.Validate(manifest);
        diagnostics.AddRange(validation.Diagnostics);

        if (manifest is null || !validation.IsValid)
        {
            return;
        }

        if (PluginId.TryCreate(manifest.Id, out var pluginId))
        {
            candidates.Add(new RuntimePluginCandidate(pluginId, plugin, manifest));
        }
    }

    private static void ValidateUniquePluginIds(
        List<RuntimePluginCandidate> candidates,
        List<PluginDiagnostic> diagnostics)
    {
        var duplicates = candidates
            .GroupBy(candidate => candidate.PluginId.Value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);

        foreach (var group in duplicates)
        {
            foreach (var duplicate in group.Skip(1))
            {
                diagnostics.Add(CreateDiagnostic(
                    PluginDiagnosticCodes.DuplicatePluginId,
                    $"Plugin ID '{group.Key}' is registered more than once (version '{duplicate.Manifest.Version}').",
                    duplicate.PluginId));
            }
        }
    }

    private static void ValidatePluginDependencies(
        List<RuntimePluginCandidate> candidates,
        List<PluginDiagnostic> diagnostics)
    {
        var registeredVersions = new Dictionary<string, SemanticVersion>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (SemanticVersion.TryParse(candidate.Manifest.Version, out var version))
            {
                registeredVersions[candidate.PluginId.Value] = version;
            }
        }

        foreach (var candidate in candidates)
        {
            foreach (var dependency in candidate.Manifest.Dependencies ?? Array.Empty<PluginDependency>())
            {
                if (dependency is null || string.IsNullOrWhiteSpace(dependency.PluginId))
                {
                    continue;
                }

                if (!registeredVersions.TryGetValue(dependency.PluginId, out var installedVersion))
                {
                    if (!dependency.IsOptional)
                    {
                        diagnostics.Add(CreateDiagnostic(
                            PluginDiagnosticCodes.MissingPluginDependency,
                            $"Plugin '{candidate.PluginId}' requires Plugin '{dependency.PluginId}', which is not registered.",
                            candidate.PluginId));
                    }

                    continue;
                }

                if (SemanticVersion.TryParse(dependency.MinimumVersion, out var minimumVersion) &&
                    installedVersion.CompareTo(minimumVersion) < 0)
                {
                    diagnostics.Add(CreateDiagnostic(
                        PluginDiagnosticCodes.PluginDependencyVersionMismatch,
                        $"Plugin '{candidate.PluginId}' requires Plugin '{dependency.PluginId}' version '{minimumVersion}' or later, but version '{installedVersion}' is registered.",
                        candidate.PluginId));
                }
            }
        }
    }

    private static void ValidateDependencyCycles(
        List<RuntimePluginCandidate> candidates,
        List<PluginDiagnostic> diagnostics)
    {
        var byId = candidates.ToDictionary(candidate => candidate.PluginId.Value, StringComparer.Ordinal);
        var state = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var candidate in candidates.OrderBy(c => c.PluginId.Value, StringComparer.Ordinal))
        {
            VisitDependency(candidate, byId, state, diagnostics, []);
        }
    }

    private static void VisitDependency(
        RuntimePluginCandidate candidate,
        IReadOnlyDictionary<string, RuntimePluginCandidate> byId,
        Dictionary<string, int> state,
        List<PluginDiagnostic> diagnostics,
        List<string> path)
    {
        var id = candidate.PluginId.Value;

        if (state.TryGetValue(id, out var current))
        {
            if (current == 2)
            {
                return;
            }

            if (current == 1)
            {
                var cycle = string.Join(" -> ", path.SkipWhile(p => p != id).Append(id));
                diagnostics.Add(CreateDiagnostic(
                    PluginDiagnosticCodes.PluginCompositionCycle,
                    $"Plugin dependencies form a cycle: {cycle}.",
                    candidate.PluginId));
                return;
            }
        }

        state[id] = 1;
        path.Add(id);

        foreach (var dependency in (candidate.Manifest.Dependencies ?? Array.Empty<PluginDependency>())
                     .Where(d => d is not null && !string.IsNullOrWhiteSpace(d.PluginId))
                     .OrderBy(d => d.PluginId, StringComparer.Ordinal))
        {
            if (byId.TryGetValue(dependency.PluginId!, out var dependencyCandidate))
            {
                VisitDependency(dependencyCandidate, byId, state, diagnostics, path);
            }
        }

        path.RemoveAt(path.Count - 1);
        state[id] = 2;
    }

    private static RuntimePluginCatalog Build(
        List<RuntimePluginCandidate> candidates,
        IReadOnlyList<RuntimePluginCandidate> ordered)
    {
        var snapshots = ordered
            .Select(candidate => SnapshotManifest(candidate.Manifest))
            .ToArray();

        var manifestSnapshots = Array.AsReadOnly(snapshots);

        var packages = Array.AsReadOnly(
            snapshots.Select(snapshot => new RuntimePluginPackageInfo(
                PluginId.Create(snapshot.Id!),
                SemanticVersion.Parse(snapshot.Version!),
                snapshot.PackageId,
                snapshot.PackageDigest)).ToArray());

        var manifestsById = new Dictionary<string, PluginManifest>(StringComparer.Ordinal);
        var packagesById = new Dictionary<string, RuntimePluginPackageInfo>(StringComparer.Ordinal);
        var pluginsById = new Dictionary<string, IRuntimePlugin>(StringComparer.Ordinal);
        var orderedPlugins = new List<IRuntimePlugin>(ordered.Count);

        for (var index = 0; index < ordered.Count; index++)
        {
            var candidate = ordered[index];
            manifestsById.Add(candidate.PluginId.Value, snapshots[index]);
            packagesById.Add(candidate.PluginId.Value, packages[index]);
            pluginsById.Add(candidate.PluginId.Value, candidate.Plugin);
            orderedPlugins.Add(candidate.Plugin);
        }

        return new RuntimePluginCatalog(
            manifestSnapshots,
            packages,
            Array.AsReadOnly(orderedPlugins.ToArray()),
            new ReadOnlyDictionary<string, PluginManifest>(manifestsById),
            new ReadOnlyDictionary<string, IRuntimePlugin>(pluginsById),
            new ReadOnlyDictionary<string, RuntimePluginPackageInfo>(packagesById));
    }

    private static PluginManifest SnapshotManifest(PluginManifest manifest) => new()
    {
        ManifestVersion = manifest.ManifestVersion,
        Id = manifest.Id,
        Name = manifest.Name,
        Version = manifest.Version,
        Description = manifest.Description,
        Publisher = manifest.Publisher,
        License = manifest.License,
        DocumentationUrl = manifest.DocumentationUrl,
        SourceRepository = manifest.SourceRepository,
        PackageId = manifest.PackageId,
        PackageDigest = manifest.PackageDigest,
        Compatibility = SnapshotCompatibility(manifest.Compatibility),
        Group = manifest.Group,
        Provides = SnapshotStrings(manifest.Provides),
        Requires = SnapshotStrings(manifest.Requires),
        Dependencies = SnapshotPluginDependencies(manifest.Dependencies),
        Deprecation = SnapshotDeprecation(manifest.Deprecation),
    };

    private static PluginCompatibility? SnapshotCompatibility(PluginCompatibility? compatibility) =>
        compatibility is null
            ? null
            : new PluginCompatibility
            {
                MinimumBitWriteVersion = compatibility.MinimumBitWriteVersion,
                SupportedTargetFrameworks = SnapshotStrings(compatibility.SupportedTargetFrameworks),
                SupportedOcelotVersions = SnapshotStrings(compatibility.SupportedOcelotVersions),
            };

    private static IReadOnlyList<PluginDependency>? SnapshotPluginDependencies(
        IReadOnlyList<PluginDependency>? dependencies) =>
        dependencies is null
            ? null
            : Array.AsReadOnly(dependencies.Select(dependency => new PluginDependency
            {
                PluginId = dependency.PluginId,
                MinimumVersion = dependency.MinimumVersion,
                IsOptional = dependency.IsOptional,
            }).ToArray());

    private static PluginDeprecation? SnapshotDeprecation(PluginDeprecation? deprecation) =>
        deprecation is null
            ? null
            : new PluginDeprecation
            {
                IsDeprecated = deprecation.IsDeprecated,
                Reason = deprecation.Reason,
                ReplacementPluginId = deprecation.ReplacementPluginId,
                RetireAfter = deprecation.RetireAfter,
            };

    private static IReadOnlyList<string>? SnapshotStrings(IReadOnlyList<string>? values) =>
        values is null ? null : Array.AsReadOnly(values.ToArray());

    private static PluginDiagnostic CreateDiagnostic(
        string code,
        string message,
        PluginId? pluginId = null) =>
        new(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.Registration,
            message,
            pluginId);

    private static void EnsureNoErrors(List<PluginDiagnostic> diagnostics)
    {
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            throw new RuntimePluginRegistrationException([.. diagnostics]);
        }
    }

    private sealed record RuntimePluginCandidate(
        PluginId PluginId,
        IRuntimePlugin Plugin,
        PluginManifest Manifest);
}
