using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

/// <summary>
/// The atomicity guarantee is a property of Redis executing the mutation and the
/// revision increment in one Lua call, so it is proven against a real Redis
/// rather than a mock.
/// </summary>
public sealed class ConfigurationRevisionIntegrationTests : IDisposable
{
    private readonly IConnectionMultiplexer _redis =
        ConnectionMultiplexer.Connect(ConfigurationOptions.Parse("localhost:6379"));

    // A unique environment isolates this run's keys from every other test.
    private readonly string _environment = $"rev-{Guid.NewGuid():N}";

    [Fact]
    public async Task ConcurrentWrites_BumpTheRevisionExactlyOncePerWrite()
    {
        var context = TestEnvironment.Context(_environment);
        var routes = new RedisRouteRepository(_redis, context);
        const int writes = 40;

        await Task.WhenAll(Enumerable.Range(0, writes)
            .Select(index => routes.AddAsync(CreateRoute($"route-{index}"))));

        var revisionStore = new RedisConfigurationRevisionStore(_redis, context);
        var revision = await revisionStore.GetCurrentAsync();

        // No lost increment and no increment without its write.
        revision.Value.Should().Be(writes);
    }

    [Fact]
    public async Task RouteCreateUpdateAndDelete_EachBumpOnce()
    {
        var context = TestEnvironment.Context(_environment);
        var routes = new RedisRouteRepository(_redis, context);
        var route = CreateRoute("one");

        await routes.AddAsync(route);
        (await RevisionAsync(context)).Should().Be(1);

        route.UpdateKey("renamed");
        await routes.UpdateAsync(route);
        (await RevisionAsync(context)).Should().Be(2);

        await routes.DeleteAsync(route.Id);
        (await RevisionAsync(context)).Should().Be(3);
    }

    [Fact]
    public async Task ServiceCreateBindingUpdateAndDelete_EachBumpOnce()
    {
        var context = TestEnvironment.Context(_environment);
        var services = new RedisServiceRepository(_redis, context);
        var service = Service.Create("orders");
        service.AddHost("localhost", 5001);

        await services.AddAsync(service);
        (await RevisionAsync(context)).Should().Be(1);

        service.SetPluginBindings(
            [new PluginBinding(DomainPluginId.From("plugin-a"), Activation: PluginActivation.Enabled)]);
        await services.UpdateAsync(service);
        (await RevisionAsync(context)).Should().Be(2);

        await services.DeleteAsync(service.Id);
        (await RevisionAsync(context)).Should().Be(3);
    }

    [Fact]
    public async Task GlobalConfigurationUpdate_BumpsOnce()
    {
        var context = TestEnvironment.Context(_environment);
        var global = new RedisGlobalConfigurationRepository(_redis, context);
        var configuration = await global.GetAsync();

        configuration.SetBaseUrl("http://gateway:5000");
        await global.UpdateAsync(configuration);

        (await RevisionAsync(context)).Should().Be(1);
    }

    [Fact]
    public async Task PluginRegistrationMetadataReplacementAndRemoval_EachBumpOnce()
    {
        var context = TestEnvironment.Context(_environment);
        var plugins = new RedisPluginRepository(_redis, context);
        var pluginId = $"plugin-{Guid.NewGuid():N}";
        var plugin = TestPluginRegistration.Register(pluginId);
        plugin.AssignRegistrationIncarnation(1);

        await plugins.AddAsync(plugin);
        (await RevisionAsync(context)).Should().Be(1);
        var loaded = await plugins.GetAsync(plugin.Id);
        loaded!.Metadata.Group.Should().Be(
            BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.ServiceRoute);
        loaded.Metadata.Version.Should().Be("1.0.0");

        plugin.ReplaceMetadata(TestPluginRegistration.Metadata(pluginId, "2.0.0"));
        await plugins.UpdateAsync(plugin);
        (await RevisionAsync(context)).Should().Be(2);

        await plugins.DeleteAsync(plugin.Id);
        (await RevisionAsync(context)).Should().Be(3);
    }

    [Fact]
    public async Task ActivationAndOrderingUpdates_EachBumpOnce()
    {
        var context = TestEnvironment.Context(_environment);
        var profiles = new RedisPluginActivationProfileRepository(_redis, context);
        var profile = await profiles.GetAsync();   // a read does not bump
        var pluginId = DomainPluginId.From("plugin-a");

        (await RevisionAsync(context)).Should().Be(0);

        profile.SetActivation(PluginActivationScope.Gateway, pluginId, PluginActivation.Enabled);
        await profiles.UpdateAsync(profile);
        (await RevisionAsync(context)).Should().Be(1);

        profile.SetGatewayPluginOrder([pluginId]);
        await profiles.UpdateAsync(profile);
        (await RevisionAsync(context)).Should().Be(2);

        profile.SetServiceRoutePluginOrder([pluginId]);
        await profiles.UpdateAsync(profile);
        (await RevisionAsync(context)).Should().Be(3);
    }

    [Fact]
    public async Task Acknowledge_OnlyAppliesToTheCurrentRevision()
    {
        var context = TestEnvironment.Context(_environment);
        var routes = new RedisRouteRepository(_redis, context);
        var revisionStore = new RedisConfigurationRevisionStore(_redis, context);

        await routes.AddAsync(CreateRoute("first"));
        var captured = await revisionStore.GetCurrentAsync();

        (await revisionStore.AcknowledgeAsync(captured)).Should().BeTrue();
        (await revisionStore.GetLastCapturedAsync()).Should().Be(captured);

        // A change after the capture advances the revision.
        await routes.AddAsync(CreateRoute("second"));

        (await revisionStore.AcknowledgeAsync(captured)).Should().BeFalse();
        (await revisionStore.GetLastCapturedAsync()).Should().Be(captured);
        (await revisionStore.GetCurrentAsync()).Value.Should().Be(captured.Value + 1);
    }

    [Fact]
    public async Task Acknowledge_WithoutAnyRevision_IsANoOp()
    {
        var context = TestEnvironment.Context(_environment);
        var revisionStore = new RedisConfigurationRevisionStore(_redis, context);

        (await revisionStore.AcknowledgeAsync(ConfigurationRevision.From(5))).Should().BeFalse();
        (await revisionStore.GetLastCapturedAsync()).Should().Be(ConfigurationRevision.Initial);
    }

    public void Dispose() => _redis.Dispose();

    private async Task<long> RevisionAsync(IEnvironmentContext context) =>
        (await new RedisConfigurationRevisionStore(_redis, context).GetCurrentAsync()).Value;

    private static Route CreateRoute(string key) =>
        Route.Create(
            HttpMethod.Get,
            UpstreamPath.From($"/api/{key}"),
            ServiceId.New(),
            [DownstreamTarget.Create("http", "localhost", 5001)],
            key);
}
