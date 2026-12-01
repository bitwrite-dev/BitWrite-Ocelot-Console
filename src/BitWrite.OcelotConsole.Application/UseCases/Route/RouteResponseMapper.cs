using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

/// <summary>
/// The single place a route aggregate is projected onto the response shape.
/// </summary>
/// <remarks>
/// Five handlers used to carry their own copy of this mapping, which is how the
/// option blocks drifted: adding one meant editing every copy, and a copy that
/// was missed reports the option as absent while the route still has it.
/// </remarks>
public static class RouteResponseMapper
{
    public static RouteResponse Map(DomainRoute route) =>
        new(
            route.Id,
            route.Key!,
            route.Method,
            route.UpstreamPath,
            route.ServiceId,
            route.IsEnabled,
            route.DownstreamTargets,
            route.AuthenticationOptions,
            route.AuthorizationOptions,
            route.RateLimitOptions,
            route.QoSOptions,
            route.CacheOptions,
            route.LoadBalancerOptions,
            route.HeaderOptions,
            route.ClaimOptions,
            route.QueryOptions,
            route.Priority,
            route.RouteIsCaseSensitive,
            route.DownstreamMethod,
            route.DownstreamTemplate,
            route.DownstreamHttpVersion,
            route.DownstreamHttpVersionPolicy,
            route.DangerousAcceptAnyServerCertificateValidator,
            route.DelegatingHandlers,
            route.HttpClientOptions,
            route.TimeoutSeconds,
            route.CreatedAt,
            route.UpdatedAt,
            route.IsDraft,
            route.PluginBindings);
    }
