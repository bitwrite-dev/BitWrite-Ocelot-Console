using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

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
/// facts come from the Runtime lifecycle snapshot, observed per Plugin. Installation evidence
/// is always <see cref="RuntimeInstallationEvidence.Unknown"/> because the
/// catalog records compile-time registration, not physical deployment.
/// </para>
/// <para>
/// Health evaluation is deferred until the owning Plugin's lifecycle has
/// successfully started, uses a bounded timeout per Plugin, and never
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
    private readonly IActiveGatewayReleaseProvider? _activeRelease;
    private readonly ReleaseDispatchCache? _releaseCache;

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
        : this(catalog, lifecycle, gateway, services, TimeProvider.System, DefaultHealthTimeout,
            services?.GetService<ReleaseDispatchCache>())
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
        : this(catalog, lifecycle, gateway, services, timeProvider, healthTimeout,
            services?.GetService<ReleaseDispatchCache>())
    {
    }

    /// <summary>
    /// Initializes a collector with the Release cache used by the Gateway activation path.
    /// </summary>
    public RuntimePluginInventoryCollector(
        IRuntimePluginCatalog catalog,
        RuntimePluginLifecycle lifecycle,
        GatewayIdentity gateway,
        IServiceProvider services,
        TimeProvider timeProvider,
        TimeSpan healthTimeout,
        ReleaseDispatchCache? releaseCache)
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
        _activeRelease = services.GetService<IActiveGatewayReleaseProvider>();
        _releaseCache = releaseCache;
    }

    /// <inheritdoc />
    public async ValueTask<RuntimePluginInventorySnapshot> CollectAsync(
        CancellationToken cancellationToken)
    {
        var collectedAt = _timeProvider.GetUtcNow();
        var diagnostics = new List<PluginDiagnostic>();
        RuntimePluginServiceScope? healthScope = null;

        try
        {
            var activeExecution = _releaseCache?.Current;
            var runtime = activeExecution?.Runtime;
            var catalog = runtime?.Catalog ?? _catalog;
            var lifecycleSnapshot = runtime?.GetLifecycleSnapshot() ?? _lifecycle.GetLifecycleSnapshot();
            healthScope = runtime?.CreateServiceScope(_services);
            var healthServices = healthScope?.ServiceProvider ?? _services;

            var observations = lifecycleSnapshot
                .GroupBy(static state => state.PluginId.Value, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.First(),
                    StringComparer.Ordinal);

            var plugins = new List<RuntimePluginInventoryEntry>();
            var activeRelease = activeExecution?.Release ?? _activeRelease?.Current;
            var hasExactActiveIdentity = activeRelease is not null &&
                !string.IsNullOrWhiteSpace(activeRelease.EnvironmentId) &&
                !string.IsNullOrWhiteSpace(activeRelease.PublicationId) &&
                !string.IsNullOrWhiteSpace(activeRelease.SnapshotId);

            foreach (var manifest in catalog.Manifests.OrderBy(
                         item => item.Id, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pluginId = PluginId.Create(manifest.Id!);
                var pluginDiagnostics = new List<PluginDiagnostic>();
                var incomplete = false;

                observations.TryGetValue(pluginId.Value, out var observation);

                var state = observation
                    ?? new RuntimePluginLifecycleState(
                        pluginId,
                        RuntimeConfigurePhase.NotRun,
                        RuntimeStartPhase.NotRun,
                        null);

                var initialization = MapInitialization(state);
                if (initialization == RuntimeInitializationState.MissingImplementation ||
                    state.Configure == RuntimeConfigurePhase.Failed ||
                    state.Start is RuntimeStartPhase.Failed or RuntimeStartPhase.RolledBack)
                {
                    incomplete = true;
                }

                var health = RuntimeHealthStatus.Unknown;

                if (!catalog.TryGetPlugin(pluginId, out var plugin))
                {
                    pluginDiagnostics.Add(new PluginDiagnostic(
                        PluginDiagnosticCodes.MissingRuntimePluginImplementation,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.Registration,
                        $"Manifest of Plugin '{pluginId}' is active but no implementation is " +
                        "registered in the Runtime catalog.",
                        pluginId,
                        "Gateway:Inventory"));
                    initialization = RuntimeInitializationState.MissingImplementation;
                    incomplete = true;
                }
                else if (PluginStarted(state))
                {
                    health = await EvaluateHealthAsync(
                            pluginId,
                            plugin,
                            pluginDiagnostics,
                            healthServices,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (health == RuntimeHealthStatus.Unknown &&
                        pluginDiagnostics.Any(diagnostic =>
                            diagnostic.Code == PluginDiagnosticCodes.RuntimeHealthEvaluationFailed ||
                            diagnostic.Code == PluginDiagnosticCodes.RuntimeHealthEvaluationTimedOut))
                    {
                        incomplete = true;
                    }
                }

                pluginDiagnostics.AddRange(state.Diagnostics);

                catalog.TryGetPackage(pluginId, out var package);
                var loadedPackage = runtime?.Packages.FirstOrDefault(item =>
                    string.Equals(item.Manifest.Id, pluginId.Value, StringComparison.Ordinal));

                var active = RuntimeActiveState.Unknown;
                var activeRouteKeys = new List<string>();
                if (hasExactActiveIdentity)
                {
                    var inGatewayPlan = activeRelease!.PluginExecutionPlan.GatewayPlugins
                        .Any(entry => string.Equals(
                            entry.PluginId.Value,
                            pluginId.Value,
                            StringComparison.Ordinal));
                    activeRouteKeys.AddRange(
                        activeRelease.PluginExecutionPlan.ServiceRoutePlans
                            .Where(pair => pair.Value.Plugins.Any(entry => string.Equals(
                                entry.PluginId.Value,
                                pluginId.Value,
                                StringComparison.Ordinal)))
                            .Select(pair => pair.Key));

                    active = (inGatewayPlan || activeRouteKeys.Count > 0) &&
                             initialization == RuntimeInitializationState.Initialized
                        ? RuntimeActiveState.Active
                        : RuntimeActiveState.Inactive;
                }

                plugins.Add(new RuntimePluginInventoryEntry(
                    pluginId,
                    SemanticVersion.Parse(manifest.Version!),
                    package?.PackageId,
                    package?.Version,
                    loadedPackage?.ContentDigest ?? package?.PackageDigest,
                    loadedPackage is not null
                        ? RuntimePackageDigestEvidence.Verified
                        : string.IsNullOrWhiteSpace(package?.PackageDigest)
                            ? RuntimePackageDigestEvidence.None
                            : RuntimePackageDigestEvidence.Declared,
                    loadedPackage is not null
                        ? RuntimeInstallationEvidence.HostDeclared
                        : RuntimeInstallationEvidence.Unknown,
                    RuntimeRegistrationState.Registered,
                    RuntimeCompatibilityState.NotEvaluated,
                    initialization,
                    health,
                    pluginDiagnostics,
                    active,
                    activeRouteKeys));

                if (incomplete)
                {
                    diagnostics.Add(new PluginDiagnostic(
                        PluginDiagnosticCodes.RuntimeInventoryCollectionFailed,
                        DiagnosticSeverity.Warning,
                        DiagnosticStage.Runtime,
                        $"Inventory for Plugin '{pluginId}' is incomplete; see Plugin diagnostics.",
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
                diagnostics,
                activeRelease?.EnvironmentId,
                activeRelease?.PublicationId,
                activeRelease?.SnapshotId,
                activeRelease?.SnapshotVersion);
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
        finally
        {
            if (healthScope is not null)
            {
                await healthScope.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static RuntimeInitializationState MapInitialization(
        RuntimePluginLifecycleState state)
    {
        if (state.Diagnostics.Any(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.MissingRuntimePluginImplementation))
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

    private static bool PluginStarted(RuntimePluginLifecycleState state) =>
        state.Configure == RuntimeConfigurePhase.Succeeded &&
        state.Start is RuntimeStartPhase.Started or RuntimeStartPhase.NotApplicable;

    private async ValueTask<RuntimeHealthStatus> EvaluateHealthAsync(
        PluginId pluginId,
        IRuntimePlugin plugin,
        List<PluginDiagnostic> diagnostics,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (plugin is not IRuntimeHealthContributor contributor)
        {
            return RuntimeHealthStatus.Unknown;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_healthTimeout);

        try
        {
            var report = await contributor
                .GetHealthAsync(
                    new RuntimeHealthContext(_gateway, pluginId, services),
                    timeout.Token)
                .ConfigureAwait(false);

            if (report is null)
            {
                diagnostics.Add(HealthDiagnostic(
                    PluginDiagnosticCodes.RuntimeHealthEvaluationFailed,
                    pluginId,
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
                $"Health evaluation exceeded the {_healthTimeout} timeout."));
            return RuntimeHealthStatus.Unknown;
        }
        catch (Exception exception)
        {
            diagnostics.Add(HealthDiagnostic(
                PluginDiagnosticCodes.RuntimeHealthEvaluationFailed,
                pluginId,
                $"Health evaluation failed: {exception.GetType().Name}."));
            return RuntimeHealthStatus.Unknown;
        }
    }

    private static PluginDiagnostic HealthDiagnostic(
        string code,
        PluginId pluginId,
        string message) =>
        new(
            code,
            DiagnosticSeverity.Warning,
            DiagnosticStage.Runtime,
            message,
            pluginId,
            "Gateway:Inventory:Health");
}
