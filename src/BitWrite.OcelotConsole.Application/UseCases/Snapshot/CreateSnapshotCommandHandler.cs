using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using Microsoft.Extensions.Logging;
using DomainDownstreamTarget = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.DownstreamTarget;
using DomainGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainRouteConfig = BitWrite.OcelotConsole.Domain.Services.RouteConfiguration;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using DomainValidationResult = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.ValidationResult;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

public class CreateSnapshotCommandHandler
{
    private readonly IGlobalConfigurationRepository _globalConfigRepository;
    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly IConfigurationBuilder _configurationBuilder;
    private readonly IRouteConflictDetector _routeConflictDetector;
    private readonly IConfigurationConsistencyValidator _consistencyValidator;
    private readonly IOcelotFeatureResolver _ocelotFeatureResolver;
    private readonly IConfigurationCanonicalizer _canonicalizer;
    private readonly ISystemSettingsRepository _systemSettings;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;
    private readonly ISnapshotVersionAllocator _versionAllocator;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IPluginRepository _pluginRepository;
    private readonly IPluginActivationProfileRepository _activationProfileRepository;
    private readonly IConfigurationRevisionStore _revisionStore;
    private readonly IPluginExecutionConfigurationCaptureProvider _captureProvider;
    private readonly ISnapshotValidator _snapshotValidator;
    private readonly IFencedDistributedLock _fencedLock;
    private readonly ILogger<CreateSnapshotCommandHandler>? _logger;

    public CreateSnapshotCommandHandler(
        IGlobalConfigurationRepository globalConfigRepository,
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        ISnapshotRepository snapshotRepository,
        IConfigurationBuilder configurationBuilder,
        IRouteConflictDetector routeConflictDetector,
        IConfigurationConsistencyValidator consistencyValidator,
        IOcelotFeatureResolver ocelotFeatureResolver,
        IConfigurationCanonicalizer canonicalizer,
        ISystemSettingsRepository systemSettings,
        ISnapshotIntegrityVerifier integrityVerifier,
        ISnapshotVersionAllocator versionAllocator,
        IDomainEventDispatcher eventDispatcher,
        IPluginRepository pluginRepository,
        IPluginActivationProfileRepository activationProfileRepository,
        IConfigurationRevisionStore revisionStore,
        IPluginExecutionConfigurationCaptureProvider captureProvider,
        ISnapshotValidator snapshotValidator,
        IFencedDistributedLock fencedLock,
        ILogger<CreateSnapshotCommandHandler>? logger = null)
    {
        _globalConfigRepository = globalConfigRepository;
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _snapshotRepository = snapshotRepository;
        _configurationBuilder = configurationBuilder;
        _routeConflictDetector = routeConflictDetector;
        _consistencyValidator = consistencyValidator;
        _ocelotFeatureResolver = ocelotFeatureResolver;
        _canonicalizer = canonicalizer;
        _systemSettings = systemSettings;
        _integrityVerifier = integrityVerifier;
        _versionAllocator = versionAllocator;
        _eventDispatcher = eventDispatcher;
        _pluginRepository = pluginRepository;
        _activationProfileRepository = activationProfileRepository;
        _revisionStore = revisionStore;
        _captureProvider = captureProvider;
        _snapshotValidator = snapshotValidator;
        _fencedLock = fencedLock;
        _logger = logger;
    }

