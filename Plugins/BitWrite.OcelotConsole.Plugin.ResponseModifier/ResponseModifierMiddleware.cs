using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier;

/// <summary>Applies configured status and header changes immediately before the response starts.</summary>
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

    /// <summary>Registers the response changes before continuing the Ocelot pipeline.</summary>
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(() =>
        {
            if (_options.StatusCode is { } statusCode)
                context.Response.StatusCode = statusCode;

            foreach (var header in _options.Headers)
                context.Response.Headers[header.Key] = header.Value;

            return Task.CompletedTask;
        });

        return _next(context);
    }
}
