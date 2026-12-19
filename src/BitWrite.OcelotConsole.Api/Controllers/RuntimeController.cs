using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiDtos = BitWrite.OcelotConsole.Api.DTOs;
using AppRuntime = BitWrite.OcelotConsole.Application.UseCases.Runtime;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/runtime")]
public class RuntimeController : BaseApiController
{
    private readonly AppRuntime.GetRuntimeStatusQueryHandler _getRuntimeStatusQueryHandler;
    private readonly AppRuntime.GetAllGatewaysQueryHandler _getAllGatewaysQueryHandler;
    private readonly AppRuntime.GetGatewayRuntimeDetailQueryHandler _getGatewayRuntimeDetailQueryHandler;
    private readonly AppRuntime.ReconcileGatewayCommandHandler _reconcileGatewayCommandHandler;
    private readonly AppRuntime.GetDeliveryMetricsQueryHandler _getDeliveryMetricsQueryHandler;

    public RuntimeController(
        AppRuntime.GetRuntimeStatusQueryHandler getRuntimeStatusQueryHandler,
        AppRuntime.GetAllGatewaysQueryHandler getAllGatewaysQueryHandler,
        AppRuntime.GetGatewayRuntimeDetailQueryHandler getGatewayRuntimeDetailQueryHandler,
        AppRuntime.ReconcileGatewayCommandHandler reconcileGatewayCommandHandler,
        AppRuntime.GetDeliveryMetricsQueryHandler getDeliveryMetricsQueryHandler)
    {
        _getRuntimeStatusQueryHandler = getRuntimeStatusQueryHandler;
        _getAllGatewaysQueryHandler = getAllGatewaysQueryHandler;
        _getGatewayRuntimeDetailQueryHandler = getGatewayRuntimeDetailQueryHandler;
        _reconcileGatewayCommandHandler = reconcileGatewayCommandHandler;
        _getDeliveryMetricsQueryHandler = getDeliveryMetricsQueryHandler;
    }

