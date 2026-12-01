using BitWrite.OcelotConsole.Domain.Plugins;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public class PluginAssemblyLoaderTests
{
    [Fact]
    public void LoadFromAssembly_DiscoversRateLimitingPlugin()
    {
        var loader = new PluginAssemblyLoader();

        var plugins = loader.LoadFromAssembly(typeof(RateLimitingPlugin).Assembly.Location);

        plugins.Should().ContainSingle();
        var manifest = plugins.Single().Manifest;
        manifest.Id.Should().Be(RateLimitingPlugin.PluginId);
        manifest.Name.Should().Be("Rate Limiting");
        manifest.Version.Should().Be("1.0.0");
        manifest.Capabilities.Should().Contain(RateLimitingPlugin.CapabilityKey);
    }

    [Fact]
    public void ConfigureRoute_WithValidConfiguration_ContributesRateLimitOptions()
    {
        var contributions = new PluginRouteContributions();
        var context = new PluginRouteContext(
            new RouteConfiguration(),
            """{"limit":9,"period":"Minute"}""",
            contributions);

        new RateLimitingPlugin().ConfigureRoute(context);

        contributions.RateLimitOptions.Should().NotBeNull();
        contributions.RateLimitOptions!.EnableRateLimiting.Should().BeTrue();
        contributions.RateLimitOptions.Limit.Should().Be(9);
        contributions.RateLimitOptions.Period.Should().Be("Minute");
    }

    [Fact]
    public void ConfigureRoute_WithoutConfiguration_ContributesNothing()
    {
        var contributions = new PluginRouteContributions();
        var context = new PluginRouteContext(new RouteConfiguration(), null, contributions);

        new RateLimitingPlugin().ConfigureRoute(context);

        contributions.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void ConfigureRoute_WithInvalidConfiguration_ContributesNothing()
    {
        var contributions = new PluginRouteContributions();
        var context = new PluginRouteContext(new RouteConfiguration(), "not-json", contributions);

        new RateLimitingPlugin().ConfigureRoute(context);

        contributions.RateLimitOptions.Should().BeNull();
    }
}
