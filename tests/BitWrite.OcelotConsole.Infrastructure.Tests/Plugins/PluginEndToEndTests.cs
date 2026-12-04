using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using FluentAssertions;
using Xunit;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

/// <summary>
/// Loads the real RateLimiting plugin through the loader and drives it through
/// the configuration builder adapter, proving the whole chain works end to end.
/// </summary>
public class PluginEndToEndTests
{
    private const string PluginIdValue = "plugin-rate-limiting";

    [Fact]
    public void LoadedPlugin_DrivesTheGeneratedRateLimit()
    {
        var catalog = LoadCatalog();

        var emitted = Build(
            catalog,
            pluginConfiguration: """{"limit":42,"period":"Hour"}""",
            routeOverride: null);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.EnableRateLimiting.Should().BeTrue();
        emitted.RateLimitOptions.Limit.Should().Be(42);
        emitted.RateLimitOptions.Period.Should().Be("Hour");
    }

    [Fact]
    public void RouteOverride_WinsOverThePluginConfiguration()
    {
        var catalog = LoadCatalog();

        var emitted = Build(
            catalog,
            pluginConfiguration: """{"limit":100,"period":"Minute"}""",
            routeOverride: """{"limit":3,"period":"Second"}""");

        emitted.RateLimitOptions!.Limit.Should().Be(3);
        emitted.RateLimitOptions.Period.Should().Be("Second");
    }

    private static ConfigurationPluginCatalog LoadCatalog() =>
        new(new ConfigurationPluginAssemblyLoader()
            .DiscoverFromAssembly(typeof(RateLimitingPlugin).Assembly.Location));

    private static OcelotRouteConfiguration Build(
        ConfigurationPluginCatalog catalog,
        string pluginConfiguration,
        string? routeOverride)
    {
        var route = new RouteConfiguration
        {
            Id = RouteId.New(),
            Method = HttpMethod.Get,
            UpstreamPath = UpstreamPath.From("/api/orders"),
            ServiceId = ServiceId.New(),
            DownstreamTargets = new List<DownstreamTarget>
            {
                DownstreamTarget.Create("http", "localhost", 5001)
            },
            PluginBindings = new List<PluginBinding>
            {
                new(PluginId.From(PluginIdValue), routeOverride)
            }
        };

        var installed = PluginAggregate.Install(
            PluginIdValue,
            "Rate Limiting",
            "1.0.0",
            configuration: pluginConfiguration);

        var adapter = new ConfigurationBuilderAdapter(
            new ConfigurationBuilder(new ConfigurationCanonicalizer()),
            catalog);

        return adapter
            .BuildConfiguration(
                new List<RouteConfiguration> { route },
                new MinimalGlobalConfig(),
                ConfigurationBuilder.BaselineVersion,
                new List<PluginAggregate> { installed })
            .Routes.Single();
    }
}
