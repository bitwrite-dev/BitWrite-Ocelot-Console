using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.Configuration;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using FluentAssertions;
using Xunit;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public class PluginBindingResolutionTests
{
    [Fact]
    public void RequiredMissingPlugin_IsRejected()
    {
        var catalog = Catalog();
        var route = Route(new PluginBinding(
            PluginId.From(RateLimitingPlugin.PluginId),
            Required: true));

        var act = () => Build(catalog, route, Array.Empty<PluginAggregate>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*Required Plugin '{RateLimitingPlugin.PluginId}' is not installed*");
    }

    [Fact]
    public void RequiredDisabledPlugin_IsRejected()
    {
        var catalog = Catalog();
        var route = Route(new PluginBinding(
            PluginId.From(RateLimitingPlugin.PluginId),
            Required: true));
        var installed = Install(catalog, enabled: false);

        var act = () => Build(catalog, route, new[] { installed });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Required Plugin*disabled*");
    }

    [Fact]
    public void OptionalMissingPlugin_IsOmitted()
    {
        var catalog = Catalog();
        var route = Route(new PluginBinding(
            PluginId.From(RateLimitingPlugin.PluginId),
            Required: false));

        var emitted = Build(catalog, route, Array.Empty<PluginAggregate>()).Routes.Single();

        emitted.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void OptionalDisabledPlugin_IsOmitted()
    {
        var catalog = Catalog();
        var route = Route(new PluginBinding(
            PluginId.From(RateLimitingPlugin.PluginId),
            Required: false));
        var installed = Install(catalog, enabled: false);

        var emitted = Build(catalog, route, new[] { installed }).Routes.Single();

        emitted.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void UnknownOptionalPlugin_IsRejected()
    {
        var catalog = Catalog();
        var route = Route(new PluginBinding(
            PluginId.From("plugin-unknown"),
            Required: false));

        var act = () => Build(catalog, route, Array.Empty<PluginAggregate>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*not declared by any available Plugin*");
    }

    [Fact]
    public void AvailableRequiredPlugin_Contributes()
    {
        var catalog = Catalog();
        var route = Route(new PluginBinding(
            PluginId.From(RateLimitingPlugin.PluginId),
            Required: true));
        var installed = Install(catalog, enabled: true);

        var emitted = Build(catalog, route, new[] { installed }).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(100);
    }

    private static ConfigurationPluginCatalog Catalog() =>
        new(new IConfigurationPlugin[] { new RateLimitingPlugin() });

    private static RouteConfiguration Route(PluginBinding binding) =>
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
            PluginBindings = new[] { binding }
        };

    private static PluginAggregate Install(ConfigurationPluginCatalog catalog, bool enabled)
    {
        var plugin = PluginAggregate.Install(
            RateLimitingPlugin.PluginId,
            "Rate Limiting",
            "1.0.0",
            configuration: """{"limit":100,"period":"Minute"}""");

        if (!enabled)
        {
            plugin.Disable();
        }

        return plugin;
    }

    private static OcelotConfiguration Build(
        ConfigurationPluginCatalog catalog,
        RouteConfiguration route,
        IReadOnlyList<PluginAggregate> plugins)
    {
        var adapter = new ConfigurationBuilderAdapter(
            new ConfigurationBuilder(new ConfigurationCanonicalizer()),
            catalog);

        return adapter.BuildConfiguration(
            new[] { route },
            new MinimalGlobalConfig(),
            ConfigurationBuilder.BaselineVersion,
            plugins);
    }
}
