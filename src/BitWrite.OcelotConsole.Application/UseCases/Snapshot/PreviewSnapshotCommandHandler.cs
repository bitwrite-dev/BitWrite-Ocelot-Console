using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainService = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// Builds and validates the artifact a snapshot would contain, without storing it.
/// </summary>
/// <remarks>
/// Creating a snapshot used to be one call that built, validated, hashed, versioned
/// and stored in a single step, which left the operator no point at which to look
/// at what was about to be sealed. This handler does everything except the last
/// two of those, so the management state can be reviewed before it becomes
/// immutable.
/// <para>
/// It deliberately does not allocate a version. Allocating here would burn a
/// number on a preview that may be abandoned, and the numbers are what a rollback
/// names.
/// </para>
/// <para>
/// The result is a preview of what the state produces right now. It is not a
/// reservation: the management state can change between this call and the create
/// that follows, so the create validates again rather than trusting a preview it
/// may never have received.
/// </para>
/// </remarks>
public class PreviewSnapshotCommandHandler
{
    private readonly IGlobalConfigurationRepository _globalConfigRepository;
    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IConfigurationBuilder _configurationBuilder;
    private readonly IRouteConflictDetector _routeConflictDetector;
    private readonly IConfigurationConsistencyValidator _consistencyValidator;
    private readonly IConfigurationCanonicalizer _canonicalizer;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;
    private readonly ISystemSettingsRepository _systemSettings;
    private readonly ISnapshotVersionAllocator _versionAllocator;
    private readonly IPluginRepository _pluginRepository;
    private readonly IPluginExecutionConfigurationCaptureProvider _captureProvider;
    private readonly ISnapshotValidator _snapshotValidator;

    public PreviewSnapshotCommandHandler(
        IGlobalConfigurationRepository globalConfigRepository,
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        IConfigurationBuilder configurationBuilder,
        IRouteConflictDetector routeConflictDetector,
        IConfigurationConsistencyValidator consistencyValidator,
        IConfigurationCanonicalizer canonicalizer,
        ISnapshotIntegrityVerifier integrityVerifier,
        ISystemSettingsRepository systemSettings,
        ISnapshotVersionAllocator versionAllocator,
        IPluginRepository pluginRepository,
        IPluginExecutionConfigurationCaptureProvider captureProvider,
        ISnapshotValidator snapshotValidator)
    {
        _globalConfigRepository = globalConfigRepository;
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _configurationBuilder = configurationBuilder;
        _routeConflictDetector = routeConflictDetector;
        _consistencyValidator = consistencyValidator;
        _canonicalizer = canonicalizer;
        _integrityVerifier = integrityVerifier;
        _systemSettings = systemSettings;
        _versionAllocator = versionAllocator;
        _pluginRepository = pluginRepository;
        _captureProvider = captureProvider;
        _snapshotValidator = snapshotValidator;
    }

