using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGatewayDeploymentState = BitWrite.OcelotConsole.Domain.Aggregates.Publication.GatewayDeploymentState;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;

namespace BitWrite.OcelotConsole.Application.UseCases.Publication;

public class GetCurrentPublicationQueryHandler
{
    private readonly IPublicationRepository _publicationRepository;
    private readonly IRuntimeConfigurationRepository _runtimeConfigurationRepository;
    private readonly IEnvironmentContext _environmentContext;

    public GetCurrentPublicationQueryHandler(
        IPublicationRepository publicationRepository,
        IRuntimeConfigurationRepository runtimeConfigurationRepository,
        IEnvironmentContext environmentContext)
    {
        _publicationRepository = publicationRepository;
        _runtimeConfigurationRepository = runtimeConfigurationRepository;
        _environmentContext = environmentContext;
    }

    public async Task<CurrentPublicationResponse> HandleAsync(GetCurrentPublicationQuery query, CancellationToken cancellationToken = default)
    {
        // CurrentVersion, not the latest Publication: after Rollback the current
        // desired state is an older historical Publication.
        var currentPublicationId = await _runtimeConfigurationRepository
            .GetCurrentPublicationAsync(_environmentContext.Current.Value, cancellationToken);
        var currentPublication = currentPublicationId is null
            ? null
            : await _publicationRepository.GetAsync(currentPublicationId, cancellationToken);

        var allPublications = await _publicationRepository.GetAllAsync(cancellationToken);
        var history = allPublications
            .OrderByDescending(p => p.StartedAt)
            .Select(MapToResponse)
            .ToList();

        var current = currentPublication != null ? MapToResponse(currentPublication) : null;

        return new CurrentPublicationResponse(current, history);
    }

    private static PublicationResponse MapToResponse(DomainPublication publication)
    {
        return new PublicationResponse(
            publication.Id,
            publication.SnapshotVersion,
            publication.Status,
            publication.InitiatedBy,
            publication.StartedAt,
            publication.CompletedAt,
            publication.FailureReason,
            publication.ProgressPercentage,
            publication.GatewayStates.Values.Select(MapGatewayState).ToList()
        );
    }

    private static GatewayDeploymentStateResponse MapGatewayState(DomainGatewayDeploymentState state)
    {
        return new GatewayDeploymentStateResponse(
            state.GatewayId,
            state.Status,
            state.ReceivedAt,
            state.ValidatedAt,
            state.AppliedAt,
            state.HealthyAt,
            state.IsValid,
            state.FailedAt,
            state.FailureReason
        );
    }
}
