using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Domain.Tests.Aggregates;

/// <summary>
/// Route.Key is the stable technical identity used by Ocelot and Plugin
/// dispatch. It is required, separate from Route.Id, and emitted verbatim as
/// the Ocelot FileRoute.Key.
/// </summary>
public class RouteKeyInvariantTests
{
    private static readonly List<DownstreamTarget> Targets =
    [
        DownstreamTarget.Create("http", "localhost", 5001)
    ];

    [Fact]
    public void Create_StoresTheKey()
    {
        var route = Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, "orders");

        route.Key.Should().Be("orders");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsMissingKey(string? key)
    {
        var act = () => Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, key!);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("INVALID_ROUTE_KEY");
    }

    [Fact]
    public void Create_TrimsTheKey()
    {
        var route = Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, "  orders  ");

        route.Key.Should().Be("orders");
    }

    [Fact]
    public void UpdateKey_RejectsMissingKey()
    {
        var route = Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, "orders");

        var act = () => route.UpdateKey(" ");

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("INVALID_ROUTE_KEY");
        route.Key.Should().Be("orders");
    }

    [Fact]
    public void Replace_RejectsMissingKey()
    {
        var route = Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, "orders");

        var act = () => route.Replace(
            route.Method,
            route.UpstreamPath,
            route.ServiceId,
            route.DownstreamTargets,
            key: null,
            host: null,
            authenticationOptions: null,
            rateLimitOptions: null,
            qosOptions: null,
            cacheOptions: null,
            loadBalancerOptions: null);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("INVALID_ROUTE_KEY");
    }

    [Fact]
    public void Reconstitute_RejectsMissingKey()
    {
        var act = () => Route.Reconstitute(
            RouteId.New(),
            HttpMethod.Get,
            UpstreamPath.From("/api"),
            ServiceId.New(),
            Targets,
            isEnabled: true,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("INVALID_ROUTE_KEY");
    }

    [Fact]
    public void IdAndKeyAreIndependentIdentities()
    {
        var first = Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, "shared-key");
        var second = Route.Create(HttpMethod.Get, UpstreamPath.From("/api"), ServiceId.New(), Targets, "shared-key");

        // Route.Id is the internal entity identity and is minted independently.
        first.Id.Should().NotBe(second.Id);
        first.Key.Should().Be(second.Key);

        var mintedId = first.Id;
        first.UpdateKey("renamed");
        first.Id.Should().Be(mintedId);
        first.Key.Should().Be("renamed");
    }

    [Fact]
    public void GeneratedOcelotConfigurationCarriesEachRouteKey()
    {
        var builder = new ConfigurationBuilder(new ConfigurationCanonicalizer());
        var serviceId = ServiceId.New();

        var first = Route.Create(HttpMethod.Get, UpstreamPath.From("/first"), serviceId, Targets, "route-one");
        var second = Route.Create(HttpMethod.Post, UpstreamPath.From("/second"), serviceId, Targets, "route-two");

        var emitted = builder.BuildConfiguration(
            new[] { ToConfiguration(first), ToConfiguration(second) },
            new GlobalConfiguration { BaseUrl = "", RequestIdKey = "" },
            ConfigurationBuilder.BaselineVersion);

        emitted.Routes.Should().HaveCount(2);
        emitted.Routes.Select(route => route.Key)
            .Should().BeEquivalentTo("route-one", "route-two");
        emitted.Routes.Should().OnlyContain(route => route.Key != null);
    }

    private static RouteConfiguration ToConfiguration(Route route) => new()
    {
        Id = route.Id,
        Host = route.Host,
        FriendlyKey = route.Key,
        Method = route.Method,
        UpstreamPath = route.UpstreamPath,
        ServiceId = route.ServiceId,
        DownstreamTargets = route.DownstreamTargets,
    };
}
