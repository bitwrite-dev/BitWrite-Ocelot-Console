using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/plugin-registrations")]
[Authorize(Policy = "perm:plugins.read")]
public sealed class PluginRegistrationsController : BaseApiController
{
    private readonly ListPluginRegistrationsQueryHandler _list;
    private readonly GetPluginRegistrationQueryHandler _get;
    private readonly GetPluginReferencesQueryHandler _references;
    private readonly RegisterPluginCommandHandler _register;
    private readonly ReplacePluginRegistrationCommandHandler _replace;
    private readonly UnregisterPluginCommandHandler _unregister;

    public PluginRegistrationsController(
        ListPluginRegistrationsQueryHandler list,
        GetPluginRegistrationQueryHandler get,
        GetPluginReferencesQueryHandler references,
        RegisterPluginCommandHandler register,
        ReplacePluginRegistrationCommandHandler replace,
        UnregisterPluginCommandHandler unregister)
    {
        _list = list;
        _get = get;
        _references = references;
        _register = register;
        _replace = replace;
        _unregister = unregister;
    }

    [HttpGet]
    public async Task<ActionResult<PluginRegistrationListResponse>> Get(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return HandleResult(await _list.HandleAsync(
                new ListPluginRegistrationsQuery(page, pageSize),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpGet("{pluginId}")]
    public async Task<ActionResult<PluginRegistrationResponse>> GetOne(
        string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _get.HandleAsync(
                new GetPluginRegistrationQuery(pluginId),
                cancellationToken);

            if (result is null)
                return NotFound();

            SetEtag(result.RegistrationIncarnation, result.RegistrationRevision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpGet("{pluginId}/references")]
    public async Task<ActionResult<PluginReferencesResponse>> GetReferences(
        string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _references.HandleAsync(
                new GetPluginReferencesQuery(pluginId),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPost]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginRegistrationResponse>> Register(
        RegisterPluginRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _register.HandleAsync(
                new RegisterPluginCommand(
                    request.PluginId,
                    User.Identity?.Name ?? "system"),
                cancellationToken);

            SetEtag(result.RegistrationIncarnation, result.RegistrationRevision);
            return Created(
                $"/api/v1/plugin-registrations/{Uri.EscapeDataString(result.PluginId)}",
                result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpPut("{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult<PluginRegistrationResponse>> Replace(
        string pluginId,
        ReplacePluginRegistrationRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedLifecycle(out var incarnation, out var revision, out var error))
            return error;

        try
        {
            if (!string.Equals(pluginId, request.PluginId, StringComparison.Ordinal))
            {
                return BadRequest(new
                {
                    correlationId = CorrelationId,
                    error = "The path PluginId and body PluginId must match exactly.",
                    type = "Validation",
                    errorCode = "PLUGIN_ID_MISMATCH",
                });
            }

            var result = await _replace.HandleAsync(
                new ReplacePluginRegistrationCommand(
                    pluginId,
                    incarnation,
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);

            SetEtag(result.RegistrationIncarnation, result.RegistrationRevision);
            return HandleResult(result);
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpDelete("{pluginId}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<ActionResult> Unregister(
        string pluginId,
        CancellationToken cancellationToken)
    {
        if (!TryReadExpectedLifecycle(out var incarnation, out var revision, out var error))
            return error;

        try
        {
            await _unregister.HandleAsync(
                new UnregisterPluginCommand(
                    pluginId,
                    incarnation,
                    revision,
                    User.Identity?.Name ?? "system"),
                cancellationToken);
            return NoContent();
        }
        catch (PluginReferencedException exception)
        {
            return Conflict(new
            {
                correlationId = CorrelationId,
                error = exception.Message,
                type = "Conflict",
                errorCode = "PLUGIN_REFERENCED",
                details = new
                {
                    references = exception.References,
                },
            });
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    private void SetEtag(long incarnation, long revision) =>
        Response.Headers.ETag = $"\"inc-{incarnation}:rev-{revision}\"";

    private bool TryReadExpectedLifecycle(
        out long incarnation,
        out long revision,
        out ActionResult error)
    {
        incarnation = 0;
        revision = 0;
        if (!TryReadSingleIfMatch(out var value, out error))
            return false;

        var inner = value.Length >= 2 && value[0] == '"' && value[^1] == '"'
            ? value[1..^1]
            : string.Empty;
        var parts = inner.Split(':');
        if (parts.Length != 2 ||
            !parts[0].StartsWith("inc-", StringComparison.Ordinal) ||
            !parts[1].StartsWith("rev-", StringComparison.Ordinal) ||
            !TryParseCanonicalPositive(parts[0][4..], out incarnation) ||
            !TryParseCanonicalPositive(parts[1][4..], out revision))
        {
            error = BadRequest(new
            {
                correlationId = CorrelationId,
                error = "If-Match must be exactly one strong ETag of the form \"inc-<number>:rev-<number>\".",
                type = "Validation",
                errorCode = "PLUGIN_INVALID_PRECONDITION",
            });
            return false;
        }

        return true;
    }

    private static bool TryParseCanonicalPositive(string value, out long parsed)
    {
        parsed = 0;
        if (string.IsNullOrEmpty(value) ||
            value[0] is < '1' or > '9' ||
            !value.All(character => character is >= '0' and <= '9'))
        {
            return false;
        }

        return long.TryParse(
            value,
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out parsed);
    }

    private bool TryReadSingleIfMatch(out string value, out ActionResult error)
    {
        value = string.Empty;
        error = new EmptyResult();
        var values = Request.Headers.IfMatch
            .Select(candidate => candidate?.Trim())
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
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

        if (values.Length != 1)
        {
            error = BadRequest(new
            {
                correlationId = CorrelationId,
                error = "If-Match must contain exactly one strong ETag.",
                type = "Validation",
                errorCode = "PLUGIN_INVALID_PRECONDITION",
            });
            return false;
        }

        value = values[0]!;
        return true;
    }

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

public sealed record RegisterPluginRequest(string PluginId);

public sealed record ReplacePluginRegistrationRequest(string PluginId);
