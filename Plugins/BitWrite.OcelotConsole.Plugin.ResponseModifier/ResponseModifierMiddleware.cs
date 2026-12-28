using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier;

/// <summary>Buffers the Ocelot response and applies configured status/header changes after downstream execution.</summary>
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

    /// <summary>Runs Ocelot, then modifies the buffered response before it is sent to the client.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await _next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        if (context.Response.HasStarted)
            throw new InvalidOperationException("The response started before Response Modifier could apply its changes.");

        if (_options.StatusCode is { } statusCode)
            context.Response.StatusCode = statusCode;

        foreach (var header in _options.Headers)
            context.Response.Headers[header.Key] = header.Value;

        buffer.Position = 0;
        await buffer.CopyToAsync(originalBody, context.RequestAborted);
    }
}
