using System.Text.Json;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/plugin-registrations/{pluginId}/default-configuration")]
[Authorize(Policy = "perm:plugins.read")]
public sealed class PluginDefaultConfigurationController : BaseApiController
{
    private readonly PluginDefaultConfigurationUseCases _useCases;

    public PluginDefaultConfigurationController(PluginDefaultConfigurationUseCases useCases)
    {
        _useCases = useCases;
    }

    [HttpGet]
    public async Task<ActionResult<PluginDefaultConfigurationResponse>> Get(
        string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _useCases.GetAsync(
                new GetPluginDefaultConfigurationQuery(pluginId),
                cancellationToken);
            SetLifecycleEtag(result.RegistrationIncarnation, result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPut]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginDefaultConfigurationResponse>> Save(
        string pluginId,
        SavePluginDefaultConfigurationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadLifecycle(out var incarnation, out var revision, out var error))
            return error;

        try
        {
            var result = await _useCases.SaveAsync(
                new SavePluginDefaultConfigurationCommand(
                    pluginId,
                    incarnation,
                    revision,
                    request.Configuration.GetRawText()),
                cancellationToken);
            SetLifecycleEtag(result.RegistrationIncarnation, result.Revision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult> Delete(
        string pluginId,
        CancellationToken cancellationToken)
    {
        if (!TryReadLifecycle(out var incarnation, out var revision, out var error))
            return error;

        try
        {
            await _useCases.DeleteAsync(
                new DeletePluginDefaultConfigurationCommand(pluginId, incarnation, revision),
                cancellationToken);
            return NoContent();
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    private void SetLifecycleEtag(long incarnation, long revision)
    {
        Response.Headers.ETag = $"\"inc-{incarnation}:rev-{revision}\"";
    }

    private bool TryReadLifecycle(
        out long incarnation,
        out long revision,
        out ActionResult error)
    {
        incarnation = 0;
        revision = 0;
        error = new EmptyResult();

        var values = Request.Headers.IfMatch;
        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
        {
            error = StatusCode(
                values.Count == 0 ? 428 : 400,
                new
                {
                    correlationId = CorrelationId,
                    error = "If-Match must contain exactly one registration lifecycle ETag.",
                    type = "Validation",
                    errorCode = values.Count == 0
                        ? "PLUGIN_PRECONDITION_REQUIRED"
                        : "PLUGIN_INVALID_PRECONDITION",
                });
            return false;
        }

        var value = values[0]!.Trim();
        if (value.Length < 4 || value[0] != '"' || value[^1] != '"')
            return InvalidEtag(out error);

        var parts = value[1..^1].Split(':');
        if (parts.Length != 2 ||
            !parts[0].StartsWith("inc-", StringComparison.Ordinal) ||
            !parts[1].StartsWith("rev-", StringComparison.Ordinal) ||
            !long.TryParse(parts[0].AsSpan(4), out incarnation) ||
            !long.TryParse(parts[1].AsSpan(4), out revision) ||
            incarnation <= 0 ||
            revision < 0)
        {
            return InvalidEtag(out error);
        }

        return true;
    }

    private ActionResult InvalidEtag()
    {
        return BadRequest(new
        {
            correlationId = CorrelationId,
            error = "If-Match must have the form \"inc-<incarnation>:rev-<revision>\".",
            type = "Validation",
            errorCode = "PLUGIN_INVALID_PRECONDITION",
        });
    }

    private bool InvalidEtag(out ActionResult error)
    {
        error = InvalidEtag();
        return false;
    }
}

public sealed record SavePluginDefaultConfigurationRequest(JsonElement Configuration);
