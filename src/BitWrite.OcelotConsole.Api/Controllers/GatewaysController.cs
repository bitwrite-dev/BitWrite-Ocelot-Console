using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiDtos = BitWrite.OcelotConsole.Api.DTOs;
using AppGateway = BitWrite.OcelotConsole.Application.UseCases.Gateway;
using AppInterfaces = BitWrite.OcelotConsole.Application.Interfaces;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/gateways")]
public class GatewaysController : BaseApiController
{
    private readonly AppGateway.RegisterGatewayCommandHandler _registerGatewayCommandHandler;
    private readonly AppGateway.GetGatewayQueryHandler _getGatewayQueryHandler;
    private readonly AppGateway.ListGatewaysQueryHandler _listGatewaysQueryHandler;
    private readonly AppGateway.UpdateGatewayCommandHandler _updateGatewayCommandHandler;
    private readonly AppGateway.UpdateGatewayStatusCommandHandler _updateGatewayStatusCommandHandler;
    private readonly AppGateway.DeleteGatewayCommandHandler _deleteGatewayCommandHandler;
    private readonly AppGateway.GetGatewayDeletionEligibilityQueryHandler _deletionEligibilityQueryHandler;
    private readonly IRuntimeInstanceRepository _runtimeInstanceRepository;
    private readonly AppGateway.RegisterGatewayBootstrapSecretCommandHandler _registerSecretHandler;
    private readonly AppGateway.RevokeGatewayBootstrapSecretCommandHandler _revokeSecretHandler;
    private readonly AppGateway.AcquireGatewaySessionCommandHandler _acquireSessionHandler;

