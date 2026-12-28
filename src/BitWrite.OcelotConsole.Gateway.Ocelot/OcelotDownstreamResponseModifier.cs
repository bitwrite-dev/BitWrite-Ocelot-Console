using System.Net;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;
using Ocelot.Middleware;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Adapts the host-neutral Runtime response override contract to Ocelot's
/// branch-local DownstreamResponse, which MultiplexingMiddleware copies back
/// to the original request context after each Route finishes.
/// </summary>
internal sealed class OcelotDownstreamResponseModifier(HttpContext context)
    : IRuntimeDownstreamResponseModifier
{
    public void Apply(int? statusCode, IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        var current = context.Items.DownstreamResponse();
        if (current is null)
        {
            // Ocelot may complete a request with a pipeline error and no
            // downstream response. In that case there is no downstream
            // response metadata to override.
            return;
        }

        if (statusCode is null && headers.Count == 0)
        {
            return;
        }

        var overriddenHeaderNames = headers.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mergedHeaders = current.Headers
            .Where(header => !overriddenHeaderNames.Contains(header.Key))
            .ToList();

        mergedHeaders.AddRange(headers.Select(header =>
            new Header(header.Key, new[] { header.Value })));

        var modified = new DownstreamResponse(
            current.Content,
            statusCode is { } value ? (HttpStatusCode)value : current.StatusCode,
            mergedHeaders,
            current.ReasonPhrase);

        context.Items.UpsertDownstreamResponse(modified);
    }
}
