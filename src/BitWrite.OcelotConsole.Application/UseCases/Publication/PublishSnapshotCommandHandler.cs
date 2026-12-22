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

public class PublishSnapshotCommandHandler
{
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly IPublicationRepository _publicationRepository;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;
    private readonly IDistributedLock _distributedLock;
    private readonly IRedisPublisher _redisPublisher;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IConnectionMultiplexer _connectionMultiplexer;

    public PublishSnapshotCommandHandler(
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

    public async Task<PublicationId> HandleAsync(PublishSnapshotCommand command, CancellationToken cancellationToken = default)
    {
        // 1. Parse and verify Snapshot exists
        if (!int.TryParse(command.SnapshotVersion, out var versionInt))
        {
            throw new ArgumentException($"Invalid snapshot version: {command.SnapshotVersion}");
        }
        var snapshotVersion = SnapshotVersion.From(versionInt);

        var snapshot = await _snapshotRepository.GetAsync(snapshotVersion, cancellationToken);
        if (snapshot == null)
        {
            throw new InvalidOperationException($"Snapshot {snapshotVersion} not found");
        }

        // 2. Verify status allows publishing (Ready or Published)
        if (snapshot.Status != SnapshotStatus.Ready && snapshot.Status != SnapshotStatus.Published)
        {
            throw new InvalidOperationException($"Snapshot {snapshotVersion} cannot be published. Current status: {snapshot.Status}");
        }

        // 3. Verify snapshot integrity
        var computedHash = _integrityVerifier.ComputeHash(snapshot.Content);
        if (!snapshot.VerifyIntegrity(computedHash))
        {
            throw new InvalidOperationException($"Snapshot {snapshotVersion} integrity verification failed");
        }

        // PE-05.01 artifact integrity. Temporary integration boundary: a Snapshot
        // without artifacts remains publishable until PE-05.03 generates artifacts
        // end-to-end. This is not approval of legacy Snapshot publication.
        var artifactVerification = SnapshotArtifactVerifier.Verify(
            snapshot.Artifacts,
            expectedOcelotContent: snapshot.Content);
        if (!artifactVerification.IsValid)
        {
            throw new InvalidOperationException(
                $"Snapshot {snapshotVersion} artifact verification failed: " +
                string.Join("; ", artifactVerification.Errors));
        }

        if (snapshot.Id is null)
        {
            throw new InvalidOperationException(
                $"Snapshot {snapshotVersion} has no explicit SnapshotId and cannot be published until it is migrated.");
        }

        // 4. TargetGatewayIds is retained only as non-operational audit metadata.
        // Environment-wide activation follows CurrentVersion and never this list.
        var targetGatewayIds = command.TargetGatewayIds?
            .Select(GatewayId.From)
            .ToList() ?? [];

        // 5. Acquire publish lock
        var lockResult = await _distributedLock.AcquireAsync(
            $"publish:{command.Environment.Value.ToLowerInvariant()}:{snapshot.Id.Value}",
            TimeSpan.FromMinutes(5),
            TimeSpan.FromSeconds(30),
            cancellationToken: cancellationToken);

        if (!lockResult.Success)
        {
            throw new InvalidOperationException($"Failed to acquire publish lock: {lockResult.ErrorMessage}");
        }

        try
        {
            // 6. Create the Environment-wide Publication.
            var publication = DomainPublication.Start(
                command.Environment,
                snapshot.Id,
                snapshotVersion,
                command.InitiatedBy,
                targetGatewayIds,
                command.CorrelationId);

            // 7. Atomically claim uniqueness, persist the Publication, and select it
            // as CurrentVersion. No partial registration is observable.
            publication.Complete();
            var registration = await _publicationRepository.RegisterCurrentAsync(
                publication,
                cancellationToken);
            var recovered = false;
            var registeredPublicationId = publication.Id;

            if (registration.Outcome == PublicationRegistrationOutcome.Conflict)
            {
                if (registration.PublicationId is not { } existing)
                {
                    throw new InvalidOperationException(
                        $"Snapshot {snapshotVersion} could not be registered in environment {command.Environment.Value}: {registration.Reason}");
                }

                var recovery = await _publicationRepository.RecoverCurrentAsync(
                    existing,
                    command.Environment,
                    snapshot.Id,
                    cancellationToken);

                if (recovery.Outcome != PublicationRegistrationOutcome.Recovered)
                {
                    throw new InvalidOperationException(
                        $"Snapshot {snapshotVersion} already has publication {existing} in environment {command.Environment.Value}: {recovery.Reason}");
                }

                recovered = true;
                registeredPublicationId = existing;
            }

            // 8. Wake Gateways; the payload is a hint and never overrides CurrentVersion.
            await _redisPublisher.PublishAsync(
                "ocelot:snapshot:published",
                new
                {
                    Version = snapshotVersion.Value.ToString(),
                    Environment = command.Environment.Value,
                    SnapshotId = snapshot.Id.Value.ToString(),
                    PublicationId = registeredPublicationId.Value.ToString()
                },
                cancellationToken);

            // 9. Mark snapshot as Published
            if (snapshot.Status != SnapshotStatus.Published)
            {
                var expectedMetadataRevision = snapshot.MetadataRevision;
                var expectedStatus = snapshot.Status.Value;
                var expectedArtifactHash = snapshot.Artifacts?.AggregateHash.Value;
                snapshot.Publish();
                if (!await _snapshotRepository.UpdateMetadataAsync(
                        snapshot,
                        expectedMetadataRevision,
                        expectedStatus,
                        expectedArtifactHash,
                        cancellationToken))
                {
                    throw new InvalidOperationException(
                        $"Snapshot {snapshot.Version.Value} changed while its publication status was being updated.");
                }
            }

            // 10. Raise domain events only for a registration this call performed.
            if (!recovered)
            {
                foreach (var domainEvent in publication.DomainEvents)
                {
                    await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
                }
            }

            // 11. Raise audit event
            var auditEvent = new AuditRecorded(
                command.InitiatedBy,
                "PublishSnapshot",
                "Publication",
                registeredPublicationId.Value.ToString(),
                recovered ? "Recovered" : "Started"
            );
            await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

            // 12. Raise integration event
            var integrationEvent = new SnapshotPublishedIntegrationEvent(snapshotVersion, DateTimeOffset.UtcNow);
            await _eventDispatcher.DispatchAsync(integrationEvent, cancellationToken);

            return registeredPublicationId;
        }
        finally
        {
            if (lockResult.LockId != null)
            {
                await _distributedLock.ReleaseAsync(
                    $"publish:{command.Environment.Value.ToLowerInvariant()}:{snapshot.Id.Value}",
                    lockResult.LockId,
                    cancellationToken);
            }
        }
    }
}
