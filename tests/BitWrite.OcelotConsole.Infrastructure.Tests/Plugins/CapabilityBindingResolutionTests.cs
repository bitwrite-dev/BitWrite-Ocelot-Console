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
using DomainCapabilityId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.CapabilityId;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public class CapabilityBindingResolutionTests
{
    [Fact]
    public void RequiredMissingCapability_IsRejected()
    {
        var catalog = Catalog();
        var route = Route(new CapabilityBinding(
            DomainCapabilityId.From(RateLimitingPlugin.CapabilityKey),
            Required: true));

        var act = () => Build(catalog, route, Array.Empty<PluginAggregate>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*Required capability '{RateLimitingPlugin.CapabilityKey}' is not installed*");
    }

    [Fact]
    public void RequiredDisabledCapability_IsRejected()
    {
        var catalog = Catalog();
        var route = Route(new CapabilityBinding(
            DomainCapabilityId.From(RateLimitingPlugin.CapabilityKey),
            Required: true));
        var installed = Install(catalog, enabled: false);

        var act = () => Build(catalog, route, new[] { installed });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*required capability*disabled*");
    }

    [Fact]
    public void OptionalMissingCapability_IsOmitted()
    {
        var catalog = Catalog();
        var route = Route(new CapabilityBinding(
            DomainCapabilityId.From(RateLimitingPlugin.CapabilityKey),
            Required: false));

        var emitted = Build(catalog, route, Array.Empty<PluginAggregate>()).Routes.Single();

        emitted.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void OptionalDisabledCapability_IsOmitted()
    {
        var catalog = Catalog();
        var route = Route(new CapabilityBinding(
            DomainCapabilityId.From(RateLimitingPlugin.CapabilityKey),
            Required: false));
        var installed = Install(catalog, enabled: false);

        var emitted = Build(catalog, route, new[] { installed }).Routes.Single();

        emitted.RateLimitOptions.Should().BeNull();
    }

    [Fact]
    public void UnknownOptionalCapability_IsRejected()
    {
        var catalog = Catalog();
        var route = Route(new CapabilityBinding(
            DomainCapabilityId.From("plugin-unknown.capability"),
            Required: false));

        var act = () => Build(catalog, route, Array.Empty<PluginAggregate>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*not declared by any available Plugin*");
    }

    [Fact]
    public void AvailableRequiredCapability_Contributes()
    {
        var catalog = Catalog();
        var route = Route(new CapabilityBinding(
            DomainCapabilityId.From(RateLimitingPlugin.CapabilityKey),
            Required: true));
        var installed = Install(catalog, enabled: true);

        var emitted = Build(catalog, route, new[] { installed }).Routes.Single();

        emitted.RateLimitOptions.Should().NotBeNull();
        emitted.RateLimitOptions!.Limit.Should().Be(100);
    }

    private static ConfigurationPluginCatalog Catalog() =>
        new(new IConfigurationPlugin[] { new RateLimitingPlugin() });

    private static RouteConfiguration Route(CapabilityBinding binding) =>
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
            CapabilityBindings = new[] { binding }
        };

    private static PluginAggregate Install(ConfigurationPluginCatalog catalog, bool enabled)
    {
        var implementation = catalog.Find(RateLimitingPlugin.PluginId)!;
        var capabilities = implementation.Manifest.Capabilities!
            .Where(capability => capability.Id is not null)
            .Select(capability => new PluginCapability
            {
                Key = capability.Id!,
                Name = capability.Name ?? capability.Id!,
                Description = capability.Description
            })
            .ToList();

        var plugin = PluginAggregate.Install(
            RateLimitingPlugin.PluginId,
            "Rate Limiting",
            "1.0.0",
            capabilities: capabilities,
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
