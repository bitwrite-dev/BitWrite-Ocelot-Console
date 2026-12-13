using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.UseCases.Publication;

public class RollbackSnapshotCommandHandler
{
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly IPublicationRepository _publicationRepository;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;
    private readonly IDistributedLock _distributedLock;
    private readonly IRedisPublisher _redisPublisher;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IRuntimeConfigurationRepository _runtimeConfigurationRepository;

    public RollbackSnapshotCommandHandler(
        ISnapshotRepository snapshotRepository,
        IPublicationRepository publicationRepository,
        ISnapshotIntegrityVerifier integrityVerifier,
        IDistributedLock distributedLock,
        IRedisPublisher redisPublisher,
        IDomainEventDispatcher eventDispatcher,
        IRuntimeConfigurationRepository runtimeConfigurationRepository)
    {
        _snapshotRepository = snapshotRepository;
        _publicationRepository = publicationRepository;
        _integrityVerifier = integrityVerifier;
        _distributedLock = distributedLock;
        _redisPublisher = redisPublisher;
        _eventDispatcher = eventDispatcher;
        _runtimeConfigurationRepository = runtimeConfigurationRepository;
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

        if (targetSnapshot.Artifacts is null)
        {
            throw new InvalidOperationException(
                $"Target snapshot {targetVersion} has no immutable artifact set; its exact Ocelot and Runtime configuration cannot be restored by rollback.");
        }

        // 2.5. Verify the complete artifact set, including the Ocelot content
        // invariant and the aggregate hash persisted with the Snapshot.
        var artifactVerification = SnapshotArtifactVerifier.Verify(
            targetSnapshot.Artifacts,
            expectedAggregateHash: targetSnapshot.Artifacts.AggregateHash.Value,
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

            if (publication.Environment != command.Environment ||
                publication.SnapshotVersion != targetVersion)
            {
                throw new InvalidOperationException(
                    $"Publication {publication.Id} does not identify Snapshot {targetVersion} in environment {command.Environment.Value}.");
            }

            if (publication.Status != PublicationStatus.Published)
            {
                throw new InvalidOperationException(
                    $"Publication {publication.Id} is not a successful Publication (status: {publication.Status}).");
            }

            var current = await _runtimeConfigurationRepository
                .GetCurrentPublicationAsync(command.Environment.Value, cancellationToken);
            var selection = await _runtimeConfigurationRepository
                .TrySelectCurrentPublicationAsync(
                    command.Environment.Value,
                    current,
                    publication.Id,
                    cancellationToken);

            if (selection == CurrentPublicationSelection.Conflict)
            {
                throw new InvalidOperationException(
                    "CurrentVersion changed while the rollback was being prepared; no rollback was applied. Retry the request.");
            }

            // 6. CurrentVersion now references the exact historical Publication.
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

            // 7. Rollback history is independent of the immutable Publication record.
            var auditEvent = new AuditRecorded(
                command.InitiatedBy,
                "RollbackSnapshot",
                "Publication",
                publication.Id.Value.ToString(),
                "RolledBack"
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
