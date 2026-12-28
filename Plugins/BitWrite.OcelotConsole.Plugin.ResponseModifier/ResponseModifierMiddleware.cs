using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier;

/// <summary>Overrides downstream response metadata without buffering the response body.</summary>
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

    /// <summary>
    /// Waits for the downstream Route to complete, then updates its response
    /// metadata before Ocelot maps that branch response to the client response.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Items.TryGetValue(typeof(IRuntimeDownstreamResponseModifier), out var value) ||
            value is not IRuntimeDownstreamResponseModifier responseModifier)
        {
            throw new InvalidOperationException(
                "The Gateway host did not provide the Runtime downstream response modifier for this Route.");
        }

        await _next(context);
        responseModifier.Apply(_options.StatusCode, _options.Headers);
    }
}
