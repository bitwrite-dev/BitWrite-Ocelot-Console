using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using ApiDtos = BitWrite.OcelotConsole.Api.DTOs;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Api.Mapping;

/// <summary>
/// The outcome of mapping a route request body onto domain value objects.
/// </summary>
public sealed record RouteMappingResult<T>(
    bool Success,
    T? Value,
    List<RouteValidationError> Errors)
{
    public static RouteMappingResult<T> Failed(List<RouteValidationError> errors) =>
        new(false, default, errors);

    public static RouteMappingResult<T> Ok(T value) => new(true, value, new List<RouteValidationError>());
}

/// <summary>
/// Maps a route request body onto domain value objects.
/// </summary>
/// <remarks>
/// Shared by create and draft validation so the two cannot disagree about what
/// a valid request is — a draft that validates here is a request that will
/// create cleanly.
/// <para>
/// The value objects reject bad input by throwing, which is right for the
/// domain but wrong for a request. Every failure is captured against the field
/// it came from instead, so the wizard can send the operator back to the step
/// that can fix it.
/// </para>
/// </remarks>
public static class RouteRequestMapper
{
    public static RouteMappingResult<CreateRouteCommand> ToCreateCommand(
        ApiDtos.CreateRouteRequest request,
        string initiatedBy)
    {
        var mapping = MapCommon(
            request.Method,
            request.UpstreamPath,
            request.ServiceId,
            request.DownstreamTargets,
            request.Host);
        if (!mapping.Success) return RouteMappingResult<CreateRouteCommand>.Failed(mapping.Errors);

        var authentication = BuildAuthentication(request.AuthenticationOptions, mapping.Errors);
        var authorization = BuildAuthorization(request.AuthorizationOptions, mapping.Errors);
        var rateLimit = BuildRateLimit(request.RateLimitOptions, mapping.Errors);
        var qos = BuildQoS(request.QoSOptions, mapping.Errors);
        var cache = BuildCache(request.CacheOptions, mapping.Errors);
        var loadBalancer = BuildLoadBalancer(request.LoadBalancerOptions, mapping.Errors);
        var headers = BuildTransformations(request.HeaderTransformations, "headerTransformations", HeaderTransform.Create, HeaderOptions.Create, mapping.Errors);
        var downstreamMethod = BuildDownstreamMethod(request.DownstreamMethod, mapping.Errors);
        var downstreamTemplate = BuildDownstreamTemplate(request.DownstreamPathTemplate, mapping.Errors);
        var httpClientOptions = BuildHttpClientOptions(request.HttpClientOptions, mapping.Errors);
        var claims = BuildTransformations(request.ClaimTransformations, "claimTransformations", ClaimTransform.Create, ClaimOptions.Create, mapping.Errors);
        var query = BuildTransformations(request.QueryTransformations, "queryTransformations", QueryTransform.Create, QueryOptions.Create, mapping.Errors);

        var pluginBindings = BuildPluginBindings(request.PluginBindings, mapping.Errors);

        if (mapping.Errors.Count > 0)
        {
            return RouteMappingResult<CreateRouteCommand>.Failed(mapping.Errors);
        }

        return RouteMappingResult<CreateRouteCommand>.Ok(new CreateRouteCommand(
            request.Key,
            mapping.Value!.Method,
            mapping.Value.UpstreamPath,
            mapping.Value.ServiceId,
            mapping.Value.DownstreamTargets,
            request.Host,
            authentication,
            authorization,
            rateLimit,
            qos,
            cache,
            loadBalancer,
            headers,
            claims,
            query,
            request.Priority,
            request.RouteIsCaseSensitive,
            initiatedBy,
            downstreamTemplate,
            downstreamMethod,
            request.DownstreamHttpVersion,
            request.DownstreamHttpVersionPolicy,
            request.AcceptAnyServerCertificate,
            request.DelegatingHandlers,
            httpClientOptions,
            request.TimeoutSeconds,
            PluginBindings: pluginBindings));
    }