    public GatewaysController(
        AppGateway.RegisterGatewayCommandHandler registerGatewayCommandHandler,
        AppGateway.GetGatewayQueryHandler getGatewayQueryHandler,
        AppGateway.ListGatewaysQueryHandler listGatewaysQueryHandler,
        AppGateway.UpdateGatewayCommandHandler updateGatewayCommandHandler,
        AppGateway.UpdateGatewayStatusCommandHandler updateGatewayStatusCommandHandler,
        AppGateway.DeleteGatewayCommandHandler deleteGatewayCommandHandler,
        AppGateway.GetGatewayDeletionEligibilityQueryHandler deletionEligibilityQueryHandler,
        IRuntimeInstanceRepository runtimeInstanceRepository,
        AppGateway.RegisterGatewayBootstrapSecretCommandHandler registerSecretHandler,
        AppGateway.RevokeGatewayBootstrapSecretCommandHandler revokeSecretHandler,
        AppGateway.AcquireGatewaySessionCommandHandler acquireSessionHandler)
    {
        _registerGatewayCommandHandler = registerGatewayCommandHandler;
        _getGatewayQueryHandler = getGatewayQueryHandler;
        _listGatewaysQueryHandler = listGatewaysQueryHandler;
        _updateGatewayCommandHandler = updateGatewayCommandHandler;
        _updateGatewayStatusCommandHandler = updateGatewayStatusCommandHandler;
        _deleteGatewayCommandHandler = deleteGatewayCommandHandler;
        _deletionEligibilityQueryHandler = deletionEligibilityQueryHandler;
        _runtimeInstanceRepository = runtimeInstanceRepository;
        _registerSecretHandler = registerSecretHandler;
        _revokeSecretHandler = revokeSecretHandler;
        _acquireSessionHandler = acquireSessionHandler;
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<ApiDtos.GatewayListResponse>> GetGateways(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        try
        {
            var query = new AppGateway.ListGatewaysQuery(page, pageSize);
            var result = await _listGatewaysQueryHandler.HandleAsync(query);

            var response = new ApiDtos.GatewayListResponse(
                result.Gateways.Select(MapToResponse).ToList(),
                result.TotalCount,
                result.Page,
                result.PageSize
            );

            return HandleResult(response);
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpGet("{id}")]
    [Authorize(Policy = "perm:gateways.read")]
    public async Task<ActionResult<ApiDtos.GatewayResponse>> GetGateway(string id)
    {
        try
        {
            var query = new AppGateway.GetGatewayQuery(GatewayId.From(id));
            var result = await _getGatewayQueryHandler.HandleAsync(query);

            if (result == null)
                return NotFound();

            return HandleResult(MapToResponse(result));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpPost]
    [AllowAnonymous]
    public async Task<ActionResult<ApiDtos.GatewayResponse>> CreateGateway(ApiDtos.CreateGatewayRequest request)
    {
        try
        {
            var command = new AppGateway.RegisterGatewayCommand(
                request.Name,
                request.Description,
                User.Identity?.Name ?? "system",
                GatewayNodeId: string.IsNullOrWhiteSpace(request.NodeId)
                    ? null
                    : BitWrite.OcelotConsole.Domain.ValueObjects.Identity.GatewayNodeId.From(request.NodeId),
                GatewayId: string.IsNullOrWhiteSpace(request.GatewayId)
                    ? null
                    : BitWrite.OcelotConsole.Domain.ValueObjects.Identity.GatewayId.From(request.GatewayId)
            );

            var result = await _registerGatewayCommandHandler.HandleAsync(command);
            return HandleResult(MapToResponse(result));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpPut("{id}")]
    [Authorize(Policy = "perm:gateways.manage")]
    public async Task<ActionResult<ApiDtos.GatewayResponse>> UpdateGateway(string id, ApiDtos.UpdateGatewayRequest request)
    {
        try
        {
            var command = new AppGateway.UpdateGatewayCommand(
                GatewayId.From(id),
                request.Name,
                request.Description,
                User.Identity?.Name ?? "system"
            );

            var result = await _updateGatewayCommandHandler.HandleAsync(command);
            return HandleResult(MapToResponse(result));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    /// <summary>
    /// Removes a gateway that has never been a publication target.
    /// </summary>
    /// <remarks>
    /// Refused once a publication has been addressed to it, since the publication
    /// history is keyed by gateway id. The gateway is not deadlocked by then — it
    /// is simply history, and history is not deletable.
    /// </remarks>
    [HttpDelete("{id}")]
    [Authorize(Policy = "perm:gateways.manage")]
    public async Task<ActionResult> DeleteGateway(string id)
    {
        try
        {
            var deleted = await _deleteGatewayCommandHandler.HandleAsync(
                new AppGateway.DeleteGatewayCommand(
                    GatewayId.From(id),
                    User.Identity?.Name ?? "system"));

            // Also remove the runtime instance so the Overview page stops
            // showing this gateway in the Gateway state section.
            var gatewayId = GatewayId.From(id);
            await _runtimeInstanceRepository.DeleteAsync(gatewayId);

            return deleted ? NoContent() : NotFound();
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    /// <summary>
    /// Whether this gateway can be deleted, and why not if it cannot.
    /// </summary>
    /// <remarks>
    /// Deletion is refused once a publication has been addressed to the gateway.
    /// Reporting that up front means the operator is told the rule before
    /// confirming a deletion, rather than by the refusal afterwards.
    /// </remarks>
    [HttpGet("{id}/deletion-eligibility")]
    [Authorize(Policy = "perm:gateways.read")]
    [ProducesResponseType(typeof(AppGateway.GatewayDeletionEligibilityResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AppGateway.GatewayDeletionEligibilityResponse>> GetDeletionEligibility(string id)
    {
        try
        {
            return Ok(await _deletionEligibilityQueryHandler.HandleAsync(
                new AppGateway.GetGatewayDeletionEligibilityQuery(
                    GatewayId.From(id),
                    User.Identity?.Name ?? "system")));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpPatch("{id}/status")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiDtos.GatewayResponse>> UpdateGatewayStatus(string id, ApiDtos.UpdateGatewayStatusRequest request)
    {
        try
        {
            // Parse RuntimeStatus from string
            var status = RuntimeStatus.From(request.Status);

            var command = new AppGateway.UpdateGatewayStatusCommand(
                GatewayId.From(id),
                status,
                User.Identity?.Name ?? "system",
                request.RegistrationGeneration,
                request.SessionId,
                request.SessionToken,
                request.Inventory is null || request.InventorySequence is null ||
                request.InventoryCollectedAtUtc is null || request.InventoryOutcome is null
                    ? null
                    : new AppInterfaces.GatewayInventoryReport(
                        request.Inventory.Value.GetRawText(),
                        request.InventoryOutcome,
                        request.InventorySequence.Value,
                        request.InventoryCollectedAtUtc.Value,
                        ReadDiagnosticCodes(request.Inventory.Value)),
                InventoryIsInvalid(request),
                string.IsNullOrWhiteSpace(request.NodeId)
                    ? null
                    : BitWrite.OcelotConsole.Domain.ValueObjects.Identity.GatewayNodeId.From(request.NodeId)
            );

            var result = await _updateGatewayStatusCommandHandler.HandleAsync(command);
            return HandleResult(MapToResponse(result!));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }


    [HttpPut("{id}/bootstrap-secret")]
    [Authorize(Policy = "perm:gateways.manage")]
    public async Task<IActionResult> RegisterBootstrapSecret(
        string id,
        ApiDtos.RegisterGatewayBootstrapSecretRequest request)
    {
        try
        {
            await _registerSecretHandler.HandleAsync(
                new AppGateway.RegisterGatewayBootstrapSecretCommand(
                    GatewayId.From(id),
                    BitWrite.OcelotConsole.Domain.ValueObjects.Identity.GatewayNodeId.From(request.NodeId),
                    request.Secret,
                    request.Rotate,
                    User.Identity?.Name ?? "system"));

            return NoContent();
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpDelete("{id}/bootstrap-secret")]
    [Authorize(Policy = "perm:gateways.manage")]
    public async Task<IActionResult> RevokeBootstrapSecret(
        string id,
        [FromQuery] string nodeId)
    {
        try
        {
            await _revokeSecretHandler.HandleAsync(
                new AppGateway.RevokeGatewayBootstrapSecretCommand(
                    GatewayId.From(id),
                    BitWrite.OcelotConsole.Domain.ValueObjects.Identity.GatewayNodeId.From(nodeId),
                    User.Identity?.Name ?? "system"));

            return NoContent();
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpPost("{id}/sessions")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiDtos.GatewaySessionResponse>> AcquireSession(
        string id,
        ApiDtos.AcquireGatewaySessionRequest request)
    {
        try
        {
            var secret = Request.Headers["X-Gateway-Bootstrap-Secret"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(secret))
            {
                return Unauthorized(new { error = "X-Gateway-Bootstrap-Secret is required" });
            }

            var result = await _acquireSessionHandler.HandleAsync(
                new AppGateway.AcquireGatewaySessionCommand(
                    GatewayId.From(id),
                    BitWrite.OcelotConsole.Domain.ValueObjects.Identity.GatewayNodeId.From(request.NodeId),
                    secret,
                    request.RegistrationGeneration,
                    request.Nonce,
                    request.SessionId));

            return Ok(new ApiDtos.GatewaySessionResponse(
                result.SessionId!,
                result.SessionToken,
                result.RegistrationGeneration,
                result.LeaseExpiresAtUtc ?? DateTimeOffset.UtcNow,
                result.ProtocolMode.ToString()));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }


    private static IReadOnlyList<string> ReadDiagnosticCodes(JsonElement inventory)
    {
        if (!inventory.TryGetProperty("diagnostics", out var diagnostics) ||
            diagnostics.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return diagnostics.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.Object)
            .Select(item => item.TryGetProperty("code", out var code) ? code.GetString() : null)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code!)
            .ToArray();
    }

    private static bool InventoryIsInvalid(ApiDtos.UpdateGatewayStatusRequest request)
    {
        if (request.Inventory is null || request.InventorySequence is null ||
            request.InventoryCollectedAtUtc is null || request.InventoryOutcome is null)
        {
            return false;
        }

        if (request.InventorySequence.Value <= 0 ||
            request.InventoryOutcome is not ("Complete" or "Partial" or "Failed") ||
            request.Inventory.Value.ValueKind != JsonValueKind.Object ||
            !request.Inventory.Value.TryGetProperty("plugins", out var plugins) ||
            plugins.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        if (!request.Inventory.Value.TryGetProperty("outcome", out var outcome) ||
            outcome.ValueKind != JsonValueKind.String ||
            outcome.GetString() != request.InventoryOutcome)
        {
            return true;
        }

        return !request.Inventory.Value.TryGetProperty("collectedAtUtc", out var collectedAt) ||
               collectedAt.ValueKind != JsonValueKind.String;
    }

    private static ApiDtos.GatewayResponse MapToResponse(AppGateway.GatewayResponse gateway)
    {
        return new ApiDtos.GatewayResponse(
            gateway.Id.Value.ToString(),
            gateway.Name,
            gateway.Description,
            gateway.Status.Value,
            gateway.CreatedAt,
            gateway.UpdatedAt,
            gateway.LastHeartbeat
        );
    }
}
