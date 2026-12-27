using System.Text.Json;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/plugin-settings")]
public sealed class PluginSettingsController : BaseApiController
{
    private readonly GetPluginSettingsQueryHandler _get;
    private readonly PluginSettingsCommandHandler _commands;

    public PluginSettingsController(
        GetPluginSettingsQueryHandler get,
        PluginSettingsCommandHandler commands)
    {
        _get = get;
        _commands = commands;
    }

    [HttpGet("configuration-schema/{pluginId}")]
    [Authorize(Policy = "perm:plugins.read")]
    public async Task<ActionResult<PluginConfigurationSchemaResponse>> GetConfigurationSchema(
        string pluginId,
        [FromQuery] string scope,
        [FromServices] GetPluginConfigurationSchemaQueryHandler schemaQuery,
        CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope>(
                scope,
                ignoreCase: true,
                out var parsedScope) ||
            !Enum.IsDefined(parsedScope) ||
            parsedScope == BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope.Unspecified)
        {
            return BadRequest(new
            {
                correlationId = CorrelationId,
                error = "A supported configuration scope is required.",
                type = "Validation",
                errorCode = "PLUGIN_CONFIGURATION_SCOPE_INVALID",
            });
        }

        try
        {
            return HandleResult(await schemaQuery.HandleAsync(
                new GetPluginConfigurationSchemaQuery(pluginId, parsedScope),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpGet]
    [Authorize(Policy = "perm:plugins.read")]
    public async Task<ActionResult<PluginSettingsResponse>> Get(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _get.HandleAsync(new GetPluginSettingsQuery(), cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPut("activation/global/{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginSettingsResponse>> SetGlobalActivation(
        string pluginId,
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedRevision(out var revision, out var error))
            return error;

        try
        {
            var result = await _commands.HandleAsync(
                new SetPluginActivationCommand(
                    PluginActivationScope.Global,
                    PluginId.From(pluginId),
                    ParseActivation(request.Activation),
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete("activation/global/{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public Task<ActionResult<PluginSettingsResponse>> RemoveGlobalActivation(
        string pluginId,
        CancellationToken cancellationToken) =>
        RemoveActivation(PluginActivationScope.Global, pluginId, cancellationToken);

    [HttpPut("activation/gateway/{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginSettingsResponse>> SetGatewayActivation(
        string pluginId,
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedRevision(out var revision, out var error))
            return error;

        try
        {
            var result = await _commands.HandleAsync(
                new SetPluginActivationCommand(
                    PluginActivationScope.Gateway,
                    PluginId.From(pluginId),
                    ParseActivation(request.Activation),
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete("activation/gateway/{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public Task<ActionResult<PluginSettingsResponse>> RemoveGatewayActivation(
        string pluginId,
        CancellationToken cancellationToken) =>
        RemoveActivation(PluginActivationScope.Gateway, pluginId, cancellationToken);

    [HttpPut("configuration/gateway/{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginSettingsResponse>> SetGatewayConfiguration(
        string pluginId,
        GatewayPluginConfigurationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedRevision(out var revision, out var error))
            return error;

        try
        {
            var result = await _commands.HandleAsync(
                new SetGatewayPluginConfigurationCommand(
                    PluginId.From(pluginId),
                    request.Configuration is { } configuration
                        ? configuration.GetRawText()
                        : null,
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete("configuration/gateway/{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginSettingsResponse>> RemoveGatewayConfiguration(
        string pluginId,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedRevision(out var revision, out var error))
            return error;

        try
        {
            var result = await _commands.HandleAsync(
                new SetGatewayPluginConfigurationCommand(
                    PluginId.From(pluginId),
                    null,
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPut("order/gateway")]
    [Authorize(Policy = "perm:plugins.manage")]
    public Task<ActionResult<PluginSettingsResponse>> SetGatewayOrder(
        PluginOrderRequest request,
        CancellationToken cancellationToken) =>
        SetOrder(PluginOrderList.Gateway, request, cancellationToken);

    [HttpPut("order/service-route")]
    [Authorize(Policy = "perm:plugins.manage")]
    public Task<ActionResult<PluginSettingsResponse>> SetServiceRouteOrder(
        PluginOrderRequest request,
        CancellationToken cancellationToken) =>
        SetOrder(PluginOrderList.ServiceRoute, request, cancellationToken);

    private async Task<ActionResult<PluginSettingsResponse>> RemoveActivation(
        PluginActivationScope scope,
        string pluginId,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedRevision(out var revision, out var error))
            return error;

        try
        {
            var result = await _commands.HandleAsync(
                new RemovePluginActivationCommand(
                    scope,
                    PluginId.From(pluginId),
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    private async Task<ActionResult<PluginSettingsResponse>> SetOrder(
        PluginOrderList list,
        PluginOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedRevision(out var revision, out var error))
            return error;

        try
        {
            var result = await _commands.HandleAsync(
                new SetPluginOrderCommand(
                    list,
                    request.PluginIds.Select(PluginId.From).ToArray(),
                    revision),
                cancellationToken);
            SetEtag(result.Revision);
            return HandleResult(result);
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

    private void SetEtag(long revision) =>
        Response.Headers["ETag"] = $"\"rev-{revision}\"";

    private bool TryReadExpectedRevision(out long revision, out ActionResult error)
    {
        revision = 0;
        error = new EmptyResult();
        var values = Request.Headers.IfMatch
            .Select(value => value?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();

        if (values.Length == 0)
        {
            error = StatusCode(StatusCodes.Status428PreconditionRequired, new
            {
                correlationId = CorrelationId,
                error = "If-Match is required.",
                type = "PreconditionRequired",
                errorCode = "PLUGIN_PRECONDITION_REQUIRED",
            });
            return false;
        }

        if (values.Length != 1 ||
            values[0] is not { Length: > 6 } value ||
            !value.StartsWith("\"rev-", StringComparison.Ordinal) ||
            !value.EndsWith('"') ||
            !long.TryParse(value.AsSpan(5, value.Length - 6), out revision))
        {
            error = BadRequest(new
            {
                correlationId = CorrelationId,
                error = "If-Match must be exactly one strong ETag of the form \"rev-<number>\".",
                type = "Validation",
                errorCode = "PLUGIN_INVALID_PRECONDITION",
            });
            return false;
        }

        return true;
    }
}

public sealed record ActivationRequest(string Activation);

public sealed record GatewayPluginConfigurationRequest(JsonElement? Configuration);

public sealed record PluginOrderRequest(IReadOnlyList<string> PluginIds);
