using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

public class UpdateGatewayStatusCommandHandler
{
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IGatewaySessionRepository? _sessions;
    private readonly IEnvironmentContext _environmentContext;

    public UpdateGatewayStatusCommandHandler(
        IGatewayRepository gatewayRepository,
        IDomainEventDispatcher eventDispatcher,
        IEnvironmentContext environmentContext,
        IGatewaySessionRepository? sessions = null)
    {
        _gatewayRepository = gatewayRepository;
        _eventDispatcher = eventDispatcher;
        _environmentContext = environmentContext;
        _sessions = sessions;
    }

    public async Task<GatewayResponse?> HandleAsync(
        UpdateGatewayStatusCommand command,
        CancellationToken cancellationToken = default)
    {
        var gateway = await _gatewayRepository.GetAsync(command.Id, cancellationToken);
        if (gateway == null)
            return null;

        var statusValue = command.Status.Value;
        RuntimeStatus? previousStatus = null;

        if (_sessions is not null)
        {
            if (command.HasSessionCredentials &&
                (command.RegistrationGeneration is null ||
                 string.IsNullOrWhiteSpace(command.SessionId) ||
                 command.SessionToken is null))
            {
                throw new DomainException(
                    "A session-aware heartbeat requires RegistrationGeneration, SessionId and SessionToken.",
                    "GATEWAY_SESSION_CREDENTIALS_INVALID");
            }

            var inventory = command.Inventory;
            if (inventory is not null &&
                !command.InventoryInvalid &&
                GatewayInventoryProjection.TryCreate(inventory.Json, out var projectionJson))
            {
                inventory = inventory with { ProjectionJson = projectionJson };
            }

            var result = await _sessions.RecordHeartbeatAsync(
                command.Id,
                _environmentContext.Current,
                statusValue,
                command.RegistrationGeneration,
                command.SessionId,
                command.SessionToken,
                inventory,
                command.InventoryInvalid,
                cancellationToken);

            if (!result.Accepted)
            {
                throw new DomainException(
                    $"Gateway heartbeat was rejected: {result.RejectedCode}.",
                    result.RejectedCode ?? "GATEWAY_HEARTBEAT_CONFLICT");
            }

            previousStatus = result.PreviousStatus;
        }
        else
        {
            previousStatus = gateway.Status;
            gateway.SetStatus(command.Status);
            await _gatewayRepository.UpdateAsync(gateway, cancellationToken);
        }

        if (previousStatus is not null && previousStatus != command.Status)
        {
            await _eventDispatcher.DispatchAsync(
                new GatewayStatusChanged(
                    command.Id,
                    previousStatus.Value,
                    statusValue),
                cancellationToken);
        }

        await _eventDispatcher.DispatchAsync(
            new AuditRecorded(
                command.InitiatedBy,
                "UpdateGatewayStatus",
                "Gateway",
                command.Id.Value.ToString(),
                "Success"),
            cancellationToken);

        return new GatewayResponse(
            command.Id,
            gateway.Name,
            gateway.Description,
            command.Status,
            gateway.CreatedAt,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
    }
}
