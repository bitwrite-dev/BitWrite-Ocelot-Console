using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Infrastructure.Adapters;

internal static class OcelotContributionMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly IReadOnlyDictionary<string, string> PeriodMappings =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Second"] = "1s",
            ["Minute"] = "1m",
            ["Hour"] = "1h",
            ["Day"] = "1d"
        };

    private static readonly IReadOnlyDictionary<string, Mapping> Mappings =
        new Dictionary<string, Mapping>(StringComparer.Ordinal)
        {
            ["bitwrite.rate-limiting"] = new(ConfigurationScope.Route, ApplyRateLimiting),
            ["ocelot.route.qos"] = new(ConfigurationScope.Route, ApplyQoS),
            ["ocelot.route.cache"] = new(ConfigurationScope.Route, ApplyCache),
            ["ocelot.route.load-balancer"] = new(ConfigurationScope.Route, ApplyLoadBalancer),
            ["ocelot.route.http-handler"] = new(ConfigurationScope.Route, ApplyHttpHandler),
            ["ocelot.route.timeout"] = new(ConfigurationScope.Route, ApplyTimeout),
            ["ocelot.global.base-url"] = new(ConfigurationScope.Global, (target, value) => target.BaseUrl = RequireString(value, "baseUrl")),
            ["ocelot.global.request-id-key"] = new(ConfigurationScope.Global, (target, value) => target.RequestIdKey = RequireString(value, "requestIdKey"))
        };

    public static void Apply(
        ConfigurationContributions target,
        ConfigurationContribution contribution,
        ConfigurationScope scope)
    {
        if (!Mappings.TryGetValue(contribution.Key.Value, out var mapping))
        {
            throw new InvalidOperationException(
                $"Configuration contribution key '{contribution.Key.Value}' is not supported.");
        }

        if (mapping.Scope != scope)
        {
            throw new InvalidOperationException(
                $"Configuration contribution key '{contribution.Key.Value}' targets " +
                $"'{mapping.Scope}' and cannot be applied to '{scope}'.");
        }

        mapping.Apply(target, contribution.Value);
    }

    private static void ApplyRateLimiting(ConfigurationContributions target, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            !value.TryGetProperty("limit", out var limitElement) ||
            !limitElement.TryGetInt32(out var limit) ||
            limit <= 0 ||
            !value.TryGetProperty("period", out var periodElement) ||
            periodElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(periodElement.GetString()))
        {
            throw new InvalidOperationException(
                "Configuration contribution 'bitwrite.rate-limiting' must contain a positive " +
                "integer 'limit' and a non-empty 'period'.");
        }

        var period = periodElement.GetString()!;
        if (!PeriodMappings.TryGetValue(period, out var ocelotPeriod))
        {
            throw new NotExpressibleException(
                "rateLimitOptions.period",
                $"Ocelot 20.0.0 does not support period '{period}'. Use 1s, 1m, 1h, or 1d.");
        }

        target.RateLimitOptions = new OcelotRateLimitOptions
        {
            EnableRateLimiting = true,
            Limit = limit,
            Period = ocelotPeriod
        };
    }

    private static void ApplyQoS(ConfigurationContributions target, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            !TryGetPositiveInt(value, "timeoutValue", out var timeoutValue) ||
            !TryGetPositiveInt(value, "durationOfBreak", out var durationOfBreak))
        {
            throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.qos' must contain positive integers " +
                "'timeoutValue' and 'durationOfBreak'.");
        }

        const int MaxSecondsForMilliseconds = int.MaxValue / 1000;

        if (timeoutValue > MaxSecondsForMilliseconds)
        {
            throw new NotExpressibleException(
                "qosOptions.timeoutValue",
                $"Qos timeoutValue {timeoutValue} seconds would overflow Int32 milliseconds when converted by multiplying by 1000.");
        }

        if (durationOfBreak > MaxSecondsForMilliseconds)
        {
            throw new NotExpressibleException(
                "qosOptions.durationOfBreak",
                $"Qos durationOfBreak {durationOfBreak} seconds would overflow Int32 milliseconds when converted by multiplying by 1000.");
        }

        target.QoSOptions = new OcelotQoSOptions
        {
            TimeoutValue = timeoutValue * 1000,
            DurationOfBreak = durationOfBreak * 1000
        };
    }

    private static void ApplyCache(ConfigurationContributions target, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            !TryGetPositiveInt(value, "ttlSeconds", out var ttlSeconds))
        {
            throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.cache' must contain a positive " +
                "integer 'ttlSeconds'.");
        }

        target.FileCacheOptions = new OcelotFileCacheOptions { TtlSeconds = ttlSeconds };
    }

    private static void ApplyLoadBalancer(ConfigurationContributions target, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            !value.TryGetProperty("type", out var typeElement) ||
            typeElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(typeElement.GetString()))
        {
            throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.load-balancer' must contain a " +
                "non-empty 'type'.");
        }

        target.LoadBalancerOptions = new OcelotLoadBalancerOptions
        {
            Type = typeElement.GetString()!
        };
    }

    private static void ApplyHttpHandler(ConfigurationContributions target, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.http-handler' must be a JSON object.");
        }

        if (value.TryGetProperty("pooledConnectionLifetime", out _))
        {
            throw new NotExpressibleException(
                "httpHandlerOptions.pooledConnectionLifetime",
                "Ocelot 20.0.0 has no pooled connection lifetime property");
        }

        try
        {
            target.HttpHandlerOptions = JsonSerializer.Deserialize<OcelotHttpHandlerOptions>(
                value.GetRawText(),
                JsonOptions) ?? throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.http-handler' must be a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.http-handler' is not valid.",
                exception);
        }
    }

    private static void ApplyTimeout(ConfigurationContributions target, JsonElement value)
    {
        if (!value.TryGetInt32(out var timeout) || timeout <= 0)
        {
            throw new InvalidOperationException(
                "Configuration contribution 'ocelot.route.timeout' must be a positive integer.");
        }

        target.Timeout = timeout;
    }

    private static string RequireString(JsonElement value, string property)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new InvalidOperationException(
                $"Configuration contribution '{property}' must be a non-empty string.");
        }

        return value.GetString()!;
    }

    private static bool TryGetPositiveInt(JsonElement value, string property, out int result)
    {
        result = 0;
        return value.TryGetProperty(property, out var element) &&
            element.TryGetInt32(out result) &&
            result > 0;
    }

    private sealed record Mapping(
        ConfigurationScope Scope,
        Action<ConfigurationContributions, JsonElement> Apply);
}
