using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Plugins;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;
using Xunit;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;

namespace BitWrite.OcelotConsole.Domain.Tests.Services;

/// <summary>
/// The configuration builder asks deployed plugin implementations to contribute
/// to a route's configuration.
/// </summary>
public class PluginContributionTests
{
    private const string PluginIdValue = "plugin-rate-limiting";

    [Fact]
    public void BuildConfiguration_ShouldUsePluginContribution()
    {
        var route = RouteWithBinding(overrideConfig: null);
        var installed = Plugin.Install(
            PluginIdValue,
            "Rate Limiting",
            "1.0.0",
            configuration: """{"limit":100,"period":"Minute"}""");
        var plugin = new RecordingPlugin();
        var registry = new FakeRegistry(plugin);

        var emitted = Build(route, installed, registry);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(7);
        emitted.RateLimitOptions.Period.Should().Be("Hour");
        plugin.SeenConfiguration.Should().Be("""{"limit":100,"period":"Minute"}""");
    }

    [Fact]
    public void BuildConfiguration_ShouldPassPerRouteOverrideToPlugin()
    {
        var route = RouteWithBinding(overrideConfig: """{"limit":9,"period":"Second"}""");
        var installed = Plugin.Install(
            PluginIdValue,
            "Rate Limiting",
            "1.0.0",
            configuration: """{"limit":100,"period":"Minute"}""");
        var plugin = new RecordingPlugin();
        var registry = new FakeRegistry(plugin);

        Build(route, installed, registry);

        plugin.SeenConfiguration.Should().Be("""{"limit":9,"period":"Second"}""");
    }

    [Fact]
    public void BuildConfiguration_ShouldSkipDisabledInstalledPlugin()
    {
        var route = RouteWithBinding(overrideConfig: null);
        var installed = Plugin.Reconstitute(
            PluginId.From(PluginIdValue),
            "Rate Limiting",
            "1.0.0",
            description: null,
            scope: PluginScope.Global,
            isEnabled: false,
            installedAt: DateTimeOffset.UtcNow,
            lastUpdated: null,
            lastEnabled: null,
            lastDisabled: DateTimeOffset.UtcNow,
            configuration: """{"limit":100,"period":"Minute"}""");
        var plugin = new RecordingPlugin();
        var registry = new FakeRegistry(plugin);

        var emitted = Build(route, installed, registry);

        emitted.RateLimitOptions.Should().BeNull();
        plugin.SeenConfiguration.Should().BeNull();
    }

    [Fact]
    public void BuildConfiguration_ShouldFallBackToRouteSettings_WhenPluginContributesNothing()
    {
        var route = RouteWithBinding(overrideConfig: null);
        var installed = Plugin.Install(
            PluginIdValue,
            "Rate Limiting",
            "1.0.0",
            configuration: """{"limit":100,"period":"Minute"}""");
        var plugin = new RecordingPlugin(contribute: false);
        var registry = new FakeRegistry(plugin);

        var emitted = Build(route, installed, registry);

        emitted.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void BuildConfiguration_ShouldUseRouteSettings_WhenPluginImplementationIsNotDeployed()
    {
        // The inline plugin configuration is no longer parsed: without the
        // deployed implementation the route's own settings are emitted.
        var route = RouteWithBinding(
            overrideConfig: """{"limit":9,"period":"Second"}""",
            routeRateLimit: RateLimitOptions.Create(5, "Minute"));
        var installed = Plugin.Install(
            PluginIdValue,
            "Rate Limiting",
            "1.0.0",
            configuration: """{"limit":100,"period":"Minute"}""");
        var registry = new FakeRegistry();

        var emitted = Build(route, installed, registry);

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(5);
        emitted.RateLimitOptions.Period.Should().Be("Minute");
    }

    private static RouteConfiguration RouteWithBinding(
        string? overrideConfig,
        RateLimitOptions? routeRateLimit = null) =>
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
            PluginBindings = new List<PluginBinding>
            {
                new(PluginId.From(PluginIdValue), overrideConfig)
            }
        };

    private static OcelotRouteConfiguration Build(
        RouteConfiguration route,
        Plugin installed,
        IPluginRegistry registry) =>
        new ConfigurationBuilder(new ConfigurationCanonicalizer(), registry)
            .BuildConfiguration(
                new List<RouteConfiguration> { route },
                new MinimalGlobalConfig(),
                ConfigurationBuilder.BaselineVersion,
                new List<Plugin> { installed })
            .Routes.Single();

    private sealed class FakeRegistry : IPluginRegistry
    {
        private readonly Dictionary<string, IOcelotPlugin> _plugins;

        public FakeRegistry(params IOcelotPlugin[] plugins) =>
            _plugins = plugins.ToDictionary(plugin => plugin.Manifest.Id);

        public IReadOnlyCollection<PluginManifest> Manifests =>
            _plugins.Values.Select(plugin => plugin.Manifest).ToList();

        public IOcelotPlugin? Find(string pluginId) =>
            _plugins.TryGetValue(pluginId, out var plugin) ? plugin : null;
    }

    private sealed class RecordingPlugin : IOcelotPlugin
    {
        private readonly bool _contribute;

        public RecordingPlugin(bool contribute = true) => _contribute = contribute;

        public string? SeenConfiguration { get; private set; }

        public PluginManifest Manifest { get; } = new(
            PluginIdValue,
            "Recording",
            "1.0.0",
            Description: null,
            Scope: PluginScope.Global,
            Capabilities: new[] { PluginIdValue });

        public void ConfigureRoute(PluginRouteContext context)
        {
            SeenConfiguration = context.Configuration;
            if (!_contribute) return;

            context.Contributions.RateLimitOptions = new OcelotRateLimitOptions
            {
                EnableRateLimiting = true,
                Period = "Hour",
                Limit = 7
            };
        }
    }
}