    public async Task<PreviewSnapshotResponse> HandleAsync(
        CancellationToken cancellationToken = default,
        string initiatedBy = "dashboard")
    {
        var globalConfig = await _globalConfigRepository.GetAsync(cancellationToken);
        var routes = await _routeRepository.GetAllAsync(cancellationToken);
        var services = await _serviceRepository.GetAllAsync(cancellationToken);
        var plugins = await _pluginRepository.GetAllAsync(cancellationToken);
        var ocelotVersion = (await _systemSettings.GetAsync(cancellationToken)).OcelotVersion;

        var routeConfigs = routes.Select(RouteConfigurationMapper.Map).ToList();

        // An unbuildable configuration cannot be validated, so this is reported
        // as a failed rule rather than as an exception: the page is supposed to
        // show why it cannot go on, not to fall over.
        var results = new List<ValidationResult>();
        OcelotConfiguration? ocelotConfig = null;
        string? content = null;
        string? hash = null;
        ConfigurationHash? computedHash = null;

        try
        {
            // Until first-run has chosen a version there is no shape to emit, and
            // `BuildConfiguration` takes a non-nullable one. Reporting the gap
            // keeps the reason on the page; passing null through would be a null
            // reference with nothing to say about it.
            var version = ocelotVersion
                ?? throw new InvalidOperationException(
                    "No Ocelot version has been chosen yet. Complete first-run setup before " +
                    "creating a snapshot.");

            ocelotConfig = _configurationBuilder.BuildConfiguration(
                routeConfigs,
                MapToGlobalConfiguration(globalConfig),
                version,
                plugins,
                services);

            // Canonicalise once and hash the exact string that would be stored, so
            // the hash shown here is the hash the snapshot would carry. Hashing the
            // object instead would produce a different text and never match.
            content = _canonicalizer.CanonicalizeJson(ocelotConfig);
            computedHash = _integrityVerifier.ComputeHash(content);
            hash = computedHash.Value;
        }
        catch (Exception ex)
        {
            results.Add(new ValidationResult(
                "ConfigurationBuild",
                false,
                $"The management state could not be turned into a configuration: {ex.Message}"));
        }

        if (content is not null)
        {
            results.AddRange(ValidateRouteConflicts(routes));
            results.AddRange(ValidateReferences(routes, services));
            results.AddRange(ValidateOcelotFeatures(routes, ocelotVersion!));
        }

        results.Add(ValidateNotEmpty(routes));

        // Not consumed: a preview does not allocate. The next number is reported
        // as what the snapshot would take, which is the number a rollback names,
        // so it must not be spent on a preview that gets abandoned.
        var nextVersion = _versionAllocator.CurrentVersion.Value + 1;
        var actor = string.IsNullOrWhiteSpace(initiatedBy) ? "dashboard" : initiatedBy.Trim();
        SnapshotArtifactSet? artifacts = null;

        // Preview uses the same activation/binding capture and artifact factory
        // as Snapshot creation, so the three tabs show the release that sealing
        // would produce rather than a UI-generated approximation.
        if (content is not null && computedHash is not null && ocelotVersion is not null)
        {
            try
            {
                var capture = await _captureProvider.CaptureAsync(cancellationToken);
                var planResult = PluginExecutionPlanBuilder.Build(capture);
                if (!planResult.IsValid || planResult.Plan is null)
                {
                    var details = string.Join("; ", planResult.Diagnostics.Select(
                        diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
                    results.Add(new ValidationResult("PluginExecutionPlan", false, details));
                }
                else
                {
                    artifacts = SnapshotArtifactFactory.Create(
                        content,
                        planResult.Plan,
                        new SnapshotManifestContext(capture.SourceRevision, actor, CreatedAt: null));
                    var snapshotForValidation = DomainSnapshot.Create(
                        content,
                        computedHash,
                        SnapshotVersion.From(nextVersion),
                        actor,
                        artifacts: artifacts);
                    var capturedGatewayPlugins = capture.Plugins
                        .Where(plugin => plugin.Group == PluginGroup.Gateway)
                        .ToDictionary(
                            plugin => plugin.PluginId.Value,
                            plugin => new CapturedGatewayPluginValidationMetadata(
                                plugin.GatewaySchema,
                                plugin.SupportedOcelotVersions),
                            StringComparer.Ordinal);
                    var pluginValidation = _snapshotValidator.ValidateForSealing(
                        snapshotForValidation,
                        ocelotVersion,
                        capturedGatewayPlugins);
                    if (!pluginValidation.IsValid)
                    {
                        var details = string.Join("; ", pluginValidation.Diagnostics.Select(
                            diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
                        results.Add(new ValidationResult("PluginSnapshot", false, details));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                artifacts = null;
                results.Add(new ValidationResult(
                    "PluginComposition",
                    false,
                    $"The Plugin execution plan or Snapshot artifacts could not be resolved: {ex.Message}"));
            }
        }

        // Composition is read from the resolved artifacts. The manifest is the
        // authority for Plugin versions and contains only entries in the plan.
        var composition = content is null
            ? new SnapshotCompositionSummary(0, 0, Array.Empty<string>())
            : new SnapshotCompositionSummary(
                SnapshotComposition.RouteCount(content) ?? 0,
                SnapshotComposition.ServiceCount(content) ?? 0,
                SnapshotComposition.PluginVersions(artifacts));

        // Only the rules that block. The empty-state warning is shown on the page
        // without gating the step, because clearing a gateway is a legitimate
        // reason to seal an artifact with no routes.
        var blocking = results.Where(result => result.Rule != "HasContent").ToList();

        return new PreviewSnapshotResponse(
            content,
            hash,
            composition,
            results,
            blocking.All(result => result.IsValid),
            // Null until first-run. Calling ToString on it was the null reference
            // the create page surfaced, and it happened after every rule had run —
            // so a preview that reported everything else could not be shown at all.
            ocelotVersion?.ToString() ?? "not chosen",
            nextVersion,
            artifacts);
    }

    private IEnumerable<ValidationResult> ValidateRouteConflicts(IReadOnlyList<DomainRoute> routes)
    {
        var routeKeys = routes.Select(route => (route.Id, route.RouteKey)).ToList();
        var conflicts = new List<RouteKey>();

        foreach (var (id, key) in routeKeys)
        {
            conflicts.AddRange(_routeConflictDetector.DetectConflicts(key, routeKeys, id));
        }

        // Reported as a rule that failed rather than an exception. Throwing here
        // would make "your routes conflict" indistinguishable from "the server is
        // broken", and only one of those is the operator's to fix.
        return
        [
            new ValidationResult(
                "RouteConflicts",
                conflicts.Count == 0,
                conflicts.Count == 0
                    ? null
                    : $"Overlapping routes: {string.Join(", ", conflicts.Select(conflict => conflict.ToSignature()))}")
        ];
    }

    private IEnumerable<ValidationResult> ValidateReferences(
        IReadOnlyList<DomainRoute> routes,
        IReadOnlyList<DomainService> services)
    {
        var serviceErrors = _consistencyValidator.ValidateServiceReferences(
            routes.Select(route => route.ServiceId),
            services.Select(service => service.Id));

        var targetErrors = _consistencyValidator.ValidateDownstreamTargets(
            routes.SelectMany(route => route.DownstreamTargets));

        var errors = serviceErrors.Concat(targetErrors).ToList();

        return
        [
            new ValidationResult(
                "References",
                errors.Count == 0,
                errors.Count == 0
                    ? null
                    : string.Join("; ", errors.Select(error => $"{error.Code}: {error.Message}")))
        ];
    }

    private IEnumerable<ValidationResult> ValidateOcelotFeatures(
        IReadOnlyList<DomainRoute> routes,
        OcelotVersion ocelotVersion)
    {
        // Only reached once something was built, which cannot happen without a
        // version: the builder refuses first. So this is never null here, and a
        // guard here would be a branch nothing can reach.
        //
        // Checked against the configured version rather than a hard-coded one, so
        // a feature that the chosen version cannot express is caught here instead
        // of by a gateway refusing to start.
        var errors = _consistencyValidator.ValidateGlobalConfiguration(
            ocelotVersion,
            routes.SelectMany(GetFeaturesFromRoute).Distinct().ToList());

        return
        [
            new ValidationResult(
                "OcelotCapabilities",
                errors.Count == 0,
                errors.Count == 0
                    ? null
                    : string.Join("; ", errors.Select(error => $"{error.Code}: {error.Message}")))
        ];
    }

    /// <summary>
    /// A snapshot with no routes in it is almost never intended.
    /// </summary>
    /// <remarks>
    /// Reported as a warning, and deliberately excluded from the validity flag:
    /// sealing an empty artifact is occasionally the point — clearing a gateway —
    /// so the operator is told and decides. A rule that blocked the step would
    /// make that impossible and would be inventing a restriction the domain does
    /// not have.
    /// </remarks>
    private static ValidationResult ValidateNotEmpty(IReadOnlyList<DomainRoute> routes)
    {
        return new ValidationResult(
            "HasContent",
            routes.Count > 0,
            routes.Count == 0
                ? "Warning: no routes are configured. This snapshot would publish an empty configuration to every gateway."
                : null);
    }

    private static DomainGlobalConfig MapToGlobalConfiguration(
        BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.GlobalConfiguration globalConfig) =>
        new()
        {
            BaseUrl = globalConfig.BaseUrl,
            RequestIdKey = globalConfig.RequestIdKey,
            RateLimit = globalConfig.RateLimit
        };

    private static IEnumerable<string> GetFeaturesFromRoute(DomainRoute route)
    {
        if (route.AuthenticationOptions != null) yield return "authentication";
        if (route.RateLimitOptions != null) yield return "rate-limiting";
        if (route.QoSOptions != null) yield return "qos";
        if (route.CacheOptions != null) yield return "caching";
        if (route.LoadBalancerOptions != null) yield return "load-balancing";
        if (route.HeaderOptions != null) yield return "header-transformation";
        if (route.ClaimOptions != null) yield return "claim-transformation";
        if (route.QueryOptions != null) yield return "query-string-transformation";
    }
}
