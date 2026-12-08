using System.Runtime.ExceptionServices;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Executes the Runtime Plugin configuration, startup, and shutdown phases in a
/// deterministic order.
/// </summary>
/// <remarks>
/// <para>
/// <b>Documented activation order.</b> Every Capability is configured first,
/// then started, in one activation order derived from the validated Capability
/// composition in the Runtime Plugin Catalog. Capabilities are topologically
/// ordered by their declared Capability dependencies and ordering
/// (<c>Before</c>/<c>After</c>), with ordinal Plugin ID and Capability ID as
/// the tie-break. Shutdown stops started Capabilities in reverse activation
/// order, as required by <see cref="IRuntimeLifecycle"/>.
/// </para>
/// <para>
/// <b>Failure handling.</b> A failed Capability result or exception is
/// converted into structured, secret-free diagnostics that are reported to the
/// <see cref="IRuntimeDiagnostics"/> sink and aggregated into
/// <see cref="RuntimePluginRegistrationException"/>. A failed configuration or
/// startup phase is terminal: the host must not restart a failed lifecycle.
/// A failed startup rolls back the Capabilities that already started, in
/// reverse activation order. A failed shutdown still attempts to stop every
/// started Capability.
/// </para>
/// <para>
/// <b>Idempotency and cancellation.</b> Repeated configuration or startup calls
/// after a successful phase are no-ops, and repeated shutdown calls are no-ops,
/// as required by <see cref="IRuntimeLifecycle"/>. Cancellation is observed at
/// phase boundaries and passed through to every Capability call. Phase methods
/// are not safe for concurrent invocation; the Gateway host serializes them.
/// </para>
/// </remarks>
public sealed class RuntimePluginLifecycle
{
    private enum LifecycleState
    {
        Created = 0,
        Configured = 1,
        Started = 2,
        Stopped = 3,
    }

    private readonly GatewayIdentity _gateway;
    private readonly RuntimeConfiguration _configuration;
    private readonly IRuntimePluginCatalog _catalog;
    private readonly IRuntimeDiagnostics _diagnostics;
    private readonly RuntimeServiceRegistry _services;
    private readonly RuntimeExtensionRegistry _extensions;
    private readonly IServiceProvider _serviceProvider;
    private readonly object _gate = new();

    private LifecycleState _state = LifecycleState.Created;
    private IReadOnlyList<LifecycleEntry>? _entries;
    private List<LifecycleEntry>? _startedEntries;
    private readonly Dictionary<(PluginId PluginId, CapabilityId CapabilityId), CapabilityLifecycleTracking> _tracking =
        new();

    /// <summary>
    /// Initializes a Runtime Plugin lifecycle.
    /// </summary>
    /// <param name="gateway">The Gateway identity exposed to Capabilities.</param>
    /// <param name="configuration">The effective Runtime configuration exposed to Capabilities.</param>
    /// <param name="catalog">The active Runtime Plugin catalog.</param>
    /// <param name="diagnostics">The Runtime diagnostics sink.</param>
    /// <param name="services">The controlled service-registration buffer.</param>
    /// <param name="extensions">The controlled extension-registration buffer.</param>
    /// <param name="serviceProvider">The Gateway service provider exposed on lifecycle contexts.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimePluginLifecycle(
        GatewayIdentity gateway,
        RuntimeConfiguration configuration,
        IRuntimePluginCatalog catalog,
        IRuntimeDiagnostics diagnostics,
        RuntimeServiceRegistry services,
        RuntimeExtensionRegistry extensions,
        IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(extensions);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        _gateway = gateway;
        _configuration = configuration;
        _catalog = catalog;
        _diagnostics = diagnostics;
        _services = services;
        _extensions = extensions;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// Gets an immutable snapshot of the observed per-Capability lifecycle execution.
    /// </summary>
    /// <remarks>
    /// The snapshot is safe to read while the lifecycle is changing. It reports
    /// only observed phase results: a Capability present in the catalog has not
    /// necessarily been configured or started, and a Capability without an
    /// <see cref="IRuntimeLifecycle"/> implementation has no independent start
    /// phase. Diagnostics are copied into each observation.
    /// </remarks>
    /// <returns>A snapshot ordered by the activation order of the Capabilities.</returns>
    public IReadOnlyList<RuntimeCapabilityLifecycleState> GetLifecycleSnapshot()
    {
        EnsureTracking();

        lock (_gate)
        {
            return _tracking.Values
                .OrderBy(static tracking => tracking.Order)
                .Select(static tracking => tracking.ToObservation())
                .ToArray();
        }
    }

