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
using StackExchange.Redis;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;

namespace BitWrite.OcelotConsole.Application.UseCases.Publication;

public class CreatePublicationCommandHandler
{
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly IPublicationRepository _publicationRepository;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly ISnapshotIntegrityVerifier _integrityVerifier;

    public CreatePublicationCommandHandler(
        ISnapshotRepository snapshotRepository,
        IPublicationRepository publicationRepository,
        IGatewayRepository gatewayRepository,
        ISnapshotIntegrityVerifier integrityVerifier)
    {
        _snapshotRepository = snapshotRepository;
        _publicationRepository = publicationRepository;
        _gatewayRepository = gatewayRepository;
        _integrityVerifier = integrityVerifier;
    }

    public async Task<CreatePublicationResponse> HandleAsync(CreatePublicationCommand command, CancellationToken cancellationToken = default)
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

        if (snapshot.Id is null)
        {
            throw new InvalidOperationException(
                $"Snapshot {snapshotVersion} has no explicit SnapshotId and cannot be published until it is migrated.");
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

        // 4. TargetGatewayIds is audit metadata only; activation is Environment-wide.
        var targetGatewayIds = command.TargetGatewayIds?.Select(GatewayId.From).ToList() ?? [];

        // 5. Create Publication aggregate (but don't execute yet)
        var publication = DomainPublication.Start(
            command.Environment,
            snapshot.Id,
            snapshotVersion,
            command.InitiatedBy,
            targetGatewayIds,
            command.CorrelationId);

        // 6. Atomically claim the permanent (Environment, Snapshot) association.
        var existing = await _publicationRepository.TryAddAsync(publication, cancellationToken);
        if (existing is not null)
        {
            throw new InvalidOperationException(
                $"Snapshot {snapshotVersion} already has publication {existing} in environment {command.Environment.Value}.");
        }

        // 7. Return response for review
        var gatewayProgress = targetGatewayIds.Select(id => new GatewayProgressResponse(
            GatewayId: id.Value.ToString(),
            GatewayName: id.Value.ToString(),
            Status: "Pending",
            ReceivedAt: null,
            ValidatedAt: null,
            AppliedAt: null,
            HealthyAt: null,
            FailedAt: null,
            IsValid: null,
            FailureReason: null
        )).ToList();

        return new CreatePublicationResponse(
            PublicationId: publication.Id.Value.ToString(),
            SnapshotVersion: snapshotVersion.Value,
            Status: publication.Status.Value,
            GatewayProgress: gatewayProgress
        );
    }
}
