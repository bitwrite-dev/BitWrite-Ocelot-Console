using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Gateway;
using BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

public class RegisterGatewayCommandHandler
{
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IRuntimeInstanceRepository _runtimeInstanceRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IGatewaySessionRepository? _sessions;
    private readonly IEnvironmentContext _environmentContext;

    public RegisterGatewayCommandHandler(
        IGatewayRepository gatewayRepository,
        IRuntimeInstanceRepository runtimeInstanceRepository,
        IDomainEventDispatcher eventDispatcher,
        IEnvironmentContext environmentContext,
        IGatewaySessionRepository? sessions = null)
    {
        _gatewayRepository = gatewayRepository;
        _runtimeInstanceRepository = runtimeInstanceRepository;
        _eventDispatcher = eventDispatcher;
        _sessions = sessions;
        _environmentContext = environmentContext;
    }

    public async Task<GatewayResponse> HandleAsync(
        RegisterGatewayCommand command,
        CancellationToken cancellationToken = default)
    {
        var environment = _environmentContext.Current;
        if (command.Environment is { } requestedEnvironment &&
            requestedEnvironment != environment)
        {
            throw new DomainException(
                $"Gateway registration requested environment '{requestedEnvironment}' but the authenticated context is '{environment}'.",
                "GATEWAY_ENVIRONMENT_MISMATCH");
        }

        if (command.GatewayId is { } requestedId)
        {
            var byId = await _gatewayRepository.GetAsync(requestedId, cancellationToken);
            if (byId is not null)
            {
                if (byId.IsDecommissioned)
                {
                    throw new DomainException(
                        $"Gateway {requestedId} has been decommissioned and cannot register again.",
                        "GATEWAY_DECOMMISSIONED");
                }

                if (byId.Environment != environment)
                {
                    throw new DomainException(
                        $"Gateway {requestedId} serves environment '{byId.Environment}' but the request is for '{environment}'.",
                        "GATEWAY_ENVIRONMENT_MISMATCH");
                }

                await InitializeSessionAsync(byId.Id, environment, cancellationToken);
                return MapToResponse(byId);
            }
        }

        var existing = await _gatewayRepository.GetByNameAsync(command.Name, cancellationToken);
        if (existing is not null)
        {
            if (existing.IsDecommissioned)
            {
                throw new DomainException(
                    $"Gateway '{command.Name}' has been decommissioned and cannot register again.",
                    "GATEWAY_DECOMMISSIONED");
            }

            if (command.GatewayId is { } configuredId && configuredId != existing.Id)
            {
                throw new DomainException(
                    $"Gateway name '{command.Name}' is already bound to {existing.Id}, not the configured {configuredId}.",
                    "GATEWAY_ID_MISMATCH");
            }

            if (existing.Environment != environment)
            {
                throw new DomainException(
                    $"Gateway '{command.Name}' serves environment '{existing.Environment}' but the request is for '{environment}'.",
                    "GATEWAY_ENVIRONMENT_MISMATCH");
            }

            await InitializeSessionAsync(existing.Id, environment, cancellationToken);
            return MapToResponse(existing);
        }

        var gateway = DomainGateway.Register(
            command.Name,
            command.Description,
            environment,
            id: command.GatewayId);

        await _gatewayRepository.AddAsync(gateway, cancellationToken);
        await InitializeSessionAsync(gateway.Id, environment, cancellationToken);

        var runtimeInstance = RuntimeInstance.Register(gateway.Id, command.Name);
        await _runtimeInstanceRepository.AddAsync(runtimeInstance, cancellationToken);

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

        await _eventDispatcher.DispatchAsync(
            new AuditRecorded(
                command.InitiatedBy,
                "RegisterGateway",
                "Gateway",
                gateway.Id.Value.ToString(),
                "Success"),
            cancellationToken);

        return MapToResponse(gateway);
    }

    private async Task InitializeSessionAsync(
        GatewayId gatewayId,
        EnvironmentName environment,
        CancellationToken cancellationToken)
    {
        if (_sessions is not null)
        {
            await _sessions.InitializeRegistrationAsync(
                gatewayId,
                environment,
                cancellationToken);
        }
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