    private void EnsureTracking()
    {
        lock (_gate)
        {
            if (_tracking.Count > 0)
            {
                return;
            }

            var composition = _catalog.CapabilityComposition;
            if (composition is null || composition.OrderedCapabilities.Count == 0)
            {
                return;
            }

            foreach (var node in composition.OrderedCapabilities)
            {
                if (!_catalog.TryGetCapability(node.PluginId, node.CapabilityId, out var capability) || capability is null)
                {
                    var missing = new PluginDiagnostic(
                        PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.Registration,
                        $"Plugin '{node.PluginId}' declares Gateway Runtime Capability '{node.CapabilityId}' but no implementation is available in the catalog.",
                        node.PluginId,
                        node.CapabilityId);
                    Track(
                        node.PluginId,
                        node.CapabilityId,
                        RuntimeConfigurePhase.NotRun,
                        RuntimeStartPhase.NotApplicable,
                        [missing]);
                    Report(missing);
                    // Do not throw here - allow inventory collector to report missing capabilities.
                    // ConfigureAsync/StartAsync will fail when they attempt to process this capability.
                    continue;
                }

                Track(
                    node.PluginId,
                    node.CapabilityId,
                    RuntimeConfigurePhase.NotRun,
                    capability is IRuntimeLifecycle
                        ? RuntimeStartPhase.NotRun
                        : RuntimeStartPhase.NotApplicable);
            }
        }
    }

