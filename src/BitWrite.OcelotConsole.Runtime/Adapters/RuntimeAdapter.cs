using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Runtime.Adapters;

public class RuntimeAdapter : BackgroundService
{
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOcelotConfigApplier _configApplier;
    private readonly ILogger<RuntimeAdapter> _logger;
    private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(30);
    private readonly TimeSpan _retryInterval = TimeSpan.FromSeconds(5);
    private readonly string _environment;
    private readonly string _nodeName;
    private GatewayId _gatewayId = null!;
    private SnapshotVersion? _currentVersion;
    private SnapshotVersion? _lastKnownGoodVersion;
    private string? _lastKnownGoodConfig;
    private string? _currentPublicationId;
    private readonly SemaphoreSlim _activationLock = new(1, 1);


    public RuntimeAdapter(
        IConnectionMultiplexer connectionMultiplexer,
        IServiceScopeFactory scopeFactory,
        IOcelotConfigApplier configApplier,
        ILogger<RuntimeAdapter> logger,
        IConfiguration configuration)
    {
        _connectionMultiplexer = connectionMultiplexer;
        _scopeFactory = scopeFactory;
        _configApplier = configApplier;
        _logger = logger;
        _environment = configuration["Environment"]
            ?? throw new InvalidOperationException(
                "Environment configuration is required for the Gateway Runtime adapter.");
        _nodeName = configuration["Gateway:NodeName"]
            ?? throw new InvalidOperationException("Gateway:NodeName configuration is required.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The control plane is the source of truth for the gateway id.
        // GatewayRegistrar already registered this node and stored its id in Redis.
        // Read it back instead of generating a new one.
        var db = _connectionMultiplexer.GetDatabase();
        var registrationKey = $"ocelot:gateway:registration:{_environment}:{_nodeName}";
        var storedId = await db.StringGetAsync(registrationKey);
        if (!string.IsNullOrEmpty(storedId))
        {
            _gatewayId = GatewayId.From(Guid.Parse(storedId.ToString()));
        }
        else
        {
            // No existing registration - this shouldn't happen normally because
            // GatewayRegistrar runs first, but handle it gracefully.
            _gatewayId = GatewayId.New();
            _logger.LogWarning(
                "No registered gateway id found in Redis for node {NodeName}. Generating new id {GatewayId}.",
                _nodeName, _gatewayId);
        }

        _logger.LogInformation("RuntimeAdapter started for gateway {GatewayId}", _gatewayId);

        // Subscribe to version notifications
        await SubscribeToVersionNotificationsAsync(stoppingToken);

        // Main reconciliation loop
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReconcileAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during reconciliation for gateway {GatewayId}", _gatewayId);
            }

            await Task.Delay(_pollInterval, stoppingToken);
        }

