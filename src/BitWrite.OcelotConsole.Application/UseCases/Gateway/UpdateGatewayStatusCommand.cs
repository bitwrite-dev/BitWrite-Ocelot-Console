using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

/// <summary>
/// Updates a Gateway status. Session fields are additive; a legacy request omits
/// all three and remains valid for a Legacy registration.
/// </summary>
/// <param name="Id">The Gateway identity.</param>
/// <param name="Status">The reported status.</param>
/// <param name="InitiatedBy">The acting identity.</param>
/// <param name="RegistrationGeneration">The session generation, when session-aware.</param>
/// <param name="SessionId">The session identity, when session-aware.</param>
/// <param name="SessionToken">The fencing token, when session-aware.</param>
/// <param name="Inventory">The Gateway-reported inventory, when present.</param>
/// <param name="InventoryInvalid">Whether the inventory failed structural validation.</param>
/// <param name="GatewayNodeId">The stable Gateway Node identity, when supplied.</param>
public sealed record UpdateGatewayStatusCommand(
    GatewayId Id,
    RuntimeStatus Status,
    string InitiatedBy,
    long? RegistrationGeneration = null,
    string? SessionId = null,
    long? SessionToken = null,
    GatewayInventoryReport? Inventory = null,
    bool InventoryInvalid = false,
    GatewayNodeId? GatewayNodeId = null)
{
    /// <summary>Whether any session credential was supplied.</summary>
    public bool HasSessionCredentials =>
        RegistrationGeneration is not null || SessionId is not null || SessionToken is not null;
}
