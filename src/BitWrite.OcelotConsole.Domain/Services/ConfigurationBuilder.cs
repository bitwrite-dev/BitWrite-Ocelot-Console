using System.Security.Cryptography;
using System.Text;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.SystemSettings;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainRateLimitConfig = BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.RateLimitConfig;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Domain.Services;

/// <summary>
/// Builds Ocelot configuration from management model (§11).
/// Transforms BitWrite management entities into Ocelot-compatible configuration.
/// </summary>
public class ConfigurationBuilder
{
    /// <summary>
    /// The Ocelot version the generated configuration targets.
    /// </summary>
    /// <remarks>
    /// Ocelot 20, the minimum supported version. Emitting the verified 20.0.0 shape lets one snapshot reach the approved target.
    /// </remarks>
    public static OcelotVersion BaselineVersion => OcelotVersion.V20_0;

    private readonly ConfigurationCanonicalizer _canonicalizer;

    public ConfigurationBuilder(ConfigurationCanonicalizer canonicalizer)
    {
        _canonicalizer = canonicalizer;
    }

    /// <summary>
    /// Builds a complete Ocelot configuration from management entities.
    /// </summary>
    public OcelotConfiguration BuildConfiguration(
        IReadOnlyList<RouteConfiguration> routes,
        GlobalConfiguration globalConfig,
        OcelotVersion ocelotVersion,
        IReadOnlyDictionary<RouteId, ConfigurationContributions>? contributions = null,
        ConfigurationContributions? globalContributions = null)
    {
        // Refuses an installation that has not chosen a version, and a version
        // whose shapes are not established. Generating a file either way would
        // publish something no gateway was ever asked to run.
        var version = OcelotVersionCatalog.RequireConfigured(ocelotVersion);

        var ocelotRoutes = new List<OcelotRouteConfiguration>();

        foreach (var route in routes)
        {
            var ocelotRoute = BuildRouteConfiguration(route, version, contributions);
            ocelotRoutes.Add(ocelotRoute);
        }

        var ocelotGlobalConfig = BuildGlobalConfiguration(globalConfig, globalContributions);

        return new OcelotConfiguration
        {
            Routes = ocelotRoutes,
            GlobalConfiguration = ocelotGlobalConfig
        };
    }

    /// <summary>
    /// Calculates a deterministic hash for the configuration.
    /// For identical management state and Ocelot version, the hash must be the same.
    /// </summary>
    public ConfigurationHash CalculateConfigurationHash(OcelotConfiguration configuration)
    {
        var canonical = _canonicalizer.Canonicalize(configuration);
        var bytes = Encoding.UTF8.GetBytes(canonical);
        var hashBytes = SHA256.HashData(bytes);
        return ConfigurationHash.FromBytes(hashBytes);
    }

