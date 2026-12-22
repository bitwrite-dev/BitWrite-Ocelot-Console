using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Gateway;
using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;

namespace BitWrite.OcelotConsole.Application.UseCases.Publication;

public class ExecutePublicationCommandHandler
{
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly IPublicationRepository _publicationRepository;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;
    private readonly IDistributedLock _distributedLock;
    private readonly IRedisPublisher _redisPublisher;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IPublicationProgressRepository _progressRepository;
    private readonly IRuntimeConfigurationRepository _runtimeConfigurationRepository;

    public ExecutePublicationCommandHandler(
        ISnapshotRepository snapshotRepository,
        IPublicationRepository publicationRepository,
        IGatewayRepository gatewayRepository,
        ISnapshotIntegrityVerifier integrityVerifier,
        IDistributedLock distributedLock,
        IRedisPublisher redisPublisher,
        IDomainEventDispatcher eventDispatcher,
        IPublicationProgressRepository progressRepository,
        IRuntimeConfigurationRepository runtimeConfigurationRepository)
    {
        _snapshotRepository = snapshotRepository;
        _publicationRepository = publicationRepository;
        _gatewayRepository = gatewayRepository;
        _integrityVerifier = integrityVerifier;
        _distributedLock = distributedLock;
        _redisPublisher = redisPublisher;
        _eventDispatcher = eventDispatcher;
        _progressRepository = progressRepository;
        _runtimeConfigurationRepository = runtimeConfigurationRepository;
    }

    public async Task<string> HandleAsync(ExecutePublicationCommand command, CancellationToken cancellationToken = default)
    {
        var publicationId = PublicationId.From(command.PublicationId);

        // 1. Get the publication
        var publication = await _publicationRepository.GetAsync(publicationId, cancellationToken);
        if (publication == null)
        {
            throw new InvalidOperationException($"Publication {publicationId} not found");
        }

        if (publication.Status != PublicationStatus.Pending)
        {
            throw new InvalidOperationException($"Publication is not in pending status (current: {publication.Status})");
        }

        if (publication.Environment != command.Environment)
        {
            throw new InvalidOperationException(
                $"Publication belongs to environment '{publication.Environment}' but the command is for '{command.Environment}'.");
        }

        // 2. Get the snapshot
        var snapshotVersion = publication.SnapshotVersion;
        var snapshot = await _snapshotRepository.GetAsync(snapshotVersion, cancellationToken);
        if (snapshot == null)
        {
            throw new InvalidOperationException($"Snapshot {snapshotVersion} not found");
        }

        // 3. Verify snapshot integrity
        var computedHash = _integrityVerifier.ComputeHash(snapshot.Content);
        if (!snapshot.VerifyIntegrity(computedHash))
        {
            throw new InvalidOperationException($"Snapshot {snapshotVersion} integrity verification failed");
        }

        // PE-05.01 artifact integrity, including the Ocelot content invariant.
        // Temporary boundary: artifact-less Snapshots remain executable until
        // PE-05.03 generates artifacts end-to-end.
        var artifactVerification = SnapshotArtifactVerifier.Verify(
            snapshot.Artifacts,
            expectedOcelotContent: snapshot.Content);
        if (!artifactVerification.IsValid)
        {
            throw new InvalidOperationException(
                $"Snapshot {snapshotVersion} artifact verification failed: " +
                string.Join("; ", artifactVerification.Errors));
        }

        // 4. Acquire publish lock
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
            // 5. Mark publication as in progress (persist to allow progress tracking)
            // Publication.Start already sets status to Pending
            // We just need to ensure it's persisted with gateway states
            await _publicationRepository.UpdateAsync(publication, cancellationToken);

            // 6. Atomic: point CurrentVersion at this exact Publication.
            await _runtimeConfigurationRepository.SetCurrentPublicationAsync(
                command.Environment.Value.ToLowerInvariant(),
                publication.Id,
                cancellationToken);

            // 6.5. Redis Pub/Sub: Notify gateways of new version
            await _redisPublisher.PublishAsync(
                "ocelot:snapshot:published",
                new
                {
                    Version = snapshot.Version.Value.ToString(),
                    Environment = command.Environment.Value,
                    SnapshotId = publication.SnapshotId.Value.ToString(),
                    PublicationId = publication.Id.Value.ToString()
                },
                cancellationToken);

            // 7. Persist publication with gateway states (still Pending)
            // Completion happens naturally when all gateways report healthy via GatewayActivationProcessor
            await _publicationRepository.UpdateAsync(publication, cancellationToken);

            // 8. Mark snapshot as Published (if not already)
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

            // 6.6. Update publication progress in Redis for real-time tracking (pending state)
            var gatewayProgress = publication.GatewayStates.Select(kvp => new GatewayProgressData(
                GatewayId: kvp.Key.Value.ToString(),
                GatewayName: kvp.Key.Value.ToString(),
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
                SnapshotVersion: snapshot.Version.Value,
                Status: publication.Status.Value,
                ProgressPercentage: publication.ProgressPercentage,
                GatewayProgress: gatewayProgress,
                StartedAt: publication.StartedAt,
                CompletedAt: publication.CompletedAt,
                FailureReason: publication.FailureReason
            );

            await _progressRepository.SetProgressAsync(publication.Id, progressData, cancellationToken);

            // 9. Raise domain events (PublicationStarted was raised in Publication.Start)
            foreach (var domainEvent in publication.DomainEvents)
            {
                await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
            }

            // 10. Raise audit event for publication initiation
            var auditEvent = new AuditRecorded(
                command.InitiatedBy,
                "PublishSnapshot",
                "Publication",
                publication.Id.Value.ToString(),
                "Initiated"
            );
            await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

            // 11. Raise integration event for snapshot publication initiation
            var integrationEvent = new SnapshotPublishedIntegrationEvent(snapshot.Version, DateTimeOffset.UtcNow);
            await _eventDispatcher.DispatchAsync(integrationEvent, cancellationToken);

            return publication.Id.Value.ToString();
        }
        catch (Exception ex)
        {
            // Mark publication as failed
            publication.RecordFailureWithoutGateway(ex.Message);
            await _publicationRepository.UpdateAsync(publication, cancellationToken);

            // Audit event for failed publication
            var auditEvent = new AuditRecorded(
                command.InitiatedBy,
                "PublishSnapshot",
                "Publication",
                publication.Id.Value.ToString(),
                "Failed"
            );
            await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

            // Update Redis progress with failed status
            try
            {
                var gatewayProgress = publication.GatewayStates.Select(kvp => new GatewayProgressData(
                    GatewayId: kvp.Key.Value.ToString(),
                    GatewayName: kvp.Key.Value.ToString(),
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
                    SnapshotVersion: snapshot.Version.Value,
                    Status: publication.Status.Value,
                    ProgressPercentage: publication.ProgressPercentage,
                    GatewayProgress: gatewayProgress,
                    StartedAt: publication.StartedAt,
                    CompletedAt: publication.CompletedAt,
                    FailureReason: publication.FailureReason
                );

                await _progressRepository.SetProgressAsync(publication.Id, progressData, cancellationToken);
            }
            catch
            {
                // Ignore Redis errors in catch block
            }

            throw;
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
