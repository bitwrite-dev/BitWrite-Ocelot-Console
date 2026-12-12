using System.Text;
using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The persisted artifact set of one Snapshot, as raw content.
/// </summary>
/// <remarks>
/// Host-neutral input shared by the Control Plane and the Gateway Node. It
/// carries exactly what PE-05.01 persists, so no Domain Snapshot type is needed
/// to verify a release.
/// </remarks>
public sealed record GatewayReleaseArtifacts
{
    /// <summary>The standard Ocelot configuration.</summary>
    public required string OcelotJson { get; init; }

    /// <summary>The Runtime extension artifact (the serialized plan).</summary>
    public required string ExtensionsJson { get; init; }

    /// <summary>The manifest, Plugin lock, and artifact digests.</summary>
    public required string ManifestJson { get; init; }

    /// <summary>The independently stored aggregate hash, when available.</summary>
    public string? AggregateHash { get; init; }
}

/// <summary>
/// The outcome of verifying one Gateway release.
/// </summary>
public sealed record GatewayReleaseVerification(
    bool IsValid,
    PluginExecutionPlan? Plan,
    IReadOnlyList<string> Diagnostics);

/// <summary>
/// Reads and writes the <c>bitwrite.extensions.json</c> plan projection.
/// </summary>
/// <remarks>
/// Read-side is shared with the Gateway Node; the writer stays with the Control
/// Plane serialization contract. Both preserve the PE-04.06 plan semantics
/// exactly and never re-resolve activation, Configuration, Route mapping, or
/// ordering.
/// </remarks>
public static class PluginExecutionPlanJson
{
    /// <summary>The artifact kind marker.</summary>
    public const string Kind = "bitwrite.extensions";

    /// <summary>The schema version of the extensions artifact.</summary>
    public const string SchemaVersion = "1.0";

    /// <summary>
    /// Reads a plan without throwing.
    /// </summary>
    public static bool TryRead(
        string? json,
        out PluginExecutionPlan? plan,
        out IReadOnlyList<string> errors)
    {
        try
        {
            plan = Read(json);
            errors = [];
            return true;
        }
        catch (ArgumentException exception)
        {
            plan = null;
            errors = [exception.Message];
            return false;
        }
    }

