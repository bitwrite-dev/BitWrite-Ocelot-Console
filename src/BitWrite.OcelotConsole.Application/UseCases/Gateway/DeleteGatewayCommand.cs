using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

/// <summary>
/// Retires one Gateway Node identity.
/// </summary>
public record DeleteGatewayCommand(
    GatewayId Id,
    string InitiatedBy = "",
    string CorrelationId = ""
);

/// <summary>
/// Decommissions the Gateway identity while retaining its record and history.
/// </summary>
public class DeleteGatewayCommandHandler
{
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;

    public DeleteGatewayCommandHandler(
        IGatewayRepository gatewayRepository,
        IDomainEventDispatcher eventDispatcher)
    {
        _gatewayRepository = gatewayRepository;
        _eventDispatcher = eventDispatcher;
    }

    public async Task<bool> HandleAsync(
        DeleteGatewayCommand command,
        CancellationToken cancellationToken = default)
    {
        var gateway = await _gatewayRepository.GetAsync(command.Id, cancellationToken);
        if (gateway == null)
            return false;

        gateway.Decommission(command.CorrelationId);
        await _gatewayRepository.UpdateAsync(gateway, cancellationToken);

        foreach (var domainEvent in gateway.DomainEvents)
        {
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }
        gateway.ClearDomainEvents();

        await _eventDispatcher.DispatchAsync(
            new AuditRecorded(
                command.InitiatedBy,
                "DecommissionGateway",
                "Gateway",
                command.Id.Value.ToString(),
                "Success"),
            cancellationToken);

        return true;
    }
}
