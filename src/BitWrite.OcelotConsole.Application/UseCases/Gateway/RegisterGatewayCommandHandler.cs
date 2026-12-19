using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Gateway;
using BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

public class RegisterGatewayCommandHandler
{
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IRuntimeInstanceRepository _runtimeInstanceRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IGatewaySessionRepository? _sessions;
    private readonly IEnvironmentContext? _environmentContext;

    public RegisterGatewayCommandHandler(
        IGatewayRepository gatewayRepository,
        IRuntimeInstanceRepository runtimeInstanceRepository,
        IDomainEventDispatcher eventDispatcher,
        IGatewaySessionRepository? sessions = null,
        IEnvironmentContext? environmentContext = null)
    {
        _gatewayRepository = gatewayRepository;
        _runtimeInstanceRepository = runtimeInstanceRepository;
        _eventDispatcher = eventDispatcher;
        _sessions = sessions;
        _environmentContext = environmentContext;
    }

    public async Task<GatewayResponse> HandleAsync(RegisterGatewayCommand command, CancellationToken cancellationToken = default)
    {
        // Guard: refuse to create a duplicate gateway under the same name.
        // A gateway is identified by its name, not just its id — a node that
        // re-registers under the same name should point at the same record,
        // not mint a new gateway every time it restarts.
        var existing = await _gatewayRepository.GetByNameAsync(command.Name, cancellationToken);
        if (existing is not null)
        {
            if (_sessions is not null && command.GatewayNodeId is not null)
            {
                await _sessions.InitializeRegistrationAsync(
                    existing.Id,
                    command.GatewayNodeId,
                    cancellationToken);
            }

            return MapToResponse(existing);
        }

        // Create Gateway aggregate
        var environment = command.Environment ??
            _environmentContext?.Current ??
            BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName.From("development");
        var gateway = DomainGateway.Register(command.Name, command.Description, environment);

        // Persist
        await _gatewayRepository.AddAsync(gateway, cancellationToken);

        if (_sessions is not null && command.GatewayNodeId is not null)
        {
            await _sessions.InitializeRegistrationAsync(
                gateway.Id,
                command.GatewayNodeId,
                cancellationToken);
        }

        // Create the matching RuntimeInstance so the Overview page can see it.
        // A newly registered gateway starts with no reported version yet.
        var runtimeInstance = RuntimeInstance.Register(
            gateway.Id,
            command.Name);

        await _runtimeInstanceRepository.AddAsync(runtimeInstance, cancellationToken);

        // Dispatch domain events from both aggregates
        foreach (var domainEvent in gateway.DomainEvents)
        {
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }
        gateway.ClearDomainEvents();

        foreach (var domainEvent in runtimeInstance.DomainEvents)
        {
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }
        runtimeInstance.ClearDomainEvents();

        // Dispatch audit event
        var auditEvent = new AuditRecorded(
            command.InitiatedBy,
            "RegisterGateway",
            "Gateway",
            gateway.Id.Value.ToString(),
            "Success"
        );
        await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

        return MapToResponse(gateway);
    }

    private static GatewayResponse MapToResponse(DomainGateway gateway)
    {
        return new GatewayResponse(
            gateway.Id,
            gateway.Name,
            gateway.Description,
            gateway.Status,
            gateway.CreatedAt,
            gateway.UpdatedAt,
            gateway.LastHeartbeat
        );
    }
}
