using System.Text.Json;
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
    public void LoadedPlugin_EmitsOcelot18RateLimitJson()
    {
        var catalog = LoadCatalog();

        var emitted = Build(
            catalog,
            pluginConfiguration: """{"limit":42,"period":"Hour"}""",
            routeOverride: null);

        var configuration = new OcelotConfiguration
        {
            Routes = new List<OcelotRouteConfiguration> { emitted }
        };
        var json = new ConfigurationCanonicalizer().CanonicalizeJson(configuration);

        using var document = JsonDocument.Parse(json);
        var rateLimit = document.RootElement
            .GetProperty("routes")[0]
            .GetProperty("rateLimitOptions");

        rateLimit.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo("enableRateLimiting", "period", "limit");
        rateLimit.GetProperty("enableRateLimiting").GetBoolean().Should().BeTrue();
        rateLimit.GetProperty("period").GetString().Should().Be("Hour");
        rateLimit.GetProperty("limit").GetInt32().Should().Be(42);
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

    [Fact]
    public void OptionalPluginWithoutConfiguration_UsesPluginDefault()
    {
        var catalog = LoadCatalog();

        var emitted = Build(
            catalog,
            pluginConfiguration: string.Empty,
            routeOverride: null);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(100);
        emitted.RateLimitOptions.Period.Should().Be("Minute");
    }

    [Fact]
    public void OptionalPluginWithInvalidSuppliedConfiguration_IsRejected()
    {
        var catalog = LoadCatalog();

        var act = () => Build(
            catalog,
            pluginConfiguration: "{}",
            routeOverride: null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*plugin.configuration.value.invalid*configuration/limit*");
    }

    [Fact]
    public void InvalidJsonConfiguration_IsRejectedBeforeBuildingTheSnapshot()
    {
        var catalog = LoadCatalog();

        var act = () => Build(
            catalog,
            pluginConfiguration: "{not-json",
            routeOverride: null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Configuration JSON is not valid*");
    }

    [Fact]
    public void InvalidPluginConfiguration_IsRejectedBeforeBuildingTheSnapshot()
    {
        var catalog = LoadCatalog();

        var act = () => Build(
            catalog,
            pluginConfiguration: """{"limit":0,"period":"Minute"}""",
            routeOverride: null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*plugin.configuration.value.invalid*configuration/limit*");
    }
    [Fact]
    public void InvalidRouteOverride_IsRejectedBeforeBuildingTheSnapshot()
    {
        var catalog = LoadCatalog();

        var act = () => Build(
            catalog,
            pluginConfiguration: """{"limit":100,"period":"Minute"}""",
            routeOverride: """{"limit":3,"period":"Year"}""");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*plugin.configuration.value.invalid*configuration/period*");
    }

    private static PluginAggregate Install(
        ConfigurationPluginCatalog catalog,
        string? configuration)
    {
        var implementation = catalog.Find(PluginIdValue);
        var capabilities = implementation?.Manifest.Capabilities?
            .Where(capability => capability.Id is not null)
            .Select(capability => new BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginCapability
            {
                Key = capability.Id!,
                Name = capability.Name ?? capability.Id!,
                Description = capability.Description
            })
            .ToList();

        return PluginAggregate.Install(
            PluginIdValue,
            "Rate Limiting",
            "1.0.0",
            capabilities: capabilities,
            configuration: configuration);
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
            CapabilityBindings = new List<CapabilityBinding>
            {
                new(CapabilityId.From(PluginIdValue), true, routeOverride)
            }
        };

        var installed = Install(catalog, pluginConfiguration);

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