        _logger.LogInformation("RuntimeAdapter stopped for gateway {GatewayId}", _gatewayId);
    }

    private async Task SubscribeToVersionNotificationsAsync(CancellationToken cancellationToken)
    {
        var subscriber = _connectionMultiplexer.GetSubscriber();

        await subscriber.SubscribeAsync(RedisChannel.Literal("ocelot:snapshot:published"), async (channel, message) =>
        {
            _logger.LogInformation("Received version notification: {Message}", message);
            await HandleVersionNotificationAsync(message.ToString(), cancellationToken);
        });

        await subscriber.SubscribeAsync(RedisChannel.Literal("ocelot:snapshot:rolled-back"), async (channel, message) =>
        {
            _logger.LogInformation("Received rollback notification: {Message}", message);
            await HandleRollbackNotificationAsync(message.ToString(), cancellationToken);
        });
    }

    private async Task HandleVersionNotificationAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            await ConvergeAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to handle version notification");
        }
    }

    private async Task HandleRollbackNotificationAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            await ConvergeAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to handle rollback notification");
        }
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await ConvergeAsync(cancellationToken);
        await UpdateHeartbeatAsync(cancellationToken);
    }

    private async Task ConvergeAsync(CancellationToken cancellationToken)
    {
        await _activationLock.WaitAsync(cancellationToken);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var publicationRepository =
                scope.ServiceProvider.GetRequiredService<IPublicationRepository>();
            var desired = await ResolveCurrentPublicationAsync(
                publicationRepository,
                cancellationToken);

            if (desired is null)
                return;

            if (string.Equals(_currentPublicationId, desired.PublicationId, StringComparison.OrdinalIgnoreCase))
                return;

            _logger.LogInformation(
                "Converging on Publication {PublicationId} for Snapshot {Version}",
                desired.PublicationId,
                desired.Version);

            await ApplySnapshotAsync(desired, cancellationToken);
        }
        finally
        {
            _activationLock.Release();
        }
    }

    private async Task<DesiredPublication?> ResolveCurrentPublicationAsync(
        IPublicationRepository publicationRepository,
        CancellationToken cancellationToken)
    {
        var db = _connectionMultiplexer.GetDatabase();
        var environment = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName.From(_environment);
        var currentKey = RedisKeyHelper.RuntimeCurrent(environment);
        var stored = await db.StringGetAsync(currentKey);

        if (stored.IsNullOrEmpty)
            return null;

        var raw = stored.ToString();
        await db.KeyPersistAsync(currentKey);

        var gatewayRecord = await db.HashGetAllAsync($"ocelot:gateway:{_gatewayId.Value}");
        var gatewayFields = gatewayRecord.ToDictionary(
            entry => entry.Name.ToString(),
            entry => entry.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);
        if (gatewayFields.Count == 0 ||
            !gatewayFields.TryGetValue("Environment", out var gatewayEnvironment) ||
            !string.Equals(gatewayEnvironment, environment.Value, StringComparison.OrdinalIgnoreCase) ||
            !gatewayFields.TryGetValue("IsDecommissioned", out var decommissioned) ||
            !bool.TryParse(decommissioned, out var retired) ||
            retired)
        {
            _logger.LogWarning(
                "Gateway {GatewayId} is missing, belongs to another environment, or is decommissioned; no activation is authorized.",
                _gatewayId);
            return null;
        }

        if (Guid.TryParse(raw, out var directId))
        {
            return await ReadPublicationAsync(
                publicationRepository,
                BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PublicationId.From(directId),
                environment,
                cancellationToken);
        }

        _logger.LogWarning(
            "CurrentVersion {Value} is not a direct PublicationId; version-only pointers are not migrated in this development line",
            raw);
        return null;
    }

    private async Task<DesiredPublication?> ReadPublicationAsync(
        IPublicationRepository publicationRepository,
        BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PublicationId publicationId,
        BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName environment,
        CancellationToken cancellationToken)
    {
        var publication = await publicationRepository.GetAsync(publicationId, cancellationToken);
        if (publication is null)
        {
            _logger.LogWarning("CurrentVersion references Publication {PublicationId}, which is not readable", publicationId);
            return null;
        }

        if (publication.Environment != environment)
        {
            _logger.LogError(
                "Publication {PublicationId} belongs to environment {PublicationEnvironment} but this runtime serves {Environment}",
                publicationId,
                publication.Environment,
                environment);
            return null;
        }

        return ToDesired(publication);
    }

    private static DesiredPublication ToDesired(
        BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication publication) =>
        new(
            publication.Id.Value.ToString(),
            publication.SnapshotId.Value.ToString(),
            publication.Environment.Value,
            publication.SnapshotVersion.Value);

    private async Task ApplySnapshotAsync(DesiredPublication desired, CancellationToken cancellationToken)
    {
        var version = SnapshotVersion.From(desired.Version);
        var retryCount = 0;
        const int maxRetries = 3;

        while (retryCount <= maxRetries)
        {
            try
            {
                _logger.LogInformation("Applying snapshot version {Version} (attempt {Attempt}/{MaxRetries})",
                    version, retryCount + 1, maxRetries + 1);

                // 1. Retrieve Snapshot
                using var scope = _scopeFactory.CreateScope();
                var snapshotRepository = scope.ServiceProvider.GetRequiredService<ISnapshotRepository>();

                var snapshot = await snapshotRepository.GetAsync(version, cancellationToken);
                if (snapshot == null)
                {
                    throw new InvalidOperationException($"Snapshot {version} not found");
                }

                // 2. Verify integrity
                var integrityVerifier = scope.ServiceProvider.GetRequiredService<ISnapshotIntegrityVerifier>();
                var computedHash = integrityVerifier.ComputeHash(snapshot.Content);
                if (!snapshot.VerifyIntegrity(computedHash))
                {
                    throw new InvalidOperationException($"Snapshot {version} integrity verification failed");
                }

                // 2.5. Verify the complete release before anything is activated:
                // artifact integrity against the immutable manifest, the
                // serialized PE-04.06 plan, the Plugin lock, and this Gateway's
                // Runtime inventory. The plan is never rebuilt here.
                var releaseVerifier = scope.ServiceProvider.GetService<GatewayReleaseVerifier>();
                if (releaseVerifier is null)
                {
                    throw new InvalidOperationException(
                        "The Gateway release verifier is not registered, so the release cannot be verified.");
                }

                var releaseArtifacts = SnapshotReleaseArtifacts.FromSnapshot(snapshot);
                if (releaseArtifacts is null)
                {
                    throw new InvalidOperationException(
                        "The release carries no complete artifact set.");
                }

                var release = releaseVerifier.Verify(releaseArtifacts);
                if (!release.IsValid)
                {
                    throw new InvalidOperationException(
                        "Gateway release verification failed: " + string.Join("; ", release.Diagnostics));
                }

                // 3. Check Ocelot version compatibility
                var ocelotVersion = OcelotVersion.Parse("20.0.0"); // In real implementation, get from config
                var features = ExtractFeaturesFromSnapshot(snapshot.Content);

                // Resolve capability resolver from scope
                var featureResolver = scope.ServiceProvider.GetRequiredService<IOcelotFeatureResolver>();

                // For now, just check if any features are incompatible
                foreach (var feature in features)
                {
                    if (!featureResolver.IsFeatureSupported(feature, ocelotVersion))
                    {
                        throw new InvalidOperationException($"Feature {feature} not supported by Ocelot {ocelotVersion}");
                    }
                }

                // 4. Activate the complete release. The Ocelot configuration is
                // applied first; only then is the release (configuration plus the
                // exact verified plan) published in one atomic transition. A
                // failed apply leaves the previous active release untouched.
                if (release.Plan is not { } verifiedPlan)
                {
                    throw new InvalidOperationException(
                        "A verified release must carry a Plugin Execution Plan.");
                }

                var activator = scope.ServiceProvider.GetService<GatewayReleaseActivator>();
                if (activator is null)
                {
                    throw new InvalidOperationException(
                        "The Gateway release activator is not registered, so the release cannot be activated.");
                }

                await activator.ActivateAsync(
                    ActiveGatewayRelease.Create(
                        version.Value.ToString(),
                        snapshot.Content,
                        verifiedPlan,
                        desired.Environment,
                        desired.PublicationId,
                        desired.SnapshotId),
                    (configuration, token) => _configApplier.ApplyAsync(configuration, token),
                    cancellationToken);

                // 5. Store as known-good version
                _lastKnownGoodVersion = _currentVersion;
                _lastKnownGoodConfig = _currentVersion != null ? snapshot.Content : null;

                // 6. Update current version
                _currentVersion = version;
                _currentPublicationId = desired.PublicationId;

                // 7. Update RuntimeInstance state
                using var scope2 = _scopeFactory.CreateScope();
                var runtimeInstanceRepository = scope2.ServiceProvider.GetRequiredService<IRuntimeInstanceRepository>();
                var runtimeInstance = await runtimeInstanceRepository.GetAsync(_gatewayId, cancellationToken);
                if (runtimeInstance == null)
                {
                    runtimeInstance = RuntimeInstance.Register(
                        _gatewayId,
                        _nodeName);
                }
                runtimeInstance.RecordHeartbeat();
                runtimeInstance.RecordConfigApplied(version);
                await runtimeInstanceRepository.UpdateAsync(runtimeInstance, cancellationToken);

                // 8. Report activation result
                await ReportActivationResultAsync(desired, true, null, cancellationToken);

                _logger.LogInformation("Successfully applied snapshot version {Version}", version);
                return;
            }
            catch (Exception ex)
            {
                retryCount++;
                _logger.LogWarning(ex, "Failed to apply snapshot {Version} (attempt {Attempt}/{MaxRetries})",
                    version, retryCount, maxRetries + 1);

                if (retryCount > maxRetries)
                {
                    // Rollback to known-good version
                    await RollbackToKnownGoodAsync(cancellationToken);
                    await ReportActivationResultAsync(desired, false, ex.Message, cancellationToken);
                    return;
                }

                await Task.Delay(_retryInterval * retryCount, cancellationToken);
            }
        }
    }

    private async Task RollbackToKnownGoodAsync(CancellationToken cancellationToken)
    {
        if (_lastKnownGoodVersion != null && _lastKnownGoodConfig != null)
        {
            _logger.LogWarning("Rolling back to known-good version {Version}", _lastKnownGoodVersion);

            try
            {
                await _configApplier.ApplyAsync(_lastKnownGoodConfig, cancellationToken);
                _currentVersion = _lastKnownGoodVersion;

                using var scope = _scopeFactory.CreateScope();
                var runtimeInstanceRepository = scope.ServiceProvider.GetRequiredService<IRuntimeInstanceRepository>();
                var runtimeInstance = await runtimeInstanceRepository.GetAsync(_gatewayId, cancellationToken);
                if (runtimeInstance != null)
                {
                    runtimeInstance.RecordConfigApplied(_lastKnownGoodVersion!);
                    await runtimeInstanceRepository.UpdateAsync(runtimeInstance, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to rollback to known-good version");
            }
        }
    }

    private async Task ReportActivationResultAsync(DesiredPublication desired, bool success, string? error, CancellationToken cancellationToken)
    {
        var db = _connectionMultiplexer.GetDatabase();
        var result = new
        {
            GatewayId = _gatewayId.Value.ToString(),
            EnvironmentId = desired.Environment,
            SnapshotId = desired.SnapshotId,
            PublicationId = desired.PublicationId,
            Version = desired.Version.ToString(),
            Success = success,
            Error = error,
            Timestamp = DateTimeOffset.UtcNow
        };

        var json = System.Text.Json.JsonSerializer.Serialize(result);
        await db.ListRightPushAsync(
            RedisKeyHelper.GatewayActivationResults(
                BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName.From(_environment)),
            json);
    }

    private async Task UpdateHeartbeatAsync(CancellationToken cancellationToken)
    {
        var db = _connectionMultiplexer.GetDatabase();
        var heartbeat = new
        {
            GatewayId = _gatewayId.Value.ToString(),
            Version = _currentVersion?.Value.ToString(),
            Timestamp = DateTimeOffset.UtcNow
        };

        var json = System.Text.Json.JsonSerializer.Serialize(heartbeat);

        // Its own key, not the instance record. A heartbeat says when the gateway
        // last reported in and what it is running; it says nothing about what the
        // control plane asked for, and it has no status to report. Writing it over
        // the instance record erased the status that was there — every 30 seconds,
        // a gateway that had just applied a configuration read back as disconnected.
        await db.StringSetAsync(RedisKeyHelper.RuntimeGatewayHeartbeat(_gatewayId), json);
    }

    private List<string> ExtractFeaturesFromSnapshot(string content)
    {
        // Simplified - in real implementation, parse the snapshot content
        return new List<string>();
    }

    private sealed record DesiredPublication(
        string PublicationId,
        string SnapshotId,
        string Environment,
        int Version);
}
