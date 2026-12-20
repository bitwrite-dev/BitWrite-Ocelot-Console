using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Services;

public class GatewayActivationProcessor : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly ILogger<GatewayActivationProcessor> _logger;
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(2);

    private const string ClaimResultScript = """
        if redis.call('GET', KEYS[3]) ~= ARGV[1] then return false end
        local value = redis.call('LPOP', KEYS[1])
        if value then redis.call('RPUSH', KEYS[2], value) end
        return value
        """;

    private const string CompleteResultScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return -1 end
        return redis.call('LREM', KEYS[2], 1, ARGV[2])
        """;

    private const string MoveResultScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return -1 end
        local removed = redis.call('LREM', KEYS[2], 1, ARGV[2])
        if removed == 1 then redis.call('RPUSH', KEYS[3], ARGV[2]) end
        return removed
        """;

    private const string DeadLetterResultScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return -1 end
        redis.call('RPUSH', KEYS[2], ARGV[2])
        redis.call('LREM', KEYS[3], 1, ARGV[2])
        return 1
        """;

    public GatewayActivationProcessor(
        IServiceScopeFactory scopeFactory,
        IConnectionMultiplexer connectionMultiplexer,
        ILogger<GatewayActivationProcessor> logger)
    {
        _scopeFactory = scopeFactory;
        _connectionMultiplexer = connectionMultiplexer;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Gateway Activation Processor started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessActivationResultsAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing gateway activation results.");
            }

            await Task.Delay(_interval, stoppingToken);
        }

        _logger.LogInformation("Gateway Activation Processor stopped.");
    }

    internal async Task ProcessActivationResultsAsync(CancellationToken cancellationToken)
    {
        using var coordinationScope = _scopeFactory.CreateScope();
        var environment = coordinationScope.ServiceProvider
            .GetRequiredService<IEnvironmentContext>()
            .Current;
        var distributedLock = coordinationScope.ServiceProvider
            .GetRequiredService<IDistributedLock>();

        var lockResource = $"activation-results:{environment.Value}";
        var lockResult = await distributedLock.AcquireAsync(
            lockResource,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(1),
            cancellationToken: cancellationToken);

        if (!lockResult.Success || lockResult.LockId is null)
            return;

        var lockKey = RedisKeyHelper.DistributedLock(lockResource);
        var lockId = lockResult.LockId;

        try
        {
            var db = _connectionMultiplexer.GetDatabase();

            await ProcessClaimedResultsAsync(
                db,
                environment,
                lockKey,
                lockId,
                cancellationToken);

            for (var index = 0; index < 100; index++)
            {
                var claimed = await db.ScriptEvaluateAsync(
                    ClaimResultScript,
                    [
                        RedisKeyHelper.GatewayActivationResults(environment),
                        RedisKeyHelper.GatewayActivationProcessing(environment),
                        lockKey,
                    ],
                    [lockId]);

                if (claimed.IsNull)
                    break;

                if (!await ProcessResultAsync(
                        db,
                        environment,
                        lockKey,
                        lockId,
                        claimed.ToString(),
                        cancellationToken))
                {
                    break;
                }
            }
        }
        finally
        {
            await distributedLock.ReleaseAsync(
                lockResource,
                lockId,
                cancellationToken);
        }
    }

    private async Task ProcessClaimedResultsAsync(
        IDatabase db,
        BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName environment,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken)
    {
        var claimed = await db.ListRangeAsync(
            RedisKeyHelper.GatewayActivationProcessing(environment),
            0,
            -1);

        foreach (var result in claimed)
        {
            if (result.IsNullOrEmpty)
                continue;

            if (!await ProcessResultAsync(
                    db,
                    environment,
                    lockKey,
                    lockId,
                    result,
                    cancellationToken))
            {
                return;
            }
        }
    }

    private async Task<bool> ProcessResultAsync(
        IDatabase db,
        BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName environment,
        string lockKey,
        string lockId,
        RedisValue result,
        CancellationToken cancellationToken)
    {
        try
        {
            await ApplyResultAsync(result, lockKey, lockId, cancellationToken);

            var removed = await db.ScriptEvaluateAsync(
                CompleteResultScript,
                [lockKey, RedisKeyHelper.GatewayActivationProcessing(environment)],
                [lockId, result]);

            return (long)removed >= 0;
        }
        catch (ForeignEnvironmentActivationResultException ex)
        {
            var moved = await db.ScriptEvaluateAsync(
                MoveResultScript,
                [
                    lockKey,
                    RedisKeyHelper.GatewayActivationProcessing(environment),
                    RedisKeyHelper.GatewayActivationResults(ex.Environment),
                ],
                [lockId, result]);

            return (long)moved >= 0;
        }
        catch (PermanentActivationResultException ex)
        {
            _logger.LogWarning(ex, "Discarding unprocessable activation result.");
            var deadLettered = await db.ScriptEvaluateAsync(
                DeadLetterResultScript,
                [
                    lockKey,
                    RedisKeyHelper.GatewayActivationDeadLetter(environment),
                    RedisKeyHelper.GatewayActivationProcessing(environment),
                ],
                [lockId, result]);

            return (long)deadLettered >= 0;
        }
        catch (LockOwnershipLostException ex)
        {
            _logger.LogWarning(ex, "Processing lock ownership was lost; abandoning this batch.");
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Activation result could not be processed; it remains queued for retry.");
            return true;
        }
    }

    private async Task ApplyResultAsync(
        RedisValue result,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken)
    {
        if (result.IsNullOrEmpty)
            throw new PermanentActivationResultException("Activation result is empty.");

        using var document = JsonDocument.Parse(result.ToString());
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            throw new PermanentActivationResultException("Activation result is not a JSON object.");

        var gatewayText = ReadText(root, "GatewayId");
        if (!Guid.TryParse(gatewayText, out var gatewayGuid))
            throw new PermanentActivationResultException("Activation result has no valid GatewayId.");

        var gatewayId = GatewayId.From(gatewayGuid);
        var version = ReadVersion(root)
            ?? throw new PermanentActivationResultException("Activation result has no SnapshotVersion.");
        var success = !root.TryGetProperty("Success", out var successElement) || successElement.GetBoolean();
        var error = ReadText(root, "Error");

        using var scope = _scopeFactory.CreateScope();
        var services = scope.ServiceProvider;
        var publicationRepository = services.GetRequiredService<IPublicationRepository>();
        var gatewayRepository = services.GetRequiredService<IGatewayRepository>();
        var runtimeInstanceRepository = services.GetRequiredService<IRuntimeInstanceRepository>();
        var eventDispatcher = services.GetRequiredService<IDomainEventDispatcher>();
        var progressRepository = services.GetRequiredService<IPublicationProgressRepository>();
        var environmentContext = services.GetRequiredService<IEnvironmentContext>();

        var environment = ReadText(root, "EnvironmentId") ?? ReadText(root, "Environment");
        if (!string.IsNullOrWhiteSpace(environment))
        {
            BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName reported;
            try
            {
                reported = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName.From(environment);
            }
            catch (Exception ex)
            {
                throw new PermanentActivationResultException(
                    $"Activation result has invalid EnvironmentId '{environment}': {ex.Message}");
            }

            if (reported != environmentContext.Current)
            {
                throw new ForeignEnvironmentActivationResultException(
                    reported,
                    $"Activation result belongs to environment '{reported}', not '{environmentContext.Current}'.");
            }
        }

        var publication = await ResolvePublicationAsync(
            publicationRepository,
            root,
            version,
            environmentContext.Current,
            cancellationToken);

        var snapshotId = ReadText(root, "SnapshotId");
        if (!string.IsNullOrWhiteSpace(snapshotId) &&
            !string.Equals(snapshotId, publication.SnapshotId.Value.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new PermanentActivationResultException(
                $"Activation result names SnapshotId '{snapshotId}' but Publication {publication.Id} belongs to '{publication.SnapshotId}'.");
        }

        if (publication.SnapshotVersion.Value != version)
        {
            throw new PermanentActivationResultException(
                $"Activation result names Snapshot version {version} but Publication {publication.Id} is {publication.SnapshotVersion}.");
        }

        if (publication.Environment != environmentContext.Current)
        {
            throw new ForeignEnvironmentActivationResultException(
                publication.Environment,
                $"Publication {publication.Id} belongs to environment '{publication.Environment}', not '{environmentContext.Current}'.");
        }

        if (await gatewayRepository.GetAsync(gatewayId, cancellationToken) is null)
        {
            throw new PermanentActivationResultException(
                $"Gateway {gatewayId} is not registered in environment '{environmentContext.Current}'.");
        }

        if (success)
        {
            publication.RecordGatewayActivationSucceeded(gatewayId);

            var runtimeInstance = await runtimeInstanceRepository.GetAsync(gatewayId, cancellationToken);
            if (runtimeInstance is not null)
            {
                runtimeInstance.RecordConfigApplied(publication.SnapshotVersion);
                runtimeInstance.MarkSynchronized(publication.SnapshotVersion);
                if (!await runtimeInstanceRepository.UpdateIfLockOwnedAsync(
                        runtimeInstance,
                        lockKey,
                        lockId,
                        cancellationToken))
                {
                    throw new LockOwnershipLostException();
                }
            }
        }
        else
        {
            publication.RecordGatewayActivationFailed(
                gatewayId,
                string.IsNullOrWhiteSpace(error) ? "Unknown activation error" : error);
        }

        if (!await publicationRepository.UpdateIfLockOwnedAsync(
                publication,
                lockKey,
                lockId,
                cancellationToken))
        {
            throw new LockOwnershipLostException();
        }

        var gateways = await gatewayRepository.GetAllAsync(cancellationToken);
        var gatewayMap = gateways.ToDictionary(gateway => gateway.Id, gateway => gateway.Name);
        if (!await UpdatePublicationProgressCacheAsync(
                progressRepository,
                publication,
                gatewayMap,
                lockKey,
                lockId,
                cancellationToken))
        {
            throw new LockOwnershipLostException();
        }

        foreach (var domainEvent in publication.DomainEvents)
        {
            await eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }

        publication.ClearDomainEvents();
    }

    private static async Task<Publication> ResolvePublicationAsync(
        IPublicationRepository repository,
        JsonElement root,
        int version,
        BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName environment,
        CancellationToken cancellationToken)
    {
        var publicationText = ReadText(root, "PublicationId");
        if (!string.IsNullOrWhiteSpace(publicationText))
        {
            if (!Guid.TryParse(publicationText, out var publicationGuid))
            {
                throw new PermanentActivationResultException(
                    $"Activation result has invalid PublicationId '{publicationText}'.");
            }

            return await repository.GetAsync(PublicationId.From(publicationGuid), cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Publication {publicationText} is not readable yet.");
        }

        if (string.IsNullOrWhiteSpace(ReadText(root, "EnvironmentId")) &&
            string.IsNullOrWhiteSpace(ReadText(root, "Environment")))
        {
            throw new PermanentActivationResultException(
                "Activation result has neither PublicationId nor EnvironmentId, so it cannot be correlated safely.");
        }

        var snapshotId = ReadText(root, "SnapshotId");
        var candidates = (await repository.GetAllAsync(cancellationToken))
            .Where(publication => publication.Environment == environment)
            .Where(publication => publication.SnapshotVersion.Value == version)
            .Where(publication => string.IsNullOrWhiteSpace(snapshotId) ||
                string.Equals(
                    publication.SnapshotId.Value.ToString(),
                    snapshotId,
                    StringComparison.OrdinalIgnoreCase))
            .ToList();

        return candidates.Count switch
        {
            1 => candidates[0],
            0 => throw new InvalidOperationException(
                $"No Publication in environment {environment} matches Snapshot version {version}."),
            _ => throw new InvalidOperationException(
                $"More than one Publication in environment {environment} matches Snapshot version {version}; operator resolution is required."),
        };
    }

    private static int? ReadVersion(JsonElement root)
    {
        if (!root.TryGetProperty("Version", out var version) &&
            !root.TryGetProperty("SnapshotVersion", out version))
        {
            return null;
        }

        return version.ValueKind switch
        {
            JsonValueKind.Number when version.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(version.GetString(), out var number) => number,
            _ => null,
        };
    }

    private static string? ReadText(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
            return null;

        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private sealed class PermanentActivationResultException(string message) : Exception(message);

    private sealed class LockOwnershipLostException()
        : Exception("The activation-result processing lock is no longer owned by this worker.");

    private sealed class ForeignEnvironmentActivationResultException(
        BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName environment,
        string message) : Exception(message)
    {
        public BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName Environment { get; } = environment;
    }

    private async Task<bool> UpdatePublicationProgressCacheAsync(
        IPublicationProgressRepository progressRepository,
        Publication publication,
        Dictionary<GatewayId, string> gatewayMap,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken)
    {
        var gatewayProgress = publication.GatewayStates.Select(kvp => new GatewayProgressData(
            GatewayId: kvp.Key.Value.ToString(),
            GatewayName: gatewayMap.TryGetValue(kvp.Key, out var name) ? name : kvp.Key.Value.ToString(),
            Status: kvp.Value.Status,
            ReceivedAt: kvp.Value.ReceivedAt,
            ValidatedAt: kvp.Value.ValidatedAt,
            AppliedAt: kvp.Value.AppliedAt,
            HealthyAt: kvp.Value.HealthyAt,
            FailedAt: kvp.Value.FailedAt,
            IsValid: kvp.Value.IsValid,
            FailureReason: kvp.Value.FailureReason
        )).ToList();

        var progressData = new PublicationProgressData(
            PublicationId: publication.Id.Value.ToString(),
            SnapshotVersion: publication.SnapshotVersion.Value,
            Status: publication.Status.Value,
            ProgressPercentage: publication.ProgressPercentage,
            GatewayProgress: gatewayProgress,
            StartedAt: publication.StartedAt,
            CompletedAt: publication.CompletedAt,
            FailureReason: publication.FailureReason
        );

        return await progressRepository.SetProgressIfLockOwnedAsync(
            publication.Id,
            progressData,
            lockKey,
            lockId,
            cancellationToken);
    }
}
