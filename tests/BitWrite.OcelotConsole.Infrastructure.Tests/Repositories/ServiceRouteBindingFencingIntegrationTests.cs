using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using BitWrite.OcelotConsole.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Xunit;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using PluginBinding = BitWrite.OcelotConsole.Domain.Aggregates.Route.PluginBinding;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public sealed class ServiceRouteBindingFencingIntegrationTests : IAsyncLifetime
{
    private const string LockToken = "epoch:1:owner";
    private const string SecondLockToken = "epoch:1:second";
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly EnvironmentName _environment = EnvironmentName.From($"pe0602bind{Guid.NewGuid():N}");
    private readonly string _pluginId = $"plugin-{Guid.NewGuid():N}";
    private readonly string _secondPluginId = $"plugin-{Guid.NewGuid():N}";
    private readonly RedisServiceRepository _services;
    private readonly RedisRouteRepository _routes;
    private readonly RedisPluginRepository _plugins;
    private readonly IDatabase _database;
    private readonly List<RouteId> _extraRouteIds = new();
    private ServiceId _serviceId = null!;
    private RouteId _routeId = null!;

    public ServiceRouteBindingFencingIntegrationTests()
    {
        _database = _redis.GetDatabase();
        _services = new RedisServiceRepository(_redis, new FixedEnvironmentContext(_environment));
        _routes = new RedisRouteRepository(_redis, new FixedEnvironmentContext(_environment));
        _plugins = new RedisPluginRepository(_redis, new FixedEnvironmentContext(_environment));
    }

    public async Task InitializeAsync()
    {
        var service = Service.Create("binding-service");
        _serviceId = service.Id;
        await _services.AddAsync(service);

        var route = DomainRoute.Create(
            DomainHttpMethod.Get,
            UpstreamPath.From("/bindings"),
            service.Id,
            [DownstreamTarget.Create("http", "localhost", 5001)],
            $"bindings-{Guid.NewGuid():N}",
            null,
            pluginBindings: []);
        _routeId = route.Id;
        await _routes.AddAsync(route);
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), "1");

        await SeedRegistrationAsync(_pluginId, "1", "1", LockToken);
        await SeedRegistrationAsync(_secondPluginId, "1", "1", SecondLockToken);
    }

    public async Task DisposeAsync()
    {
        var keys = new List<RedisKey>
        {
            RedisKeyHelper.Service(_serviceId, _environment),
            RedisKeyHelper.Route(_routeId, _environment),
            RedisKeyHelper.ConfigurationRevision(_environment),
            RedisKeyHelper.IndexServices(_environment),
            RedisKeyHelper.IndexRoutes(_environment),
        };
        keys.AddRange(_extraRouteIds.Select(id => (RedisKey)RedisKeyHelper.Route(id, _environment)));
        foreach (var pluginId in new[] { _pluginId, _secondPluginId })
        {
            keys.Add(RedisKeyHelper.Plugin(PluginId.From(pluginId)));
            keys.Add(RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}"));
            keys.Add($"{RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}")}:fence");
        }

        await _database.KeyDeleteAsync(keys.ToArray());
        await _database.SetRemoveAsync(
            "ocelot:index:plugins",
            [PluginId.From(_pluginId).Value, PluginId.From(_secondPluginId).Value]);
        _redis.Dispose();
    }

    [Fact]
    public async Task ValidFencePersistsAServiceBinding()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);

        await WriteServiceAsync(service, LockToken);

        var loaded = await _services.GetAsync(_serviceId);
        loaded!.PluginBindings.Should().ContainSingle(binding => binding.PluginId.Value == _pluginId);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    [Fact]
    public async Task ValidFencePersistsARouteBinding()
    {
        var route = await _routes.GetAsync(_routeId);
        route!.SetPluginBindings([Binding(_pluginId)]);

        await WriteRouteAsync(route, LockToken);

        var loaded = await _routes.GetAsync(_routeId);
        loaded!.PluginBindings.Should().ContainSingle(binding => binding.PluginId.Value == _pluginId);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    [Fact]
    public async Task StaleFencingTokenIsRejectedWithoutMutation()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}"),
            "epoch:2:new-owner");

        var act = () => WriteServiceAsync(service, LockToken);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        await AssertNoServiceBindingAsync();
    }

    [Fact]
    public async Task MismatchedIncarnationIsRejectedWithoutMutation()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);

        var act = () => WriteServiceAsync(service, LockToken, incarnation: 2);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");
        await AssertNoServiceBindingAsync();
    }

    [Fact]
    public async Task MismatchedRegistrationRevisionIsRejectedWithoutMutation()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);

        var act = () => WriteServiceAsync(service, LockToken, registrationRevision: 2);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertNoServiceBindingAsync();
    }

    [Fact]
    public async Task StaleConfigurationRevisionIsRejectedWithoutMutation()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);
        var current = await _services.GetConfigurationRevisionAsync();

        var act = () => WriteServiceAsync(service, LockToken, configurationRevision: current + 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertNoServiceBindingAsync();
    }

    [Fact]
    public async Task NonCanonicalConfigurationRevisionIsRejectedWithoutMutation()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);
        var revisionKey = RedisKeyHelper.ConfigurationRevision(_environment);
        await _database.StringSetAsync(revisionKey, "01");

        var act = () => WriteServiceAsync(service, LockToken, configurationRevision: 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
        (await _services.GetAsync(_serviceId))!.PluginBindings.Should().BeEmpty();
        (await _database.StringGetAsync(revisionKey)).ToString().Should().Be("01");
    }

    [Fact]
    public async Task MultiPluginFenceValidatesEveryPlugin()
    {
        var route = await _routes.GetAsync(_routeId);
        route!.SetPluginBindings([Binding(_pluginId), Binding(_secondPluginId)]);
        var revision = await _routes.GetConfigurationRevisionAsync();
        var fence = new FencedPluginWrite(
            [
                PluginId.From(_pluginId),
                PluginId.From(_secondPluginId),
            ],
            [LockToken, SecondLockToken],
            [1, 1],
            [1, 1],
            revision);

        await _routes.UpdateFencedAsync(route, fence);

        var loaded = await _routes.GetAsync(_routeId);
        loaded!.PluginBindings.Select(binding => binding.PluginId.Value)
            .Should().BeEquivalentTo(_pluginId, _secondPluginId);
    }

    [Fact]
    public async Task StaleTokenForSecondPluginRejectsTheWholeMutation()
    {
        var route = await _routes.GetAsync(_routeId);
        route!.SetPluginBindings([Binding(_pluginId), Binding(_secondPluginId)]);
        var revision = await _routes.GetConfigurationRevisionAsync();
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_secondPluginId}"),
            "epoch:2:new-owner");
        var fence = new FencedPluginWrite(
            [
                PluginId.From(_pluginId),
                PluginId.From(_secondPluginId),
            ],
            [LockToken, SecondLockToken],
            [1, 1],
            [1, 1],
            revision);

        var act = () => _routes.UpdateFencedAsync(route, fence);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        (await _routes.GetAsync(_routeId))!.PluginBindings.Should().BeEmpty();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
    }

    [Fact]
    public async Task StaleWriterAfterUnregisterIsRejectedWithoutPartialReference()
    {
        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}"),
            "epoch:2:unregister");
        var deleted = await _plugins.TryDeleteFencedAsync(
            PluginId.From(_pluginId), 1, 1, "epoch:2:unregister");

        deleted.Should().BeTrue();

        var act = () => WriteServiceAsync(service, LockToken, configurationRevision: 2);
        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_SETTINGS_INVALID_STATE");
        (await _services.GetAsync(_serviceId))!.PluginBindings.Should().BeEmpty();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    [Fact]
    public async Task RouteCreationWithBindingsPersistsThroughAddFencedAsync()
    {
        var route = NewRouteWithBindings();
        _extraRouteIds.Add(route.Id);
        var revision = await _routes.GetConfigurationRevisionAsync();
        var fence = new FencedPluginWrite(
            [PluginId.From(_pluginId)],
            [LockToken],
            [1],
            [1],
            revision);

        await _routes.AddFencedAsync(route, fence);

        var loaded = await _routes.GetAsync(route.Id);
        loaded!.PluginBindings.Should().ContainSingle(binding => binding.PluginId.Value == _pluginId);
    }

    [Fact]
    public async Task RouteCreationReleasesClaimedKeyWhenFencedWriteFails()
    {
        var route = NewRouteWithBindings();
        _extraRouteIds.Add(route.Id);
        var claimKey = RedisKeyHelper.IndexRouteFriendlyKey(route.Key!, _environment);
        var revision = await _routes.GetConfigurationRevisionAsync();
        var fence = new FencedPluginWrite(
            [PluginId.From(_pluginId)],
            ["epoch:2:stale"],
            [1],
            [1],
            revision);

        var act = () => _routes.AddFencedAsync(route, fence);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        (await _database.KeyExistsAsync(RedisKeyHelper.Route(route.Id, _environment))).Should().BeFalse();
        (await _database.StringGetAsync(claimKey)).IsNull.Should().BeTrue();
    }

    [Fact]
    public async Task EmptyOrderReplaceWithStaleRevisionDoesNotDiscardConcurrentBinding()
    {
        var expectedRevision = await _routes.GetConfigurationRevisionAsync();
        var route = await _routes.GetAsync(_routeId);
        route!.SetPluginBindings([Binding(_pluginId)]);
        await _routes.UpdateFencedAsync(
            route,
            new FencedPluginWrite(
                [PluginId.From(_pluginId)],
                [LockToken],
                [1],
                [1],
                expectedRevision));

        var stale = await _routes.GetAsync(_routeId);
        stale!.SetPluginBindings([]);
        var act = () => _routes.UpdateFencedAsync(
            stale,
            new FencedPluginWrite([], [], [], [], expectedRevision));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        var loaded = await _routes.GetAsync(_routeId);
        loaded!.PluginBindings.Should().ContainSingle(binding => binding.PluginId.Value == _pluginId);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be((expectedRevision + 1).ToString());
    }

    [Fact]
    public async Task ConcurrentBindingWriterCommitsBeforeUnregisterScanAndUnregisterAborts()
    {
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(candidate => candidate["Fencing:Epoch"]).Returns("test");
        var redisLock = new RedisDistributedLock(
            _redis,
            Mock.Of<ILogger<RedisDistributedLock>>(),
            configuration.Object);
        var events = new Mock<IDomainEventDispatcher>();
        events.Setup(dispatcher => dispatcher.DispatchAsync(
                It.IsAny<DomainEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var unregister = new UnregisterPluginCommandHandler(
            new PluginRepositoryAdapter(_plugins),
            new RedisPluginReferenceInspector(_redis),
            events.Object,
            redisLock);
        var resource = $"plugin-reference:{_pluginId}";
        await _database.KeyDeleteAsync(RedisKeyHelper.Plugin(PluginId.From(_pluginId)));
        await _plugins.AddAsync(ValidPlugin(_pluginId));
        await _database.KeyDeleteAsync(RedisKeyHelper.DistributedLock(resource));
        var writerLease = await redisLock.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(2));
        writerLease.Success.Should().BeTrue();

        var unregisterTask = Task.Run(() => unregister.HandleAsync(
            new UnregisterPluginCommand(_pluginId, 1, 1)));
        await Task.Delay(300);

        var service = await _services.GetAsync(_serviceId);
        service!.SetPluginBindings([Binding(_pluginId)]);
        var revision = await _services.GetConfigurationRevisionAsync();
        await _services.UpdateFencedAsync(
            service,
            new FencedPluginWrite(
                [PluginId.From(_pluginId)],
                [writerLease.Token!],
                [1],
                [1],
                revision));
        await redisLock.ReleaseAsync(resource, writerLease.Token!);

        var act = () => unregisterTask;
        await act.Should().ThrowAsync<PluginReferencedException>();
        (await _plugins.GetAsync(PluginId.From(_pluginId))).Should().NotBeNull();
        (await _services.GetAsync(_serviceId))!.PluginBindings
            .Should().ContainSingle(binding => binding.PluginId.Value == _pluginId);
    }

    private static Domain.Aggregates.Plugin.Plugin ValidPlugin(string id)
    {
        var plugin = Domain.Aggregates.Plugin.Plugin.Register(
            PluginId.From(id),
            new PluginRegistrationMetadata(
                "1.0", id, "1.0.0", null, "BitWrite", null, null, null,
                $"{id}.package", "sha256:test", PluginRegistrationGroup.ServiceRoute,
                new PluginCompatibilityMetadata("1.0.0", ["net10.0"], ["20.0.0"]),
                [], [], [], null));
        plugin.AssignRegistrationIncarnation(1);
        return plugin;
    }

    private DomainRoute NewRouteWithBindings() =>
        DomainRoute.Create(
            DomainHttpMethod.Get,
            UpstreamPath.From($"/binding-{Guid.NewGuid():N}"),
            _serviceId,
            [DownstreamTarget.Create("http", "localhost", 5001)],
            $"binding-{Guid.NewGuid():N}",
            null,
            pluginBindings: [Binding(_pluginId)]);

    private PluginBinding Binding(string pluginId) =>
        new(PluginId.From(pluginId), true, null, PluginActivation.Inherit);

    private async Task SeedRegistrationAsync(
        string pluginId,
        string incarnation,
        string revision,
        string token)
    {
        await _database.HashSetAsync(
            RedisKeyHelper.Plugin(PluginId.From(pluginId)),
            [
                new HashEntry("RegistrationIncarnation", incarnation),
                new HashEntry("RegistrationRevision", revision),
            ]);
        await _database.SetAddAsync("ocelot:index:plugins", pluginId);
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}"),
            token,
            TimeSpan.FromMinutes(1));
    }

    private Task WriteServiceAsync(
        Domain.Aggregates.Service.Service service,
        string token,
        long? incarnation = null,
        long? registrationRevision = null,
        long? configurationRevision = null) =>
        _services.UpdateFencedAsync(
            service,
            new FencedPluginWrite(
                [PluginId.From(_pluginId)],
                [token],
                [incarnation ?? 1],
                [registrationRevision ?? 1],
                configurationRevision ?? 1));

    private Task WriteRouteAsync(DomainRoute route, string token) =>
        _routes.UpdateFencedAsync(
            route,
            new FencedPluginWrite(
                [PluginId.From(_pluginId)],
                [token],
                [1],
                [1],
                1));

    private async Task AssertNoServiceBindingAsync()
    {
        (await _services.GetAsync(_serviceId))!.PluginBindings.Should().BeEmpty();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
    }
}
