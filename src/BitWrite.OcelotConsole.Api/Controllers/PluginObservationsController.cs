using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize(Policy = "perm:plugins.read")]
public sealed class PluginObservationsController : BaseApiController
{
    private readonly GetPluginObservationsQueryHandler _byPlugin;
    private readonly GetGatewayPluginObservationsQueryHandler _byGateway;

    public PluginObservationsController(
        GetPluginObservationsQueryHandler byPlugin,
        GetGatewayPluginObservationsQueryHandler byGateway)
    {
        _byPlugin = byPlugin;
        _byGateway = byGateway;
    }

    [HttpGet("plugin-observations")]
    public async Task<ActionResult<PluginObservationsResponse>> GetByPlugin(
        [FromQuery] string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _byPlugin.HandleAsync(
                new GetPluginObservationsQuery(pluginId),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpGet("gateways/{gatewayId}/plugin-observations")]
    public async Task<ActionResult<GatewayPluginObservationsResponse>> GetByGateway(
        string gatewayId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _byGateway.HandleAsync(
                new GetGatewayPluginObservationsQuery(GatewayId.From(gatewayId)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }
}
