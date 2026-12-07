using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Xunit;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Domain.Tests.Services;

public sealed class ConfigurationBuilderAuthenticationTests
{
    private static readonly ConfigurationCanonicalizer Canonicalizer = new();

    [Fact]
    public void AuthenticationScheme_IsEmittedAsRouteProviderKey()
    {
        var built = Build(NewRoute(
            authentication: AuthenticationOptions.Create("runtime-scheme"),
            authorization: null));

        built.Routes.Single().AuthenticationOptions!.AuthenticationProviderKey
            .Should().Be("runtime-scheme");
    }

    [Fact]
    public void ClaimsRequirement_IsEmittedAsFlatDictionary()
    {
        var built = Build(NewRoute(
            authentication: AuthenticationOptions.Create("runtime-scheme"),
            authorization: AuthorizationOptions.Create(
                requirements: new Dictionary<string, string>
                {
                    ["role"] = "admin",
                    ["permission"] = "users.read",
                })));

        built.Routes.Single().RouteClaimsRequirement.Should().Equal(
            new Dictionary<string, string>
            {
                ["role"] = "admin",
                ["permission"] = "users.read",
            });
    }

    [Fact]
    public void ClaimsRequirement_WithoutAuthenticationScheme_IsRejected()
    {
        var route = NewRoute(
            authentication: null,
            authorization: AuthorizationOptions.Create(
                requirements: new Dictionary<string, string> { ["role"] = "admin" }));

        Action act = () => Build(route);

        act.Should().Throw<NotExpressibleException>();
    }

    [Fact]
    public void CanonicalizedSnapshot_PreservesProviderKeyAndFlatClaims()
    {
        var content = Canonicalizer.CanonicalizeJson(Build(NewRoute(
            authentication: AuthenticationOptions.Create("runtime-scheme"),
            authorization: AuthorizationOptions.Create(
                requirements: new Dictionary<string, string> { ["role"] = "admin" }))));

        content.Should().Contain("authenticationProviderKey").And.Contain("runtime-scheme");
        content.Should().Contain("\"routeClaimsRequirement\":{\"role\":\"admin\"}");
        content.Should().NotContain("\"Claims\":");
    }

    private static OcelotConfiguration Build(RouteConfiguration route) =>
        new ConfigurationBuilder(Canonicalizer).BuildConfiguration(
            new[] { route },
            new GlobalConfiguration
            {
                BaseUrl = "http://localhost:5000",
                RequestIdKey = "X-Request-Id",
            },
            OcelotVersion.V20_0);

    private static RouteConfiguration NewRoute(
        AuthenticationOptions? authentication,
        AuthorizationOptions? authorization) =>
        new()
        {
            Id = RouteId.New(),
            FriendlyKey = "orders",
            Method = HttpMethod.Get,
            UpstreamPath = UpstreamPath.From("/api/orders"),
            DownstreamTemplate = DownstreamPathTemplate.From("/api/orders"),
            DownstreamTargets = new[]
            {
                DownstreamTarget.Create("http", "127.0.0.1", 5099, "/api/orders"),
            },
            AuthenticationOptions = authentication,
            AuthorizationOptions = authorization,
        };
}
