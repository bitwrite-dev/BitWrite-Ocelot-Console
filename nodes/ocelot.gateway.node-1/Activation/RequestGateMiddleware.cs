using BitWrite.OcelotConsole.Gateway.Ocelot;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ocelot.gateway.node1.Activation;

/// <summary>
/// Admits each request through the <see cref="RequestGate"/> before it reaches
/// Ocelot or Plugin dispatch.
/// </summary>
public sealed class RequestGateMiddleware
{
    private readonly RequestDelegate _next;
    private readonly RequestGate _gate;
    private readonly ReleaseDispatchCache _releases;

    public RequestGateMiddleware(RequestDelegate next, RequestGate gate, ReleaseDispatchCache releases)
    {
        _next = next;
        _gate = gate;
        _releases = releases;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        RequestGate.RequestGateLease lease;
        try
        {
            lease = await _gate.EnterAsync(context.RequestAborted);
        }
        catch (RequestGateRejectedException rejection)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.RetryAfter = "1";
            await context.Response.WriteAsJsonAsync(new { error = rejection.Message });
            return;
        }

        // The lease covers the whole request, including streaming and WebSocket
        // lifetimes. It is released when processing finishes.
        using (lease)
        {
            // Captured while the lease is held. Activation closes the gate and
            // waits for every admitted request to drain before it publishes a
            // new execution, so a request holding a lease always sees the
            // execution of the release it was admitted under.
            var execution = _releases.Current;
            if (execution is null)
            {
                await RejectAsync(context, "No active Gateway release is available.");
                return;
            }

            // Runtime Plugin Scoped services are resolved from this release's
            // provider while host request services remain the fallback.
            // One overlay scope is shared by all Plugin stages for this request.
            var hostRequestServices = context.RequestServices;
            var pluginScope = execution.Runtime?.ServiceProvider.CreateRequestScope(hostRequestServices);
            if (pluginScope is not null)
            {
                context.RequestServices = pluginScope.ServiceProvider;
            }

            try
            {
                // Exactly once per request; a second assignment throws and the
                // lease is still released by the using block.
                context.RequestServices.GetRequiredService<RequestReleaseScope>().Assign(execution);
                await _next(context);
            }
            finally
            {
                context.RequestServices = hostRequestServices;
                if (pluginScope is not null)
                {
                    await pluginScope.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task RejectAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "1";
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
}

public static class RequestGateApplicationBuilderExtensions
{
    /// <summary>
    /// Installs the Request Gate. It must precede the Ocelot pipeline so every
    /// routed request passes through it.
    /// </summary>
    public static IApplicationBuilder UseRequestGate(this IApplicationBuilder app) =>
        app.UseMiddleware<RequestGateMiddleware>();
}