    private OcelotRouteConfiguration BuildRouteConfiguration(
        RouteConfiguration route,
        OcelotVersion ocelotVersion,
        IReadOnlyDictionary<RouteId, ConfigurationContributions>? contributions)
    {
        // Draft routes are validated before persistence and may not have an
        // identity. They simply have no route-scoped contribution entry.
        var routeContributions = route.Id is not null &&
            contributions is not null &&
            contributions.TryGetValue(route.Id, out var resolvedContributions)
            ? resolvedContributions
            : null;

        var downstreamHostAndPorts = new List<OcelotHostAndPort>();
        OcelotLoadBalancerOptions? loadBalancerOptions = null;

        if (route.DownstreamTargets.Count == 1)
        {
            var target = route.DownstreamTargets[0];
            downstreamHostAndPorts.Add(new OcelotHostAndPort { Host = target.Host, Port = target.Port });
        }
        else if (route.DownstreamTargets.Count > 1)
        {
            loadBalancerOptions = new OcelotLoadBalancerOptions { Type = "RoundRobin" };
            downstreamHostAndPorts = route.DownstreamTargets
                .Select(t => new OcelotHostAndPort { Host = t.Host, Port = t.Port })
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(route.DownstreamHttpVersionPolicy))
        {
            throw new NotExpressibleException(
                "downstreamHttpVersionPolicy",
                $"Ocelot {ocelotVersion} has no downstream HTTP version policy");
        }

        const int OcelotPooledConnectionLifetimeDefault = 120;

        if (route.HttpClientOptions is not null &&
            route.HttpClientOptions.PooledConnectionLifetimeSeconds != OcelotPooledConnectionLifetimeDefault)
        {
            throw new NotExpressibleException(
                "httpHandlerOptions.pooledConnectionLifetime",
                $"Ocelot {ocelotVersion} has no pooled connection lifetime");
        }

        // Authorization is only enforced by Ocelot when the route also names an
        // authentication scheme. Emitting claims without a provider key would
        // publish a route that looks protected but is served unauthenticated.
        var routeClaimsRequirement = FeatureOptionEmitter.Authorization(route.AuthorizationOptions, ocelotVersion);
        var authenticationProviderKey = route.AuthenticationOptions?.Scheme;
        if (routeClaimsRequirement is { Count: > 0 } && string.IsNullOrWhiteSpace(authenticationProviderKey))
        {
            throw new NotExpressibleException(
                "authenticationOptions.scheme",
                "authorization requirements can only be enforced when the route declares an " +
                "authentication scheme; without one Ocelot treats the route as unauthenticated");
        }

        var ocelotRoute = new OcelotRouteConfiguration
        {
            UpstreamPathTemplate = route.UpstreamPath.Value,
            UpstreamHttpMethod = new[] { route.Method.Value },
            // Collected on the route and previously never emitted, so an operator
            // could set a host and watch it not reach the gateway.
            UpstreamHost = route.Host,
            Priority = route.Priority,
            RouteIsCaseSensitive = route.RouteIsCaseSensitive,
            // Was hardcoded, so every route forwarded the upstream path and a
            // service under a different prefix could not be reached.
            DownstreamPathTemplate = route.DownstreamTemplate?.Value ?? "/{everything}",
            DownstreamScheme = route.DownstreamTargets.FirstOrDefault()?.Scheme ?? "http",
            DownstreamHostAndPorts = downstreamHostAndPorts,
            // The operator's own name, not the recomputed "Method:Path"
            // signature. The signature was published instead, so a route saved
            // as "header-transformation" reached the gateway as
            // "GET:/api/orders/{orderId}" and lost its name.
            Key = route.FriendlyKey,
            // The scopes a user configured used to be replaced with an empty
            // list here, so authentication was published with no scopes and the
            // gateway ignored it. They live in Properties["scopes"] as one
            // comma-separated value.
            AuthenticationOptions = route.AuthenticationOptions != null
                ? new OcelotAuthenticationOptions
                {
                    AuthenticationProviderKey = authenticationProviderKey ?? string.Empty,
                    AllowedScopes = ParseScopes(route.AuthenticationOptions)
                }
                : null,
            RateLimitOptions = BuildRateLimitOptions(route, routeContributions),
            QoSOptions = routeContributions?.QoSOptions ?? BuildRouteQoSOptions(route.QoSOptions, ocelotVersion),
            FileCacheOptions = routeContributions?.FileCacheOptions ?? (route.CacheOptions != null
                ? new OcelotFileCacheOptions { TtlSeconds = route.CacheOptions.TtlSeconds }
                : null),
            // Authorization and the transformation blocks. A value the target
            // version cannot express throws rather than being dropped, so a
            // rule an operator configured never silently fails to apply.
            RouteClaimsRequirement = routeClaimsRequirement,
            AddClaimsToRequest = FeatureOptionEmitter.AddClaimsToRequest(route.ClaimOptions, ocelotVersion),
            UpstreamHeaderTransform = FeatureOptionEmitter.UpstreamHeaderTransform(route.HeaderOptions, ocelotVersion),
            DownstreamHeaderTransform = FeatureOptionEmitter.DownstreamHeaderTransform(route.HeaderOptions, ocelotVersion),
            LoadBalancerOptions = routeContributions?.LoadBalancerOptions ?? (loadBalancerOptions ??
                (route.LoadBalancerOptions != null
                    ? new OcelotLoadBalancerOptions { Type = route.LoadBalancerOptions.Algorithm }
                    : null)),
            // Transport and client behaviour. Ocelot's route-level `Timeout` is
            // separate from `QoSOptions.TimeoutValue`, which configures the
            // retry policy, so setting one never quietly changes the other.
            DownstreamHttpMethod = route.DownstreamMethod?.Value,
            DownstreamHttpVersion = route.DownstreamHttpVersion,
            DownstreamHttpVersionPolicy = route.DownstreamHttpVersionPolicy,
            DangerousAcceptAnyServerCertificateValidator =
                route.DangerousAcceptAnyServerCertificateValidator,
            DelegatingHandlers = route.DelegatingHandlers.Count > 0
                ? route.DelegatingHandlers.ToArray()
                : null,
            HttpHandlerOptions = routeContributions?.HttpHandlerOptions ?? (route.HttpClientOptions != null
                ? new OcelotHttpHandlerOptions
                {
                    AllowAutoRedirect = route.HttpClientOptions.AllowAutoRedirect,
                    MaxConnectionsPerServer = route.HttpClientOptions.MaxConnectionsPerServer,
                    UseCookieContainer = route.HttpClientOptions.UseCookieContainer,
                    UseProxy = route.HttpClientOptions.UseProxy,
                    UseTracing = route.HttpClientOptions.UseTracing
                }
                : null),
            Timeout = routeContributions?.Timeout ?? route.TimeoutSeconds
        };

        // Query transformation has no counterpart in the target version, so this
        // throws when one is configured. Called last so the blocks that can be
        // expressed are validated first and the error names the right field.
        FeatureOptionEmitter.RejectQueryTransformations(route.QueryOptions, ocelotVersion);

        return ocelotRoute;
    }

