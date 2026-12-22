using BitWrite.OcelotConsole.Api.Middleware;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Middleware;

public sealed class PluginLegacyEndpointAttributeTests
{
    [Fact]
    public void Apply_EmitsDeprecationAndReplacementWithoutInventingSunset()
    {
        var context = Context();

        PluginLegacyEndpointAttribute.Apply(context, "/api/v1/plugin-registrations");

        context.Response.Headers["Deprecation"].ToString().Should().Be("true");
        context.Response.Headers.Link.ToString()
            .Should().Be("</api/v1/plugin-registrations>; rel=\"alternate\"");
        context.Response.Headers["Sunset"].ToString().Should().BeEmpty();
    }

    [Fact]
    public void Apply_EmitsConfiguredSunsetDate()
    {
        var context = Context(("Plugins:LegacyApi:SunsetUtc", "2026-12-31T00:00:00Z"));

        PluginLegacyEndpointAttribute.Apply(
            context,
            "/api/v1/plugin-registrations",
            DateTimeOffset.Parse("2026-06-01T00:00:00Z"));

        context.Response.Headers["Sunset"].ToString()
            .Should().Be("Thu, 31 Dec 2026 00:00:00 GMT");
    }

    [Theory]
    [InlineData(null, "2026-06-01T00:00:00Z", false)]
    [InlineData("not-a-date", "2026-06-01T00:00:00Z", false)]
    [InlineData("2027-01-01T00:00:00Z", "2026-06-01T00:00:00Z", false)]
    [InlineData("2026-06-01T00:00:00Z", "2026-06-01T00:00:00Z", true)]
    [InlineData("2026-05-31T23:59:59Z", "2026-06-01T00:00:00Z", true)]
    public void Apply_RetiresOnlyAtOrAfterAValidConfiguredSunset(
        string? sunset,
        string now,
        bool expected)
    {
        var context = Context(sunset is null
            ? []
            : [("Plugins:LegacyApi:SunsetUtc", sunset)]);

        var retired = PluginLegacyEndpointAttribute.Apply(
            context,
            "/api/v1/plugin-registrations",
            DateTimeOffset.Parse(now));

        retired.Should().Be(expected);
        context.Response.Headers["Deprecation"].ToString().Should().Be("true");
        if (sunset is "2026-05-31T23:59:59Z" or "2026-06-01T00:00:00Z" or "2027-01-01T00:00:00Z")
            context.Response.Headers["Sunset"].ToString().Should().NotBeEmpty();
        else
            context.Response.Headers["Sunset"].ToString().Should().BeEmpty();
    }

    private static DefaultHttpContext Context(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .BuildServiceProvider();

        return new DefaultHttpContext { RequestServices = services };
    }
}
