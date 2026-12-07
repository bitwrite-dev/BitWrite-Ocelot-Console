using System.ComponentModel.DataAnnotations;

namespace BitWrite.OcelotConsole.SDK.Models.Responses;

public record GatewayResponse(
    string Id,
    string Name,
    string? Description,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record GatewayListResponse(
    List<GatewayResponse> Gateways,
    int TotalCount,
    int Page,
    int PageSize
);

public record GatewaySessionResponse(
    string SessionId,
    long SessionToken,
    long RegistrationGeneration,
    DateTimeOffset LeaseExpiresAtUtc,
    string ProtocolMode
);
