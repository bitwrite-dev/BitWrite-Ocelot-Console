using BitWrite.OcelotConsole.Application.Common;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Gateway;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

public class GetGatewayQueryHandler
{
    private readonly IGatewayRepository _gatewayRepository;

    public GetGatewayQueryHandler(IGatewayRepository gatewayRepository)
    {
        _gatewayRepository = gatewayRepository;
    }

    public async Task<GatewayResponse?> HandleAsync(GetGatewayQuery query, CancellationToken cancellationToken = default)
    {
        var gateway = await _gatewayRepository.GetAsync(query.Id, cancellationToken);
        if (gateway == null)
            return null;

        var status = GatewayStatusResolver.Resolve(gateway.Status, gateway.LastHeartbeat, DateTimeOffset.UtcNow);
        return MapToResponse(gateway, status);
    }

    private static GatewayResponse MapToResponse(DomainGateway gateway, RuntimeStatus status)
    {
        return new GatewayResponse(
            gateway.Id,
            gateway.Name,
            gateway.Description,
            status,
            gateway.CreatedAt,
            gateway.UpdatedAt,
            gateway.LastHeartbeat
        );
    }
}
