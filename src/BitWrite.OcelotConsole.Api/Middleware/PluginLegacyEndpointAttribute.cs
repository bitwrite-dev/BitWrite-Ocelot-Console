using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;

namespace BitWrite.OcelotConsole.Api.Middleware;

/// <summary>
/// Marks a pre-PE-06.02 Plugin lifecycle route as deprecated without changing
/// its existing contract during the announced migration window.
/// </summary>
/// <remarks>
/// The Sunset header is emitted only when release management has configured a
/// concrete HTTP-date. This attribute never invents one, and no legacy route may
/// return 410 before that date has passed.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PluginLegacyEndpointAttribute(string? replacement) : Attribute, IAsyncActionFilter
{
    public const string SunsetConfigurationKey = "Plugins:LegacyApi:SunsetUtc";

    public string? Replacement { get; } = replacement;

    public async Task OnActionExecutionAsync(
        ActionExecutingContext context,
        ActionExecutionDelegate next)
    {
        var now = context.HttpContext.RequestServices
            .GetService<TimeProvider>()?.GetUtcNow() ?? DateTimeOffset.UtcNow;

        if (Apply(context.HttpContext, Replacement, now))
        {
            context.Result = new ObjectResult(new
            {
                correlationId = context.HttpContext.TraceIdentifier,
                error = "This Plugin lifecycle endpoint has been retired.",
                type = "Gone",
                errorCode = "PLUGIN_ENDPOINT_RETIRED",
                details = new
                {
                    replacement = Replacement,
                    issue = "#806",
                },
            })
            {
                StatusCode = StatusCodes.Status410Gone,
            };
            return;
        }

        await next();
    }

    public static void Apply(HttpContext context, string? replacement) =>
        Apply(context, replacement, DateTimeOffset.UtcNow);

    public static bool Apply(
        HttpContext context,
        string? replacement,
        DateTimeOffset now)
    {
        context.Response.Headers["Deprecation"] = "true";
        if (!string.IsNullOrWhiteSpace(replacement))
        {
            context.Response.Headers["Link"] = $"<{replacement}>; rel=\"alternate\"";
        }

        var configured = context.RequestServices
            .GetService<IConfiguration>()?[SunsetConfigurationKey];
        if (string.IsNullOrWhiteSpace(configured) ||
            !DateTimeOffset.TryParse(
                configured,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var sunset))
        {
            return false;
        }

        context.Response.Headers["Sunset"] = sunset.ToString("R", CultureInfo.InvariantCulture);
        return now >= sunset;
    }
}