    /// <summary>
    /// Reads the allowed scopes back out of the stored authentication options.
    /// </summary>
    /// <remarks>
    /// The options hold the scopes as a single comma-separated entry under
    /// "scopes", which is how the API layer stores them. Splitting happens here
    /// so the wire shape stays an Ocelot list.
    /// </remarks>
    private static List<string> ParseScopes(AuthenticationOptions options)
    {
        if (!options.Properties.TryGetValue("scopes", out var raw) || string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        return raw
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(scope => scope.Trim())
            .Where(scope => scope.Length > 0)
            .ToList();
    }

    /// <summary>
    /// Emits rate limiting for a route. A resolved plugin contribution takes
    /// precedence; otherwise the route's own
    /// <see cref="RouteConfiguration.RateLimitOptions"/> is used.
    /// </summary>
    private static OcelotRateLimitOptions? BuildRateLimitOptions(
        RouteConfiguration route,
        ConfigurationContributions? routeContributions)
    {
        if (routeContributions?.RateLimitOptions is not null)
        {
            return routeContributions.RateLimitOptions;
        }

        return route.RateLimitOptions != null
            ? new OcelotRateLimitOptions
            {
                EnableRateLimiting = true,
                Period = route.RateLimitOptions.Period switch
                {
                    "Second" => "1s",
                    "Minute" => "1m",
                    "Hour" => "1h",
                    "Day" => "1d",
                    _ => throw new NotExpressibleException("rateLimitOptions.period", "Invalid period")
                },
                Limit = route.RateLimitOptions.Limit ?? 100
            }
            : null;
    }

    private static OcelotQoSOptions? BuildRouteQoSOptions(
        QoSOptions? qosOptions,
        OcelotVersion ocelotVersion)
    {
        if (qosOptions is null)
            return null;

        var timeoutSeconds = qosOptions.TimeoutSeconds ?? 30;
        var durationOfBreak = qosOptions.CircuitBreakerTimeoutSeconds ?? 30;

        const int MaxSecondsForMilliseconds = int.MaxValue / 1000;

        if (timeoutSeconds > MaxSecondsForMilliseconds)
        {
            throw new NotExpressibleException(
                "qosOptions.timeoutValue",
                $"Qos timeoutValue {timeoutSeconds} seconds would overflow Int32 milliseconds when converted by multiplying by 1000.");
        }

        if (durationOfBreak > MaxSecondsForMilliseconds)
        {
            throw new NotExpressibleException(
                "qosOptions.durationOfBreak",
                $"Qos durationOfBreak {durationOfBreak} seconds would overflow Int32 milliseconds when converted by multiplying by 1000.");
        }

        return new OcelotQoSOptions
        {
            TimeoutValue = timeoutSeconds * 1000,
            DurationOfBreak = durationOfBreak * 1000
        };
    }

    private OcelotGlobalConfiguration BuildGlobalConfiguration(
        GlobalConfiguration globalConfig,
        ConfigurationContributions? globalContributions)
    {
        return new OcelotGlobalConfiguration
        {
            BaseUrl = globalContributions?.BaseUrl ?? globalConfig.BaseUrl ?? "http://localhost:5000",
            RequestIdKey = globalContributions?.RequestIdKey ?? globalConfig.RequestIdKey ?? "X-Request-Id",
            DownstreamScheme = globalConfig.DownstreamScheme ?? "http",
            RateLimitOptions = BuildGlobalRateLimitOptions(globalConfig.RateLimit)
        };
    }

    private static OcelotGlobalRateLimitOptions? BuildGlobalRateLimitOptions(DomainRateLimitConfig? rateLimit)
    {
        if (rateLimit is null)
        {
            return null;
        }

        return new OcelotGlobalRateLimitOptions
        {
            DisableRateLimitHeaders = rateLimit.DisableRateLimitHeaders,
            QuotaExceededMessage = rateLimit.QuotaExceededMessage,
            HttpStatusCode = rateLimit.HttpStatusCode ?? 429,
            ClientIdHeader = rateLimit.ClientIdHeader ?? "ClientId"
        };
    }
}

public class RouteConfiguration
{
    public RouteId Id { get; init; } = default!;
    public RouteKey Key => RouteKey.Create(Method, UpstreamPath, Host);
    /// <summary>
    /// The name the operator gave the route, as distinct from the computed
    /// <see cref="Key"/> signature. Ocelot publishes this one, so a route saved
    /// as "orders" is recognisable in logs instead of appearing as
    /// "GET:/api/orders".
    /// </summary>
    public string? FriendlyKey { get; init; }
    public string? Host { get; init; }
    public HttpMethod Method { get; init; } = default!;
    public UpstreamPath UpstreamPath { get; init; } = default!;
    public ServiceId ServiceId { get; init; } = default!;
    public IReadOnlyList<DownstreamTarget> DownstreamTargets { get; init; } = Array.Empty<DownstreamTarget>();
    public AuthenticationOptions? AuthenticationOptions { get; init; }
    public AuthorizationOptions? AuthorizationOptions { get; init; }
    public RateLimitOptions? RateLimitOptions { get; init; }
    public QoSOptions? QoSOptions { get; init; }
    public CacheOptions? CacheOptions { get; init; }
    public LoadBalancerOptions? LoadBalancerOptions { get; init; }
    public HeaderOptions? HeaderOptions { get; init; }
    public ClaimOptions? ClaimOptions { get; init; }
    public QueryOptions? QueryOptions { get; init; }
    public int Priority { get; init; }
    public bool RouteIsCaseSensitive { get; init; }
    public DownstreamPathTemplate? DownstreamTemplate { get; init; }
    public HttpMethod? DownstreamMethod { get; init; }
    public string? DownstreamHttpVersion { get; init; }
    public string? DownstreamHttpVersionPolicy { get; init; }
    public bool DangerousAcceptAnyServerCertificateValidator { get; init; }
    public IReadOnlyList<string> DelegatingHandlers { get; init; } = Array.Empty<string>();
    public HttpClientOptions? HttpClientOptions { get; init; }
    public int? TimeoutSeconds { get; init; }
    public IReadOnlyList<PluginBinding> PluginBindings { get; init; } = Array.Empty<PluginBinding>();
}

public class GlobalConfiguration
{
    public string? BaseUrl { get; init; }
    public string? RequestIdKey { get; init; }
    public string? DownstreamScheme { get; init; }
    public DomainRateLimitConfig? RateLimit { get; init; }
}

public class OcelotConfiguration
{
    public List<OcelotRouteConfiguration> Routes { get; init; } = new();
    public OcelotGlobalConfiguration GlobalConfiguration { get; init; } = new();
}

public class OcelotRouteConfiguration
{
    public string UpstreamPathTemplate { get; init; } = string.Empty;
    public string[] UpstreamHttpMethod { get; init; } = Array.Empty<string>();
    public string? UpstreamHost { get; init; }
    public int Priority { get; init; }
    public bool RouteIsCaseSensitive { get; init; }
    /// <summary>
    /// A single verb, unlike <see cref="UpstreamHttpMethod"/> which is a list.
    /// </summary>
    public string? DownstreamHttpMethod { get; init; }