    public async Task<SnapshotVersion> HandleAsync(CreateSnapshotCommand command, CancellationToken cancellationToken = default)
    {
        // 1. Load all management state
        var globalConfig = await _globalConfigRepository.GetAsync(cancellationToken);
        var routes = await _routeRepository.GetAllAsync(cancellationToken);
        var services = await _serviceRepository.GetAllAsync(cancellationToken);
        var plugins = await _pluginRepository.GetAllAsync(cancellationToken);

        // 1.5. Guard: refuse to create a snapshot when nothing is pending.
        //
        // The committed configuration revision is the authority: every
        // Snapshot-affecting mutation (Route, Service, GlobalConfiguration,
        // Plugin registration/enablement/configuration, bindings, activation,
        // ordering) bumps it, so Plugin-only changes are eligible even when the
        // Ocelot document would be unchanged.
        var committedRevision = await _revisionStore.GetCurrentAsync(cancellationToken);
        var lastCapturedRevision = await _revisionStore.GetLastCapturedAsync(cancellationToken);

        // Migration only: data written before revision tracking has no revision,
        // so its IsDraft flags are the only pending signal.
        var legacyPending = false;
        if (committedRevision.Value == 0)
        {
            var activationProfile =
                await _activationProfileRepository.GetAsync(cancellationToken);

            legacyPending =
                routes.Any(r => r.IsDraft) ||
                services.Any(s => s.IsDraft) ||
                globalConfig.IsDraft ||
                activationProfile?.IsDraft == true;
        }

        if (committedRevision.Value <= lastCapturedRevision.Value && !legacyPending)
        {
            throw new InvalidOperationException(
                "No pending changes to capture. Create a snapshot only after a change to a route, service, global configuration, or Plugin state.");
        }

        // 1.6. One stable capture, and the Plugin Execution Plan composed from it.
        //
        // The capture provider guarantees a single committed revision; its
        // SourceRevision is the provenance carried into the manifest and the
        // revision that may be acknowledged later.
        var capture = await _captureProvider.CaptureAsync(cancellationToken);

        if (!long.TryParse(capture.SourceRevision, out var capturedRevisionValue))
        {
            throw new InvalidOperationException(
                $"The configuration capture returned an invalid source revision '{capture.SourceRevision}'.");
        }

        var capturedRevision = ConfigurationRevision.From(capturedRevisionValue);

        var planResult = PluginExecutionPlanBuilder.Build(capture);
        if (!planResult.IsValid || planResult.Plan is null)
        {
            throw new InvalidOperationException(
                "Plugin execution plan composition failed: " +
                string.Join("; ", planResult.Diagnostics.Select(
                    diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")));
        }

        var executionPlan = planResult.Plan;

        // Convert to RouteConfiguration for ConfigurationBuilder
        var routeConfigs = routes.Select(RouteConfigurationMapper.Map).ToList();

        // 2. Build Ocelot configuration using Domain Service
        var ocelotVersion = (await _systemSettings.GetAsync(cancellationToken)).OcelotVersion!;

        var ocelotConfig = _configurationBuilder.BuildConfiguration(
            routeConfigs,
            MapToGlobalConfiguration(globalConfig),
            ocelotVersion,
            plugins,
            services);

        // 3. 5 Validation Layers
        // 3.1 Domain Validation - each aggregate validates itself
        // (Already validated during aggregate operations)

        // 3.2–3.4 Run every rule, then decide.
        //
        // These used to throw at the first failure, which meant an operator fixing
        // one problem was told about the next one only after fixing the first —
        // and the results were computed and then thrown away, so a snapshot that
        // failed left no record of why. Collecting first costs nothing and answers
        // everything at once.
        var results = new List<DomainValidationResult>();

        // 3.2 Route conflicts.
        var routeKeys = routes.Select(r => (r.Id, r.RouteKey)).ToList();
        var allConflicts = new List<RouteKey>();

        foreach (var (id, key) in routeKeys)
        {
            allConflicts.AddRange(_routeConflictDetector.DetectConflicts(key, routeKeys, id));
        }

        results.Add(new DomainValidationResult
        {
            Rule = "RouteConflicts",
            IsValid = allConflicts.Count == 0,
            Message = allConflicts.Count == 0
                ? null
                : $"Overlapping routes: {string.Join(", ", allConflicts.Select(c => c.ToSignature()))}",
        });

        // 3.3 References.
        var referenceErrors = _consistencyValidator
            .ValidateServiceReferences(routes.Select(r => r.ServiceId), services.Select(s => s.Id))
            .Concat(_consistencyValidator.ValidateDownstreamTargets(
                routes.SelectMany(r => r.DownstreamTargets)))
            .ToList();

        results.Add(new DomainValidationResult
        {
            Rule = "References",
            IsValid = referenceErrors.Count == 0,
            Message = referenceErrors.Count == 0
                ? null
                : string.Join("; ", referenceErrors.Select(e => $"{e.Code}: {e.Message}")),
        });

        // 3.4 Ocelot features, checked against the configured version rather than a
        // hard-coded one. It used V20_0 whatever the installation had chosen, so a
        // deployment targeting 18 was validated against 20's capabilities.
        var capabilityErrors = _consistencyValidator.ValidateGlobalConfiguration(
            (await _systemSettings.GetAsync(cancellationToken)).OcelotVersion ?? OcelotVersion.V20_0,
            routes.SelectMany(GetFeaturesFromRoute).Distinct().ToList());

        results.Add(new DomainValidationResult
        {
            Rule = "OcelotCapabilities",
            IsValid = capabilityErrors.Count == 0,
            Message = capabilityErrors.Count == 0
                ? null
                : string.Join("; ", capabilityErrors.Select(e => $"{e.Code}: {e.Message}")),
        });

        // A warning rather than a failure: sealing an artifact with no routes is
        // occasionally deliberate — clearing a gateway — so the operator is told and
        // decides. A rule that blocked here would invent a restriction the domain
        // does not have.
        results.Add(new DomainValidationResult
        {
            Rule = "HasContent",
            IsValid = routes.Count > 0,
            Message = routes.Count == 0
                ? "Warning: no routes are configured. This snapshot would publish an empty configuration to every gateway."
                : null,
        });

        // `HasContent` is a warning, not a failure: it says the snapshot would
        // publish an empty configuration, but sealing one is occasionally how a
        // gateway gets cleared, so the operator is told and decides. Treating it as
        // a failure here would make that impossible — and would have quietly
        // contradicted the create page, which shows the same rule as a warning and
        // lets the step through.
        var failures = results
            .Where(r => !r.IsValid && !r.Message!.StartsWith("Warning", StringComparison.Ordinal))
            .ToList();

        if (failures.Any())
        {
            var summary = string.Join("; ", failures.Select(f => $"{f.Rule}: {f.Message}"));
            await _eventDispatcher.DispatchAsync(
                new SnapshotValidationFailed(SnapshotVersion.First(), summary),
                cancellationToken);
            throw new InvalidOperationException($"Snapshot validation failed: {summary}");
        }

        // 4. Canonicalize once, then hash exactly the string that is stored.
        //
        // The stored hash must cover Snapshot.Content, because that is what
        // VerifyIntegrity hashes when it re-reads a snapshot. Hashing the
        // configuration object instead — CalculateConfigurationHash canonicalises
        // it into a different, human-readable text format — guaranteed a
        // mismatch, so every snapshot failed its own integrity check.
        var canonicalJson = _canonicalizer.CanonicalizeJson(ocelotConfig);
        var hash = _integrityVerifier.ComputeHash(canonicalJson);

        // 5. Version Allocation
        var version = _versionAllocator.AllocateNext();

        // 6. Create Snapshot aggregate with the complete immutable artifact set.
        //
        // The Ocelot artifact is the standard document above; the extensions
        // artifact is the immutable plan, and the manifest locks the exact Plugin
        // entries it contains. SourceRevision ties the release to the capture.
        var artifacts = SnapshotArtifactFactory.Create(
            canonicalJson,
            executionPlan,
            // No wall-clock timestamp: identical inputs must produce identical
            // manifest bytes and aggregate hashes. The Snapshot itself records when
            // it was created, and SourceRevision/createdBy remain as provenance.
            new SnapshotManifestContext(
                capture.SourceRevision,
                command.InitiatedBy,
                CreatedAt: null));

        var snapshot = DomainSnapshot.Create(
            canonicalJson,
            hash,
            version,
            command.InitiatedBy,
            validationResults: results,
            artifacts: artifacts);

        // 6.5. Complete Plugin-aware validation before the Snapshot can be sealed.
        // Gateway package schema and compatibility come from this same stable
        // capture, not the local catalog or a newer imported package.
        var capturedGatewayPlugins = capture.Plugins
            .Where(plugin => plugin.Group == PluginGroup.Gateway)
            .ToDictionary(
                plugin => plugin.PluginId.Value,
                plugin => new CapturedGatewayPluginValidationMetadata(
                    plugin.GatewaySchema,
                    plugin.SupportedOcelotVersions),
                StringComparer.Ordinal);
        var snapshotValidation = _snapshotValidator.ValidateForSealing(
            snapshot,
            ocelotVersion,
            capturedGatewayPlugins);
        if (!snapshotValidation.IsValid)
        {
            var details = string.Join(
                "; ",
                snapshotValidation.Diagnostics.Select(
                    diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
            throw new InvalidOperationException($"Snapshot validation failed: {details}");
        }

        // 7. Persist Snapshot under every Plugin lock in the execution plan.
        var snapshotPluginIds = SnapshotManifestBuilder.LockPlugins(executionPlan)
            .Select(entry => PluginId.From(entry.PluginId))
            .ToArray();
        var lease = await PluginFenceCoordinator.AcquireAsync(
            _fencedLock, snapshotPluginIds, cancellationToken, _logger);
        try
        {
            var registrations = await PluginFenceCoordinator.CaptureRegistrationsAsync(
                _pluginRepository,
                lease.PluginIds,
                requiredGroup: null,
                cancellationToken);
            ValidatePlanAgainstRegistrations(executionPlan, registrations);
            await _snapshotRepository.AddFencedAsync(
                snapshot,
                PluginFenceCoordinator.ToWrite(lease, registrations, capturedRevision.Value),
                cancellationToken);
        }
        finally
        {
            await PluginFenceCoordinator.ReleaseAsync(_fencedLock, lease.HeldLocks, _logger);
        }

        // 7.5 Clear the pending-capture flag on everything the snapshot sealed.
        //
        // 7.5. Acknowledge the captured revision.
        //
        // The acknowledgement is a compare-and-set: it applies only when the
        // committed revision is still the one this snapshot started from. A
        // concurrent edit advances the revision, so a stale snapshot cannot
        // clear it and that newer change stays pending for the next snapshot.
        // The pending flags are display state and are cleared only when the
        // acknowledgement applied; the acknowledgement writes do not bump the
        // revision themselves.
        var acknowledged = await _revisionStore.AcknowledgeAsync(capturedRevision, cancellationToken);

        if (acknowledged)
        {
            foreach (var route in routes)
            {
                await _routeRepository.MarkCapturedAsync(route.Id, cancellationToken);
            }

            foreach (var service in services)
            {
                await _serviceRepository.MarkCapturedAsync(service.Id, cancellationToken);
            }

            await _globalConfigRepository.MarkCapturedAsync(cancellationToken);
            await _activationProfileRepository.MarkCapturedAsync(cancellationToken);
        }

        // 8. Raise domain event
        var createdEvent = new SnapshotCreated(version, hash, command.InitiatedBy);
        await _eventDispatcher.DispatchAsync(createdEvent, cancellationToken);

        // 9. Raise audit event
        var auditEvent = new AuditRecorded(
            command.InitiatedBy,
            "CreateSnapshot",
            "Snapshot",
            version.Value.ToString(),
            "Success"
        );
        await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

        return version;
    }

    private DomainGlobalConfig MapToGlobalConfiguration(BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.GlobalConfiguration globalConfig)
    {
        return new DomainGlobalConfig
        {
            BaseUrl = globalConfig.BaseUrl,
            RequestIdKey = globalConfig.RequestIdKey,
            RateLimit = globalConfig.RateLimit
        };
    }

    private IEnumerable<string> GetFeaturesFromRoute(DomainRoute route)
    {
        var features = new List<string>();

        if (route.AuthenticationOptions != null)
            features.Add("authentication");
        if (route.RateLimitOptions != null)
            features.Add("rate-limiting");
        if (route.QoSOptions != null)
            features.Add("qos");
        if (route.CacheOptions != null)
            features.Add("caching");
        if (route.LoadBalancerOptions != null)
            features.Add("load-balancing");
        if (route.HeaderOptions != null)
            features.Add("header-transformation");
        if (route.ClaimOptions != null)
            features.Add("claim-transformation");
        if (route.QueryOptions != null)
            features.Add("query-string-transformation");

        return features;
    }
    private static void ValidatePlanAgainstRegistrations(
        BitWrite.OcelotConsole.Gateway.Abstractions.PluginExecutionPlan plan,
        IReadOnlyDictionary<string, BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin> registrations)
    {
        foreach (var entry in SnapshotManifestBuilder.LockPlugins(plan))
        {
            var registration = registrations[entry.PluginId];
            if (!string.Equals(
                    registration.Metadata.Version,
                    entry.PackageVersion,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    registration.Metadata.PackageDigest,
                    entry.ContentDigest,
                    StringComparison.Ordinal))
            {
                throw new DomainException(
                    $"Plugin '{entry.PluginId}' metadata changed after the execution plan was composed.",
                    "PLUGIN_REVISION_CONFLICT");
            }
        }
    }

}
