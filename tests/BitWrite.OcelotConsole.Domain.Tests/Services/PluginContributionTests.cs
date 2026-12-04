using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Xunit;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;

namespace BitWrite.OcelotConsole.Domain.Tests.Services;

/// <summary>
/// The configuration builder emits contributions resolved by the host for a
/// route, falling back to the route's own settings when none are present.
/// </summary>
public class PluginContributionTests
{
    [Fact]
    public void BuildConfiguration_ShouldUseContribution()
    {
        var route = RouteWithBinding(routeRateLimit: null);
        var contributions = ContributionsFor(
            route.Id,
            new OcelotRateLimitOptions
            {
                EnableRateLimiting = true,
                Limit = 7,
                Period = "Hour"
            });

        var emitted = Build(route, contributions);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(7);
        emitted.RateLimitOptions.Period.Should().Be("Hour");
    }

    [Fact]
    public void BuildConfiguration_ShouldPreferContributionOverRouteSettings()
    {
        var route = RouteWithBinding(routeRateLimit: RateLimitOptions.Create(5, "Minute"));
        var contributions = ContributionsFor(
            route.Id,
            new OcelotRateLimitOptions
            {
                EnableRateLimiting = true,
                Limit = 9,
                Period = "Second"
            });

        var emitted = Build(route, contributions);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(9);
        emitted.RateLimitOptions.Period.Should().Be("Second");
    }

    [Fact]
    public void BuildConfiguration_ShouldUseRouteSettings_WhenNoContributionExists()
    {
        var route = RouteWithBinding(routeRateLimit: RateLimitOptions.Create(5, "Minute"));

        var emitted = Build(route, contributions: null);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(5);
        emitted.RateLimitOptions.Period.Should().Be("Minute");
    }

    [Fact]
    public void BuildConfiguration_ShouldIgnoreContributionForAnotherRoute()
    {
        var route = RouteWithBinding(routeRateLimit: null);
        var contributions = ContributionsFor(
            RouteId.New(),
            new OcelotRateLimitOptions
            {
                EnableRateLimiting = true,
                Limit = 7,
                Period = "Hour"
            });

        var emitted = Build(route, contributions);

        emitted.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void BuildConfiguration_ShouldApplyExtensibleRouteSettings()
    {
        var route = RouteWithBinding(routeRateLimit: null);
        var contributions = new Dictionary<RouteId, ConfigurationContributions>
        {
            [route.Id] = new ConfigurationContributions
            {
                QoSOptions = new OcelotQoSOptions
                {
                    TimeoutValue = 10,
                    DurationOfBreak = 20
                },
                FileCacheOptions = new OcelotFileCacheOptions { TtlSeconds = 30 },
                LoadBalancerOptions = new OcelotLoadBalancerOptions { Type = "LeastConnection" },
                HttpHandlerOptions = new OcelotHttpHandlerOptions { MaxConnectionsPerServer = 50 },
                Timeout = 45
            }
        };

        var emitted = Build(route, contributions);

        emitted.QoSOptions.Should().BeEquivalentTo(new OcelotQoSOptions
        {
            TimeoutValue = 10,
            DurationOfBreak = 20
        });
        emitted.FileCacheOptions!.TtlSeconds.Should().Be(30);
        emitted.LoadBalancerOptions!.Type.Should().Be("LeastConnection");
        emitted.HttpHandlerOptions!.MaxConnectionsPerServer.Should().Be(50);
        emitted.Timeout.Should().Be(45);
    }

    [Fact]
    public void BuildConfiguration_ShouldApplyGlobalSettings()
    {
        var route = RouteWithBinding(routeRateLimit: null);
        var globalContributions = new ConfigurationContributions
        {
            BaseUrl = "https://gateway.example",
            RequestIdKey = "X-Trace-Id"
        };

        var emitted = BuildConfiguration(route, contributions: null, globalContributions);

        emitted.GlobalConfiguration.BaseUrl.Should().Be("https://gateway.example");
        emitted.GlobalConfiguration.RequestIdKey.Should().Be("X-Trace-Id");
    }

    [Fact]
    public void BuildConfiguration_ShouldIgnoreEmptyContribution()
    {
        var route = RouteWithBinding(routeRateLimit: null);
        var contributions = new Dictionary<RouteId, ConfigurationContributions>
        {
            [route.Id] = new ConfigurationContributions()
        };

        var emitted = Build(route, contributions);

        emitted.RateLimitOptions.Should().BeNull();
    }

    private static RouteConfiguration RouteWithBinding(RateLimitOptions? routeRateLimit) =>
        new()
        {
            Id = RouteId.New(),
            Method = HttpMethod.Get,
            UpstreamPath = UpstreamPath.From("/api/orders"),
            ServiceId = ServiceId.New(),
            DownstreamTargets = new List<DownstreamTarget>
            {
                DownstreamTarget.Create("http", "localhost", 5001)
            },
            RateLimitOptions = routeRateLimit,
            CapabilityBindings = new List<CapabilityBinding>
            {
                new(CapabilityId.From("plugin-rate-limiting"), true, null)
            }
        };

    private static IReadOnlyDictionary<RouteId, ConfigurationContributions> ContributionsFor(
        RouteId routeId,
        OcelotRateLimitOptions rateLimitOptions) =>
        new Dictionary<RouteId, ConfigurationContributions>
        {
            [routeId] = new ConfigurationContributions
            {
                RateLimitOptions = rateLimitOptions
            }
        };

    private static OcelotRouteConfiguration Build(
        RouteConfiguration route,
        IReadOnlyDictionary<RouteId, ConfigurationContributions>? contributions) =>
        BuildConfiguration(route, contributions, globalContributions: null).Routes.Single();

    private static OcelotConfiguration BuildConfiguration(
        RouteConfiguration route,
        IReadOnlyDictionary<RouteId, ConfigurationContributions>? contributions,
        ConfigurationContributions? globalContributions) =>
        new ConfigurationBuilder(new ConfigurationCanonicalizer())
            .BuildConfiguration(
                new List<RouteConfiguration> { route },
                new MinimalGlobalConfig(),
                ConfigurationBuilder.BaselineVersion,
                contributions,
                globalContributions);
}