    /// <summary>
    /// Reads a plan.
    /// </summary>
    /// <exception cref="ArgumentException">The content is not a valid plan artifact.</exception>
    public static PluginExecutionPlan Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("Extensions artifact content is required.", nameof(json));
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The extensions artifact is not valid JSON.", nameof(json), exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !string.Equals(
                    root.TryGetProperty("kind", out var kind) ? kind.GetString() : null,
                    Kind,
                    StringComparison.Ordinal) ||
                !root.TryGetProperty("plan", out var planElement) ||
                planElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("The extensions artifact does not contain a BitWrite plan.", nameof(json));
            }

            var contractVersion =
                planElement.TryGetProperty("contractVersion", out var version) && version.TryGetInt32(out var parsed)
                    ? parsed
                    : 0;
            var deploymentId =
                planElement.TryGetProperty("gatewayDeploymentId", out var deployment) &&
                deployment.ValueKind == JsonValueKind.String
                    ? deployment.GetString()
                    : null;

            if (contractVersion != PluginExecutionPlan.CurrentContractVersion)
            {
                throw new ArgumentException(
                    $"Plan contract version '{contractVersion}' is not supported.", nameof(json));
            }

            if (string.IsNullOrWhiteSpace(deploymentId))
            {
                throw new ArgumentException("The plan has no Gateway deployment identity.", nameof(json));
            }

            var gatewayPlugins = ReadEntries(
                planElement.TryGetProperty("gatewayPlugins", out var gateway) ? gateway : default,
                "gatewayPlugins");

            var routePlans = new List<ServiceRoutePluginPlan>();
            if (!planElement.TryGetProperty("serviceRoutePlans", out var routes) ||
                routes.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("The plan has no serviceRoutePlans object.", nameof(json));
            }

            foreach (var route in routes.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(route.Name))
                {
                    throw new ArgumentException("A Route plan has an empty key.", nameof(json));
                }

                routePlans.Add(new ServiceRoutePluginPlan(
                    route.Name,
                    ReadEntries(
                        route.Value.TryGetProperty("plugins", out var plugins) ? plugins : default,
                        $"serviceRoutePlans.{route.Name}.plugins")));
            }

            try
            {
                return PluginExecutionPlan.Create(contractVersion, deploymentId, gatewayPlugins, routePlans);
            }
            catch (ArgumentException exception)
            {
                throw new ArgumentException(
                    $"The plan does not conform to the PE-04.06 contract: {exception.Message}",
                    nameof(json),
                    exception);
            }
        }
    }

    private static List<PluginExecutionEntry> ReadEntries(JsonElement array, string path)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"'{path}' must be an array.");
        }

        var entries = new List<PluginExecutionEntry>();
        foreach (var entry in array.EnumerateArray())
        {
            var pluginIdText = entry.ValueKind == JsonValueKind.Object &&
                               entry.TryGetProperty("pluginId", out var id) &&
                               id.ValueKind == JsonValueKind.String
                ? id.GetString()
                : null;

            if (!PluginId.TryCreate(pluginIdText, out var pluginId))
            {
                throw new ArgumentException($"'{path}' contains an invalid Plugin ID.");
            }

            var versionText = entry.TryGetProperty("packageVersion", out var versionElement) &&
                              versionElement.ValueKind == JsonValueKind.String
                ? versionElement.GetString()
                : null;
            if (!SemanticVersion.TryParse(versionText, out var version))
            {
                throw new ArgumentException($"Plugin '{pluginId.Value}' has no valid package version in '{path}'.");
            }

            var digest = entry.TryGetProperty("contentDigest", out var digestElement) &&
                         digestElement.ValueKind == JsonValueKind.String
                ? digestElement.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(digest))
            {
                throw new ArgumentException($"Plugin '{pluginId.Value}' has no content digest in '{path}'.");
            }

            if (!entry.TryGetProperty("configuration", out var configurationElement))
            {
                throw new ArgumentException($"Plugin '{pluginId.Value}' has no configuration field in '{path}'.");
            }

            var configurationJson = configurationElement.ValueKind == JsonValueKind.Null
                ? null
                : configurationElement.GetRawText();
            if (!RuntimeConfiguration.TryFromJson(configurationJson, out var configuration, out _))
            {
                throw new ArgumentException($"Plugin '{pluginId.Value}' configuration is not valid JSON in '{path}'.");
            }

            entries.Add(new PluginExecutionEntry(pluginId, version, digest, configuration));
        }

        return entries;
    }
}

/// <summary>
/// Verifies a Gateway release artifact set. Host-neutral, BCL-only, and shared
/// by the Control Plane and the Gateway Node.
/// </summary>
/// <remarks>
/// Validates artifact integrity against the immutable manifest, the aggregate
/// hash, the serialized PE-04.06 plan, the Plugin Lock, and (when a catalog is
/// supplied) the local Runtime inventory. It never re-resolves activation,
/// Configuration precedence, Route mapping, or execution ordering, and never
/// rebuilds the plan from catalog data.
/// </remarks>
public sealed class GatewayReleaseVerifier
{
    private readonly IRuntimePluginCatalog? _catalog;

    /// <summary>
    /// Initializes a verifier.
    /// </summary>
    /// <param name="catalog">The local Runtime catalog, when inventory is to be validated.</param>
    public GatewayReleaseVerifier(IRuntimePluginCatalog? catalog = null)
    {
        _catalog = catalog;
    }

