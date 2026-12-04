using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using FluentAssertions;
using Xunit;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public class ConfigurationContributionModelTests
{
    [Fact]
    public void MultipleRoutePlugins_ContributeIndependentSupportedSettings()
    {
        var rateLimiting = new RateLimitingPlugin();
        var qos = new StaticContributionPlugin(
            "plugin-qos",
            ConfigurationScope.Route,
            ("ocelot.route.qos", """{"timeoutValue":10,"durationOfBreak":20}"""));

        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { rateLimiting, qos });
        var route = Route(
            new PluginBinding(DomainPluginId.From(RateLimitingPlugin.PluginId), """{"limit":5,"period":"Minute"}"""),
            new PluginBinding(DomainPluginId.From("plugin-qos"), """{"timeoutValue":10,"durationOfBreak":20}"""));

        var installed = new[]
        {
            PluginAggregate.Install(
                RateLimitingPlugin.PluginId,
                "Rate Limiting",
                "1.0.0",
                configuration: """{"limit":5,"period":"Minute"}"""),
            PluginAggregate.Install(
                "plugin-qos",
                "QoS",
                "1.0.0",
                configuration: """{"timeoutValue":10,"durationOfBreak":20}""")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(5);
        emitted.QoSOptions.Should().NotBeNull();
        emitted.QoSOptions!.TimeoutValue.Should().Be(10);
        emitted.QoSOptions.DurationOfBreak.Should().Be(20);

        var json = JsonSerializer.Serialize(
            emitted,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        json.Should().Contain("\"rateLimitOptions\"");
        json.Should().Contain("\"qoSOptions\"");
    }

    [Fact]
    public void RoutePlugin_ContributesAllSupportedRouteSettings()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-route-settings",
            ConfigurationScope.Route,
            ("ocelot.route.cache", """{"ttlSeconds":30}"""),
            ("ocelot.route.load-balancer", """{"type":"LeastConnection"}"""),
            ("ocelot.route.http-handler", """{"maxConnectionsPerServer":50}"""),
            ("ocelot.route.timeout", "45"));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new PluginBinding(DomainPluginId.From("plugin-route-settings"), "{}"));
        var installed = new[]
        {
            PluginAggregate.Install(
                "plugin-route-settings",
                "Route Settings",
                "1.0.0",
                configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.FileCacheOptions!.TtlSeconds.Should().Be(30);
        emitted.LoadBalancerOptions!.Type.Should().Be("LeastConnection");
        emitted.HttpHandlerOptions!.MaxConnectionsPerServer.Should().Be(50);
        emitted.Timeout.Should().Be(45);
    }

    [Fact]
    public void GlobalPlugin_ContributesSupportedGlobalSettings()
    {
        var global = new StaticContributionPlugin(
            "plugin-global",
            ConfigurationScope.Global,
            ("ocelot.global.base-url", "\"https://gateway.example\""),
            ("ocelot.global.request-id-key", "\"X-Trace-Id\""));

        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { global });
        var installed = new[]
        {
            PluginAggregate.Install("plugin-global", "Global", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, Array.Empty<RouteConfiguration>(), installed);

        emitted.GlobalConfiguration.BaseUrl.Should().Be("https://gateway.example");
        emitted.GlobalConfiguration.RequestIdKey.Should().Be("X-Trace-Id");
    }

    [Fact]
    public void UnsupportedContributionKey_IsRejected()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-unknown",
            ConfigurationScope.Route,
            ("ocelot.route.unknown", "{}"));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new PluginBinding(DomainPluginId.From("plugin-unknown"), "{}"));
        var installed = new[]
        {
            PluginAggregate.Install("plugin-unknown", "Unknown", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*'ocelot.route.unknown' is not supported*");
    }

    [Fact]
    public void ContributionForUnsupportedTargetScope_IsRejected()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-wrong-scope",
            ConfigurationScope.Route,
            ("ocelot.global.base-url", "\"https://gateway.example\""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new PluginBinding(DomainPluginId.From("plugin-wrong-scope"), "{}"));
        var installed = new[]
        {
            PluginAggregate.Install("plugin-wrong-scope", "Wrong Scope", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*'ocelot.global.base-url' targets 'Global'*");
    }

    private static OcelotConfiguration Build(
        ConfigurationPluginCatalog catalog,
        IReadOnlyList<RouteConfiguration> routes,
        IReadOnlyList<PluginAggregate> plugins)
    {
        var adapter = new ConfigurationBuilderAdapter(
            new ConfigurationBuilder(new ConfigurationCanonicalizer()),
            catalog);

        return adapter.BuildConfiguration(
            routes,
            new MinimalGlobalConfig(),
            ConfigurationBuilder.BaselineVersion,
            plugins);
    }

    private static RouteConfiguration Route(params PluginBinding[] bindings) =>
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
            PluginBindings = bindings
        };

    private sealed class StaticContributionPlugin : IConfigurationPlugin
    {
        private readonly StaticContributionCapability _capability;

        public StaticContributionPlugin(
            string pluginId,
            ConfigurationScope scope,
            params (string Key, string Json)[] contributions)
        {
            Manifest = TestPluginManifest.Create(pluginId) with
            {
                Capabilities = new[]
                {
                    new PluginCapabilityDescriptor
                    {
                        Id = pluginId,
                        Name = pluginId,
                        Type = CapabilityType.ConfigurationContribution,
                        Host = PluginHost.ControlPlane,
                        ContractVersion = "1.0.0",
                        ConfigurationRequirement = ConfigurationRequirement.Optional,
                        SupportedConfigurationScopes = new[] { scope },
                        ExecutionScope = ExecutionScope.Unspecified
                    }
                }
            };

            _capability = new StaticContributionCapability(pluginId, scope, contributions);
            ConfigurationCapabilities = new[] { _capability };
        }

        public PluginManifest Manifest { get; }

        public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; }
    }

    private sealed class StaticContributionCapability : IConfigurationCapability
    {
        private readonly ConfigurationScope _scope;
        private readonly IReadOnlyList<(string Key, string Json)> _contributions;

        public StaticContributionCapability(
            string capabilityId,
            ConfigurationScope scope,
            IReadOnlyList<(string Key, string Json)> contributions)
        {
            Id = CapabilityId.Create(capabilityId);
            _scope = scope;
            _contributions = contributions;
        }

        public CapabilityId Id { get; }

        public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
            scope == _scope
                ? new ConfigurationSchema
                {
                    Scope = scope,
                    SchemaVersion = "1.0",
                    JsonSchema = """{"type":"object"}"""
                }
                : null;

        public ValueTask<ConfigurationContributionResult> ContributeAsync(
            ConfigurationContributionContext context,
            CancellationToken cancellationToken)
        {
            var contributions = new List<ConfigurationContribution>();
            foreach (var (key, json) in _contributions)
            {
                using var document = JsonDocument.Parse(json);
                contributions.Add(new ConfigurationContribution(
                    ConfigurationContributionKey.Create(key),
                    document.RootElement.Clone()));
            }

            return ValueTask.FromResult(ConfigurationContributionResult.Success(contributions));
        }
    }
}
