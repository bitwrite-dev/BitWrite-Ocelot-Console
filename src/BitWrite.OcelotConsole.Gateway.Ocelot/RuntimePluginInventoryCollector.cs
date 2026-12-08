using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Collects a Gateway-owned Runtime Plugin inventory snapshot from the
/// authoritative Runtime catalog and lifecycle observations.
/// </summary>
public interface IRuntimePluginInventoryCollector
{
    /// <summary>
    /// Collects one snapshot. Health is evaluated on demand only.
    /// </summary>
    /// <param name="cancellationToken">The caller's cancellation token.</param>
    /// <returns>The collected inventory snapshot.</returns>
    ValueTask<RuntimePluginInventorySnapshot> CollectAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Default <see cref="IRuntimePluginInventoryCollector"/> implementation.
/// </summary>
/// <remarks>
/// <para>
/// Registered facts come from <see cref="IRuntimePluginCatalog"/>; lifecycle
/// facts come from the Stage 1 per-Capability snapshot. Installation evidence
/// is always <see cref="RuntimeInstallationEvidence.Unknown"/> because the
/// catalog records compile-time registration, not physical deployment.
/// </para>
/// <para>
/// Health evaluation is deferred until the owning Plugin's lifecycle has
/// successfully started, uses a bounded timeout per Capability, and never
/// converts an unavailable contributor, exception, or timeout into
/// <see cref="RuntimeHealthStatus.Healthy"/>. Compatibility is reported as
/// <see cref="RuntimeCompatibilityState.NotEvaluated"/> until an evaluator
/// backed by verified host facts exists.
/// </para>
/// </remarks>
internal sealed class RuntimePluginInventoryCollector : IRuntimePluginInventoryCollector
{
    private static readonly TimeSpan DefaultHealthTimeout = TimeSpan.FromSeconds(2);

    private readonly IRuntimePluginCatalog _catalog;
    private readonly RuntimePluginLifecycle _lifecycle;
    private readonly GatewayIdentity _gateway;
    private readonly IServiceProvider _services;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _healthTimeout;

    /// <summary>
    /// Initializes a collector with framework defaults.
    /// </summary>
    /// <param name="catalog">The authoritative Runtime catalog.</param>
    /// <param name="lifecycle">The Runtime Plugin lifecycle.</param>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="services">The Gateway service provider for health contexts.</param>
    public RuntimePluginInventoryCollector(
        IRuntimePluginCatalog catalog,
        RuntimePluginLifecycle lifecycle,
        GatewayIdentity gateway,
        IServiceProvider services)
        : this(catalog, lifecycle, gateway, services, TimeProvider.System, DefaultHealthTimeout)
    {
    }

    /// <summary>
    /// Initializes a collector with explicit time and timeout policy.
    /// </summary>
    /// <param name="catalog">The authoritative Runtime catalog.</param>
    /// <param name="lifecycle">The Runtime Plugin lifecycle.</param>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="services">The Gateway service provider for health contexts.</param>
    /// <param name="timeProvider">The clock used for collection timestamps.</param>
    /// <param name="healthTimeout">The bounded timeout for each health evaluation.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is not positive.</exception>
    public RuntimePluginInventoryCollector(
        IRuntimePluginCatalog catalog,
        RuntimePluginLifecycle lifecycle,
        GatewayIdentity gateway,
        IServiceProvider services,
        TimeProvider timeProvider,
        TimeSpan healthTimeout)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(lifecycle);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (healthTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(healthTimeout),
                "The health evaluation timeout must be positive.");
        }

