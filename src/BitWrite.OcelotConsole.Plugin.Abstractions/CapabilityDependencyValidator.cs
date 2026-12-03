using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Validates Capability dependencies and ordering constraints across Manifests.
/// </summary>
/// <remarks>
/// <para>
/// The validator resolves provider Capabilities by Plugin ID and Capability ID,
/// rejects missing required providers, verifies minimum contract versions, detects
/// duplicate providers, and reports dependency or ordering cycles with a path.
/// </para>
/// <para>
/// The returned order is deterministic. Independent Capabilities are ordered by
/// Plugin ID and Capability ID, never by discovery or filesystem order.
/// </para>
/// </remarks>
public static class CapabilityDependencyValidator
{
    /// <summary>
    /// Validates Capability dependencies and ordering constraints.
    /// </summary>
    /// <param name="manifests">The Manifests that participate in composition.</param>
    /// <returns>The diagnostics and deterministic Capability order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="manifests"/> is <see langword="null"/>.</exception>
    public static CapabilityDependencyValidationResult Validate(IEnumerable<PluginManifest?> manifests)
    {
        ArgumentNullException.ThrowIfNull(manifests);

        var diagnostics = new List<PluginDiagnostic>();
        var candidates = CollectCandidates(manifests, diagnostics);
        var orderedCandidates = candidates
            .OrderBy(candidate => candidate.Key, StringComparer.Ordinal)
            .ToArray();

        var nodes = new Dictionary<string, CapabilityDependencyNode>(StringComparer.Ordinal);
        var capabilities = new Dictionary<string, PluginCapabilityDescriptor>(StringComparer.Ordinal);
        var edges = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var candidate in orderedCandidates)
        {
            if (!nodes.TryAdd(
                    candidate.Key,
                    new CapabilityDependencyNode(
                        candidate.PluginId,
                        candidate.CapabilityId,
                        candidate.ContractVersion)))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.DuplicateCapabilityProvider,
                    DiagnosticSeverity.Error,
                    $"Capability '{candidate.PluginId}/{candidate.CapabilityId}' is declared by more than one Plugin.",
                    candidate.PluginId,
                    candidate.CapabilityId,
                    candidate.Path);

