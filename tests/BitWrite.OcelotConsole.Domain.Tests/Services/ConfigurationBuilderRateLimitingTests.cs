using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using FluentAssertions;
using Xunit;
using ManagementGlobalConfiguration = BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.GlobalConfiguration;
using RateLimitConfig = BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.RateLimitConfig;

namespace BitWrite.OcelotConsole.Domain.Tests.Services;

public sealed class ConfigurationBuilderRateLimitingTests
{
    [Fact]
    public void GlobalRateLimitOptions_AreEmittedUsingOcelot20NamesAndValues()
    {
        var managementConfiguration = ManagementGlobalConfiguration.Create();
        managementConfiguration.SetRateLimit(new RateLimitConfig
        {
            DisableRateLimitHeaders = true,
            QuotaExceededMessage = "Too many requests",
            HttpStatusCode = 429,
            ClientIdHeader = "X-Client-Id"
        });

        var configuration = new ConfigurationBuilder(new ConfigurationCanonicalizer())
            .BuildConfiguration(
                Array.Empty<RouteConfiguration>(),
                new BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration
                {
                    BaseUrl = managementConfiguration.BaseUrl,
                    RequestIdKey = managementConfiguration.RequestIdKey,
                    DownstreamScheme = managementConfiguration.DownstreamScheme,
                    RateLimit = managementConfiguration.RateLimit
                },
                OcelotVersion.V20_0);

        configuration.GlobalConfiguration.DownstreamScheme.Should().Be("http");
        configuration.GlobalConfiguration.RateLimitOptions.Should().NotBeNull();
        configuration.GlobalConfiguration.RateLimitOptions!.DisableRateLimitHeaders.Should().BeTrue();
        configuration.GlobalConfiguration.RateLimitOptions.QuotaExceededMessage.Should().Be("Too many requests");
        configuration.GlobalConfiguration.RateLimitOptions.HttpStatusCode.Should().Be(429);
        configuration.GlobalConfiguration.RateLimitOptions.ClientIdHeader.Should().Be("X-Client-Id");

        var json = new ConfigurationCanonicalizer().CanonicalizeJson(configuration);
        json.Should().Contain("\"rateLimitOptions\"")
            .And.Contain("\"disableRateLimitHeaders\":true")
            .And.Contain("\"quotaExceededMessage\":\"Too many requests\"")
            .And.Contain("\"httpStatusCode\":429")
            .And.Contain("\"clientIdHeader\":\"X-Client-Id\"")
            .And.NotContain("\"enableRateLimiting\"");
    }

    [Fact]
    public void GlobalRateLimitOptions_UseOcelot20DefaultsWhenOptionalValuesAreOmitted()
    {
        var configuration = new ConfigurationBuilder(new ConfigurationCanonicalizer())
            .BuildConfiguration(
                Array.Empty<RouteConfiguration>(),
                new BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration
                {
                    RateLimit = new RateLimitConfig()
                },
                OcelotVersion.V20_0);

        configuration.GlobalConfiguration.RateLimitOptions.Should().NotBeNull();
        configuration.GlobalConfiguration.RateLimitOptions!.HttpStatusCode.Should().Be(429);
        configuration.GlobalConfiguration.RateLimitOptions.ClientIdHeader.Should().Be("ClientId");
        configuration.GlobalConfiguration.RateLimitOptions.DisableRateLimitHeaders.Should().BeFalse();
    }
}


public sealed class ConfigurationBuilderDownstreamSchemeTests
{
    [Theory]
    [InlineData("http")]
    [InlineData("https")]
    [InlineData("grpc")]
    [InlineData("grpcs")]
    public void GlobalDownstreamScheme_IsEmittedToOcelotGlobalConfiguration(string scheme)
    {
        var configuration = new ConfigurationBuilder(new ConfigurationCanonicalizer())
            .BuildConfiguration(
                Array.Empty<RouteConfiguration>(),
                new BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration
                {
                    DownstreamScheme = scheme
                },
                OcelotVersion.V20_0);

        configuration.GlobalConfiguration.DownstreamScheme.Should().Be(scheme);
        new ConfigurationCanonicalizer().CanonicalizeJson(configuration)
            .Should().Contain($"\"downstreamScheme\":\"{scheme}\"");
    }
}
