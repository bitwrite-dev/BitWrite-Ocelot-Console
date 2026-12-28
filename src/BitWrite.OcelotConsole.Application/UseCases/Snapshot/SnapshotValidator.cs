using System.Text.Json;
using System.Text.RegularExpressions;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using ConfigurationScope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope;
using SnapshotAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// Validates a complete Plugin-aware Snapshot against the PE-04.06 plan
/// contract, the PE-05.01 artifact format, and the verified Ocelot model.
/// </summary>
/// <remarks>
/// The serialized plan is validated, never re-derived: this class does not
/// resolve activation, Configuration precedence, Route mapping, or ordering.
/// </remarks>
public sealed class SnapshotValidator : ISnapshotValidator
{
    /// <summary>The only Ocelot release with verified integration.</summary>
    public static readonly OcelotVersion VerifiedOcelotVersion = OcelotVersion.V20_0;

    private static readonly Regex OcelotRateLimitPeriod = new(
        "^[0-9]+(s|m|h|d)$",
        RegexOptions.Compiled);

    // The Ocelot 20.0.0 FileRoute / FileGlobalConfiguration property names.
    private static readonly HashSet<string> OcelotRouteProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "DownstreamPathTemplate", "UpstreamPathTemplate", "UpstreamHttpMethod", "DownstreamHttpMethod",
        "AddHeadersToRequest", "UpstreamHeaderTransform", "DownstreamHeaderTransform", "AddClaimsToRequest",
        "RouteClaimsRequirement", "AddQueriesToRequest", "ChangeDownstreamPathTemplate", "RequestIdKey",
        "FileCacheOptions", "RouteIsCaseSensitive", "ServiceName", "ServiceNamespace", "DownstreamScheme",
        "QoSOptions", "LoadBalancerOptions", "RateLimitOptions", "AuthenticationOptions",
        "HttpHandlerOptions", "DownstreamHostAndPorts", "UpstreamHost", "Key", "DelegatingHandlers",
        "Priority", "Timeout", "DangerousAcceptAnyServerCertificateValidator", "SecurityOptions",
        "DownstreamHttpVersion",
    };

    private static readonly HashSet<string> OcelotGlobalProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "RequestIdKey", "ServiceDiscoveryProvider", "RateLimitOptions", "QoSOptions", "BaseUrl",
        "LoadBalancerOptions", "DownstreamScheme", "HttpHandlerOptions", "DownstreamHttpVersion",
    };

    private readonly IConfigurationPluginCatalog _catalog;
    private readonly IConfigurationConsistencyValidator _consistencyValidator;
    private readonly IOcelotFeatureResolver _featureResolver;

    public SnapshotValidator(
        IConfigurationPluginCatalog catalog,
        IConfigurationConsistencyValidator consistencyValidator,
        IOcelotFeatureResolver featureResolver)
    {
        _catalog = catalog;
        _consistencyValidator = consistencyValidator;
        _featureResolver = featureResolver;
    }

    /// <inheritdoc />
    public SnapshotValidationOutcome Validate(SnapshotAggregate snapshot, OcelotVersion ocelotVersion) =>
        ValidateCore(snapshot, ocelotVersion, sealing: false, capturedGatewayPlugins: null);

    /// <inheritdoc />
    public SnapshotValidationOutcome ValidateForSealing(
        SnapshotAggregate snapshot,
        OcelotVersion ocelotVersion,
        IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>? capturedGatewayPlugins = null) =>
        ValidateCore(
            snapshot,
            ocelotVersion,
            sealing: true,
            capturedGatewayPlugins: capturedGatewayPlugins);

    private SnapshotValidationOutcome ValidateCore(
        SnapshotAggregate snapshot,
        OcelotVersion ocelotVersion,
        bool sealing,
        IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>? capturedGatewayPlugins)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(ocelotVersion);

        var diagnostics = new List<SnapshotValidationDiagnostic>();

        ValidateArtifactCompleteness(snapshot, diagnostics);
        ValidateOcelotVersion(ocelotVersion, diagnostics);
        ValidateOcelotDocument(snapshot.Content, ocelotVersion, diagnostics);

        if (snapshot.Artifacts is not { } artifacts)
        {
            return Result(diagnostics);
        }

        var plan = ValidateManifest(artifacts, diagnostics);

        if (plan is not null)
        {
            // These checks use only the Snapshot's own artifacts.
            ValidateLock(artifacts, plan, diagnostics);
            ValidateRouteCoverage(snapshot.Content, plan, diagnostics);

            // These depend on the current mutable catalog and apply only while
            // a new Snapshot is being sealed, never to a persisted one.
            if (sealing)
            {
                // Registration existence and exact package identity are checked
                // against the fenced Plugin repository immediately before the
                // Snapshot write. The local configuration catalog is not the
                // authority for independently packaged Runtime Plugins.
                ValidateSchemasAndConfiguration(plan, ocelotVersion, diagnostics, capturedGatewayPlugins);
            }
        }

        return Result(diagnostics);
    }

    private static SnapshotValidationOutcome Result(List<SnapshotValidationDiagnostic> diagnostics) =>
        new(diagnostics.Count == 0, diagnostics);

    private static void Add(
        List<SnapshotValidationDiagnostic> diagnostics,
        string code,
        string message,
        string? path = null,
        PluginId? pluginId = null) =>
        diagnostics.Add(new SnapshotValidationDiagnostic(code, message, path, pluginId));

    // --- artifacts -------------------------------------------------------

    private static void ValidateArtifactCompleteness(
        SnapshotAggregate snapshot,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        if (snapshot.Artifacts is not { } artifacts)
        {
            Add(
                diagnostics,
                "SNAPSHOT_ARTIFACTS_MISSING",
                "A Plugin-aware Snapshot must carry the complete artifact set before it can be sealed.");
            return;
        }

        if (!artifacts.IsSupportedVersion)
        {
            Add(
                diagnostics,
                "SNAPSHOT_ARTIFACT_FORMAT_UNSUPPORTED",
                $"Artifact format version {artifacts.FormatVersion} is not supported.");
        }

        if (!artifacts.VerifyAggregateHash())
        {
            Add(
                diagnostics,
                "SNAPSHOT_ARTIFACT_AGGREGATE_HASH_MISMATCH",
                "The artifact set aggregate hash does not match its artifacts.");
        }

        if (!string.Equals(snapshot.Content, artifacts.OcelotJson.Content, StringComparison.Ordinal))
        {
            Add(
                diagnostics,
                "SNAPSHOT_CONTENT_ARTIFACT_MISMATCH",
                "The Snapshot content differs from the ocelot.json artifact content.");
        }
    }

    private static void ValidateOcelotVersion(
        OcelotVersion ocelotVersion,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        if (ocelotVersion != VerifiedOcelotVersion)
        {
            Add(
                diagnostics,
                "SNAPSHOT_OCELOT_VERSION_UNVERIFIED",
                $"Ocelot version '{ocelotVersion}' is not verified. Only Ocelot 20.0.0 has proven integration.");
        }
    }

    // --- manifest --------------------------------------------------------

    private static PluginExecutionPlan? ValidateManifest(
        SnapshotArtifactSet artifacts,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        using var document = TryParse(artifacts.ManifestJson.Content, "manifest.json", diagnostics);
        if (document is null)
        {
            return null;
        }

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            Add(diagnostics, "SNAPSHOT_MANIFEST_INVALID", "manifest.json must be a JSON object.", "manifest.json");
            return null;
        }

        if (!string.Equals(GetString(root, "kind"), "bitwrite.manifest", StringComparison.Ordinal))
        {
            Add(diagnostics, "SNAPSHOT_MANIFEST_INVALID", "manifest.json has an unexpected kind.", "manifest.json");
        }

        if (GetInt(root, "formatVersion") != artifacts.FormatVersion)
        {
            Add(
                diagnostics,
                "SNAPSHOT_MANIFEST_INVALID",
                "The manifest format version does not match the artifact set.",
                "manifest.json.formatVersion");
        }

        if (string.IsNullOrWhiteSpace(GetString(root, "sourceRevision")))
        {
            Add(
                diagnostics,
                "SNAPSHOT_SOURCE_REVISION_MISSING",
                "The manifest must record the captured source revision.",
                "manifest.json.sourceRevision");
        }

        var planContractVersion = GetInt(root, "planContractVersion");
        if (planContractVersion != PluginExecutionPlan.CurrentContractVersion)
        {
            Add(
                diagnostics,
                "SNAPSHOT_PLAN_CONTRACT_VERSION_UNSUPPORTED",
                $"Manifest plan contract version '{planContractVersion}' is not supported.",
                "manifest.json.planContractVersion");
        }

        ValidateManifestArtifacts(root, artifacts, diagnostics);

        return ValidateExtensions(document.RootElement, artifacts, diagnostics);
    }

    private static void ValidateManifestArtifacts(
        JsonElement root,
        SnapshotArtifactSet artifacts,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        if (!root.TryGetProperty("artifacts", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            Add(
                diagnostics,
                "SNAPSHOT_MANIFEST_INVALID",
                "The manifest must record artifact digests.",
                "manifest.json.artifacts");
            return;
        }

        var recorded = new Dictionary<string, (string? Digest, int Length)>(StringComparer.Ordinal);
        foreach (var entry in entries.EnumerateArray())
        {
            var fileName = GetString(entry, "fileName");
            if (string.IsNullOrWhiteSpace(fileName))
            {
                Add(diagnostics, "SNAPSHOT_MANIFEST_INVALID", "An artifact entry has no file name.", "manifest.json.artifacts");
                continue;
            }

            if (!recorded.TryAdd(fileName, (GetString(entry, "sha256"), GetInt(entry, "byteLength"))))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_MANIFEST_INVALID",
                    $"Artifact '{fileName}' is recorded more than once.",
                    "manifest.json.artifacts");
            }
        }

        foreach (var artifact in new[] { artifacts.OcelotJson, artifacts.ExtensionsJson })
        {
            if (!recorded.TryGetValue(artifact.FileName, out var entry))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_MANIFEST_ARTIFACT_MISSING",
                    $"The manifest does not record artifact '{artifact.FileName}'.",
                    "manifest.json.artifacts");
            }
            else if (!string.Equals(entry.Digest, artifact.Hash.Value, StringComparison.OrdinalIgnoreCase) ||
                     entry.Length != artifact.ByteLength)
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_MANIFEST_ARTIFACT_MISMATCH",
                    $"Artifact '{artifact.FileName}' does not match the digest recorded in the manifest.",
                    "manifest.json.artifacts");
            }
        }
    }

    // --- extensions / plan ----------------------------------------------

    private static PluginExecutionPlan? ValidateExtensions(
        JsonElement manifest,
        SnapshotArtifactSet artifacts,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        using var document = TryParse(artifacts.ExtensionsJson.Content, "bitwrite.extensions.json", diagnostics);
        if (document is null)
        {
            return null;
        }

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !string.Equals(GetString(root, "kind"), "bitwrite.extensions", StringComparison.Ordinal) ||
            !root.TryGetProperty("plan", out var planElement) ||
            planElement.ValueKind != JsonValueKind.Object)
        {
            Add(
                diagnostics,
                "SNAPSHOT_EXTENSIONS_INVALID",
                "bitwrite.extensions.json must contain a plan object.",
                "bitwrite.extensions.json");
            return null;
        }

        var contractVersion = GetInt(planElement, "contractVersion");
        if (contractVersion != PluginExecutionPlan.CurrentContractVersion)
        {
            Add(
                diagnostics,
                "SNAPSHOT_PLAN_CONTRACT_VERSION_UNSUPPORTED",
                $"Plan contract version '{contractVersion}' is not supported.",
                "bitwrite.extensions.json.plan.contractVersion");
        }

        var deploymentId = GetString(planElement, "gatewayDeploymentId");
        var manifestDeploymentId = GetString(manifest, "gatewayDeploymentId");
        if (string.IsNullOrWhiteSpace(deploymentId))
        {
            Add(
                diagnostics,
                "SNAPSHOT_PLAN_DEPLOYMENT_ID_MISSING",
                "The plan must name its Gateway deployment.",
                "bitwrite.extensions.json.plan.gatewayDeploymentId");
        }
        else if (!string.Equals(deploymentId, manifestDeploymentId, StringComparison.Ordinal))
        {
            Add(
                diagnostics,
                "SNAPSHOT_PLAN_DEPLOYMENT_MISMATCH",
                $"The plan deployment '{deploymentId}' does not match the manifest '{manifestDeploymentId}'.",
                "bitwrite.extensions.json.plan.gatewayDeploymentId");
        }

        var gatewayEntries = ReadEntries(
            planElement.TryGetProperty("gatewayPlugins", out var gatewayPlugins) ? gatewayPlugins : default,
            "bitwrite.extensions.json.plan.gatewayPlugins",
            diagnostics);

        var routePlans = new List<ServiceRoutePluginPlan>();
        if (!planElement.TryGetProperty("serviceRoutePlans", out var routeElement) ||
            routeElement.ValueKind != JsonValueKind.Object)
        {
            Add(
                diagnostics,
                "SNAPSHOT_EXTENSIONS_INVALID",
                "The plan must contain a serviceRoutePlans object.",
                "bitwrite.extensions.json.plan.serviceRoutePlans");
        }
        else
        {
            foreach (var route in routeElement.EnumerateObject())
            {
                var path = $"bitwrite.extensions.json.plan.serviceRoutePlans.{route.Name}";
                if (string.IsNullOrWhiteSpace(route.Name))
                {
                    Add(diagnostics, "SNAPSHOT_EXTENSIONS_INVALID", "A Route plan has an empty key.", path);
                    continue;
                }

                var routeKey = GetString(route.Value, "routeKey");
                if (!string.Equals(routeKey, route.Name, StringComparison.Ordinal))
                {
                    Add(
                        diagnostics,
                        "SNAPSHOT_PLAN_ROUTE_MISMATCH",
                        $"Route plan key '{route.Name}' does not match its routeKey '{routeKey}'.",
                        path);
                }

                var entries = ReadEntries(
                    route.Value.TryGetProperty("plugins", out var plugins) ? plugins : default,
                    path + ".plugins",
                    diagnostics);
                routePlans.Add(new ServiceRoutePluginPlan(route.Name, entries));
            }
        }

        if (contractVersion != PluginExecutionPlan.CurrentContractVersion ||
            string.IsNullOrWhiteSpace(deploymentId))
        {
            return null;
        }

        try
        {
            return PluginExecutionPlan.Create(
                contractVersion,
                deploymentId,
                gatewayEntries,
                routePlans);
        }
        catch (ArgumentException exception)
        {
            Add(
                diagnostics,
                "SNAPSHOT_EXTENSIONS_INVALID",
                $"The serialized plan does not conform to the PE-04.06 contract: {exception.Message}",
                "bitwrite.extensions.json.plan");
            return null;
        }
    }

    private static List<PluginExecutionEntry> ReadEntries(
        JsonElement array,
        string path,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        var entries = new List<PluginExecutionEntry>();

        if (array.ValueKind != JsonValueKind.Array)
        {
            Add(diagnostics, "SNAPSHOT_EXTENSIONS_INVALID", "A Plugin list must be an array.", path);
            return entries;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in array.EnumerateArray())
        {
            var pluginIdText = GetString(entry, "pluginId");
            if (string.IsNullOrWhiteSpace(pluginIdText) || !PluginId.TryCreate(pluginIdText, out var pluginId))
            {
                Add(diagnostics, "SNAPSHOT_PLAN_ENTRY_INVALID", "A Plugin entry has an invalid Plugin ID.", path);
                continue;
            }

            if (!seen.Add(pluginId.Value))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLAN_DUPLICATE_PLUGIN",
                    $"Plugin '{pluginId.Value}' appears more than once in one plan section.",
                    path,
                    pluginId);
            }

            var versionText = GetString(entry, "packageVersion");
            if (!SemanticVersion.TryParse(versionText, out var version))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLAN_ENTRY_INVALID",
                    $"Plugin '{pluginId.Value}' has no valid exact package version.",
                    path + ".packageVersion",
                    pluginId);
                continue;
            }

            var digest = GetString(entry, "contentDigest");
            if (string.IsNullOrWhiteSpace(digest))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLAN_ENTRY_INVALID",
                    $"Plugin '{pluginId.Value}' has no content digest.",
                    path + ".contentDigest",
                    pluginId);
                continue;
            }

            if (!entry.TryGetProperty("configuration", out var configuration))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLAN_ENTRY_INVALID",
                    $"Plugin '{pluginId.Value}' entry has no configuration field.",
                    path,
                    pluginId);
                continue;
            }

            var configurationJson = configuration.ValueKind == JsonValueKind.Null
                ? null
                : configuration.GetRawText();
            if (!RuntimeConfiguration.TryFromJson(configurationJson, out var runtimeConfiguration, out _))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLAN_ENTRY_INVALID",
                    $"Plugin '{pluginId.Value}' configuration is not valid JSON.",
                    path + ".configuration",
                    pluginId);
                continue;
            }

            entries.Add(new PluginExecutionEntry(pluginId, version, digest, runtimeConfiguration));
        }

        return entries;
    }

    // --- lock, registration, schemas ------------------------------------

    private static void ValidateLock(
        SnapshotArtifactSet artifacts,
        PluginExecutionPlan plan,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        using var document = JsonDocument.Parse(artifacts.ManifestJson.Content);
        if (!document.RootElement.TryGetProperty("plugins", out var plugins) ||
            plugins.ValueKind != JsonValueKind.Array)
        {
            Add(diagnostics, "SNAPSHOT_MANIFEST_INVALID", "The manifest must contain the Plugin lock.", "manifest.json.plugins");
            return;
        }

        var locked = new Dictionary<string, (string? Version, string? Digest)>(StringComparer.Ordinal);
        foreach (var entry in plugins.EnumerateArray())
        {
            var id = GetString(entry, "pluginId");
            if (string.IsNullOrWhiteSpace(id))
            {
                Add(diagnostics, "SNAPSHOT_MANIFEST_INVALID", "A lock entry has no Plugin ID.", "manifest.json.plugins");
                continue;
            }

            if (!locked.TryAdd(id, (GetString(entry, "packageVersion"), GetString(entry, "contentDigest"))))
            {
                Add(diagnostics, "SNAPSHOT_MANIFEST_PLUGIN_DUPLICATE", $"Plugin '{id}' is locked more than once.", "manifest.json.plugins");
            }
        }

        var expected = ExpectedLock(plan);
        foreach (var pair in expected)
        {
            if (!locked.TryGetValue(pair.Key, out var entry))
            {
                Add(diagnostics, "SNAPSHOT_PLUGIN_LOCK_MISSING", $"Active Plugin '{pair.Key}' is missing from the Plugin lock.", "manifest.json.plugins");
            }
            else if (!string.Equals(entry.Version, pair.Value.Version, StringComparison.Ordinal) ||
                     !string.Equals(entry.Digest, pair.Value.Digest, StringComparison.Ordinal))
            {
                Add(diagnostics, "SNAPSHOT_PLUGIN_LOCK_MISMATCH", $"Plugin lock for '{pair.Key}' does not match the plan.", "manifest.json.plugins");
            }
        }

        foreach (var id in locked.Keys.Where(id => !expected.ContainsKey(id)))
        {
            Add(diagnostics, "SNAPSHOT_PLUGIN_LOCK_UNEXPECTED", $"Plugin '{id}' is locked but absent from the plan.", "manifest.json.plugins");
        }
    }

    private static Dictionary<string, (string Version, string Digest)> ExpectedLock(PluginExecutionPlan plan)
    {
        var expected = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var entries = plan.GatewayPlugins
            .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins));

        foreach (var entry in entries)
        {
            var candidate = (entry.PackageVersion.ToString(), entry.ContentDigest);
            if (expected.TryGetValue(entry.PluginId.Value, out var existing) && existing != candidate)
            {
                // A conflicting identity is a plan defect; the lock validator
                // reports it as a mismatch against either value.
                continue;
            }

            expected[entry.PluginId.Value] = candidate;
        }

        return expected;
    }

    private void ValidateSchemasAndConfiguration(
        PluginExecutionPlan plan,
        OcelotVersion ocelotVersion,
        List<SnapshotValidationDiagnostic> diagnostics,
        IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>? capturedGatewayPlugins)
    {
        foreach (var (entry, scope) in EntriesWithScope(plan))
        {
            CapturedGatewayPluginValidationMetadata? capturedGatewayPlugin = null;
            if (scope == ConfigurationScope.Gateway && capturedGatewayPlugins is not null &&
                !capturedGatewayPlugins.TryGetValue(entry.PluginId.Value, out capturedGatewayPlugin))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_GATEWAY_PLUGIN_CAPTURE_MISSING",
                    $"Gateway Plugin '{entry.PluginId.Value}' is missing from the stable configuration capture.",
                    pluginId: entry.PluginId);
                continue;
            }

            var manifest = capturedGatewayPlugin is null
                ? _catalog.Manifests.FirstOrDefault(candidate =>
                    string.Equals(candidate?.Id, entry.PluginId.Value, StringComparison.Ordinal))
                : null;
            var supportedOcelotVersions = capturedGatewayPlugin?.SupportedOcelotVersions
                ?? manifest?.Compatibility?.SupportedOcelotVersions;

            if (supportedOcelotVersions is { Count: > 0 } versions &&
                !versions.Contains(ocelotVersion.ToString(), StringComparer.Ordinal))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLUGIN_OCELOT_INCOMPATIBLE",
                    $"Plugin '{entry.PluginId.Value}' does not support Ocelot '{ocelotVersion}'.",
                    pluginId: entry.PluginId);
            }

            // Runtime-only package Plugins need not implement the optional
            // Configuration catalog contract. They can participate in a plan
            // without a schema only when no configuration is carried. A supplied
            // document still requires a schema and is rejected below.
            // Captured package schema is authoritative, including an explicit
            // null when the exact registered package has no schema. This prevents
            // another local/latest package from supplying a different schema.
            var schema = capturedGatewayPlugin is not null
                ? capturedGatewayPlugin.Schema
                : _catalog.Find(entry.PluginId.Value)?.GetSchema(scope);
            if (schema is null)
            {
                if (entry.Configuration.Json is not null)
                {
                    Add(
                        diagnostics,
                        "SNAPSHOT_PLUGIN_SCHEMA_MISSING",
                        $"Plugin '{entry.PluginId.Value}' has configuration but no configuration schema for scope '{scope}'.",
                        pluginId: entry.PluginId);
                }

                continue;
            }

            if (entry.Configuration.Json is not null &&
                !ConfigurationDocument.TryFromJson(entry.Configuration.Json, out var document, out var error))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_CONFIGURATION_INVALID",
                    $"Plugin '{entry.PluginId.Value}' configuration is not valid JSON: {error}",
                    pluginId: entry.PluginId);
                continue;
            }
            else if (entry.Configuration.Json is null)
            {
                ConfigurationDocument.TryFromJson(null, out document, out _);
            }

            var requirement = schema.ConfigurationRequirement;
            if (requirement == ConfigurationRequirement.Unspecified)
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_CONFIGURATION_REQUIREMENT_INVALID",
                    $"Plugin '{entry.PluginId.Value}' schema has no supported configuration requirement.",
                    pluginId: entry.PluginId);
                continue;
            }

            if (requirement == ConfigurationRequirement.None)
            {
                if (entry.Configuration.Json is not null)
                {
                    Add(
                        diagnostics,
                        "SNAPSHOT_CONFIGURATION_NOT_ACCEPTED",
                        $"Plugin '{entry.PluginId.Value}' does not accept configuration but one is carried.",
                        pluginId: entry.PluginId);
                }

                continue;
            }

            if (requirement == ConfigurationRequirement.Required && entry.Configuration.Json is null)
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_CONFIGURATION_REQUIRED",
                    $"Plugin '{entry.PluginId.Value}' requires configuration but none is carried.",
                    pluginId: entry.PluginId);
                continue;
            }

            ConfigurationDocument.TryFromJson(entry.Configuration.Json, out document, out _);
            var validation = ConfigurationSchemaValidator.ValidateConfiguration(
                schema,
                document!,
                scope,
                entry.PluginId);

            foreach (var diagnostic in validation.Diagnostics)
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_CONFIGURATION_INVALID",
                    diagnostic.Message,
                    diagnostic.Path,
                    entry.PluginId);
            }
        }
    }

    private static void ValidateRouteCoverage(
        string ocelotContent,
        PluginExecutionPlan plan,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        using var document = JsonDocument.Parse(ocelotContent);
        if (!TryGetPropertyIgnoreCase(document.RootElement, "Routes", out var routes) ||
            routes.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var routeKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in routes.EnumerateArray())
        {
            var key = GetStringIgnoreCase(route, "Key");
            if (string.IsNullOrWhiteSpace(key))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_ROUTE_KEY_MISSING",
                    "An Ocelot Route has no Key, so no Plugin plan can be matched to it.");
                continue;
            }

            routeKeys.Add(key);
            if (!plan.ServiceRoutePlans.ContainsKey(key))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_PLAN_ROUTE_MISSING",
                    $"Ocelot Route '{key}' has no ServiceRoute plan entry.");
            }
        }

        foreach (var routeKey in plan.ServiceRoutePlans.Keys.Where(key => !routeKeys.Contains(key)))
        {
            Add(
                diagnostics,
                "SNAPSHOT_PLAN_ROUTE_UNKNOWN",
                $"ServiceRoute plan '{routeKey}' does not correspond to an Ocelot Route.");
        }
    }

    // --- Ocelot document -------------------------------------------------

    private void ValidateOcelotDocument(
        string content,
        OcelotVersion ocelotVersion,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        using var document = TryParse(content, "ocelot.json", diagnostics);
        if (document is null)
        {
            return;
        }

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            Add(diagnostics, "SNAPSHOT_OCELOT_INVALID", "ocelot.json must be a JSON object.");
            return;
        }

        if (!TryGetPropertyIgnoreCase(root, "Routes", out var routes) || routes.ValueKind != JsonValueKind.Array)
        {
            Add(diagnostics, "SNAPSHOT_OCELOT_INVALID", "ocelot.json must contain a Routes array.");
            return;
        }

        if (TryGetPropertyIgnoreCase(root, "GlobalConfiguration", out var global))
        {
            RejectUnknownProperties(global, OcelotGlobalProperties, "GlobalConfiguration", diagnostics);
            ValidateGlobal(global, diagnostics);
        }

        var features = new List<string>();
        var index = 0;
        foreach (var route in routes.EnumerateArray())
        {
            var path = $"ocelot.json.Routes[{index++}]";
            if (route.ValueKind != JsonValueKind.Object)
            {
                Add(diagnostics, "SNAPSHOT_OCELOT_INVALID", "A Route must be a JSON object.", path);
                continue;
            }

            RejectUnknownProperties(route, OcelotRouteProperties, path, diagnostics);
            RejectBitWriteMetadata(route, path, diagnostics);
            ValidateRoute(route, path, features, diagnostics);
        }

        foreach (var feature in features.Distinct(StringComparer.Ordinal))
        {
            if (!_featureResolver.IsFeatureSupported(feature, ocelotVersion))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_FEATURE_UNSUPPORTED",
                    $"Ocelot '{ocelotVersion}' does not support feature '{feature}'.");
            }
        }

        var consistency = _consistencyValidator.ValidateGlobalConfiguration(ocelotVersion, features.Distinct().ToList());
        foreach (var error in consistency)
        {
            Add(diagnostics, "SNAPSHOT_OCELOT_FEATURE_UNSUPPORTED", $"{error.Code}: {error.Message}");
        }
    }

    private static void ValidateRoute(
        JsonElement route,
        string path,
        List<string> features,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        var hasAuthentication =
            TryGetPropertyIgnoreCase(route, "AuthenticationOptions", out var authentication) &&
            authentication.ValueKind == JsonValueKind.Object;

        if (hasAuthentication)
        {
            features.Add("authentication");
            var key = GetStringIgnoreCase(authentication, "AuthenticationProviderKey");
            if (string.IsNullOrWhiteSpace(key))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_AUTHENTICATION_INVALID",
                    "AuthenticationOptions requires a non-empty AuthenticationProviderKey.",
                    path + ".AuthenticationOptions");
            }
        }

        // A null or empty claim-requirement map does not enable authorization.
        // Only a populated object represents an active Ocelot authorization rule.
        var hasRouteClaimsRequirement =
            TryGetPropertyIgnoreCase(route, "RouteClaimsRequirement", out var claimsRequirement) &&
            claimsRequirement.ValueKind == JsonValueKind.Object &&
            claimsRequirement.EnumerateObject().Any();

        if (hasRouteClaimsRequirement)
        {
            features.Add("authorization");
            if (!hasAuthentication)
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_AUTHORIZATION_INVALID",
                    "RouteClaimsRequirement requires AuthenticationOptions.",
                    path + ".RouteClaimsRequirement");
            }
        }

        if (TryGetPropertyIgnoreCase(route, "RateLimitOptions", out var rateLimit) &&
            rateLimit.ValueKind == JsonValueKind.Object)
        {
            features.Add("rate-limiting");
            var period = GetStringIgnoreCase(rateLimit, "Period");
            if (!string.IsNullOrEmpty(period) && !OcelotRateLimitPeriod.IsMatch(period))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_RATE_LIMIT_INVALID",
                    $"Rate limit period '{period}' is not an Ocelot duration (for example '1s', '1m', '1h', '1d').",
                    path + ".RateLimitOptions.Period");
            }

            if (TryGetPropertyIgnoreCase(rateLimit, "Limit", out var limit) &&
                (limit.ValueKind != JsonValueKind.Number || limit.GetInt32() <= 0))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_RATE_LIMIT_INVALID",
                    "Rate limit requires a positive integer Limit.",
                    path + ".RateLimitOptions.Limit");
            }
        }

        if (TryGetPropertyIgnoreCase(route, "QoSOptions", out var qos) && qos.ValueKind == JsonValueKind.Object)
        {
            features.Add("qos");
            if (TryGetPropertyIgnoreCase(qos, "TimeoutValue", out var timeout) &&
                (timeout.ValueKind != JsonValueKind.Number || timeout.GetInt32() <= 0))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_QOS_INVALID",
                    "QoS TimeoutValue must be a positive number of milliseconds.",
                    path + ".QoSOptions.TimeoutValue");
            }

            if (TryGetPropertyIgnoreCase(qos, "DurationOfBreak", out var duration) &&
                (duration.ValueKind != JsonValueKind.Number || duration.GetInt32() <= 0))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_QOS_INVALID",
                    "QoS DurationOfBreak must be a positive number of milliseconds.",
                    path + ".QoSOptions.DurationOfBreak");
            }
        }

        var methods = TryGetPropertyIgnoreCase(route, "UpstreamHttpMethod", out var methodElement) ? methodElement : default;
        if (methods.ValueKind != JsonValueKind.Array || methods.GetArrayLength() == 0)
        {
            Add(diagnostics, "SNAPSHOT_OCELOT_INVALID", "A Route must declare UpstreamHttpMethod.", path);
        }

        if (!TryGetPropertyIgnoreCase(route, "DownstreamHostAndPorts", out var hosts) ||
            hosts.ValueKind != JsonValueKind.Array ||
            hosts.GetArrayLength() == 0)
        {
            Add(diagnostics, "SNAPSHOT_OCELOT_INVALID", "A Route must have at least one downstream host.", path);
        }
    }

    private static void ValidateGlobal(JsonElement global, List<SnapshotValidationDiagnostic> diagnostics)
    {
        RejectBitWriteMetadata(global, "ocelot.json.GlobalConfiguration", diagnostics);

        if (TryGetPropertyIgnoreCase(global, "RateLimitOptions", out var rateLimit) &&
            rateLimit.ValueKind == JsonValueKind.Object)
        {
            var period = GetStringIgnoreCase(rateLimit, "Period");
            if (!string.IsNullOrEmpty(period) && !OcelotRateLimitPeriod.IsMatch(period))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_RATE_LIMIT_INVALID",
                    $"Global rate limit period '{period}' is not an Ocelot duration.",
                    "ocelot.json.GlobalConfiguration.RateLimitOptions.Period");
            }
        }
    }

    private static void RejectUnknownProperties(
        JsonElement element,
        HashSet<string> allowed,
        string path,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_UNSUPPORTED_PROPERTY",
                    $"'{property.Name}' is not a supported Ocelot property.",
                    $"{path}.{property.Name}");
            }
        }
    }

    private static void RejectBitWriteMetadata(
        JsonElement element,
        string path,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Contains("bitwrite", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Contains("plugin", StringComparison.OrdinalIgnoreCase))
            {
                Add(
                    diagnostics,
                    "SNAPSHOT_OCELOT_BITWRITE_METADATA",
                    $"ocelot.json must not contain BitWrite-only metadata ('{property.Name}').",
                    $"{path}.{property.Name}");
            }
        }
    }

    // --- helpers ---------------------------------------------------------

    private static IEnumerable<PluginExecutionEntry> AllEntries(PluginExecutionPlan plan) =>
        plan.GatewayPlugins.Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins));

    private static IEnumerable<(PluginExecutionEntry Entry, ConfigurationScope Scope)> EntriesWithScope(
        PluginExecutionPlan plan)
    {
        foreach (var entry in plan.GatewayPlugins)
        {
            yield return (entry, ConfigurationScope.Gateway);
        }

        foreach (var entry in plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins))
        {
            yield return (entry, ConfigurationScope.Route);
        }
    }

    private static JsonDocument? TryParse(
        string content,
        string artifact,
        List<SnapshotValidationDiagnostic> diagnostics)
    {
        try
        {
            return JsonDocument.Parse(content);
        }
        catch (JsonException exception)
        {
            Add(
                diagnostics,
                "SNAPSHOT_ARTIFACT_INVALID_JSON",
                $"{artifact} is not valid JSON: {exception.Message}");
            return null;
        }
    }

    private static bool TryGetPropertyIgnoreCase(
        JsonElement element,
        string name,
        out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? GetStringIgnoreCase(JsonElement element, string name) =>
        TryGetPropertyIgnoreCase(element, name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int GetInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number)
            ? number
            : 0;
}