    /// <summary>
    /// Maps a replacement body onto a command that replaces rather than merges.
    /// </summary>
    /// <remarks>
    /// Reuses the create mapping so the two endpoints cannot disagree about what
    /// a valid route is. Optional blocks come through as null, which the replace
    /// path treats as "remove this".
    /// </remarks>
    public static RouteMappingResult<ReplaceRouteCommand> ToReplaceCommand(
        ApiDtos.UpdateRouteRequest request,
        RouteId id,
        string initiatedBy)
    {
        var mapping = MapCommon(
            request.Method,
            request.UpstreamPath,
            request.ServiceId,
            request.DownstreamTargets,
            request.Host);

        if (!mapping.Success) return RouteMappingResult<ReplaceRouteCommand>.Failed(mapping.Errors);

        var authentication = BuildAuthentication(request.AuthenticationOptions, mapping.Errors);
        var authorization = BuildAuthorization(request.AuthorizationOptions, mapping.Errors);
        var rateLimit = BuildRateLimit(request.RateLimitOptions, mapping.Errors);
        var qos = BuildQoS(request.QoSOptions, mapping.Errors);
        var cache = BuildCache(request.CacheOptions, mapping.Errors);
        var loadBalancer = BuildLoadBalancer(request.LoadBalancerOptions, mapping.Errors);
        var headers = BuildTransformations(request.HeaderTransformations, "headerTransformations", HeaderTransform.Create, HeaderOptions.Create, mapping.Errors);
        var downstreamMethod = BuildDownstreamMethod(request.DownstreamMethod, mapping.Errors);
        var downstreamTemplate = BuildDownstreamTemplate(request.DownstreamPathTemplate, mapping.Errors);
        var httpClientOptions = BuildHttpClientOptions(request.HttpClientOptions, mapping.Errors);
        var claims = BuildTransformations(request.ClaimTransformations, "claimTransformations", ClaimTransform.Create, ClaimOptions.Create, mapping.Errors);
        var query = BuildTransformations(request.QueryTransformations, "queryTransformations", QueryTransform.Create, QueryOptions.Create, mapping.Errors);

        var pluginBindings = BuildPluginBindings(request.PluginBindings, mapping.Errors);

        if (mapping.Errors.Count > 0)
        {
            return RouteMappingResult<ReplaceRouteCommand>.Failed(mapping.Errors);
        }

        return RouteMappingResult<ReplaceRouteCommand>.Ok(new ReplaceRouteCommand(
            id,
            mapping.Value!.Method,
            mapping.Value.UpstreamPath,
            mapping.Value.ServiceId,
            mapping.Value.DownstreamTargets,
            request.Key,
            request.Host,
            authentication,
            authorization,
            rateLimit,
            qos,
            cache,
            loadBalancer,
            headers,
            claims,
            query,
            request.Priority,
            request.RouteIsCaseSensitive,
            initiatedBy,
            downstreamTemplate,
            downstreamMethod,
            request.DownstreamHttpVersion,
            request.DownstreamHttpVersionPolicy,
            request.AcceptAnyServerCertificate,
            request.DelegatingHandlers,
            httpClientOptions,
            request.TimeoutSeconds,
            PluginBindings: pluginBindings));
    }

