using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using ocelot.gateway.node1.Activation;
using Ocelot.Configuration.File;
using StackExchange.Redis;

namespace ocelot.gateway.node1.Configuration;

/// <summary>
/// Watches for a publication and loads the Snapshot it names.
/// </summary>
/// <remarks>
/// The order is the spec's, not a choice (§19, §20.3). The Gateway consumes a published
/// Snapshot rather than editable management state, and Pub/Sub is a notification
/// rather than a source of truth — the message carries a version and nothing more. So
/// the configuration is retrieved from the immutable snapshot at
/// <c>ocelot:snapshot:{environment}:{version}</c>, and the notification only says
/// which one.
/// <para>
/// The snapshot is read from this gateway's own environment, never from whatever the
/// notification names. A notification that names a different environment is refused
/// rather than followed: the control plane publishing production's snapshot to a
/// development gateway is the cross-environment leak environment isolation exists to
/// prevent, and a gateway that followed the message would serve it.
/// </para>
/// <para>
/// A notification for a snapshot that cannot be read leaves the last configuration in
/// place. A gateway that emptied its file because a read failed would stop routing,
/// which is a worse outcome than being briefly behind.
/// </para>
/// </remarks>
public sealed class ConfigurationSubscriber : BackgroundService
{
    /// <summary>Where the control plane announces a publication (§20.3).</summary>
    public const string PublishedChannel = "ocelot:snapshot:published";

    /// <summary>And a rollback, which is a publication of an earlier snapshot.</summary>
    public const string RolledBackChannel = "ocelot:snapshot:rolled-back";

    private readonly ISubscriber _subscriber;
    private readonly IDatabase _database;
    private readonly OcelotConfigurationWriter _writer;
    private readonly PublishedEnvironment _environment;
    private readonly ILogger<ConfigurationSubscriber> _logger;
    private readonly string _nodeName;
    private readonly ActiveGatewayReleaseHolder _releaseHolder;
    private readonly RequestGate _gate;
    private readonly TimeSpan _drainTimeout;
    private readonly ReleaseDispatchCache _releaseCache;
    private readonly RuntimeExtensionRegistry _extensions;
    private readonly IOcelotConfigurationActivation _ocelotActivation;
    private readonly IGatewayLifecycleGate _lifecycleGate;
    private readonly IServiceProvider _services;
    private readonly GatewaySessionLease? _gatewaySessionLease;
    private readonly IControlPlaneClient? _controlPlaneClient;
    private readonly GatewayPluginPackageLoader? _packageLoader;
    private readonly TimeSpan _ocelotAckTimeout;
    private readonly TimeSpan _reconciliationInterval;
    private readonly SemaphoreSlim _activationLock = new(1, 1);
    private readonly CurrentPublicationResolver _publicationResolver;
    private string? _activePublicationId;

