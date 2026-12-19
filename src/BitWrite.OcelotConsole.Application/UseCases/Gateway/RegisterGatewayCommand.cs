using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

public record RegisterGatewayCommand(
    string Name,
    string? Description,
    string InitiatedBy,
    string CorrelationId = "",
    GatewayNodeId? GatewayNodeId = null,
    EnvironmentName? Environment = null,
    GatewayId? GatewayId = null
);
