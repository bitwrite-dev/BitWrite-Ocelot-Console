using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Plugin.Consumers;

/// <summary>Resolves the configured Consumer identity for the current Gateway request.</summary>
public sealed class ConsumerResolutionMiddleware
{
    private const int MaximumConsumerIdLength = 256;
    private readonly RequestDelegate _next;
    private readonly ConsumerIdentityOptions _options;

    /// <summary>Creates the middleware using the effective Plugin execution configuration.</summary>
    /// <param name="next">The next middleware delegate.</param>
    /// <param name="executionContext">The effective Runtime Plugin execution context.</param>
    public ConsumerResolutionMiddleware(RequestDelegate next, RuntimePluginExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(executionContext);
        _next = next;
        if (!ConsumerIdentityOptions.TryParse(executionContext.Configuration, out var options, out var error))
            throw new InvalidOperationException(error);
        _options = options!;
    }

    /// <summary>Resolves the Consumer identity and continues the request when it is valid.</summary>
    /// <param name="context">The current Ocelot request branch context.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!TryResolveConsumerId(context, out var consumerId))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("Consumer identity could not be resolved.", context.RequestAborted);
            return;
        }

        context.SetConsumerContext(new ConsumerContext(consumerId!, _options.Source));
        await _next(context);
    }

    private bool TryResolveConsumerId(HttpContext context, out string? consumerId)
    {
        consumerId = null;
        string? candidate;
        if (_options.Source == ConsumerIdentitySource.Header)
        {
            var values = context.Request.Headers[_options.Name];
            if (values.Count != 1 || values[0] is null || values[0]!.Contains(",", StringComparison.Ordinal))
                return false;
            candidate = values[0];
        }
        else
        {
            var matches = context.User.Identities
                .Where(identity => identity.IsAuthenticated)
                .SelectMany(identity => identity.Claims)
                .Where(claim => string.Equals(claim.Type, _options.Name, StringComparison.Ordinal))
                .Select(claim => claim.Value)
                .ToArray();
            if (matches.Length != 1)
                return false;
            candidate = matches[0];
        }

        if (string.IsNullOrWhiteSpace(candidate))
            return false;
        var normalized = candidate.Trim();
        if (normalized.Length is 0 or > MaximumConsumerIdLength || normalized.Any(char.IsControl))
            return false;
        consumerId = normalized;
        return true;
    }
}