                continue;
            }

            capabilities.Add(candidate.Key, candidate.Capability);
            edges.Add(candidate.Key, new HashSet<string>(StringComparer.Ordinal));
        }

        var processed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in orderedCandidates)
        {
            if (!processed.Add(candidate.Key))
            {
                continue;
            }

            AddDependencyEdges(
                candidate,
                nodes,
                edges,
                diagnostics);
            AddOrderingEdges(
                candidate,
                nodes,
                edges,
                diagnostics);
        }

        var keys = nodes.Keys
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        var cycle = FindCycle(keys, edges);
        if (cycle is not null)
        {
            var cyclePath = string.Join(" -> ", cycle.Select(key => FormatNode(nodes[key])));
            var first = nodes[cycle[0]];

            Add(
                diagnostics,
                PluginDiagnosticCodes.CapabilityCompositionCycle,
                DiagnosticSeverity.Error,
                $"Capability dependency or ordering cycle detected: {cyclePath}.",
                first.PluginId,
                first.CapabilityId,
                "capabilityGraph");
        }

        var orderedCapabilities = CreateOrder(keys, nodes, edges);

        return new CapabilityDependencyValidationResult(diagnostics, orderedCapabilities);
    }

    private static IReadOnlyList<CapabilityCandidate> CollectCandidates(
        IEnumerable<PluginManifest?> manifests,
        List<PluginDiagnostic> diagnostics)
    {
        var candidates = new List<CapabilityCandidate>();
        var manifestIndex = 0;

        foreach (var manifest in manifests)
        {
            if (manifest is null)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.MissingManifest,
                    DiagnosticSeverity.Error,
                    "A Plugin Manifest is required.",
                    path: $"manifests[{manifestIndex}]",
                    stage: DiagnosticStage.ManifestValidation);

                manifestIndex++;
                continue;
            }

            var validation = PluginManifestValidator.Validate(manifest);
            diagnostics.AddRange(validation.Diagnostics);

            var capabilities = manifest.Capabilities;

            if (capabilities is not null &&
                PluginId.TryCreate(manifest.Id, out var pluginId))
            {
                for (var capabilityIndex = 0; capabilityIndex < capabilities.Count; capabilityIndex++)
                {
                    var capability = capabilities[capabilityIndex];

                    if (capability is null ||
                        !CapabilityId.TryCreate(capability.Id, out var capabilityId) ||
                        !SemanticVersion.TryParse(capability.ContractVersion, out var contractVersion))
                    {
                        continue;
                    }

                    var path = $"manifests[{manifestIndex}].capabilities[{capabilityIndex}]";
                    candidates.Add(new CapabilityCandidate(
                        pluginId,
                        capabilityId,
                        contractVersion,
                        capability,
                        path,
                        CreateCapabilityKey(pluginId, capabilityId)));
                }
            }

            manifestIndex++;
        }

        return candidates;
    }

    private static void AddDependencyEdges(
        CapabilityCandidate candidate,
        IReadOnlyDictionary<string, CapabilityDependencyNode> nodes,
        Dictionary<string, HashSet<string>> edges,
        List<PluginDiagnostic> diagnostics)
    {
        var dependencies = candidate.Capability.Dependencies;
        if (dependencies is null)
        {
            return;
        }

        for (var index = 0; index < dependencies.Count; index++)
        {
            var dependency = dependencies[index];
            var path = $"{candidate.Path}.dependencies[{index}]";

            if (dependency is null ||
                !TryCreateReferenceKey(
                    dependency.Capability,
                    out var providerPluginId,
                    out var providerCapabilityId,
                    out var providerKey))
            {
                continue;
            }

            if (string.Equals(providerKey, candidate.Key, StringComparison.Ordinal))
            {
                continue;
            }

            if (!nodes.TryGetValue(providerKey, out var provider))
            {
                if (dependency.IsOptional)
                {
                    Add(
                        diagnostics,
                        PluginDiagnosticCodes.OptionalCapabilityDependencyMissing,
                        DiagnosticSeverity.Warning,
                        $"Optional Capability dependency '{providerPluginId}/{providerCapabilityId}' is unavailable.",
                        candidate.PluginId,
                        candidate.CapabilityId,
                        path);
                }
                else
                {
                    Add(
                        diagnostics,
                        PluginDiagnosticCodes.MissingCapabilityDependency,
                        DiagnosticSeverity.Error,
                        $"Required Capability dependency '{providerPluginId}/{providerCapabilityId}' is unavailable.",
                        candidate.PluginId,
                        candidate.CapabilityId,
                        path);
                }

                continue;
            }

            if (SemanticVersion.TryParse(dependency.MinimumContractVersion, out var minimumVersion) &&
                provider.ContractVersion.CompareTo(minimumVersion) < 0)
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.CapabilityDependencyVersionMismatch,
                    DiagnosticSeverity.Error,
                    $"Capability dependency '{providerPluginId}/{providerCapabilityId}' requires contract " +
                    $"version {minimumVersion} or later, but provider version is {provider.ContractVersion}.",
                    candidate.PluginId,
                    candidate.CapabilityId,
                    $"{path}.minimumContractVersion");
            }

            edges[providerKey].Add(candidate.Key);
        }
    }

    private static void AddOrderingEdges(
        CapabilityCandidate candidate,
        IReadOnlyDictionary<string, CapabilityDependencyNode> nodes,
        Dictionary<string, HashSet<string>> edges,
        List<PluginDiagnostic> diagnostics)
    {
        var ordering = candidate.Capability.Ordering;
        if (ordering is null)
        {
            return;
        }

        AddOrderingReferences(
            ordering.Before,
            "before",
            before: true,
            candidate,
            nodes,
            edges,
            diagnostics);
        AddOrderingReferences(
            ordering.After,
            "after",
            before: false,
            candidate,
            nodes,
            edges,
            diagnostics);
    }

    private static void AddOrderingReferences(
        IReadOnlyList<CapabilityReference>? references,
        string listName,
        bool before,
        CapabilityCandidate candidate,
        IReadOnlyDictionary<string, CapabilityDependencyNode> nodes,
        Dictionary<string, HashSet<string>> edges,
        List<PluginDiagnostic> diagnostics)
    {
        if (references is null)
        {
            return;
        }

        for (var index = 0; index < references.Count; index++)
        {
            var path = $"{candidate.Path}.ordering.{listName}[{index}]";

            if (references[index] is null ||
                !TryCreateReferenceKey(
                    references[index],
                    out var targetPluginId,
                    out var targetCapabilityId,
                    out var targetKey))
            {
                continue;
            }

            if (string.Equals(targetKey, candidate.Key, StringComparison.Ordinal))
            {
                continue;
            }

            if (!nodes.ContainsKey(targetKey))
            {
                Add(
                    diagnostics,
                    PluginDiagnosticCodes.MissingCapabilityOrderingTarget,
                    DiagnosticSeverity.Warning,
                    $"Capability ordering target '{targetPluginId}/{targetCapabilityId}' is unavailable.",
                    candidate.PluginId,
                    candidate.CapabilityId,
                    path);

                continue;
            }

            if (before)
            {
                edges[candidate.Key].Add(targetKey);
            }
            else
            {
                edges[targetKey].Add(candidate.Key);
            }
        }
    }

    private static IReadOnlyList<string>? FindCycle(
        IReadOnlyList<string> keys,
        IReadOnlyDictionary<string, HashSet<string>> edges)
    {
        var states = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        var stackIndexes = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var key in keys)
        {
            states[key] = 0;
        }

        foreach (var key in keys)
        {
            var cycle = Visit(key);
            if (cycle is not null)
            {
                return cycle;
            }
        }

        return null;

        IReadOnlyList<string>? Visit(string key)
        {
            states[key] = 1;
            stackIndexes[key] = stack.Count;
            stack.Add(key);

            foreach (var target in edges[key].OrderBy(value => value, StringComparer.Ordinal))
            {
                if (!states.TryGetValue(target, out var state))
                {
                    continue;
                }

                if (state == 0)
                {
                    var cycle = Visit(target);
                    if (cycle is not null)
                    {
                        return cycle;
                    }
                }
                else if (state == 1)
                {
                    var start = stackIndexes[target];
                    var cycle = new List<string>(stack.Count - start + 1);

                    for (var index = start; index < stack.Count; index++)
                    {
                        cycle.Add(stack[index]);
                    }

                    cycle.Add(target);
                    return cycle;
                }
            }

            stack.RemoveAt(stack.Count - 1);
            stackIndexes.Remove(key);
            states[key] = 2;
            return null;
        }
    }

    private static IReadOnlyList<CapabilityDependencyNode> CreateOrder(
        IReadOnlyList<string> keys,
        IReadOnlyDictionary<string, CapabilityDependencyNode> nodes,
        IReadOnlyDictionary<string, HashSet<string>> edges)
    {
        var inDegrees = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var key in keys)
        {
            inDegrees[key] = 0;
        }

        foreach (var key in keys)
        {
            foreach (var target in edges[key])
            {
                inDegrees[target]++;
            }
        }

        var ready = new SortedSet<string>(
            keys.Where(key => inDegrees[key] == 0),
            StringComparer.Ordinal);
        var orderedKeys = new List<string>(keys.Count);
        var processed = new HashSet<string>(StringComparer.Ordinal);

        while (ready.Count > 0)
        {
            var key = ready.Min!;
            ready.Remove(key);
            orderedKeys.Add(key);
            processed.Add(key);

            foreach (var target in edges[key].OrderBy(value => value, StringComparer.Ordinal))
            {
                inDegrees[target]--;

                if (inDegrees[target] == 0)
                {
                    ready.Add(target);
                }
            }
        }

        if (orderedKeys.Count < keys.Count)
        {
            foreach (var key in keys)
            {
                if (processed.Add(key))
                {
                    orderedKeys.Add(key);
                }
            }
        }

        return orderedKeys.Select(key => nodes[key]).ToArray();
    }

    private static bool TryCreateReferenceKey(
        CapabilityReference? reference,
        out PluginId pluginId,
        out CapabilityId capabilityId,
        out string key)
    {
        pluginId = null!;
        capabilityId = null!;
        key = string.Empty;

        if (reference is null ||
            !PluginId.TryCreate(reference.PluginId, out var validatedPluginId) ||
            !CapabilityId.TryCreate(reference.CapabilityId, out var validatedCapabilityId))
        {
            return false;
        }

        pluginId = validatedPluginId;
        capabilityId = validatedCapabilityId;
        key = CreateCapabilityKey(pluginId, capabilityId);
        return true;
    }

    private static string CreateCapabilityKey(PluginId pluginId, CapabilityId capabilityId) =>
        string.Concat(pluginId.Value, "\u001f", capabilityId.Value);

    private static string FormatNode(CapabilityDependencyNode node) =>
        $"{node.PluginId}/{node.CapabilityId}";

    private static void Add(
        List<PluginDiagnostic> diagnostics,
        string code,
        DiagnosticSeverity severity,
        string message,
        PluginId? pluginId = null,
        CapabilityId? capabilityId = null,
        string? path = null,
        DiagnosticStage stage = DiagnosticStage.CapabilityValidation)
    {
        diagnostics.Add(new PluginDiagnostic(
            code,
            severity,
            stage,
            message,
            pluginId,
            capabilityId,
            path));
    }

    private sealed record CapabilityCandidate(
        PluginId PluginId,
        CapabilityId CapabilityId,
        SemanticVersion ContractVersion,
        PluginCapabilityDescriptor Capability,
        string Path,
        string Key);
}