    /// <summary>
    /// How configuration delivery to gateways has been going.
    /// </summary>
    /// <remarks>
    /// Configuration delivery, not request traffic. No request rate, latency or error
    /// rate appears here because none is recorded anywhere in the system; reporting a
    /// zero for them would read as a measurement. What it does report is every attempt
    /// a gateway made to apply a snapshot, and what happened.
    /// </remarks>
    /// <param name="from">Inclusive start of the range. Defaults to 24 hours ago.</param>
    /// <param name="to">Exclusive end of the range. Defaults to now.</param>
    /// <param name="limit">Most recent attempts to consider, newest first.</param>
    [HttpGet("delivery-metrics")]
    [Authorize(Policy = "perm:runtime.read")]
    public async Task<ActionResult<ApiDtos.DeliveryMetricsResponse>> GetDeliveryMetrics(
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int limit = 1000)
    {
        try
        {
            var query = new AppRuntime.GetDeliveryMetricsQuery(from, to, limit);
            var result = await _getDeliveryMetricsQueryHandler.HandleAsync(query);

            return HandleResult(new ApiDtos.DeliveryMetricsResponse(
                result.From,
                result.To,
                result.ConsideredAttempts,
                result.TotalAttempts,
                result.Successful,
                result.Failed,
                result.SuccessRate,
                result.SnapshotVersions.ToList(),
                result.Gateways.Select(gateway => new ApiDtos.GatewayDeliveryMetrics(
                    gateway.GatewayId,
                    gateway.Attempts,
                    gateway.Successful,
                    gateway.Failed,
                    gateway.SuccessRate,
                    gateway.LastAttemptAt,
                    gateway.RecentErrors.ToList())).ToList(),
                result.Errors.Select(error => new ApiDtos.DeliveryErrorFrequency(
                    error.Message,
                    error.Occurrences,
                    error.LastSeenAt)).ToList()));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpGet("status")]
    [Authorize(Policy = "perm:runtime.read")]
    public async Task<ActionResult<ApiDtos.RuntimeStatusResponse>> GetRuntimeStatus(
        [FromQuery] string gatewayId)
    {
        try
        {
            var query = new AppRuntime.GetRuntimeStatusQuery(GatewayId.From(gatewayId));
            var result = await _getRuntimeStatusQueryHandler.HandleAsync(query);

            if (result == null)
                return NotFound();

            return HandleResult(MapToResponse(result));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpGet("gateways")]
    [Authorize(Policy = "perm:runtime.read")]
    public async Task<ActionResult<ApiDtos.RuntimeGatewaysResponse>> GetAllGateways()
    {
        try
        {
            var query = new AppRuntime.GetAllGatewaysQuery();
            var result = await _getAllGatewaysQueryHandler.HandleAsync(query);

            var response = new ApiDtos.RuntimeGatewaysResponse(
                result.Gateways.Select(MapToResponse).ToList()
            );

            return HandleResult(response);
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpGet("gateways/{id}")]
    [Authorize(Policy = "perm:runtime.read")]
    public async Task<ActionResult<ApiDtos.RuntimeStatusResponse>> GetGatewayRuntime(string id)
    {
        try
        {
            var query = new AppRuntime.GetGatewayRuntimeDetailQuery(GatewayId.From(id));
            var result = await _getGatewayRuntimeDetailQueryHandler.HandleAsync(query);

            if (result == null)
                return NotFound();

            return HandleResult(MapToResponse(result));
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    [HttpPost("reconcile")]
    [Authorize(Policy = "perm:runtime.manage")]
    public async Task<ActionResult<ApiDtos.ReconcileResponse>> Reconcile(ApiDtos.ReconcileRequest request)
    {
        try
        {
            var command = new AppRuntime.ReconcileGatewayCommand(
                GatewayId.From(request.GatewayId),
                SnapshotVersion.From(request.TargetVersion),
                request.InitiatedBy
            );

            var result = await _reconcileGatewayCommandHandler.HandleAsync(command);

            if (!result.Success)
                return BadRequest(new { error = result.ErrorMessage });

            var response = new ApiDtos.ReconcileResponse(
                result.GatewayId.Value.ToString(),
                result.TargetVersion.Value,
                result.Success,
                result.ErrorMessage,
                result.ReconciledAt
            );

            return HandleResult(response);
        }
        catch (Exception ex)
        {
            return HandleError(ex);
        }
    }

    private static List<ApiDtos.GatewayInventoryResponse> MapInventories(
        IReadOnlyList<AppRuntime.GatewayInventoryReadModel> inventories) =>
        inventories.Select(inventory =>
            new ApiDtos.GatewayInventoryResponse(
                inventory.GatewayNodeId.Value.ToString(),
                inventory.SessionId,
                inventory.ProtocolMode,
                inventory.CollectionOutcome,
                inventory.Sequence,
                inventory.ReportId,
                inventory.CollectedAtUtc,
                inventory.AcceptedAtUtc,
                inventory.LastHeartbeat,
                inventory.IsStale,
                inventory.EnvironmentId,
                inventory.PublicationId,
                inventory.SnapshotId,
                inventory.SnapshotVersion,
                inventory.Plugins.Select(plugin => new ApiDtos.GatewayPluginObservationResponse(
                    plugin.PluginId.Value,
                    plugin.PackagePresence,
                    plugin.Registration,
                    plugin.Initialization,
                    plugin.Compatibility,
                    plugin.Health,
                    plugin.Active,
                    plugin.ActiveRouteKeys.ToList(),
                    plugin.DiagnosticCodes.ToList())).ToList(),
                inventory.LastAcceptedInventory,
                inventory.LastCompleteInventory,
                inventory.LastCollectionAttempt,
                inventory.DiagnosticCodes.ToList())).ToList();

    private static ApiDtos.RuntimeStatusResponse MapToResponse(AppRuntime.RuntimeStatusResponse runtime)
    {
        return new ApiDtos.RuntimeStatusResponse(
            runtime.GatewayId.Value.ToString(),
            runtime.Name,
            runtime.Status.Value,
            runtime.CurrentVersion,
            runtime.TargetVersion,
            runtime.LastHeartbeat,
            runtime.LastSynchronized,
            runtime.LastConfigApplied,
            runtime.RuntimeInfo.ToDictionary(k => k.Key, v => v.Value),
            runtime.ActiveRoutes.ToList(),
            MapInventories(runtime.Inventories)
        );
    }

    private static ApiDtos.RuntimeStatusResponse MapToResponse(AppRuntime.GatewayRuntimeDetailResponse runtime)
    {
        return new ApiDtos.RuntimeStatusResponse(
            runtime.GatewayId.Value.ToString(),
            runtime.Name,
            runtime.Status.Value,
            runtime.CurrentVersion,
            runtime.TargetVersion,
            runtime.LastHeartbeat,
            runtime.LastSynchronized,
            runtime.LastConfigApplied,
            runtime.RuntimeInfo.ToDictionary(k => k.Key, v => v.Value),
            runtime.ActiveRoutes.ToList(),
            MapInventories(runtime.Inventories)
        );
    }
}

public record ReconcileResponse(
    string GatewayId,
    int TargetVersion,
    bool Success,
    string? ErrorMessage,
    DateTimeOffset ReconciledAt
);