    /// <summary>
    /// Maps a request body onto the shared validator's input, so an unsaved
    /// draft runs the same checks a stored route does.
    /// </summary>
    /// <param name="request">The route request body.</param>
    /// <param name="existingRouteId">Optional ID of the route being edited. When provided, this ID is excluded from conflict detection.</param>
    public static RouteMappingResult<RouteValidationInput> ToValidationInput(
        ApiDtos.CreateRouteRequest request,
        RouteId? existingRouteId = null)
    {
        var mapping = MapCommon(
            request.Method,
            request.UpstreamPath,
            request.ServiceId,
            request.DownstreamTargets,
            request.Host);
        if (!mapping.Success) return RouteMappingResult<RouteValidationInput>.Failed(mapping.Errors);

        var features = new List<string>();
        var authentication = BuildAuthentication(request.AuthenticationOptions, mapping.Errors);
        var authorization = BuildAuthorization(request.AuthorizationOptions, mapping.Errors);
        var rateLimit = BuildRateLimit(request.RateLimitOptions, mapping.Errors);
        var qos = BuildQoS(request.QoSOptions, mapping.Errors);
        var cache = BuildCache(request.CacheOptions, mapping.Errors);
        var loadBalancer = BuildLoadBalancer(request.LoadBalancerOptions, mapping.Errors);
        var headers = BuildTransformations(request.HeaderTransformations, "headerTransformations", HeaderTransform.Create, HeaderOptions.Create, mapping.Errors);
        var claims = BuildTransformations(request.ClaimTransformations, "claimTransformations", ClaimTransform.Create, ClaimOptions.Create, mapping.Errors);
        var query = BuildTransformations(request.QueryTransformations, "queryTransformations", QueryTransform.Create, QueryOptions.Create, mapping.Errors);
        var downstreamMethod = BuildDownstreamMethod(request.DownstreamMethod, mapping.Errors);
        var downstreamTemplate = BuildDownstreamTemplate(request.DownstreamPathTemplate, mapping.Errors);
        var httpClientOptions = BuildHttpClientOptions(request.HttpClientOptions, mapping.Errors);

        if (authentication is not null) features.Add("authentication");
        if (authorization is not null) features.Add("authorization");
        if (rateLimit is not null) features.Add("rate-limiting");
        if (qos is not null) features.Add("qos");
        if (cache is not null) features.Add("caching");
        if (loadBalancer is not null) features.Add("load-balancing");
        if (headers is not null) features.Add("header-transformation");
        if (claims is not null) features.Add("claim-transformation");
        if (query is not null) features.Add("query-string-transformation");

        if (mapping.Errors.Count > 0)
        {
            return RouteMappingResult<RouteValidationInput>.Failed(mapping.Errors);
        }

        var configuration = new RouteConfiguration
        {
            // Validation builds the same route-scoped plugin contribution
            // context as publication, so the draft needs a temporary identity.
            // This ID is never persisted and is not used for conflict exclusion.
            Id = RouteId.New(),
            Host = request.Host,
            // Draft validation must carry the operator-facing Route key as well
            // as the derived RouteKey used for conflict detection. Without this,
            // RouteValidator sees FriendlyKey as null and reports a false
            // ROUTE_KEY_REQUIRED error even when the request contains a key.
            FriendlyKey = request.Key?.Trim(),
            Method = mapping.Value!.Method,
            UpstreamPath = mapping.Value.UpstreamPath,
            ServiceId = mapping.Value.ServiceId,
            DownstreamTargets = mapping.Value.DownstreamTargets,
            AuthenticationOptions = authentication,
            AuthorizationOptions = authorization,
            RateLimitOptions = rateLimit,
            QoSOptions = qos,
            CacheOptions = cache,
            LoadBalancerOptions = loadBalancer,
            HeaderOptions = headers,
            ClaimOptions = claims,
            QueryOptions = query,
            DownstreamMethod = downstreamMethod,
            DownstreamTemplate = downstreamTemplate,
            DownstreamHttpVersion = request.DownstreamHttpVersion,
            DownstreamHttpVersionPolicy = request.DownstreamHttpVersionPolicy,
            DangerousAcceptAnyServerCertificateValidator = request.AcceptAnyServerCertificate,
            DelegatingHandlers = request.DelegatingHandlers,
            HttpClientOptions = httpClientOptions,
            TimeoutSeconds = request.TimeoutSeconds,
            Priority = request.Priority,
            RouteIsCaseSensitive = request.RouteIsCaseSensitive,
            PluginBindings = BuildPluginBindings(request.PluginBindings, mapping.Errors)
        };

        return RouteMappingResult<RouteValidationInput>.Ok(new RouteValidationInput(
            configuration,
            mapping.Value!.Key,
            existingRouteId,
            features));
    }

    /// <summary>
    /// The fields both entry points need, mapped once.
    /// </summary>
    private static RouteMappingResult<CommonFields> MapCommon(
        string method,
        string upstreamPathValue,
        string serviceIdValue,
        IReadOnlyList<ApiDtos.DownstreamTargetRequest>? requestTargets,
        string? host)
    {
        var errors = new List<RouteValidationError>();
        var targets = new List<DownstreamTarget>();

        DomainHttpMethod? parsedMethod = null;
        try
        {
            parsedMethod = DomainHttpMethod.Parse(method);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("method", "INVALID_METHOD", ex.Message));
        }

