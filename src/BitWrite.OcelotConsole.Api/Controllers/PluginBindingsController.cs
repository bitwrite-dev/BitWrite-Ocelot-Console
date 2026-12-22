using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1")]
public sealed class PluginBindingsController : BaseApiController
{
    private readonly ServicePluginBindingCommandHandler _services;
    private readonly RoutePluginBindingCommandHandler _routes;

    public PluginBindingsController(
        ServicePluginBindingCommandHandler services,
        RoutePluginBindingCommandHandler routes)
    {
        _services = services;
        _routes = routes;
    }

    [HttpGet("services/{serviceId}/plugins")]
    [Authorize(Policy = "perm:services.read")]
    public async Task<ActionResult<IReadOnlyList<PluginBindingResponse>>> GetServiceBindings(
        string serviceId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _services.HandleAsync(
                new ListServicePluginBindingsQuery(ServiceId.From(serviceId)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPut("services/{serviceId}/plugins/{pluginId}")]
    [Authorize(Policy = "perm:services.manage")]
    public async Task<ActionResult<IReadOnlyList<PluginBindingResponse>>> SetServiceBinding(
        string serviceId,
        string pluginId,
        PluginBindingRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _services.HandleAsync(
                new SetServicePluginBindingCommand(
                    ServiceId.From(serviceId),
                    PluginId.From(pluginId),
                    request.Required,
                    request.Configuration,
                    ParseActivation(request.Activation)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete("services/{serviceId}/plugins/{pluginId}")]
    [Authorize(Policy = "perm:services.manage")]
    public async Task<ActionResult<IReadOnlyList<PluginBindingResponse>>> RemoveServiceBinding(
        string serviceId,
        string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _services.HandleAsync(
                new RemoveServicePluginBindingCommand(
                    ServiceId.From(serviceId),
                    PluginId.From(pluginId)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpGet("routes/{routeId}/plugins")]
    [Authorize(Policy = "perm:routes.read")]
    public async Task<ActionResult<IReadOnlyList<PluginBindingResponse>>> GetRouteBindings(
        string routeId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _routes.HandleAsync(
                new ListRoutePluginBindingsQuery(RouteId.From(routeId)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPut("routes/{routeId}/plugins/{pluginId}")]
    [Authorize(Policy = "perm:routes.manage")]
    public async Task<ActionResult<IReadOnlyList<PluginBindingResponse>>> SetRouteBinding(
        string routeId,
        string pluginId,
        PluginBindingRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _routes.HandleAsync(
                new SetRoutePluginBindingCommand(
                    RouteId.From(routeId),
                    PluginId.From(pluginId),
                    request.Required,
                    request.Configuration,
                    ParseActivation(request.Activation)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete("routes/{routeId}/plugins/{pluginId}")]
    [Authorize(Policy = "perm:routes.manage")]
    public async Task<ActionResult<IReadOnlyList<PluginBindingResponse>>> RemoveRouteBinding(
        string routeId,
        string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _routes.HandleAsync(
                new RemoveRoutePluginBindingCommand(
                    RouteId.From(routeId),
                    PluginId.From(pluginId)),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    private static PluginActivation ParseActivation(string value) =>
        Enum.TryParse<PluginActivation>(value, ignoreCase: true, out var activation)
            ? activation
            : throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Unknown Activation value '{value}'.",
                "PLUGIN_ACTIVATION_INVALID");
}

public sealed record PluginBindingRequest(
    bool Required = true,
    string? Configuration = null,
    string Activation = "Inherit");
