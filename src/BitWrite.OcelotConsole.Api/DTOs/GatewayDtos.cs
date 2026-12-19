using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace BitWrite.OcelotConsole.Api.DTOs;

public record CreateGatewayRequest(
    [Required][MaxLength(200)] string Name,
    [MaxLength(1000)] string? Description,
    string? NodeId = null,
    string? GatewayId = null
);

public record UpdateGatewayRequest(
    [MaxLength(200)] string? Name,
    [MaxLength(1000)] string? Description
);

public record UpdateGatewayStatusRequest(
    [Required] string Status,
    long? RegistrationGeneration = null,
    string? SessionId = null,
    long? SessionToken = null,
    long? InventorySequence = null,
    DateTimeOffset? InventoryCollectedAtUtc = null,
    string? InventoryOutcome = null,
    JsonElement? Inventory = null,
    string? NodeId = null
);

/// <summary>
/// Registers or rotates the deployment-provisioned bootstrap secret fingerprint.
/// The raw secret is written only in the request body and is never returned.
/// </summary>
/// <param name="Secret">The Base64URL-encoded secret.</param>
/// <param name="Rotate">Whether replacement of an existing fingerprint is authorized.</param>
public record RegisterGatewayBootstrapSecretRequest(
    [Required] string NodeId,
    [Required] string Secret,
    bool Rotate = false
);

/// <summary>
/// Requests a Runtime Session for one Gateway process startup.
/// </summary>
/// <param name="RegistrationGeneration">The expected registration generation.</param>
/// <param name="Nonce">The process-start nonce.</param>
/// <param name="SessionId">The newly generated session identity.</param>
public record AcquireGatewaySessionRequest(
    [Required] string NodeId,
    long RegistrationGeneration,
    [Required] string Nonce,
    [Required] string SessionId
);

/// <summary>
/// The session credentials returned to a Gateway. The fencing token is a bearer
/// credential and must not be logged or exposed by query APIs.
/// </summary>
/// <param name="SessionId">The active session identity.</param>
/// <param name="SessionToken">The fencing token.</param>
/// <param name="RegistrationGeneration">The current registration generation.</param>
/// <param name="LeaseExpiresAtUtc">The lease expiry in server time.</param>
/// <param name="ProtocolMode">The resulting protocol mode.</param>
public record GatewaySessionResponse(
    string SessionId,
    long SessionToken,
    long RegistrationGeneration,
    DateTimeOffset LeaseExpiresAtUtc,
    string ProtocolMode
);

public record GatewayResponse(
    string Id,
    string Name,
    string? Description,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    /// <summary>
    /// When the gateway last reported in, or null if it never has.
    /// </summary>
    /// <remarks>
    /// Carried with the status because the status is a label the control plane
    /// records and nothing updates it on its own. A gateway that has not reported
    /// in hours is not the thing its status says.
    /// </remarks>
    DateTimeOffset? LastHeartbeat = null
);

public record GatewayListResponse(
    List<GatewayResponse> Gateways,
    int TotalCount,
    int Page,
    int PageSize
);