        UpstreamPath? upstreamPath = null;
        try
        {
            upstreamPath = UpstreamPath.From(upstreamPathValue);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("upstreamPath", "INVALID_UPSTREAM_PATH", ex.Message));
        }

        ServiceId? serviceId = null;
        try
        {
            serviceId = ServiceId.From(serviceIdValue);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("serviceId", "INVALID_SERVICE_ID", ex.Message));
        }

        for (var index = 0; index < (requestTargets?.Count ?? 0); index++)
        {
            var target = requestTargets![index];
            try
            {
                targets.Add(DownstreamTarget.Create(target.Scheme, target.Host, target.Port, target.Path));
            }
            catch (Exception ex)
            {
                // Indexed, so the wizard can point at the offending target row.
                errors.Add(new RouteValidationError(
                    $"downstreamTargets[{index}]",
                    "INVALID_TARGET",
                    ex.Message));
            }
        }

        // Conflicts are detected on the derived signature, not the friendly
        // key: this is the same value Route.RouteKey exposes, so a draft
        // conflicts with exactly the routes a saved one would.
        var key = parsedMethod is not null && upstreamPath is not null
            ? RouteKey.Create(parsedMethod, upstreamPath, host)
            : null;

        if (key is null)
        {
            errors.Add(new RouteValidationError(
                "upstreamPath",
                "INCOMPLETE_ROUTE",
                "A method and an upstream path are required to identify the route"));
        }

        var fields = new CommonFields(parsedMethod!, upstreamPath!, serviceId!, key!, targets);

        return errors.Count > 0
            ? RouteMappingResult<CommonFields>.Failed(errors)
            : RouteMappingResult<CommonFields>.Ok(fields);
    }

    private static AuthenticationOptions? BuildAuthentication(
        ApiDtos.AuthenticationOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        try
        {
            return AuthenticationOptions.Create(
                request.AuthenticationProviderKey,
                null,
                new Dictionary<string, string>
                {
                    ["scopes"] = string.Join(
                        ",",
                        request.AllowedScopes ?? new List<string>())
                });
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError(
                "authenticationOptions.allowedScopes",
                "INVALID_AUTHENTICATION",
                ex.Message));
            return null;
        }
    }

    private static RateLimitOptions? BuildRateLimit(
        ApiDtos.RateLimitOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        try
        {
            return RateLimitOptions.Create(request.Limit, request.Period);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("rateLimitOptions", "INVALID_RATE_LIMIT", ex.Message));
            return null;
        }
    }

    /// <summary>
    /// Turns Plugin binding requests into route bindings. Invalid or duplicate
    /// Plugin IDs are reported against their request field rather than being
    /// dropped, so a malformed binding cannot reach the aggregate unnoticed.
    /// </summary>
    private static IReadOnlyList<PluginBinding> BuildPluginBindings(
        IReadOnlyList<ApiDtos.PluginBindingRequest>? requests,
        List<RouteValidationError> errors)
    {
        if (requests == null) return Array.Empty<PluginBinding>();

        var bindings = new List<PluginBinding>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            var field = $"pluginBindings[{index}].pluginId";

            if (request is null || string.IsNullOrWhiteSpace(request.PluginId))
            {
                errors.Add(new RouteValidationError(
                    field,
                    "INVALID_PLUGIN_BINDING",
                    "A Plugin binding must name a Plugin."));
                continue;
            }

            PluginId pluginId;
            try
            {
                pluginId = PluginId.From(request.PluginId);
            }
            catch (Exception ex)
            {
                errors.Add(new RouteValidationError(
                    field,
                    "INVALID_PLUGIN_ID",
                    ex.Message));
                continue;
            }

            if (!seen.Add(pluginId.Value))
            {
                errors.Add(new RouteValidationError(
                    field,
                    "DUPLICATE_PLUGIN_BINDING",
                    $"Plugin '{pluginId.Value}' is bound more than once."));
                continue;
            }

            PluginActivation activation;
            if (string.IsNullOrWhiteSpace(request.Activation))
            {
                activation = PluginActivation.Inherit;
            }
            else if (!Enum.TryParse<PluginActivation>(request.Activation, ignoreCase: true, out activation) ||
                     !Enum.IsDefined(activation))
            {
                errors.Add(new RouteValidationError(
                    $"{field}.activation",
                    "INVALID_ACTIVATION_STATE",
                    $"Activation '{request.Activation}' is not supported."));
                continue;
            }

            bindings.Add(new PluginBinding(
                pluginId,
                request.Required,
                string.IsNullOrWhiteSpace(request.Configuration)
                    ? null
                    : request.Configuration,
                activation));
        }

        return bindings;
    }

    private static QoSOptions? BuildQoS(
        ApiDtos.QoSOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        try
        {
            return QoSOptions.Create(
                request.TimeoutSeconds,
                circuitBreakerTimeoutSeconds: request.CircuitBreakerTimeoutSeconds);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("qosOptions", "INVALID_QOS", ex.Message));
            return null;
        }
    }

    private static CacheOptions? BuildCache(
        ApiDtos.CacheOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        try
        {
            return CacheOptions.Create(request.TtlSeconds);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("cacheOptions", "INVALID_CACHE", ex.Message));
            return null;
        }
    }

    private static LoadBalancerOptions? BuildLoadBalancer(
        ApiDtos.LoadBalancerOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        try
        {
            return LoadBalancerOptions.Create(request.Algorithm);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("loadBalancerOptions", "INVALID_LOAD_BALANCER", ex.Message));
            return null;
        }
    }

    /// <summary>
    /// Parses the downstream path template, which arrives as a string.
    /// </summary>
    /// <remarks>
    /// A malformed placeholder is a field error here rather than a thrown
    /// exception, so the wizard can send the operator back to the field.
    /// </remarks>
    private static DownstreamPathTemplate? BuildDownstreamTemplate(
        string? value,
        List<RouteValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        try
        {
            return DownstreamPathTemplate.From(value);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("downstreamPathTemplate", "INVALID_DOWNSTREAM_PATH_TEMPLATE", ex.Message));
            return null;
        }
    }

    /// <summary>
    /// Parses the downstream verb, which arrives as a string.
    /// </summary>
    /// <remarks>
    /// Ocelot models the downstream verb as one string rather than a list, the
    /// opposite of the upstream one, so a list is refused rather than collapsed.
    /// </remarks>
    private static DomainHttpMethod? BuildDownstreamMethod(
        string? value,
        List<RouteValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        try
        {
            return DomainHttpMethod.Parse(value);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("downstreamMethod", "INVALID_METHOD", ex.Message));
            return null;
        }
    }

    private static HttpClientOptions? BuildHttpClientOptions(
        ApiDtos.HttpClientOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        try
        {
            return HttpClientOptions.Create(
                request.AllowAutoRedirect,
                request.MaxConnectionsPerServer,
                request.PooledConnectionLifetimeSeconds,
                request.UseCookieContainer,
                request.UseProxy,
                request.UseTracing);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("httpClientOptions", "INVALID_HTTP_CLIENT_OPTIONS", ex.Message));
            return null;
        }
    }

    private static AuthorizationOptions? BuildAuthorization(
        ApiDtos.AuthorizationOptionsRequest? request,
        List<RouteValidationError> errors)
    {
        if (request is null) return null;

        var hasUnsupportedOptions = false;
        if (request.Policies is { Count: > 0 })
        {
            hasUnsupportedOptions = true;
            errors.Add(new RouteValidationError(
                "authorizationOptions.policies",
                "UNSUPPORTED_OCELOT_FEATURE",
                "Ocelot 20 Route configuration does not support authorization policies. Use Route Claims Requirements instead."));
        }

        if (request.Scopes is { Count: > 0 })
        {
            hasUnsupportedOptions = true;
            errors.Add(new RouteValidationError(
                "authorizationOptions.scopes",
                "UNSUPPORTED_OCELOT_FEATURE",
                "Ocelot 20 Route configuration does not support a separate authorization scopes block. Configure AllowedScopes under AuthenticationOptions."));
        }

        if (hasUnsupportedOptions) return null;

        try
        {
            return AuthorizationOptions.Create(requirements: request.Requirements);
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError("authorizationOptions", "INVALID_AUTHORIZATION", ex.Message));
            return null;
        }
    }

    /// <summary>
    /// Builds one of the three transformation blocks.
    /// </summary>
    /// <remarks>
    /// Headers, claims and query strings share a shape and differ only in the
    /// domain type they produce, so one implementation serves all three.
    /// </remarks>
    private static TOptions? BuildTransformations<TOptions, TTransform>(
        ApiDtos.TransformationsRequest? request,
        string field,
        Func<string, string, TTransform> makeTransform,
        Func<List<TTransform>?, List<string>?, List<TTransform>?, TOptions> build,
        List<RouteValidationError> errors)
        where TOptions : class
    {
        if (request is null) return null;

        try
        {
            List<TTransform>? Add() =>
                request.Add?.Select(entry => makeTransform(entry.Key, entry.Value)).ToList();

            List<TTransform>? Transform() =>
                request.Transform?.Select(entry => makeTransform(entry.Key, entry.Value)).ToList();

            return build(Add(), request.Remove, Transform());
        }
        catch (Exception ex)
        {
            errors.Add(new RouteValidationError(field, "INVALID_TRANSFORMATIONS", ex.Message));
            return null;
        }
    }

    private sealed record CommonFields(
        DomainHttpMethod Method,
        UpstreamPath UpstreamPath,
        ServiceId ServiceId,
        RouteKey Key,
        IReadOnlyList<DownstreamTarget> DownstreamTargets);
}
