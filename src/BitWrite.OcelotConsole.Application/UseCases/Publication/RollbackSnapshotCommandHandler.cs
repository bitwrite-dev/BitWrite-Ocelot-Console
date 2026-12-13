using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Gateway;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using StackExchange.Redis;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;

namespace BitWrite.OcelotConsole.Application.UseCases.Publication;

public class RollbackSnapshotCommandHandler
{
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly IPublicationRepository _publicationRepository;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;
    private readonly IDistributedLock _distributedLock;
    private readonly IRedisPublisher _redisPublisher;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IConnectionMultiplexer _connectionMultiplexer;

    public RollbackSnapshotCommandHandler(
        ISnapshotRepository snapshotRepository,
        IPublicationRepository publicationRepository,
        IGatewayRepository gatewayRepository,
        ISnapshotIntegrityVerifier integrityVerifier,
        IDistributedLock distributedLock,
        IRedisPublisher redisPublisher,
        IDomainEventDispatcher eventDispatcher,
        IConnectionMultiplexer connectionMultiplexer)
    {
        _snapshotRepository = snapshotRepository;
        _publicationRepository = publicationRepository;
        _gatewayRepository = gatewayRepository;
        _integrityVerifier = integrityVerifier;
        _distributedLock = distributedLock;
        _redisPublisher = redisPublisher;
        _eventDispatcher = eventDispatcher;
        _connectionMultiplexer = connectionMultiplexer;
    }

    public async Task<PublicationId> HandleAsync(RollbackSnapshotCommand command, CancellationToken cancellationToken = default)
    {
        // 1. Parse and verify target Snapshot exists
        if (!int.TryParse(command.TargetSnapshotVersion, out var versionInt))
        {
            throw new ArgumentException($"Invalid target snapshot version: {command.TargetSnapshotVersion}");
        }
        var targetVersion = SnapshotVersion.From(versionInt);

        var targetSnapshot = await _snapshotRepository.GetAsync(targetVersion, cancellationToken);
        if (targetSnapshot == null)
        {
            throw new InvalidOperationException($"Target snapshot {targetVersion} not found");
        }

        // 2. Verify target snapshot is valid
        var computedHash = _integrityVerifier.ComputeHash(targetSnapshot.Content);
        if (!targetSnapshot.VerifyIntegrity(computedHash))
        {
            throw new InvalidOperationException($"Target snapshot {targetVersion} integrity verification failed");
        }

        // 2.5. Verify the complete artifact set of an artifact-bearing Snapshot,
        // including the Ocelot content invariant. Temporary boundary: artifact-less
        // historical Snapshots remain rollback-able until PE-05.03 generates
        // artifacts end-to-end.
        var artifactVerification = SnapshotArtifactVerifier.Verify(
            targetSnapshot.Artifacts,
            expectedOcelotContent: targetSnapshot.Content);
        if (!artifactVerification.IsValid)
        {
            throw new InvalidOperationException(
                $"Target snapshot {targetVersion} artifact verification failed: " +
                string.Join("; ", artifactVerification.Errors));
        }

        if (targetSnapshot.Id is null)
        {
            throw new InvalidOperationException(
                $"Target snapshot {targetVersion} has no explicit SnapshotId and cannot be rolled back until it is migrated.");
        }

        // 4. Acquire rollback lock
        var lockResult = await _distributedLock.AcquireAsync(
            $"rollback:{command.Environment.Value.ToLowerInvariant()}:{targetSnapshot.Id.Value}",
            TimeSpan.FromMinutes(5),
            TimeSpan.FromSeconds(30),
            cancellationToken: cancellationToken);

        if (!lockResult.Success)
        {
            throw new InvalidOperationException($"Failed to acquire rollback lock: {lockResult.ErrorMessage}");
        }

        try
        {
            // 5. A rollback selects an existing Publication; it never creates one.
            var publications = await _publicationRepository.GetAllAsync(cancellationToken);
            var matching = publications
                .Where(publication => publication.Environment == command.Environment)
                .Where(publication => publication.SnapshotId == targetSnapshot.Id)
                .ToList();

            if (matching.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Snapshot {targetVersion} has never been published in environment {command.Environment.Value}; rollback cannot create a Publication.");
            }

            if (matching.Count > 1)
            {
                throw new InvalidOperationException(
                    $"Snapshot {targetVersion} has more than one Publication in environment {command.Environment.Value}; operator resolution is required.");
            }

            var publication = matching[0];
            var currentPublication = await _publicationRepository.GetLatestAsync(cancellationToken);

            // Also mark target snapshot as rolled back
            targetSnapshot.Rollback(currentPublication?.SnapshotVersion ?? targetVersion, command.CorrelationId);

            // Persist snapshot with rollback event
            await _snapshotRepository.UpdateAsync(targetSnapshot, cancellationToken);

            // 6. Select the existing Publication as CurrentVersion.
            var db = _connectionMultiplexer.GetDatabase();
            await db.StringSetAsync(
                $"ocelot:runtime:current:{command.Environment.Value.ToLowerInvariant()}",
                publication.Id.Value.ToString());

            // 7. Redis Pub/Sub: Notify gateways of rollback
            await _redisPublisher.PublishAsync(
                "ocelot:snapshot:rolled-back",
                new
                {
                    Version = targetVersion.Value.ToString(),
                    SnapshotId = publication.SnapshotId.Value.ToString(),
                    PublicationId = publication.Id.Value.ToString(),
                    Reason = command.Reason,
                    Environment = command.Environment.Value
                },
                cancellationToken);

            // 10. Raise domain events
            foreach (var domainEvent in publication.DomainEvents)
            {
                await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
            }

            foreach (var domainEvent in targetSnapshot.DomainEvents)
            {
                await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
            }
            targetSnapshot.ClearDomainEvents();

            // 11. Raise audit event
            var auditEvent = new AuditRecorded(
                command.InitiatedBy,
                "RollbackSnapshot",
                "Publication",
                publication.Id.Value.ToString(),
                "Started"
            );
            await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

            return publication.Id;
        }
        finally
        {
            if (lockResult.LockId != null)
            {
                await _distributedLock.ReleaseAsync(
                    $"rollback:{command.Environment.Value.ToLowerInvariant()}:{targetSnapshot.Id.Value}",
                    lockResult.LockId,
                    cancellationToken);
            }
        }
    }
}
