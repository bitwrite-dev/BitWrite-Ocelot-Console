using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier;

/// <summary>Applies configured status and header changes without buffering the response body.</summary>
public sealed class ResponseModifierMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ResponseModifierOptions _options;

    /// <summary>Creates the middleware using the effective Plugin execution configuration.</summary>
    public ResponseModifierMiddleware(RequestDelegate next, RuntimePluginExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(executionContext);
        _next = next;

        if (!ResponseModifierOptions.TryParse(executionContext.Configuration, out var options, out var error))
            throw new InvalidOperationException(error);

        _options = options!;
    }

    /// <summary>Applies response changes now and reasserts them when response headers are committed.</summary>
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ApplyResponseChanges(context);

        context.Response.OnStarting(() =>
        {
            ApplyResponseChanges(context);
            return Task.CompletedTask;
        });

        return _next(context);
    }

    private void ApplyResponseChanges(HttpContext context)
    {
        if (_options.StatusCode is { } statusCode)
            context.Response.StatusCode = statusCode;

        foreach (var header in _options.Headers)
            context.Response.Headers[header.Key] = header.Value;
    }
}
