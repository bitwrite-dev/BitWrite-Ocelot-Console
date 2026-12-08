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
/// Plugins are ordered by Plugin ID using ordinal comparison so the catalog is
/// deterministic regardless of registration order.
/// </para>
/// <para>
/// Construction validates Manifest metadata, registration completeness,
/// duplicate identities, and Plugin dependencies. Invalid registrations fail
/// with <see cref="RuntimePluginRegistrationException"/> before any catalog is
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
    private readonly IReadOnlyDictionary<(string PluginId, string CapabilityId), IRuntimeCapability> _capabilitiesByCompositeId;
    private readonly IReadOnlyDictionary<string, RuntimePluginPackageInfo> _packagesById;
    private readonly CapabilityDependencyValidationResult? _capabilityComposition;

    private RuntimePluginCatalog(
        IReadOnlyList<PluginManifest> manifestSnapshots,
        IReadOnlyList<RuntimePluginPackageInfo> packages,
        IReadOnlyDictionary<string, PluginManifest> manifestsById,
        IReadOnlyDictionary<(string PluginId, string CapabilityId), IRuntimeCapability> capabilitiesByCompositeId,
        IReadOnlyDictionary<string, RuntimePluginPackageInfo> packagesById,
        CapabilityDependencyValidationResult? capabilityComposition)
    {
        _manifestSnapshots = manifestSnapshots;
        Packages = packages;
        _manifestsById = manifestsById;
        _capabilitiesByCompositeId = capabilitiesByCompositeId;
        _packagesById = packagesById;
        _capabilityComposition = capabilityComposition;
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
    /// Gets the validated Capability composition result.
    /// </summary>
    public CapabilityDependencyValidationResult? CapabilityComposition => _capabilityComposition;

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
        ValidateUniqueRuntimeCapabilityIds(candidates, diagnostics);

        var compositionResult = ValidateCapabilityComposition(candidates, diagnostics);
        EnsureNoErrors(diagnostics);

        return Build(candidates, compositionResult);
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
    public bool TryGetCapability(
        PluginId pluginId,
        CapabilityId capabilityId,
        [NotNullWhen(true)] out IRuntimeCapability? capability)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(capabilityId);

        return _capabilitiesByCompositeId.TryGetValue((pluginId.Value, capabilityId.Value), out capability);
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

        ValidateImplementation(plugin, manifest, diagnostics);

        if (PluginId.TryCreate(manifest.Id, out var pluginId))
        {
            candidates.Add(new RuntimePluginCandidate(pluginId, plugin, manifest));
        }
    }

    private static void ValidateImplementation(
        IRuntimePlugin plugin,
        PluginManifest manifest,
        List<PluginDiagnostic> diagnostics)
    {
        var pluginId = PluginId.TryCreate(manifest.Id, out var parsedId) ? parsedId : null;

        var declaredGatewayCapabilityIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var descriptor in manifest.Capabilities ?? Array.Empty<PluginCapabilityDescriptor>())
        {
            if (descriptor is not null &&
                CapabilityId.TryCreate(descriptor.Id, out var declaredId) &&
                (descriptor.Host & PluginHost.GatewayRuntime) != 0)
            {
                declaredGatewayCapabilityIds.Add(declaredId.Value);
            }
        }

        if (plugin.RuntimeCapabilities is null)
        {
            diagnostics.Add(CreateDiagnostic(
                PluginDiagnosticCodes.InvalidRuntimePluginRegistration,
                $"Plugin '{pluginId}' returned a null Runtime Capability collection.",
                pluginId));

            return;
        }

        var implementedCapabilityIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var capability in plugin.RuntimeCapabilities)
        {
            if (capability?.Id is null)
            {
                diagnostics.Add(CreateDiagnostic(
                    PluginDiagnosticCodes.InvalidRuntimePluginRegistration,
                    $"Plugin '{pluginId}' registered a Runtime Capability with a missing identity.",
                    pluginId));

                continue;
            }

            if (!implementedCapabilityIds.Add(capability.Id.Value))
            {
                diagnostics.Add(CreateDiagnostic(
                    PluginDiagnosticCodes.DuplicateCapabilityId,
                    $"Plugin '{pluginId}' registers Runtime Capability '{capability.Id}' more than once.",
                    pluginId,
                    capability.Id));

                continue;
            }

            if (!declaredGatewayCapabilityIds.Contains(capability.Id.Value))
            {
                diagnostics.Add(CreateDiagnostic(
                    PluginDiagnosticCodes.UndeclaredRuntimeCapability,
                    $"Runtime Capability '{capability.Id}' of Plugin '{pluginId}' is not declared in the Manifest as a Gateway Runtime Capability.",
                    pluginId,
                    capability.Id));
            }
        }

        foreach (var declaredId in declaredGatewayCapabilityIds.OrderBy(
                     value => value,
                     StringComparer.Ordinal))
        {
            if (!implementedCapabilityIds.Contains(declaredId))
            {
                diagnostics.Add(CreateDiagnostic(
                    PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation,
                    $"Manifest declares Gateway Runtime Capability '{declaredId}' for Plugin '{pluginId}', but no Runtime Capability implementation is registered.",
                    pluginId,
                    CapabilityId.Create(declaredId)));
            }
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

    private static void ValidateUniqueRuntimeCapabilityIds(
        List<RuntimePluginCandidate> candidates,
        List<PluginDiagnostic> diagnostics)
    {
        var owners = new Dictionary<(string PluginId, string CapabilityId), PluginId>();

        foreach (var candidate in candidates)
        {
            foreach (var capability in candidate.Plugin.RuntimeCapabilities)
            {
                if (capability?.Id is null)
                {
                    continue;
                }

                var compositeKey = (candidate.PluginId.Value, capability.Id.Value);

                if (!owners.TryAdd(compositeKey, candidate.PluginId))
                {
                    diagnostics.Add(CreateDiagnostic(
                        PluginDiagnosticCodes.DuplicateCapabilityId,
                        $"Plugin '{candidate.PluginId}' registers Runtime Capability '{capability.Id}' more than once.",
                        candidate.PluginId,
                        capability.Id));
                }
            }
        }
    }

    private static CapabilityDependencyValidationResult ValidateCapabilityComposition(
        List<RuntimePluginCandidate> candidates,
        List<PluginDiagnostic> diagnostics)
    {
        var result = CapabilityDependencyValidator.Validate(
            candidates.Select(candidate => candidate.Manifest));

        diagnostics.AddRange(
            result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        return result;
    }

    private static RuntimePluginCatalog Build(
        List<RuntimePluginCandidate> candidates,
        CapabilityDependencyValidationResult compositionResult)
    {
        var ordered = candidates
            .OrderBy(candidate => candidate.PluginId.Value, StringComparer.Ordinal)
            .ToArray();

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
        var capabilitiesByCompositeId = new Dictionary<(string PluginId, string CapabilityId), IRuntimeCapability>();

        for (var index = 0; index < ordered.Length; index++)
        {
            var candidate = ordered[index];
            manifestsById.Add(candidate.PluginId.Value, snapshots[index]);
            packagesById.Add(candidate.PluginId.Value, packages[index]);

            foreach (var capability in candidate.Plugin.RuntimeCapabilities.OrderBy(
                         capability => capability.Id.Value,
                         StringComparer.Ordinal))
            {
                capabilitiesByCompositeId.TryAdd((candidate.PluginId.Value, capability.Id.Value), capability);
            }
        }

        return new RuntimePluginCatalog(
            manifestSnapshots,
            packages,
            new ReadOnlyDictionary<string, PluginManifest>(manifestsById),
            new ReadOnlyDictionary<(string PluginId, string CapabilityId), IRuntimeCapability>(capabilitiesByCompositeId),
            new ReadOnlyDictionary<string, RuntimePluginPackageInfo>(packagesById),
            compositionResult);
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
        Capabilities = SnapshotCapabilities(manifest.Capabilities),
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

    private static IReadOnlyList<PluginCapabilityDescriptor>? SnapshotCapabilities(
        IReadOnlyList<PluginCapabilityDescriptor>? capabilities) =>
        capabilities is null
            ? null
            : Array.AsReadOnly(capabilities.Select(SnapshotCapability).ToArray());

    private static PluginCapabilityDescriptor SnapshotCapability(PluginCapabilityDescriptor descriptor) => new()
    {
        Id = descriptor.Id,
        Name = descriptor.Name,
        Description = descriptor.Description,
        Type = descriptor.Type,
        Host = descriptor.Host,
        ContractVersion = descriptor.ContractVersion,
        ConfigurationRequirement = descriptor.ConfigurationRequirement,
        SupportedConfigurationScopes = descriptor.SupportedConfigurationScopes is null
            ? null
            : Array.AsReadOnly(descriptor.SupportedConfigurationScopes.ToArray()),
        ExecutionScope = descriptor.ExecutionScope,
        Dependencies = descriptor.Dependencies is null
            ? null
            : Array.AsReadOnly(descriptor.Dependencies.Select(SnapshotCapabilityDependency).ToArray()),
        Ordering = SnapshotOrdering(descriptor.Ordering),
    };

    private static CapabilityDependency SnapshotCapabilityDependency(CapabilityDependency dependency) => new()
    {
        Capability = dependency.Capability is null
            ? null
            : new CapabilityReference
            {
                PluginId = dependency.Capability.PluginId,
                CapabilityId = dependency.Capability.CapabilityId,
            },
        MinimumContractVersion = dependency.MinimumContractVersion,
        IsOptional = dependency.IsOptional,
    };

    private static CapabilityOrdering? SnapshotOrdering(CapabilityOrdering? ordering) =>
        ordering is null
            ? null
            : new CapabilityOrdering
            {
                Before = SnapshotReferences(ordering.Before),
                After = SnapshotReferences(ordering.After),
            };

    private static IReadOnlyList<CapabilityReference>? SnapshotReferences(
        IReadOnlyList<CapabilityReference>? references) =>
        references is null
            ? null
            : Array.AsReadOnly(references.Select(reference => new CapabilityReference
            {
                PluginId = reference.PluginId,
                CapabilityId = reference.CapabilityId,
            }).ToArray());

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
        PluginId? pluginId = null,
        CapabilityId? capabilityId = null) =>
        new(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.Registration,
            message,
            pluginId,
            capabilityId);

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