    /// <summary>
    /// Runs the configuration phase for every registered Runtime Capability in
    /// activation order.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when configuration succeeds.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// A Capability failed to configure or returned an invalid result.
    /// </exception>
    /// <exception cref="InvalidOperationException">The lifecycle already failed or stopped.</exception>
    public async ValueTask ConfigureAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_state is LifecycleState.Configured or LifecycleState.Started)
            {
                return;
            }

            EnsureNotStopped("configure");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entries = GetOrderedEntries();

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var context = new RuntimeCapabilityRegistrationContext(
                    _gateway,
                    entry.PluginId,
                    entry.CapabilityId,
                    _configuration,
                    _catalog,
                    _diagnostics,
                    _services,
                    _extensions);

                RuntimeOperationResult result;
                try
                {
                    result = await entry.Capability
                        .ConfigureAsync(context, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (RuntimePluginRegistrationException exception)
                {
                    var rejection = ReportRejection(exception, entry);
                    Update(entry, RuntimeConfigurePhase.Failed, null, rejection.Diagnostics);
                    throw rejection;
                }
                catch (Exception exception)
                {
                    var rejection = ReportFailure(
                        exception,
                        entry,
                        PluginDiagnosticCodes.RuntimeConfigureFailed,
                        DiagnosticStage.Registration,
                        "configuration");
                    Update(entry, RuntimeConfigurePhase.Failed, null, rejection.Diagnostics);
                    throw rejection;
                }

                var failures = EvaluateResult(result, entry, DiagnosticStage.Registration);
                if (failures.Count > 0)
                {
                    Update(entry, RuntimeConfigurePhase.Failed, null, failures);
                    throw new RuntimePluginRegistrationException(failures);
                }

                Update(entry, RuntimeConfigurePhase.Succeeded, null, null);
            }

            lock (_gate)
            {
                _entries = entries;
                _state = LifecycleState.Configured;
            }
        }
        catch (OperationCanceledException)
        {
            MarkStopped();
            throw;
        }
        catch
        {
            MarkStopped();
            throw;
        }
    }

    /// <summary>
    /// Runs the startup phase for every Runtime Capability that implements
    /// <see cref="IRuntimeLifecycle"/>, in activation order.
    /// </summary>
    /// <remarks>
    /// When the host has not configured the lifecycle yet, configuration runs
    /// first. A failed startup rolls back the Capabilities that already started
    /// in reverse activation order before the failure is reported.
    /// </remarks>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when startup succeeds.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// A Capability failed to start or returned an invalid result.
    /// </exception>
    /// <exception cref="InvalidOperationException">The lifecycle already failed or stopped.</exception>
    public async ValueTask StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        bool mustConfigure;
        lock (_gate)
        {
            if (_state == LifecycleState.Started)
            {
                return;
            }

            EnsureNotStopped("start");
            mustConfigure = _state == LifecycleState.Created;
        }

        if (mustConfigure)
        {
            await ConfigureAsync(cancellationToken).ConfigureAwait(false);
        }

        var entries = GetOrderedEntries();
        var started = new List<LifecycleEntry>(entries.Count);
        List<PluginDiagnostic>? failures = null;
        OperationCanceledException? cancellation = null;

        foreach (var entry in entries)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancellation = new OperationCanceledException(cancellationToken);
                break;
            }

            if (entry.Capability is not IRuntimeLifecycle lifecycle)
            {
                continue;
            }

            var context = CreateLifecycleContext(entry);
            try
            {
                var result = await lifecycle
                    .StartAsync(context, cancellationToken)
                    .ConfigureAwait(false);

                var phaseFailures = EvaluateResult(result, entry, DiagnosticStage.Activation);
                if (phaseFailures.Count > 0)
                {
                    Update(entry, null, RuntimeStartPhase.Failed, phaseFailures);
                    failures = phaseFailures;
                    break;
                }

                started.Add(entry);
                Update(entry, null, RuntimeStartPhase.Started, null);
            }
            catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
            {
                cancellation = exception;
                break;
            }
            catch (RuntimePluginRegistrationException exception)
            {
                failures = Tag(exception.Diagnostics, entry).ToList();
                ReportAll(failures);
                Update(entry, null, RuntimeStartPhase.Failed, failures);
                break;
            }
            catch (Exception exception)
            {
                var diagnostic = PhaseFailure(
                    PluginDiagnosticCodes.RuntimeStartupFailed,
                    DiagnosticStage.Activation,
                    entry,
                    $"Runtime Capability '{entry.CapabilityId}' of Plugin '{entry.PluginId}' failed during startup: {exception.GetType().Name}: {exception.Message}");
                failures = [diagnostic];
                Report(diagnostic);
                Update(entry, null, RuntimeStartPhase.Failed, failures);
                break;
            }
        }

        if (cancellation is not null || failures is not null)
        {
            var rollback = await StopEntriesAsync(started.AsEnumerable().Reverse(), CancellationToken.None)
                .ConfigureAwait(false);
            MarkStopped();
            ReportAll(rollback);

            if (cancellation is not null)
            {
                ExceptionDispatchInfo.Capture(cancellation).Throw();
            }

            failures!.AddRange(rollback);
            throw new RuntimePluginRegistrationException(failures);
        }

        lock (_gate)
        {
            _startedEntries = started;
            _state = LifecycleState.Started;
        }
    }

    /// <summary>
    /// Stops every started Runtime Capability in reverse activation order.
    /// </summary>
    /// <remarks>
    /// Every started Capability is offered the chance to stop even when an
    /// earlier shutdown call fails; failures are reported as diagnostics and
    /// aggregated. Cancellation stops further attempts but still marks the
    /// lifecycle stopped. Calling this method when nothing was started, or
    /// calling it again after it completed, is a no-op.
    /// </remarks>
    /// <param name="cancellationToken">The host shutdown token.</param>
    /// <returns>A task that completes when shutdown finishes.</returns>
    /// <exception cref="RuntimePluginRegistrationException">
    /// One or more Capabilities failed to stop.
    /// </exception>
    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        List<LifecycleEntry>? started;
        lock (_gate)
        {
            if (_state != LifecycleState.Started)
            {
                // Nothing is running: stopping is a no-op that must not make
                // the lifecycle terminal, so a later start stays possible.
                return;
            }

            started = _startedEntries ?? [];
            _startedEntries = null;
            _state = LifecycleState.Stopped;
        }

        var failures = await StopEntriesAsync(started.AsEnumerable().Reverse(), cancellationToken)
            .ConfigureAwait(false);

        if (failures.Count > 0)
        {
            throw new RuntimePluginRegistrationException(failures);
        }
    }

    private async Task<List<PluginDiagnostic>> StopEntriesAsync(
        IEnumerable<LifecycleEntry> entries,
        CancellationToken cancellationToken)
    {
        var failures = new List<PluginDiagnostic>();
        var cancelled = false;

        foreach (var entry in entries)
        {
            if (cancelled || cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            if (entry.Capability is not IRuntimeLifecycle lifecycle)
            {
                continue;
            }

            var context = CreateLifecycleContext(entry);
            try
            {
                var result = await lifecycle
                    .StopAsync(context, cancellationToken)
                    .ConfigureAwait(false);
                var stopFailures = EvaluateResult(result, entry, DiagnosticStage.Runtime);
                failures.AddRange(stopFailures);
                Update(entry, null, RuntimeStartPhase.RolledBack, stopFailures);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (RuntimePluginRegistrationException exception)
            {
                var tagged = Tag(exception.Diagnostics, entry);
                failures.AddRange(tagged);
                ReportAll(tagged);
                Update(entry, null, RuntimeStartPhase.RolledBack, tagged);
            }
            catch (Exception exception)
            {
                var diagnostic = PhaseFailure(
                    PluginDiagnosticCodes.RuntimeShutdownFailed,
                    DiagnosticStage.Runtime,
                    entry,
                    $"Runtime Capability '{entry.CapabilityId}' of Plugin '{entry.PluginId}' failed during shutdown: {exception.GetType().Name}: {exception.Message}");
                failures.Add(diagnostic);
                Report(diagnostic);
                Update(entry, null, RuntimeStartPhase.RolledBack, [diagnostic]);
            }
        }

        if (cancelled)
        {
            Report(new PluginDiagnostic(
                PluginDiagnosticCodes.RuntimeShutdownFailed,
                DiagnosticSeverity.Warning,
                DiagnosticStage.Runtime,
                "Shutdown was cancelled before every Runtime Capability stopped."));
        }

        return failures;
    }

    private IReadOnlyList<LifecycleEntry> GetOrderedEntries()
    {
        var cached = _entries;
        if (cached is not null)
        {
            return cached;
        }

        EnsureTracking();

        var composition = _catalog.CapabilityComposition;
        if (composition is null || composition.OrderedCapabilities.Count == 0)
        {
            _entries = [];
            return _entries;
        }

        var entries = new List<LifecycleEntry>(composition.OrderedCapabilities.Count);

        foreach (var node in composition.OrderedCapabilities)
        {
            if (!_catalog.TryGetCapability(node.PluginId, node.CapabilityId, out var capability) || capability is null)
            {
                var missing = new PluginDiagnostic(
                    PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Plugin '{node.PluginId}' declares Gateway Runtime Capability '{node.CapabilityId}' but no implementation is available in the catalog.",
                    node.PluginId,
                    node.CapabilityId);
                Report(missing);
                throw new RuntimePluginRegistrationException([missing]);
            }

            var descriptor = FindDescriptor(node.PluginId, node.CapabilityId);
            if (descriptor is null)
            {
                var missing = new PluginDiagnostic(
                    PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Plugin '{node.PluginId}' declares Gateway Runtime Capability '{node.CapabilityId}' but no descriptor is available in the Manifest.",
                    node.PluginId,
                    node.CapabilityId);
                Report(missing);
                throw new RuntimePluginRegistrationException([missing]);
            }

            var entry = new LifecycleEntry(node.PluginId, node.CapabilityId, descriptor, capability);
            entries.Add(entry);
        }

        _entries = entries;
        return entries;
    }

    private PluginCapabilityDescriptor? FindDescriptor(PluginId pluginId, CapabilityId capabilityId)
    {
        foreach (var manifest in _catalog.Manifests)
        {
            if (manifest?.Id is null)
            {
                continue;
            }

            var manifestPluginId = PluginId.Create(manifest.Id);
            if (manifestPluginId.Value != pluginId.Value)
            {
                continue;
            }

            if (manifest.Capabilities is null)
            {
                continue;
            }

            foreach (var descriptor in manifest.Capabilities)
            {
                if (descriptor is not null &&
                    descriptor.Id is not null &&
                    CapabilityId.TryCreate(descriptor.Id, out var descCapabilityId) &&
                    descCapabilityId.Value == capabilityId.Value &&
                    (descriptor.Host & PluginHost.GatewayRuntime) != 0)
                {
                    return descriptor;
                }
            }
        }

        return null;
    }

    private RuntimeLifecycleContext CreateLifecycleContext(LifecycleEntry entry) =>
        new(
            _gateway,
            entry.PluginId,
            entry.CapabilityId,
            _configuration,
            _catalog,
            _diagnostics,
            _serviceProvider);

    private List<PluginDiagnostic> EvaluateResult(
        RuntimeOperationResult? result,
        LifecycleEntry entry,
        DiagnosticStage stage)
    {
        var validation = RuntimeOperationResultValidator.Validate(
            result,
            entry.PluginId,
            entry.CapabilityId,
            stage);

        ReportAll(validation.Diagnostics);

        var failures = validation.Diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

        if (result is null)
        {
            return failures;
        }

        ReportAll(result.Diagnostics);

        if (!result.Succeeded)
        {
            failures.AddRange(result.Diagnostics.Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        }

        return failures;
    }

    private RuntimePluginRegistrationException ReportRejection(
        RuntimePluginRegistrationException exception,
        LifecycleEntry entry)
    {
        var tagged = Tag(exception.Diagnostics, entry);
        ReportAll(tagged);
        return new RuntimePluginRegistrationException(tagged);
    }

    private RuntimePluginRegistrationException ReportFailure(
        Exception exception,
        LifecycleEntry entry,
        string code,
        DiagnosticStage stage,
        string phase)
    {
        var diagnostic = PhaseFailure(
            code,
            stage,
            entry,
            $"Runtime Capability '{entry.CapabilityId}' of Plugin '{entry.PluginId}' failed during {phase}: {exception.GetType().Name}: {exception.Message}");

        Report(diagnostic);
        return new RuntimePluginRegistrationException([diagnostic]);
    }

    private static PluginDiagnostic PhaseFailure(
        string code,
        DiagnosticStage stage,
        LifecycleEntry entry,
        string message) =>
        new(
            code,
            DiagnosticSeverity.Error,
            stage,
            message,
            entry.PluginId,
            entry.CapabilityId);

    private static PluginDiagnostic WithIdentity(PluginDiagnostic diagnostic, LifecycleEntry entry) =>
        new(
            diagnostic.Code,
            diagnostic.Severity,
            diagnostic.Stage,
            diagnostic.Message,
            entry.PluginId,
            entry.CapabilityId,
            diagnostic.Path);

    private static IReadOnlyList<PluginDiagnostic> Tag(
        IReadOnlyList<PluginDiagnostic> diagnostics,
        LifecycleEntry entry) =>
        diagnostics.Select(diagnostic => WithIdentity(diagnostic, entry)).ToList();

    private void ReportAll(IEnumerable<PluginDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            Report(diagnostic);
        }
    }

    private void Report(PluginDiagnostic diagnostic) => _diagnostics.Report(diagnostic);

    private void MarkStopped()
    {
        lock (_gate)
        {
            _state = LifecycleState.Stopped;
            _startedEntries = null;
        }
    }

    private void EnsureNotStopped(string operation)
    {
        if (_state == LifecycleState.Stopped)
        {
            throw new InvalidOperationException(
                $"The Runtime Plugin lifecycle has already completed or failed and cannot {operation} again.");
        }
    }

    private void Track(
        PluginId pluginId,
        CapabilityId capabilityId,
        RuntimeConfigurePhase configure,
        RuntimeStartPhase start,
        IReadOnlyList<PluginDiagnostic>? diagnostics = null)
    {
        lock (_gate)
        {
            var key = (pluginId, capabilityId);
            if (_tracking.TryGetValue(key, out var existing))
            {
                if (diagnostics is not null)
                {
                    existing.Diagnostics.AddRange(diagnostics);
                }

                return;
            }

            _tracking[key] = new CapabilityLifecycleTracking(
                pluginId,
                capabilityId,
                _tracking.Count,
                configure,
                start,
                diagnostics);
        }
    }

    private void Update(
        LifecycleEntry entry,
        RuntimeConfigurePhase? configure,
        RuntimeStartPhase? start,
        IReadOnlyList<PluginDiagnostic>? diagnostics)
    {
        lock (_gate)
        {
            var key = (entry.PluginId, entry.CapabilityId);
            if (!_tracking.TryGetValue(key, out var tracking))
            {
                return;
            }

            if (configure is not null)
            {
                tracking.Configure = configure.Value;
            }

            if (start is not null)
            {
                tracking.Start = start.Value;
            }

            if (diagnostics is not null)
            {
                tracking.Diagnostics.AddRange(diagnostics);
            }
        }
    }

    private sealed class CapabilityLifecycleTracking(
        PluginId pluginId,
        CapabilityId capabilityId,
        int order,
        RuntimeConfigurePhase configure,
        RuntimeStartPhase start,
        IReadOnlyList<PluginDiagnostic>? diagnostics)
    {
        public PluginId PluginId { get; } = pluginId;

        public CapabilityId CapabilityId { get; } = capabilityId;

        public int Order { get; } = order;

        public RuntimeConfigurePhase Configure { get; set; } = configure;

        public RuntimeStartPhase Start { get; set; } = start;

        public List<PluginDiagnostic> Diagnostics { get; } =
            diagnostics?.ToList() ?? [];

        public RuntimeCapabilityLifecycleState ToObservation() =>
            new(PluginId, CapabilityId, Configure, Start, Diagnostics);
    }

    private sealed record LifecycleEntry(
        PluginId PluginId,
        CapabilityId CapabilityId,
        PluginCapabilityDescriptor Descriptor,
        IRuntimeCapability Capability);
}
