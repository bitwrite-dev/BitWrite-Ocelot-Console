using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace BitWrite.OcelotConsole.SDK.Models.Requests;

public record CreateGatewayRequest(
    [Required][MaxLength(200)] string Name,
    [MaxLength(1000)] string? Description = null
);

public record UpdateGatewayRequest(
    [MaxLength(200)] string? Name = null,
    [MaxLength(1000)] string? Description = null
);

public record UpdateGatewayStatusRequest(
    [Required] string Status,
    long? RegistrationGeneration = null,
    string? SessionId = null,
    long? SessionToken = null
);

public record AcquireGatewaySessionRequest(
    long RegistrationGeneration,
    [Required] string Nonce,
    [Required] string SessionId
);