    public string? DownstreamHttpVersion { get; init; }

    public string? DownstreamHttpVersionPolicy { get; init; }

    public string DownstreamPathTemplate { get; init; } = string.Empty;
    public string DownstreamScheme { get; init; } = "http";
    public List<OcelotHostAndPort>? DownstreamHostAndPorts { get; init; }
    public string? Key { get; init; }
    public OcelotAuthenticationOptions? AuthenticationOptions { get; init; }
    public OcelotRateLimitOptions? RateLimitOptions { get; init; }
    public OcelotQoSOptions? QoSOptions { get; init; }
    public OcelotFileCacheOptions? FileCacheOptions { get; init; }
    public OcelotLoadBalancerOptions? LoadBalancerOptions { get; init; }
    public Dictionary<string, string>? RouteClaimsRequirement { get; init; }
    public Dictionary<string, string>? AddClaimsToRequest { get; init; }
    public Dictionary<string, string>? AddHeadersToRequest { get; init; }
    public Dictionary<string, string>? AddQueriesToRequest { get; init; }
    public Dictionary<string, string>? ChangeDownstreamPathTemplate { get; init; }
    public Dictionary<string, string>? UpstreamHeaderTransform { get; init; }
    public Dictionary<string, string>? DownstreamHeaderTransform { get; init; }
    public string[]? DelegatingHandlers { get; init; }
    public OcelotHttpHandlerOptions? HttpHandlerOptions { get; init; }
    public bool DangerousAcceptAnyServerCertificateValidator { get; init; }
    public int? Timeout { get; init; }
}

/// <summary>
/// Ocelot calls these <c>HttpHandlerOptions</c> even though they configure the
/// client that makes the downstream call.
/// </summary>
public class OcelotHttpHandlerOptions
{
    public bool AllowAutoRedirect { get; init; }
    public int MaxConnectionsPerServer { get; init; }
    public int PooledConnectionLifetime { get; init; }
    public bool UseCookieContainer { get; init; }
    public bool UseProxy { get; init; }
    public bool UseTracing { get; init; }
}

public class OcelotGlobalConfiguration
{
    public string BaseUrl { get; init; } = "http://localhost:5000";
    public string RequestIdKey { get; init; } = "X-Request-Id";
    public string DownstreamScheme { get; init; } = "http";
    public OcelotGlobalRateLimitOptions? RateLimitOptions { get; init; }
}

public class OcelotGlobalRateLimitOptions
{
    public bool DisableRateLimitHeaders { get; init; }
    public string? QuotaExceededMessage { get; init; }
    public int HttpStatusCode { get; init; } = 429;
    public string ClientIdHeader { get; init; } = "ClientId";
}

public class OcelotHostAndPort
{
    public string Host { get; init; } = string.Empty;
    public int Port { get; init; }
}

public class OcelotAuthenticationOptions
{
    public string AuthenticationProviderKey { get; init; } = string.Empty;
    public List<string> AllowedScopes { get; init; } = new();
}

public class OcelotRateLimitOptions
{
    public bool EnableRateLimiting { get; init; }
    public string Period { get; init; } = "Minute";
    public int Limit { get; init; }
}

public class OcelotQoSOptions
{
    public int TimeoutValue { get; init; }
    public int DurationOfBreak { get; init; }
}

public class OcelotFileCacheOptions
{
    public int TtlSeconds { get; init; }
}

public class OcelotLoadBalancerOptions
{
    public string Type { get; init; } = "RoundRobin";
}

/// <summary>
/// Ocelot 20 route-level authorization, which is a flat set of claim requirements.
/// </summary>
/// <remarks>
/// This is the native route-level authorization shape in Ocelot 20. There is no policy concept at route
/// level and no scope, so \`AuthorizationOptions.Policies\` and \`.Scopes\` have
/// nowhere to go — see the emission guard.
/// </remarks>
public class OcelotClaimsRequirement
{
    public Dictionary<string, string> Claims { get; init; } = new();
}