    public ConfigurationSubscriber(
        IConnectionMultiplexer connectionMultiplexer,
        OcelotConfigurationWriter writer,
        PublishedEnvironment environment,
        ILogger<ConfigurationSubscriber> logger,
        IConfiguration configuration,
        GatewayReleaseVerifier releaseVerifier,
        ActiveGatewayReleaseHolder releaseHolder,
        RequestGateOptions gateOptions,
        ReleaseDispatchCache releaseCache,
        RuntimeExtensionRegistry extensions,
        IOcelotConfigurationActivation ocelotActivation,
        IGatewayLifecycleGate lifecycleGate,
        IServiceProvider services,
        GatewaySessionLease? gatewaySessionLease = null,
        IControlPlaneClient? controlPlaneClient = null,
        GatewayPluginPackageLoader? packageLoader = null)
    {
        _subscriber = connectionMultiplexer.GetSubscriber();
        _database = connectionMultiplexer.GetDatabase();
        _writer = writer;
        _environment = environment;
        _logger = logger;
        _nodeName = configuration["Gateway:NodeName"] ?? "unknown";
        ArgumentNullException.ThrowIfNull(releaseVerifier);
        _releaseHolder = releaseHolder;
        _gate = gateOptions.Gate;
        _drainTimeout = gateOptions.DrainTimeout;
        _releaseCache = releaseCache;
        _extensions = extensions;
        _ocelotActivation = ocelotActivation;
        _lifecycleGate = lifecycleGate;
        _services = services;
        _gatewaySessionLease = gatewaySessionLease;
        _controlPlaneClient = controlPlaneClient;
        _packageLoader = packageLoader;
        _ocelotAckTimeout = TimeSpan.FromSeconds(
            configuration.GetValue("Gateway:Activation:OcelotAcknowledgementTimeoutSeconds", 15));
        _reconciliationInterval = TimeSpan.FromSeconds(
            configuration.GetValue("Gateway:ReconciliationIntervalSeconds", 30));
        _publicationResolver = new CurrentPublicationResolver(_database, environment);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Both channels, because a rollback is how an operator says "go back to that
        // one" and a gateway that ignored it would keep serving the version they
        // just withdrew.
        await _subscriber.SubscribeAsync(RedisChannel.Literal(PublishedChannel), async (_, message) =>
            await HandleAsync(message.ToString(), stoppingToken));

        await _subscriber.SubscribeAsync(RedisChannel.Literal(RolledBackChannel), async (_, message) =>
            await HandleAsync(message.ToString(), stoppingToken));

        _logger.LogInformation(
            "Subscribed to {Published} and {RolledBack}", PublishedChannel, RolledBackChannel);

        // A gateway starting after a publication never sees the notification, so it
        // asks what is current. §19 puts the Current Published Version directly above
        // the Snapshot in the chain, which is exactly this.
        await LoadCurrentAsync(stoppingToken);

        using var timer = new PeriodicTimer(_reconciliationInterval);
        while (!stoppingToken.IsCancellationRequested &&
               await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await ReconcileAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Periodic Gateway reconciliation failed; keeping the current release and retrying.");
            }
        }
    }

    /// <summary>
    /// Handles a wake-up notification by converging on the authoritative pointer.
    /// </summary>
    public async Task HandleAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            var namedEnvironment = ReadEnvironment(message);
            if (!_environment.Matches(namedEnvironment))
            {
                _logger.LogWarning(
                    "Notification published for environment {Environment} but this gateway serves {Served}; keeping the current configuration",
                    namedEnvironment, _environment.KeySegment);
                return;
            }

            await ConvergeAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not reconcile the notification; keeping the current configuration");
        }
    }

    /// <summary>
    /// Startup recovery from the authoritative Environment CurrentVersion pointer.
    /// </summary>
    internal async Task LoadCurrentAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ConvergeAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not read the current Publication at startup; keeping the configuration on disk and retrying.");
        }
    }

    /// <summary>
    /// Periodic reconciliation entry point.
    /// </summary>
    internal Task ReconcileAsync(CancellationToken cancellationToken) =>
        ConvergeAsync(cancellationToken);

    /// <summary>
    /// The one activation path shared by startup, notification, and reconciliation.
    /// </summary>
    private async Task ConvergeAsync(CancellationToken cancellationToken)
    {
        await _activationLock.WaitAsync(cancellationToken);
        try
        {
            LifecycleAuthorization lifecycle;
            try
            {
                lifecycle = await CheckLifecycleAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                await _gate.DrainAsync(_drainTimeout, cancellationToken);
                _logger.LogWarning(
                    exception,
                    "Gateway lifecycle could not be verified; RequestGate remains closed and reconciliation will retry.");
                return;
            }

            if (!lifecycle.Allowed)
            {
                _logger.LogWarning(
                    "Gateway {GatewayId} is not authorized to participate in activation ({Lifecycle}).",
                    _environment.GatewayId,
                    lifecycle.State);
                if (lifecycle.StopServing)
                {
                    await _gate.DrainAsync(_drainTimeout, cancellationToken);
                }

                return;
            }

            var publication = await _publicationResolver.ResolveAsync(cancellationToken);
            if (publication is null)
            {
                _logger.LogInformation(
                    "No current Publication recorded for environment {Environment}; keeping the configuration on disk.",
                    _environment.KeySegment);
                if (!_gate.IsOpen)
                {
                    await TryOpenGateAsync("no-current-publication", cancellationToken);
                }

                return;
            }

            if (string.Equals(_activePublicationId, publication.PublicationId, StringComparison.OrdinalIgnoreCase))
            {
                if (!_gate.IsOpen)
                {
                    await TryOpenGateAsync("already-active-publication", cancellationToken);
                }

                return;
            }

            await LoadAsync(publication, cancellationToken);
        }
        finally
        {
            _activationLock.Release();
        }
    }

    /// <summary>
    /// Reads the environment out of a notification.
    /// </summary>
    private static string? ReadEnvironment(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;

        try
        {
            using var parsed = JsonDocument.Parse(message);
            var root = parsed.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return null;

            return ReadProperty(root, "Environment", "environment");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<LifecycleAuthorization> CheckLifecycleAsync(
        CancellationToken cancellationToken)
    {
        var state = await _lifecycleGate.CheckAsync(cancellationToken);

        return state switch
        {
            GatewayLifecycleState.Active => new LifecycleAuthorization(true, false, state),
            _ => new LifecycleAuthorization(false, true, state),
        };
    }

    private sealed record LifecycleAuthorization(
        bool Allowed,
        bool StopServing,
        GatewayLifecycleState State);

    private async Task LoadAsync(DesiredPublication publication, CancellationToken cancellationToken)
    {
        var version = publication.Version;
        var key = _environment.SnapshotKey(version);
        var stored = await _database.StringGetAsync(key);

        if (stored.IsNullOrEmpty)
        {
            _logger.LogWarning(
                "Notification named version {Version} but {Key} holds nothing; keeping the current configuration",
                version, key);
            await ReportActivationResultAsync(publication, false, $"Snapshot {version} not found in Redis", cancellationToken);
            return;
        }

        var storedDocument = stored.ToString();
        var content = ReadContent(storedDocument);

        if (content is null)
        {
            _logger.LogError(
                "Snapshot {Version} has no readable content; keeping the current configuration", version);
            await ReportActivationResultAsync(publication, false, $"Snapshot {version} has no readable content", cancellationToken);
            return;
        }

        // PE-05.05: the complete artifact set is verified before any active state
        // changes. The legacy top-level content alone is not a release.
        var artifacts = ReadArtifacts(storedDocument);
        if (artifacts is null)
        {
            _logger.LogError(
                "Snapshot {Version} carries no complete artifact set; keeping the current configuration", version);
            await ReportActivationResultAsync(publication, false, $"Snapshot {version} carries no complete artifact set", cancellationToken);
            return;
        }

        var verification = GatewayReleaseVerifier.VerifyArtifacts(artifacts);
        if (!verification.IsValid || verification.Plan is null)
        {
            _logger.LogError(
                "Snapshot {Version} failed release verification; keeping the current configuration: {Diagnostics}",
                version, string.Join("; ", verification.Diagnostics));
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} failed release verification: {string.Join("; ", verification.Diagnostics)}",
                cancellationToken);
            return;
        }

        if (!string.Equals(content, artifacts.OcelotJson, StringComparison.Ordinal))
        {
            _logger.LogError(
                "Snapshot {Version} Ocelot content does not match its artifact; keeping the current configuration", version);
            await ReportActivationResultAsync(publication, false, $"Snapshot {version} artifact mismatch", cancellationToken);
            return;
        }

        // Activation starts here: admission closes before any active state changes.
        var previousExecution = _releaseCache.Current;
        var previousLastKnownGood = _releaseCache.LastKnownGood;
        var previousRelease = previousExecution?.Release ?? _releaseHolder.Current;

        // Resolve only the unique Plugin packages referenced by this exact
        // Snapshot plan. Installed packages outside the Plugin Lock are ignored.
        var candidateRelease = ActiveGatewayRelease.Create(
            version,
            content,
            verification.Plan,
            publication.Environment,
            publication.PublicationId,
            publication.SnapshotId);

        IReadOnlyList<LoadedGatewayPlugin> loadedPackages = [];
        RuntimePluginReleaseRuntime? candidateRuntime = null;
        ActiveReleaseExecution candidateExecution;
        try
        {
            loadedPackages = await LoadLockedPackagesAsync(verification.Plan, cancellationToken);

            if (loadedPackages.Count > 0)
            {
                candidateRuntime = await RuntimePluginReleaseRuntime.PrepareAsync(
                    candidateRelease,
                    loadedPackages,
                    _services,
                    _extensions,
                    cancellationToken);
            }

            var candidateExtensions = candidateRuntime?.Extensions.Middleware ?? _extensions.Middleware;
            var candidateServices = candidateRuntime?.ServiceProvider ?? _services;
            candidateExecution = new ActiveReleaseExecution(
                candidateRelease,
                new PluginDispatchChainFactory(candidateServices, candidateExtensions).Create(candidateRelease),
                candidateRuntime);
        }
        catch (Exception exception)
        {
            if (candidateRuntime is not null)
            {
                await candidateRuntime.DisposeAsync();
            }
            else
            {
                await DisposeUnownedPackagesAsync(loadedPackages);
            }

            _logger.LogError(
                exception,
                "Snapshot {Version} Plugin packages could not be resolved and prepared; keeping the active Release.",
                version);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} Plugin package preparation failed: {exception.GetType().Name}",
                cancellationToken);
            return;
        }

        // Every Plugin stage is installed in the Host pipeline up front, so the
        // candidate can safely prepare new stage registrations at Release time.
        var expectedOcelot = ParseOcelotFileConfiguration(
            OcelotConfigurationWriter.ToOcelotConfiguration(content) ?? string.Empty);
        if (expectedOcelot is null)
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            _logger.LogWarning(
                "Snapshot {Version} is not a readable Ocelot configuration; keeping the current one", version);
            await ReportActivationResultAsync(
                publication, false, $"Snapshot {version} is not a readable Ocelot configuration", cancellationToken);
            return;
        }

        // Validate the candidate with Ocelot before draining requests or closing
        // admission. In particular, AuthenticationProviderKey values must name
        // schemes registered by this Gateway host; API-host registrations do not
        // satisfy Ocelot's Gateway validation.
        IReadOnlyList<string> validationErrors;
        try
        {
            validationErrors = await _ocelotActivation.ValidateConfigurationAsync(
                expectedOcelot, cancellationToken);
        }
        catch (Exception exception)
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            _logger.LogError(
                exception,
                "Snapshot {Version} Ocelot pre-validation failed; the active release and RequestGate remain unchanged.",
                version);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} Ocelot pre-validation failed: {exception.Message}",
                cancellationToken);
            return;
        }

        if (validationErrors.Count > 0)
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            var diagnostics = string.Join("; ", validationErrors);
            _logger.LogError(
                "Snapshot {Version} was rejected by Ocelot pre-validation; the active release and RequestGate remain unchanged: {Diagnostics}",
                version,
                diagnostics);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} failed Ocelot validation: {diagnostics}",
                cancellationToken);
            return;
        }

        if (!await _gate.DrainAsync(_drainTimeout, cancellationToken))
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            _logger.LogWarning(
                "Snapshot {Version} activation aborted: admitted requests did not drain within {Timeout}",
                version, _drainTimeout);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} activation aborted: admitted requests did not drain within {_drainTimeout}",
                cancellationToken);
            return;
        }

        LifecycleAuthorization preCommit;
        try
        {
            preCommit = await CheckLifecycleAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            _logger.LogWarning(
                exception,
                "Snapshot {Version} activation aborted: Gateway lifecycle could not be verified; RequestGate remains closed.",
                version);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} activation refused: Gateway lifecycle could not be verified.",
                cancellationToken);
            return;
        }

        if (!preCommit.Allowed)
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            _logger.LogWarning(
                "Snapshot {Version} activation refused for Gateway {GatewayId}: {Lifecycle}",
                version,
                _environment.GatewayId,
                preCommit.State);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} activation refused: Gateway lifecycle is {preCommit.State}.",
                cancellationToken);
            return;
        }

        var activated = false;
        string? failure = null;
        string? previousFile = null;
        var configurationWriteAttempted = false;

        try
        {
            // Recover from the exact active file if the candidate is not accepted.
            previousFile = await TryReadCurrentFileAsync(cancellationToken);

            // Configure ran while preparing the candidate; start only after all
            // admitted requests have drained and the fenced session was rechecked.
            if (candidateRuntime is not null)
            {
                await candidateRuntime.StartAsync(cancellationToken).ConfigureAwait(false);
            }

            configurationWriteAttempted = true;
            if (!await _writer.WriteAsync(content, cancellationToken))
            {
                throw new InvalidOperationException("Ocelot rejected the configuration");
            }

            // A file write is not activation: wait until Ocelot's own active
            // internal configuration is the candidate.
            if (!await _ocelotActivation.WaitForActiveConfigurationAsync(
                    expectedOcelot, _ocelotAckTimeout, cancellationToken))
            {
                throw new InvalidOperationException(
                    "Ocelot did not confirm the candidate configuration within the timeout");
            }

            // One atomic publication of the release, its dispatch chains, and its Runtime owner.
            _releaseCache.Activate(candidateExecution);

            if (_releaseCache.Current is not { } current || !current.Equals(candidateExecution))
            {
                throw new InvalidOperationException("The active release could not be confirmed");
            }

            activated = true;
        }
        catch (Exception exception)
        {
            failure = exception.Message;

            // A failed Plugin Start does not mutate Ocelot or the active cache.
            // Avoid an unnecessary rollback when no configuration write began.
            var restored = !configurationWriteAttempted;
            if (configurationWriteAttempted)
            {
                restored = await RestoreAsync(
                    previousExecution,
                    previousLastKnownGood,
                    previousRelease,
                    previousFile,
                    cancellationToken);
            }

            if (!restored)
            {
                _logger.LogCritical(
                    "CRITICAL: activation of Snapshot {Version} failed ({Failure}) and the previous release could not be restored and confirmed. The Request Gate remains closed.",
                    version, failure);
                await ReportActivationResultAsync(
                    publication,
                    false,
                    $"CRITICAL: activation failed ({failure}) and restoration failed; gate remains closed",
                    cancellationToken);

                // Do not dispose a candidate still referenced by the cache.
                if (!ReferenceEquals(_releaseCache.Current, candidateExecution))
                {
                    await DisposeCandidateRuntimeAsync(candidateRuntime);
                }

                return;
            }
        }

        if (activated)
        {
            LifecycleAuthorization postCommit;
            try
            {
                postCommit = await CheckLifecycleAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Snapshot {Version} activated but Gateway lifecycle could not be re-verified; restoring the previous Release.",
                    version);
                postCommit = new LifecycleAuthorization(
                    false,
                    true,
                    GatewayLifecycleState.Unavailable);
            }

            if (!postCommit.Allowed)
            {
                var restored = await RestoreAsync(
                    previousExecution,
                    previousLastKnownGood,
                    previousRelease,
                    previousFile,
                    cancellationToken);

                _logger.LogWarning(
                    "Snapshot {Version} activation was rolled back for Gateway {GatewayId}: {Lifecycle}; restored={Restored}",
                    version,
                    _environment.GatewayId,
                    postCommit.State,
                    restored);
                if (restored || !ReferenceEquals(_releaseCache.Current, candidateExecution))
                {
                    await DisposeCandidateRuntimeAsync(candidateRuntime);
                }
                else
                {
                    _logger.LogCritical(
                        "Snapshot {Version} could not restore the previous Release after lifecycle revalidation failed. RequestGate remains closed and the candidate Runtime is retained because it is still referenced by the dispatch cache.",
                        version);
                }

                await ReportActivationResultAsync(
                    publication,
                    false,
                    $"Snapshot {version} activation refused after commit: Gateway lifecycle is {postCommit.State}; restored={restored}.",
                    cancellationToken);
                return;
            }
        }

        var gateOpened = await TryOpenGateAsync("post-activation", cancellationToken);

        if (activated && !gateOpened)
        {
            var restored = await RestoreAsync(
                previousExecution,
                previousLastKnownGood,
                previousRelease,
                previousFile,
                cancellationToken);
            if (restored || !ReferenceEquals(_releaseCache.Current, candidateExecution))
            {
                await DisposeCandidateRuntimeAsync(candidateRuntime);
            }
            else
            {
                _logger.LogCritical(
                    "Snapshot {Version} lost RequestGate authorization and the previous Release could not be restored. RequestGate remains closed and the candidate Runtime is retained because it is still referenced by the dispatch cache.",
                    version);
            }

            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} was activated but RequestGate authorization was lost; restored={restored}.",
                cancellationToken);
            return;
        }

        if (activated)
        {
            _activePublicationId = publication.PublicationId;
            _logger.LogInformation(
                "Loaded published snapshot {Version} from Publication {PublicationId}",
                version,
                publication.PublicationId);

            // The just-replaced active execution is now Last Known-Good. Only
            // the older LKG is no longer reachable and can be retired.
            if (previousLastKnownGood?.Runtime is not null &&
                !ReferenceEquals(previousLastKnownGood, previousExecution) &&
                !ReferenceEquals(previousLastKnownGood.Runtime, candidateRuntime))
            {
                await previousLastKnownGood.Runtime.DisposeAsync();
            }

            await ReportActivationResultAsync(publication, true, null, cancellationToken);
        }
        else
        {
            await DisposeCandidateRuntimeAsync(candidateRuntime);
            _logger.LogWarning(
                "Snapshot {Version} could not be activated ({Failure}); the previous release was retained",
                version, failure);
            await ReportActivationResultAsync(
                publication,
                false,
                $"Snapshot {version} activation failed ({failure}); previous release retained",
                cancellationToken);
        }
    }

    private static async ValueTask DisposeCandidateRuntimeAsync(RuntimePluginReleaseRuntime? runtime)
    {
        if (runtime is not null)
        {
            await runtime.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<LoadedGatewayPlugin>> LoadLockedPackagesAsync(
        PluginExecutionPlan plan,
        CancellationToken cancellationToken)
    {
        var entries = plan.GatewayPlugins
            .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins))
            .GroupBy(entry => entry.PluginId.Value, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(entry => entry.PluginId.Value, StringComparer.Ordinal)
            .ToArray();

        if (entries.Length == 0)
        {
            return [];
        }

        var session = _gatewaySessionLease?.Current;
        if (session is null || _controlPlaneClient is null || _packageLoader is null)
        {
            throw new InvalidOperationException(
                "The Gateway has active Plugin packages in its Snapshot but no active Control Plane Runtime Session is available.");
        }

        var trustedPublishers = await _controlPlaneClient.GetTrustedPublisherFingerprintsAsync(
            _environment.GatewayId,
            session,
            cancellationToken);

        var loaded = new List<LoadedGatewayPlugin>(entries.Length);
        try
        {
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                byte[] packageBytes;
                try
                {
                    packageBytes = await _controlPlaneClient.DownloadPluginPackageAsync(
                        _environment.GatewayId,
                        entry.PluginId.Value,
                        entry.PackageVersion.ToString(),
                        entry.ContentDigest,
                        session,
                        cancellationToken);
                }
                catch (HttpRequestException exception) when (
                    exception.StatusCode is null ||
                    exception.StatusCode == HttpStatusCode.NotFound ||
                    exception.StatusCode == HttpStatusCode.RequestTimeout ||
                    (int)exception.StatusCode >= 500)
                {
                    _logger.LogWarning(
                        exception,
                        "Could not retrieve Plugin {PluginId} package {PackageVersion} from the Control Plane; attempting the exact digest from the Gateway package cache.",
                        entry.PluginId.Value,
                        entry.PackageVersion);

                    var cachedPackage = await _packageLoader.LoadCachedAsync(
                        entry.PluginId.Value,
                        entry.PackageVersion.ToString(),
                        entry.ContentDigest,
                        trustedPublishers,
                        cancellationToken);
                    loaded.Add(cachedPackage);
                    continue;
                }

                await using var packageStream = new MemoryStream(packageBytes, writable: false);
                var package = await _packageLoader.LoadAsync(
                    packageStream,
                    entry.PluginId.Value,
                    entry.PackageVersion.ToString(),
                    entry.ContentDigest,
                    trustedPublishers,
                    cancellationToken);
                loaded.Add(package);
            }

            return Array.AsReadOnly(loaded.ToArray());
        }
        catch
        {
            await DisposeUnownedPackagesAsync(loaded);
            throw;
        }
    }

    private static async ValueTask DisposeUnownedPackagesAsync(
        IReadOnlyList<LoadedGatewayPlugin> packages)
    {
        foreach (var package in packages.Reverse())
        {
            package.LoadContext.Unload();
            try
            {
                if (Directory.Exists(package.ExtractionDirectory))
                {
                    Directory.Delete(package.ExtractionDirectory, recursive: true);
                }
            }
            catch (IOException)
            {
                // A collectible context may still be awaiting the final GC.
            }
            catch (UnauthorizedAccessException)
            {
                // Exact package bytes remain in the digest-addressed cache.
            }
        }

        await ValueTask.CompletedTask;
    }

    /// <summary>
    /// The only transition that may open RequestGate.
    /// </summary>
    /// <remarks>
    /// Every caller performs a fresh lifecycle and session authorization in
    /// the same operation. A prior authorization result is never reused.
    /// </remarks>
    private async Task<bool> TryOpenGateAsync(
        string reason,
        CancellationToken cancellationToken)
    {
        try
        {
            var authorization = await CheckLifecycleAsync(cancellationToken);
            if (authorization.Allowed)
            {
                _gate.Open();
                return true;
            }

            _logger.LogWarning(
                "RequestGate was not opened for {Reason}: Gateway {GatewayId} lifecycle is {Lifecycle}.",
                reason,
                _environment.GatewayId,
                authorization.State);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "RequestGate was not opened for {Reason}: Gateway lifecycle could not be verified.",
                reason);
        }

        await _gate.DrainAsync(_drainTimeout, cancellationToken);
        return false;
    }

    /// <summary>
    /// Restores the exact previous release: the Ocelot configuration first,
    /// confirmed by Ocelot, then the previous immutable execution with its
    /// original dispatch chains.
    /// </summary>
    private async Task<bool> RestoreAsync(
        ActiveReleaseExecution? previousExecution,
        ActiveReleaseExecution? previousLastKnownGood,
        ActiveGatewayRelease? previousRelease,
        string? previousFile,
        CancellationToken cancellationToken)
    {
        var release = previousExecution?.Release ?? previousRelease;

        // Without a previous release, the only state to restore is the file that
        // was active before the candidate was written.
        var restoreContent = release?.OcelotConfiguration ?? previousFile;
        if (restoreContent is null)
        {
            // No file existed before. A candidate may already have been written,
            // so restoration cannot be confirmed; fail closed.
            return false;
        }

        var expected = ParseOcelotFileConfiguration(
            OcelotConfigurationWriter.ToOcelotConfiguration(restoreContent) ?? string.Empty);
        if (expected is null)
        {
            _logger.LogError("The previous Ocelot configuration could not be parsed during rollback.");
            return false;
        }

        try
        {
            if (!await _writer.WriteAsync(restoreContent, cancellationToken) ||
                !await _ocelotActivation.WaitForActiveConfigurationAsync(
                    expected, _ocelotAckTimeout, cancellationToken))
            {
                _logger.LogError(
                    "Ocelot did not confirm the restored configuration during rollback.");
                return false;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Ocelot rejected or failed to activate the restored configuration during rollback.");
            return false;
        }

        // On first publication there is no previous in-memory Release to restore.
        // In that case the exact startup file captured before the candidate write
        // is the recovery point. It must still be loaded and acknowledged by Ocelot
        // before the caller is allowed to reopen the Request Gate.
        // Restore the exact previous active execution and its prior
        // Last Known-Good pointer. Do not promote the previous LKG to a new
        // LKG as a side effect of rollback.
        _releaseCache.RestoreExecution(previousExecution, previousLastKnownGood);
        if (!ReferenceEquals(_releaseCache.Current, previousExecution) ||
            !ReferenceEquals(_releaseCache.LastKnownGood, previousLastKnownGood))
        {
            return false;
        }

        if (release is not null && !Equals(_releaseHolder.Current, release))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Reads the exact Ocelot file that is active before activation.
    /// </summary>
    private async Task<string?> TryReadCurrentFileAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(_writer.ConfigPath, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses the stored Snapshot content as Ocelot's file configuration. Ocelot
    /// itself uses Newtonsoft, so the comparison uses the same model.
    /// </summary>
    private static FileConfiguration? ParseOcelotFileConfiguration(string content)
    {
        try
        {
            return Newtonsoft.Json.JsonConvert.DeserializeObject<FileConfiguration>(content);
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return null;
        }
    }

    private async Task ReportActivationResultAsync(
        DesiredPublication publication,
        bool success,
        string? error,
        CancellationToken cancellationToken)
    {
        try
        {
            // Read the actual GatewayId (GUID) from Redis registration key
            var registrationKey = $"ocelot:gateway:registration:{_environment.KeySegment}:{_nodeName}";
            var storedGatewayId = await _database.StringGetAsync(registrationKey);

            if (storedGatewayId.IsNullOrEmpty)
            {
                _logger.LogWarning("No gateway registration found for {NodeName} in {Environment}, cannot report activation result", _nodeName, _environment.KeySegment);
                return;
            }

            var gatewayId = storedGatewayId.ToString();

            var result = new
            {
                GatewayId = gatewayId,
                EnvironmentId = publication.Environment,
                SnapshotId = publication.SnapshotId,
                PublicationId = publication.PublicationId,
                Version = publication.Version,
                Success = success,
                Error = error,
                Timestamp = DateTimeOffset.UtcNow
            };

            var json = JsonSerializer.Serialize(result);
            await _database.ListRightPushAsync(_environment.ActivationResultsKey(), json);
            _logger.LogInformation(
                "Reported activation result for gateway {GatewayId}, Publication {PublicationId}, version {Version}, success={Success}",
                gatewayId,
                publication.PublicationId,
                publication.Version,
                success);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to report activation result for Publication {PublicationId}", publication.PublicationId);
        }
    }

    private static string? ReadProperty(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!root.TryGetProperty(name, out var value))
                continue;

            var text = value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ToString();

            if (!string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }

        return null;
    }

    /// <summary>
    /// Reads the complete artifact set out of a stored Snapshot document.
    /// </summary>
    /// <returns>The artifacts, or null when the document carries no complete set.</returns>
    private static GatewayReleaseArtifacts? ReadArtifacts(string document)
    {
        try
        {
            using var parsed = JsonDocument.Parse(document);
            var root = parsed.RootElement;

            if (!root.TryGetProperty("artifacts", out var artifacts) ||
                artifacts.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var ocelot = ReadString(artifacts, "ocelotJson");
            var extensions = ReadString(artifacts, "extensionsJson");
            var manifest = ReadString(artifacts, "manifestJson");

            if (ocelot is null || extensions is null || manifest is null)
            {
                return null;
            }

            return new GatewayReleaseArtifacts
            {
                OcelotJson = ocelot,
                ExtensionsJson = extensions,
                ManifestJson = manifest,
                AggregateHash = ReadString(artifacts, "aggregateHash"),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Reads a snapshot's configuration out of its stored document.
    /// </summary>
    private static string? ReadContent(string document)
    {
        try
        {
            using var parsed = JsonDocument.Parse(document);
            var root = parsed.RootElement;

            return root.TryGetProperty("content", out var content)
                ? content.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
