using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using FluentAssertions;
using Xunit;
using DomainCapabilityId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.CapabilityId;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using PublicCapabilityId = BitWrite.OcelotConsole.Plugin.Abstractions.CapabilityId;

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
            new ContributionSpec("ocelot.route.qos", """{"timeoutValue":10,"durationOfBreak":20}"""));

        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { rateLimiting, qos });
        var route = Route(
            new CapabilityBinding(DomainCapabilityId.From(RateLimitingPlugin.PluginId), true, """{"limit":5,"period":"Minute"}"""),
            new CapabilityBinding(DomainCapabilityId.From("plugin-qos"), true, """{"timeoutValue":10,"durationOfBreak":20}"""));

        var installed = new[]
        {
            Install(
                catalog,
                RateLimitingPlugin.PluginId,
                "Rate Limiting",
                "1.0.0",
                configuration: """{"limit":5,"period":"Minute"}"""),
            Install(
                catalog,
                "plugin-qos",
                "QoS",
                "1.0.0",
                configuration: """{"timeoutValue":10,"durationOfBreak":20}""")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(5);
        emitted.RateLimitOptions.Period.Should().Be("1m");
        emitted.QoSOptions.Should().NotBeNull();
        emitted.QoSOptions!.TimeoutValue.Should().Be(10000);
        emitted.QoSOptions.DurationOfBreak.Should().Be(20000);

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
            new ContributionSpec("ocelot.route.cache", """{"ttlSeconds":30}"""),
            new ContributionSpec("ocelot.route.load-balancer", """{"type":"LeastConnection"}"""),
            new ContributionSpec("ocelot.route.http-handler", """{"maxConnectionsPerServer":50}"""),
            new ContributionSpec("ocelot.route.timeout", "45"));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-route-settings"), true, "{}"));
        var installed = new[]
        {
            Install(
                catalog,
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
            new ContributionSpec("ocelot.global.base-url", "\"https://gateway.example\""),
            new ContributionSpec("ocelot.global.request-id-key", "\"X-Trace-Id\""));

        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { global });
        var installed = new[]
        {
            Install(catalog, "plugin-global", "Global", "1.0.0", configuration: "{}")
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
            new ContributionSpec("ocelot.route.unknown", "{}"));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-unknown"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-unknown", "Unknown", "1.0.0", configuration: "{}")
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
            new ContributionSpec("ocelot.global.base-url", "\"https://gateway.example\""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-wrong-scope"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-wrong-scope", "Wrong Scope", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*'ocelot.global.base-url' targets 'Global'*");
    }

    [Fact]
    public void ConflictingRouteContributions_AreRejected()
    {
        var first = new StaticContributionPlugin(
            "plugin-conflict-a",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.timeout", "45"));
        var second = new StaticContributionPlugin(
            "plugin-conflict-b",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.timeout", "60"));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { first, second });
        var route = Route(
            new CapabilityBinding(DomainCapabilityId.From("plugin-conflict-a"), true, "{}"),
            new CapabilityBinding(DomainCapabilityId.From("plugin-conflict-b"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-conflict-a", "Conflict A", "1.0.0", configuration: "{}"),
            Install(catalog, "plugin-conflict-b", "Conflict B", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{PluginDiagnosticCodes.ConfigurationContributionConflict}*ocelot.route.timeout*");
    }

    [Fact]
    public void ConflictingGlobalContributions_AreRejected()
    {
        var first = new StaticContributionPlugin(
            "plugin-global-a",
            ConfigurationScope.Global,
            new ContributionSpec("ocelot.global.base-url", "\"https://a.example\""));
        var second = new StaticContributionPlugin(
            "plugin-global-b",
            ConfigurationScope.Global,
            new ContributionSpec("ocelot.global.base-url", "\"https://b.example\""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { first, second });
        var installed = new[]
        {
            Install(catalog, "plugin-global-a", "Global A", "1.0.0", configuration: "{}"),
            Install(catalog, "plugin-global-b", "Global B", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, Array.Empty<RouteConfiguration>(), installed);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{PluginDiagnosticCodes.ConfigurationContributionConflict}*ocelot.global.base-url*");
    }

    [Fact]
    public void MergeContributions_WithNonOverlappingProperties_AreCombined()
    {
        var first = new StaticContributionPlugin(
            "plugin-merge-a",
            ConfigurationScope.Route,
            new ContributionSpec(
                "ocelot.route.http-handler",
                """{"maxConnectionsPerServer":50}""",
                ConfigurationMergeBehavior.Merge));
        var second = new StaticContributionPlugin(
            "plugin-merge-b",
            ConfigurationScope.Route,
            new ContributionSpec(
                "ocelot.route.http-handler",
                """{"useTracing":true}""",
                ConfigurationMergeBehavior.Merge));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { first, second });
        var route = Route(
            new CapabilityBinding(DomainCapabilityId.From("plugin-merge-a"), true, "{}"),
            new CapabilityBinding(DomainCapabilityId.From("plugin-merge-b"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-merge-a", "Merge A", "1.0.0", configuration: "{}"),
            Install(catalog, "plugin-merge-b", "Merge B", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.HttpHandlerOptions.Should().NotBeNull();
        emitted.HttpHandlerOptions!.MaxConnectionsPerServer.Should().Be(50);
        emitted.HttpHandlerOptions.UseTracing.Should().BeTrue();
    }

    [Fact]
    public void MergeContributions_WithOverlappingDifferentValues_AreRejected()
    {
        var first = new StaticContributionPlugin(
            "plugin-merge-conflict-a",
            ConfigurationScope.Route,
            new ContributionSpec(
                "ocelot.route.http-handler",
                """{"maxConnectionsPerServer":50}""",
                ConfigurationMergeBehavior.Merge));
        var second = new StaticContributionPlugin(
            "plugin-merge-conflict-b",
            ConfigurationScope.Route,
            new ContributionSpec(
                "ocelot.route.http-handler",
                """{"maxConnectionsPerServer":60}""",
                ConfigurationMergeBehavior.Merge));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { first, second });
        var route = Route(
            new CapabilityBinding(DomainCapabilityId.From("plugin-merge-conflict-a"), true, "{}"),
            new CapabilityBinding(DomainCapabilityId.From("plugin-merge-conflict-b"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-merge-conflict-a", "Merge Conflict A", "1.0.0", configuration: "{}"),
            Install(catalog, "plugin-merge-conflict-b", "Merge Conflict B", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{PluginDiagnosticCodes.ConfigurationContributionConflict}*maxConnectionsPerServer*");
    }

    [Fact]
    public void ContributionOrder_DoesNotDependOnBindingOrder()
    {
        var timeout = new StaticContributionPlugin(
            "plugin-order-timeout",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.timeout", "45"));
        var cache = new StaticContributionPlugin(
            "plugin-order-cache",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.cache", """{"ttlSeconds":30}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { timeout, cache });
        var installed = new[]
        {
            Install(catalog, "plugin-order-timeout", "Timeout", "1.0.0", configuration: "{}"),
            Install(catalog, "plugin-order-cache", "Cache", "1.0.0", configuration: "{}")
        };

        var first = Build(
            catalog,
            new[]
            {
                Route(
                    new CapabilityBinding(DomainCapabilityId.From("plugin-order-timeout"), true, "{}"),
                    new CapabilityBinding(DomainCapabilityId.From("plugin-order-cache"), true, "{}"))
            },
            installed);
        var second = Build(
            catalog,
            new[]
            {
                Route(
                    new CapabilityBinding(DomainCapabilityId.From("plugin-order-cache"), true, "{}"),
                    new CapabilityBinding(DomainCapabilityId.From("plugin-order-timeout"), true, "{}"))
            },
            installed);
        var canonicalizer = new ConfigurationCanonicalizer();

        canonicalizer.CanonicalizeJson(first).Should().Be(canonicalizer.CanonicalizeJson(second));
    }

    [Fact]
    public void RateLimitingPeriod_Second_IsConvertedToOneSecond()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-rate-second",
            ConfigurationScope.Route,
            new ContributionSpec("bitwrite.rate-limiting", """{"limit":5,"period":"Second"}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-rate-second"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-rate-second", "Rate Second", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Period.Should().Be("1s");
    }

    [Fact]
    public void RateLimitingPeriod_Minute_IsConvertedToOneMinute()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-rate-minute",
            ConfigurationScope.Route,
            new ContributionSpec("bitwrite.rate-limiting", """{"limit":5,"period":"Minute"}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-rate-minute"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-rate-minute", "Rate Minute", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Period.Should().Be("1m");
    }

    [Fact]
    public void RateLimitingPeriod_Hour_IsConvertedToOneHour()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-rate-hour",
            ConfigurationScope.Route,
            new ContributionSpec("bitwrite.rate-limiting", """{"limit":5,"period":"Hour"}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-rate-hour"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-rate-hour", "Rate Hour", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Period.Should().Be("1h");
    }

    [Fact]
    public void RateLimitingPeriod_Day_IsConvertedToOneDay()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-rate-day",
            ConfigurationScope.Route,
            new ContributionSpec("bitwrite.rate-limiting", """{"limit":5,"period":"Day"}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-rate-day"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-rate-day", "Rate Day", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Period.Should().Be("1d");
    }

    [Fact]
    public void RateLimitingPeriod_Invalid_IsRejected()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-rate-invalid",
            ConfigurationScope.Route,
            new ContributionSpec("bitwrite.rate-limiting", """{"limit":5,"period":"Week"}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-rate-invalid"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-rate-invalid", "Rate Invalid", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<NotExpressibleException>()
            .Which.Field.Should().Be("rateLimitOptions.period");
    }

    [Fact]
    public void QosTimeoutValue_Seconds_AreConvertedToMilliseconds()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-qos-seconds",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", """{"timeoutValue":5,"durationOfBreak":30}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-seconds"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-seconds", "QoS Seconds", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.QoSOptions.Should().NotBeNull();
        emitted.QoSOptions!.TimeoutValue.Should().Be(5000);
        emitted.QoSOptions.DurationOfBreak.Should().Be(30000);
    }

    [Fact]
    public void QosTimeoutValue_MaxSafeSeconds_ConvertsToMilliseconds()
    {
        const int MaxSafeSeconds = 2_147_483;
        var plugin = new StaticContributionPlugin(
            "plugin-qos-max-safe",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", $$"""{"timeoutValue":{{MaxSafeSeconds}},"durationOfBreak":1}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-max-safe"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-max-safe", "QoS Max Safe", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.QoSOptions.Should().NotBeNull();
        emitted.QoSOptions!.TimeoutValue.Should().Be(MaxSafeSeconds * 1000);
        emitted.QoSOptions.DurationOfBreak.Should().Be(1000);
    }

    [Fact]
    public void QosTimeoutValue_FirstOverflowingSeconds_IsRejected()
    {
        const int FirstOverflowSeconds = 2_147_484;
        var plugin = new StaticContributionPlugin(
            "plugin-qos-timeout-overflow",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", $$"""{"timeoutValue":{{FirstOverflowSeconds}},"durationOfBreak":1}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-timeout-overflow"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-timeout-overflow", "QoS Timeout Overflow", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<NotExpressibleException>()
            .Which.Field.Should().Be("qosOptions.timeoutValue");
    }

    [Fact]
    public void QosTimeoutValue_LargePositiveInt32_IsRejected()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-qos-timeout-max",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", """{"timeoutValue":2147483647,"durationOfBreak":1}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-timeout-max"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-timeout-max", "QoS Timeout Max", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<NotExpressibleException>()
            .Which.Field.Should().Be("qosOptions.timeoutValue");
    }

    [Fact]
    public void QosDurationOfBreak_MaxSafeSeconds_ConvertsToMilliseconds()
    {
        const int MaxSafeSeconds = 2_147_483;
        var plugin = new StaticContributionPlugin(
            "plugin-qos-break-max-safe",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", $$"""{"timeoutValue":1,"durationOfBreak":{{MaxSafeSeconds}}}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-break-max-safe"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-break-max-safe", "QoS Break Max Safe", "1.0.0", configuration: "{}")
        };

        var emitted = Build(catalog, new[] { route }, installed).Routes.Single();

        emitted.QoSOptions.Should().NotBeNull();
        emitted.QoSOptions!.TimeoutValue.Should().Be(1000);
        emitted.QoSOptions.DurationOfBreak.Should().Be(MaxSafeSeconds * 1000);
    }

    [Fact]
    public void QosDurationOfBreak_FirstOverflowingSeconds_IsRejected()
    {
        const int FirstOverflowSeconds = 2_147_484;
        var plugin = new StaticContributionPlugin(
            "plugin-qos-break-overflow",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", $$"""{"timeoutValue":1,"durationOfBreak":{{FirstOverflowSeconds}}}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-break-overflow"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-break-overflow", "QoS Break Overflow", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<NotExpressibleException>()
            .Which.Field.Should().Be("qosOptions.durationOfBreak");
    }

    [Fact]
    public void QosDurationOfBreak_LargePositiveInt32_IsRejected()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-qos-break-max",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.qos", """{"timeoutValue":1,"durationOfBreak":2147483647}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-qos-break-max"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-qos-break-max", "QoS Break Max", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<NotExpressibleException>()
            .Which.Field.Should().Be("qosOptions.durationOfBreak");
    }

    [Fact]
    public void HttpHandlerOptions_PooledConnectionLifetime_IsRejected()
    {
        var plugin = new StaticContributionPlugin(
            "plugin-http-handler-unsupported",
            ConfigurationScope.Route,
            new ContributionSpec("ocelot.route.http-handler", """{"pooledConnectionLifetime":30}"""));
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[] { plugin });
        var route = Route(new CapabilityBinding(DomainCapabilityId.From("plugin-http-handler-unsupported"), true, "{}"));
        var installed = new[]
        {
            Install(catalog, "plugin-http-handler-unsupported", "Http Handler Unsupported", "1.0.0", configuration: "{}")
        };

        var act = () => Build(catalog, new[] { route }, installed);

        act.Should().Throw<NotExpressibleException>()
            .Which.Field.Should().Be("httpHandlerOptions.pooledConnectionLifetime");
    }

    private static PluginAggregate Install(
        ConfigurationPluginCatalog catalog,
        string pluginId,
        string name,
        string version,
        string? configuration = null)
    {
        var implementation = catalog.Find(pluginId);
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
            pluginId,
            name,
            version,
            capabilities: capabilities,
            configuration: configuration);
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

    private static RouteConfiguration Route(params CapabilityBinding[] bindings) =>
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
            CapabilityBindings = bindings
        };

    private sealed record ContributionSpec(
        string Key,
        string Json,
        ConfigurationMergeBehavior MergeBehavior = ConfigurationMergeBehavior.Replace);

    private sealed class StaticContributionPlugin : IConfigurationPlugin
    {
        private readonly StaticContributionCapability _capability;

        public StaticContributionPlugin(
            string pluginId,
            ConfigurationScope scope,
            params ContributionSpec[] contributions)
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
        private readonly IReadOnlyList<ContributionSpec> _contributions;

        public StaticContributionCapability(
            string capabilityId,
            ConfigurationScope scope,
            IReadOnlyList<ContributionSpec> contributions)
        {
            Id = PublicCapabilityId.Create(capabilityId);
            _scope = scope;
            _contributions = contributions;
        }

        public PublicCapabilityId Id { get; }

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
            foreach (var contribution in _contributions)
            {
                using var document = JsonDocument.Parse(contribution.Json);
                contributions.Add(new ConfigurationContribution(
                    ConfigurationContributionKey.Create(contribution.Key),
                    document.RootElement.Clone(),
                    contribution.MergeBehavior));
            }

            return ValueTask.FromResult(ConfigurationContributionResult.Success(contributions));
        }
    }
}