    /// <summary>
    /// Verifies the artifact set, the plan, and the Plugin Lock without an
    /// inventory check.
    /// </summary>
    public static GatewayReleaseVerification VerifyArtifacts(GatewayReleaseArtifacts artifacts)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        return new GatewayReleaseVerifier().Verify(artifacts);
    }

    /// <summary>
    /// Verifies the artifact set, the plan, the Plugin Lock, and (when a catalog
    /// was supplied) the local Runtime inventory.
    /// </summary>
    public GatewayReleaseVerification Verify(GatewayReleaseArtifacts artifacts)
    {
        ArgumentNullException.ThrowIfNull(artifacts);

        var diagnostics = new List<string>();

        if (string.IsNullOrWhiteSpace(artifacts.OcelotJson) ||
            string.IsNullOrWhiteSpace(artifacts.ExtensionsJson) ||
            string.IsNullOrWhiteSpace(artifacts.ManifestJson))
        {
            diagnostics.Add("SNAPSHOT_ARTIFACT_INCOMPLETE: every artifact is required.");
            return Invalid(diagnostics);
        }

        if (!PluginExecutionPlanJson.TryRead(artifacts.ExtensionsJson, out var plan, out var planErrors))
        {
            diagnostics.AddRange(planErrors.Select(error => $"PLAN_INVALID: {error}"));
            return Invalid(diagnostics);
        }

        VerifyManifest(artifacts, plan!, diagnostics);

        if (!string.IsNullOrWhiteSpace(artifacts.AggregateHash) &&
            !IsAggregateHash(artifacts.AggregateHash))
        {
            diagnostics.Add(
                "SNAPSHOT_ARTIFACT_AGGREGATE_HASH_INVALID: the aggregate hash is not a SHA-256 hex value.");
        }

        if (_catalog is not null)
        {
            VerifyInventory(plan!, diagnostics);
        }

        return diagnostics.Count == 0
            ? new GatewayReleaseVerification(true, plan, diagnostics)
            : Invalid(diagnostics);
    }

    private static GatewayReleaseVerification Invalid(List<string> diagnostics) =>
        new(false, null, diagnostics);

    private static void VerifyManifest(
        GatewayReleaseArtifacts artifacts,
        PluginExecutionPlan plan,
        List<string> diagnostics)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(artifacts.ManifestJson);
        }
        catch (JsonException)
        {
            diagnostics.Add("MANIFEST_INVALID: the manifest artifact is not valid JSON.");
            return;
        }

        using (document)
        {
            var root = document.RootElement;

            var contractVersion =
                root.TryGetProperty("planContractVersion", out var versionElement) &&
                versionElement.ValueKind == JsonValueKind.Number
                    ? versionElement.GetInt32()
                    : -1;
            if (contractVersion != plan.ContractVersion)
            {
                diagnostics.Add(
                    $"PLAN_CONTRACT_MISMATCH: the manifest declares plan contract version '{contractVersion}' but the plan is '{plan.ContractVersion}'.");
            }

            var deploymentId =
                root.TryGetProperty("gatewayDeploymentId", out var deploymentElement) &&
                deploymentElement.ValueKind == JsonValueKind.String
                    ? deploymentElement.GetString()
                    : null;
            if (!string.Equals(deploymentId, plan.GatewayDeploymentId, StringComparison.Ordinal))
            {
                diagnostics.Add(
                    "PLAN_DEPLOYMENT_MISMATCH: the plan's Gateway deployment does not match the manifest.");
            }

            var recorded = new Dictionary<string, (string? Digest, int Length)>(StringComparer.Ordinal);
            if (!root.TryGetProperty("artifacts", out var artifactArray) ||
                artifactArray.ValueKind != JsonValueKind.Array)
            {
                diagnostics.Add("MANIFEST_INVALID: the manifest records no artifact digests.");
            }
            else
            {
                foreach (var entry in artifactArray.EnumerateArray())
                {
                    var fileName = entry.TryGetProperty("fileName", out var name) &&
                                   name.ValueKind == JsonValueKind.String
                        ? name.GetString()
                        : null;
                    var digest = entry.TryGetProperty("sha256", out var hash) &&
                                 hash.ValueKind == JsonValueKind.String
                        ? hash.GetString()
                        : null;
                    var length = entry.TryGetProperty("byteLength", out var bytes) &&
                                 bytes.ValueKind == JsonValueKind.Number
                        ? bytes.GetInt32()
                        : -1;

                    if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(digest))
                    {
                        diagnostics.Add("MANIFEST_INVALID: an artifact digest entry is incomplete.");
                        continue;
                    }

                    if (!recorded.TryAdd(fileName, (digest, length)))
                    {
                        diagnostics.Add($"MANIFEST_INVALID: artifact '{fileName}' is recorded more than once.");
                    }
                }
            }

            VerifyRecordedArtifact("ocelot.json", artifacts.OcelotJson, recorded, diagnostics);
            VerifyRecordedArtifact("bitwrite.extensions.json", artifacts.ExtensionsJson, recorded, diagnostics);

            var locked = new Dictionary<string, (string? Version, string? Digest)>(StringComparer.Ordinal);
            if (!root.TryGetProperty("plugins", out var plugins) || plugins.ValueKind != JsonValueKind.Array)
            {
                diagnostics.Add("MANIFEST_INVALID: the manifest has no Plugin lock.");
            }
            else
            {
                foreach (var entry in plugins.EnumerateArray())
                {
                    var id = entry.TryGetProperty("pluginId", out var idElement) &&
                             idElement.ValueKind == JsonValueKind.String
                        ? idElement.GetString()
                        : null;
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        diagnostics.Add("MANIFEST_INVALID: a lock entry has no Plugin ID.");
                        continue;
                    }

                    var version = entry.TryGetProperty("packageVersion", out var v) &&
                                  v.ValueKind == JsonValueKind.String
                        ? v.GetString()
                        : null;
                    var digest = entry.TryGetProperty("contentDigest", out var d) &&
                                 d.ValueKind == JsonValueKind.String
                        ? d.GetString()
                        : null;

                    if (!locked.TryAdd(id, (version, digest)))
                    {
                        diagnostics.Add($"PLUGIN_LOCK_DUPLICATE: Plugin '{id}' is locked more than once.");
                    }
                }
            }

            var expected = new Dictionary<string, (string Version, string Digest)>(StringComparer.Ordinal);
            foreach (var entry in plan.GatewayPlugins
                         .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins)))
            {
                var candidate = (entry.PackageVersion.ToString(), entry.ContentDigest);
                if (expected.TryGetValue(entry.PluginId.Value, out var existing) && existing != candidate)
                {
                    diagnostics.Add(
                        $"PLUGIN_LOCK_CONFLICT: Plugin '{entry.PluginId.Value}' has conflicting package identity in the plan.");
                    continue;
                }

                expected[entry.PluginId.Value] = candidate;
            }

            foreach (var pair in expected)
            {
                if (!locked.TryGetValue(pair.Key, out var entry))
                {
                    diagnostics.Add($"PLUGIN_LOCK_MISSING: Plugin '{pair.Key}' is active but not locked.");
                }
                else if (!string.Equals(entry.Version, pair.Value.Version, StringComparison.Ordinal) ||
                         !string.Equals(entry.Digest, pair.Value.Digest, StringComparison.Ordinal))
                {
                    diagnostics.Add($"PLUGIN_LOCK_MISMATCH: Plugin '{pair.Key}' lock does not match the plan.");
                }
            }

            foreach (var id in locked.Keys.Where(id => !expected.ContainsKey(id)))
            {
                diagnostics.Add($"PLUGIN_LOCK_UNEXPECTED: Plugin '{id}' is locked but absent from the plan.");
            }
        }
    }

    private static void VerifyRecordedArtifact(
        string fileName,
        string content,
        IReadOnlyDictionary<string, (string? Digest, int Length)> recorded,
        List<string> diagnostics)
    {
        var digest = Sha256(content);
        var length = Encoding.UTF8.GetByteCount(content);

        if (!recorded.TryGetValue(fileName, out var entry))
        {
            diagnostics.Add($"MANIFEST_ARTIFACT_MISSING: '{fileName}' is not recorded in the manifest.");
        }
        else if (!string.Equals(entry.Digest, digest, StringComparison.OrdinalIgnoreCase) ||
                 entry.Length != length)
        {
            diagnostics.Add($"MANIFEST_ARTIFACT_MISMATCH: '{fileName}' does not match its recorded digest.");
        }
    }

    private void VerifyInventory(PluginExecutionPlan plan, List<string> diagnostics)
    {
        foreach (var entry in plan.GatewayPlugins
                     .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins)))
        {
            if (!_catalog!.TryGetPlugin(entry.PluginId, out _))
            {
                diagnostics.Add(
                    $"PLUGIN_NOT_AVAILABLE: Plugin '{entry.PluginId.Value}' is required by the release but not registered on this Gateway.");
                continue;
            }

            if (!_catalog.TryGetPackage(entry.PluginId, out var package) || package is null)
            {
                diagnostics.Add(
                    $"PLUGIN_PACKAGE_METADATA_MISSING: Plugin '{entry.PluginId.Value}' has no package metadata on this Gateway.");
                continue;
            }

            if (package.Version != entry.PackageVersion)
            {
                diagnostics.Add(
                    $"PLUGIN_VERSION_MISMATCH: Plugin '{entry.PluginId.Value}' is '{package.Version}' on this Gateway but the release requires '{entry.PackageVersion}'.");
            }

            if (!string.Equals(package.PackageDigest, entry.ContentDigest, StringComparison.Ordinal))
            {
                diagnostics.Add(
                    $"PLUGIN_DIGEST_MISMATCH: Plugin '{entry.PluginId.Value}' package digest does not match the release.");
            }
        }
    }

    private static bool IsAggregateHash(string value) =>
        value.Length == 64 && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

    private static string Sha256(string content) =>
        Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content)))
            .ToLowerInvariant();
}