        _catalog = catalog;
        _lifecycle = lifecycle;
        _gateway = gateway;
        _services = services;
        _timeProvider = timeProvider;
        _healthTimeout = healthTimeout;
    }

    /// <inheritdoc />
    public async ValueTask<RuntimePluginInventorySnapshot> CollectAsync(
        CancellationToken cancellationToken)
    {
        var collectedAt = _timeProvider.GetUtcNow();
        var diagnostics = new List<PluginDiagnostic>();

        try
        {
            var observations = _lifecycle.GetLifecycleSnapshot()
                .GroupBy(static state => state.PluginId.Value, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.ToDictionary(
                        state => state.CapabilityId.Value,
                        StringComparer.Ordinal),
                    StringComparer.Ordinal);

            var plugins = new List<RuntimePluginInventoryEntry>();

            foreach (var manifest in _catalog.Manifests.OrderBy(
                         item => item.Id, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pluginId = PluginId.Create(manifest.Id!);
                var pluginDiagnostics = new List<PluginDiagnostic>();
                var capabilityEntries = new List<RuntimeCapabilityInventoryEntry>();
                var incomplete = false;

                var descriptors = (manifest.Capabilities ?? [])
                    .Where(descriptor =>
                        descriptor is not null &&
                        descriptor.Id is not null &&
                        (descriptor.Host & PluginHost.GatewayRuntime) != 0)
                    .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal);

                foreach (var descriptor in descriptors)
                {
                    var capabilityId = CapabilityId.Create(descriptor.Id!);
                    observations.TryGetValue(pluginId.Value, out var pluginObservations);
                    RuntimeCapabilityLifecycleState? observation = null;
                    pluginObservations?.TryGetValue(capabilityId.Value, out observation);

                    var state = observation is null
                        ? new RuntimeCapabilityLifecycleState(
                            pluginId,
                            capabilityId,
                            RuntimeConfigurePhase.NotRun,
                            RuntimeStartPhase.NotRun,
                            null)
                        : observation;

                    var initialization = MapInitialization(state);
                    if (initialization == RuntimeInitializationState.MissingImplementation ||
                        state.Configure == RuntimeConfigurePhase.Failed ||
                        state.Start is RuntimeStartPhase.Failed or RuntimeStartPhase.RolledBack)
                    {
                        incomplete = true;
                    }

                    var capabilityDiagnostics = new List<PluginDiagnostic>(state.Diagnostics);
                    var health = RuntimeHealthStatus.Unknown;

                    if (!_catalog.TryGetCapability(pluginId, capabilityId, out var capability))
                    {
                        capabilityDiagnostics.Add(new PluginDiagnostic(
                            PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation,
                            DiagnosticSeverity.Error,
                            DiagnosticStage.Registration,
                            $"Manifest of Plugin '{pluginId}' declares Capability '{capabilityId}' " +
                            "but no implementation is registered in the Runtime catalog.",
                            pluginId,
                            capabilityId,
                            "Gateway:Inventory"));
                        initialization = RuntimeInitializationState.MissingImplementation;
                        incomplete = true;
                    }
                    else if (PluginStarted(pluginObservations?.Values))
                    {
                        health = await EvaluateHealthAsync(
                                pluginId,
                                capabilityId,
                                capability,
                                capabilityDiagnostics,
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (health == RuntimeHealthStatus.Unknown &&
                            capabilityDiagnostics.Any(diagnostic =>
                                diagnostic.Code == PluginDiagnosticCodes.RuntimeHealthEvaluationFailed ||
                                diagnostic.Code == PluginDiagnosticCodes.RuntimeHealthEvaluationTimedOut))
                        {
                            incomplete = true;
                        }
                    }

                    capabilityEntries.Add(new RuntimeCapabilityInventoryEntry(
                        capabilityId,
                        descriptor.Type,
                        descriptor.ContractVersion,
                        initialization,
                        health,
                        RuntimeCompatibilityState.NotEvaluated,
                        state,
                        capabilityDiagnostics));

                    pluginDiagnostics.AddRange(state.Diagnostics);
                }

                _catalog.TryGetPackage(pluginId, out var package);

                plugins.Add(new RuntimePluginInventoryEntry(
                    pluginId,
                    SemanticVersion.Parse(manifest.Version!),
                    package?.PackageId,
                    package?.Version,
                    package?.PackageDigest,
                    string.IsNullOrWhiteSpace(package?.PackageDigest)
                        ? RuntimePackageDigestEvidence.None
                        : RuntimePackageDigestEvidence.Declared,
                    RuntimeInstallationEvidence.Unknown,
                    RuntimeRegistrationState.Registered,
                    RuntimeCompatibilityState.NotEvaluated,
                    capabilityEntries,
                    pluginDiagnostics));

                if (incomplete)
                {
                    diagnostics.Add(new PluginDiagnostic(
                        PluginDiagnosticCodes.RuntimeInventoryCollectionFailed,
                        DiagnosticSeverity.Warning,
                        DiagnosticStage.Runtime,
                        $"Inventory for Plugin '{pluginId}' is incomplete; see Capability diagnostics.",
                        pluginId,
                        path: "Gateway:Inventory"));
                }
            }

            return new RuntimePluginInventorySnapshot(
                collectedAt,
                diagnostics.Count > 0
                    ? RuntimeCollectionOutcome.Partial
                    : RuntimeCollectionOutcome.Complete,
                plugins,
                diagnostics);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new RuntimePluginInventorySnapshot(
                collectedAt,
                RuntimeCollectionOutcome.Failed,
                [],
                [
                    new PluginDiagnostic(
                        PluginDiagnosticCodes.RuntimeInventoryCollectionFailed,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.Runtime,
                        $"Gateway inventory collection failed: {exception.GetType().Name}.",
                        path: "Gateway:Inventory"),
                ]);
        }
    }

    private static RuntimeInitializationState MapInitialization(
        RuntimeCapabilityLifecycleState state)
    {
        if (state.Diagnostics.Any(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation ||
                diagnostic.Code == PluginDiagnosticCodes.MissingCapabilityDependency))
        {
            return RuntimeInitializationState.MissingImplementation;
        }

        if (state.Configure == RuntimeConfigurePhase.Failed ||
            state.Start is RuntimeStartPhase.Failed or RuntimeStartPhase.RolledBack)
        {
            return RuntimeInitializationState.InitializationFailed;
        }

        if (state.Configure == RuntimeConfigurePhase.Succeeded &&
            state.Start is RuntimeStartPhase.Started or RuntimeStartPhase.NotApplicable)
        {
            return RuntimeInitializationState.Initialized;
        }

        return RuntimeInitializationState.NotStarted;
    }

    private static bool PluginStarted(
        IEnumerable<RuntimeCapabilityLifecycleState>? observations)
    {
        var states = observations?.ToArray() ?? [];
        return states.Length > 0 &&
               states.All(state =>
                   state.Configure == RuntimeConfigurePhase.Succeeded &&
                   state.Start is RuntimeStartPhase.Started or RuntimeStartPhase.NotApplicable);
    }

    private async ValueTask<RuntimeHealthStatus> EvaluateHealthAsync(
        PluginId pluginId,
        CapabilityId capabilityId,
        IRuntimeCapability? capability,
        List<PluginDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        if (capability is not IRuntimeHealthContributor contributor)
        {
            return RuntimeHealthStatus.Unknown;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_healthTimeout);

        try
        {
            var report = await contributor
                .GetHealthAsync(
                    new RuntimeHealthContext(_gateway, pluginId, capabilityId, _services),
                    timeout.Token)
                .ConfigureAwait(false);

            if (report is null)
            {
                diagnostics.Add(HealthDiagnostic(
                    PluginDiagnosticCodes.RuntimeHealthEvaluationFailed,
                    pluginId,
                    capabilityId,
                    "Health contributor returned no report."));
                return RuntimeHealthStatus.Unknown;
            }

            return report.Status;
        }
        catch (OperationCanceledException) when (
            timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            diagnostics.Add(HealthDiagnostic(
                PluginDiagnosticCodes.RuntimeHealthEvaluationTimedOut,
                pluginId,
                capabilityId,
                $"Health evaluation exceeded the {_healthTimeout} timeout."));
            return RuntimeHealthStatus.Unknown;
        }
        catch (Exception exception)
        {
            diagnostics.Add(HealthDiagnostic(
                PluginDiagnosticCodes.RuntimeHealthEvaluationFailed,
                pluginId,
                capabilityId,
                $"Health evaluation failed: {exception.GetType().Name}."));
            return RuntimeHealthStatus.Unknown;
        }
    }

    private static PluginDiagnostic HealthDiagnostic(
        string code,
        PluginId pluginId,
        CapabilityId capabilityId,
        string message) =>
        new(
            code,
            DiagnosticSeverity.Warning,
            DiagnosticStage.Runtime,
            message,
            pluginId,
            capabilityId,
            "Gateway:Inventory:Health");
}
