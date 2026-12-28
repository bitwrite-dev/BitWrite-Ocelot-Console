using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using Moq;
using StackExchange.Redis;
using Xunit;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

/// <summary>
/// Round-trip tests for the repositories that rehydrate aggregates.
///
/// The defect these guard against: reads called the domain's Create factory
/// instead of a reconstitution path. Create mints a new id, so reading the same
/// record twice produced two different ids — observed live, where a service
/// returned a different id on every request and creating a route against it
/// failed with "Service not found".
/// </summary>
public class RepositoryRoundTripTests
{
    private readonly Mock<IDatabase> _db = new();
    private readonly Dictionary<string, HashEntry[]> _store = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);

    public RepositoryRoundTripTests()
    {
        var mux = new Mock<IConnectionMultiplexer>();
        mux.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_db.Object);

        _db.Setup(d => d.HashSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<HashEntry[]>(), It.IsAny<CommandFlags>()))
            .Returns<RedisKey, HashEntry[], CommandFlags>((key, entries, _) =>
            {
                _store[key.ToString()!] = entries;
                return Task.CompletedTask;
            });

        _db.Setup(d => d.HashGetAllAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .Returns<RedisKey, CommandFlags>((key, _) =>
                Task.FromResult(_store.TryGetValue(key.ToString()!, out var entries)
                    ? entries
                    : Array.Empty<HashEntry>()));

        // The Route.Key uniqueness claim is a string key written with SET NX.
        _db.Setup(d => d.StringSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(),
                It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .Returns<RedisKey, RedisValue, Nullable<TimeSpan>, bool, When, CommandFlags>((key, value, _, _, when, _) =>
            {
                var name = key.ToString()!;
                if (when == When.NotExists && _strings.ContainsKey(name))
                {
                    return Task.FromResult(false);
                }

                _strings[name] = value.ToString()!;
                return Task.FromResult(true);
            });

        _db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .Returns<RedisKey, CommandFlags>((key, _) =>
                Task.FromResult(_strings.TryGetValue(key.ToString()!, out var value)
                    ? (RedisValue)value
                    : RedisValue.Null));

        _db.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .Returns<RedisKey, CommandFlags>((key, _) =>
                Task.FromResult(_strings.Remove(key.ToString()!)));

        RevisionScriptEmulator.Setup(_db, _store, _strings);
    }


    [Fact]
    public async Task Route_DuplicateKey_IsRejectedByTheRepository()
    {
        var repository = NewRoutes();
        var first = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/first"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "shared-key");
        var second = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/second"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "shared-key");

        await repository.AddAsync(first);

        var act = () => repository.AddAsync(second);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("DUPLICATE_ROUTE_KEY");
    }

    [Fact]
    public async Task Route_KeyIsReleasedWhenRenamed()
    {
        var repository = NewRoutes();
        var first = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/first"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "shared-key");
        await repository.AddAsync(first);

        first.UpdateKey("renamed-key");
        await repository.UpdateAsync(first);

        var second = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/second"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "shared-key");

        var act = () => repository.AddAsync(second);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Route_KeyIsReleasedWhenDeleted()
    {
        var repository = NewRoutes();
        var first = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/first"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "shared-key");
        await repository.AddAsync(first);

        await repository.DeleteAsync(first.Id);

        var second = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/second"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "shared-key");

        var act = () => repository.AddAsync(second);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Route_RenameAcquiresTheNewClaimAndReleasesTheOld()
    {
        var repository = NewRoutes();
        var route = CreateRoute("old-key");
        await repository.AddAsync(route);

        route.UpdateKey("new-key");
        await repository.UpdateAsync(route);

        // The old key is free again.
        var reuseOld = () => repository.AddAsync(CreateRoute("old-key"));
        await reuseOld.Should().NotThrowAsync();

        // The new key is held for the renamed route.
        var reuseNew = () => repository.AddAsync(CreateRoute("new-key"));
        (await reuseNew.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("DUPLICATE_ROUTE_KEY");
    }

    [Fact]
    public async Task Route_RenameToADuplicateKey_LeavesTheOldClaimAndRouteUnchanged()
    {
        var repository = NewRoutes();
        var owner = CreateRoute("target-key");
        await repository.AddAsync(owner);
        var renaming = CreateRoute("original-key");
        await repository.AddAsync(renaming);

        renaming.UpdateKey("target-key");
        var act = () => repository.UpdateAsync(renaming);
        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("DUPLICATE_ROUTE_KEY");

        // The persisted Route still carries the old key.
        var stored = await repository.GetAsync(renaming.Id);
        stored!.Key.Should().Be("original-key");

        // The old claim is still held by the renaming route.
        var reuseOld = () => repository.AddAsync(CreateRoute("original-key"));
        await reuseOld.Should().ThrowAsync<DomainException>();

        // The target claim is still held by its owner: the failed rename never released it.
        var reuseTarget = () => repository.AddAsync(CreateRoute("target-key"));
        await reuseTarget.Should().ThrowAsync<DomainException>();
    }

    [Fact]
    public async Task Route_RenamePersistenceFailure_ReleasesTheNewClaimAndPreservesTheOld()
    {
        var repository = NewRoutes();
        var route = CreateRoute("original-key");
        await repository.AddAsync(route);

        route.UpdateKey("new-key");

        // Fail only the hash write for this route.
        // Persistence now runs through the revision-tracked Lua script. Fail only
        // this route's record write, so the later claim assertions still run.
        _db.Setup(d => d.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.Is<RedisKey[]>(keys => keys[0].ToString()!.EndsWith(
                    route.Id.Value.ToString(), StringComparison.Ordinal)),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ThrowsAsync(new InvalidOperationException("storage unavailable"));

        var act = () => repository.UpdateAsync(route);
        await act.Should().ThrowAsync<InvalidOperationException>();

        // The newly acquired claim was released.
        var reuseNew = () => repository.AddAsync(CreateRoute("new-key"));
        await reuseNew.Should().NotThrowAsync();

        // The old claim was preserved: the persisted Route still uses it.
        var reuseOld = () => repository.AddAsync(CreateRoute("original-key"));
        (await reuseOld.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("DUPLICATE_ROUTE_KEY");
    }

    private static Route CreateRoute(string key) =>
        Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From($"/api/{key}"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: key);

    [Fact]
    public async Task PluginActivationProfile_ShouldRoundTrip()
    {
        var repository = NewActivationProfile();
        var profile = PluginActivationProfile.Create();
        var rateLimiting = PluginId.From("plugin-rate-limiting");
        var audit = PluginId.From("plugin-audit");
        profile.SetActivation(PluginActivationScope.Gateway, rateLimiting, PluginActivation.Enabled);
        profile.SetActivation(PluginActivationScope.Gateway, audit, PluginActivation.Disabled);
        profile.SetGatewayPluginOrder([audit]);
        profile.SetServiceRoutePluginOrder([audit, rateLimiting]);

        await repository.UpdateAsync(profile);
        var loaded = await repository.GetAsync();

        loaded.Find(PluginActivationScope.Gateway, rateLimiting)!.Activation
            .Should().Be(PluginActivation.Enabled);
        loaded.Find(PluginActivationScope.Gateway, audit)!.Activation
            .Should().Be(PluginActivation.Disabled);
        loaded.GatewayPluginOrder.Select(id => id.Value).Should().Equal("plugin-audit");
        loaded.ServiceRoutePluginOrder.Select(id => id.Value)
            .Should().Equal("plugin-audit", "plugin-rate-limiting");
    }

    [Fact]
    public async Task Service_ShouldPreservePluginBindings()
    {
        var repository = NewServices();
        var service = Service.Create("orders");
        service.SetPluginBindings(
        [
            new PluginBinding(
                PluginId.From("plugin-rate-limiting"),
                Required: true,
                Configuration: """{"limit":5}""",
                Activation: PluginActivation.Enabled),
        ]);

        await repository.AddAsync(service);
        var loaded = await repository.GetAsync(service.Id);

        loaded!.PluginBindings.Should().ContainSingle();
        loaded.PluginBindings[0].PluginId.Value.Should().Be("plugin-rate-limiting");
        loaded.PluginBindings[0].Configuration.Should().Be("""{"limit":5}""");
        loaded.PluginBindings[0].Activation.Should().Be(PluginActivation.Enabled);
    }

    [Fact]
    public async Task Route_ShouldPreservePluginBindingActivation()
    {
        var repository = NewRoutes();
        var route = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/activation"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "activation-route",
            pluginBindings:
            [
                new PluginBinding(
                    PluginId.From("plugin-rate-limiting"),
                    Required: false,
                    Activation: PluginActivation.Disabled),
            ]);

        await repository.AddAsync(route);
        var loaded = await repository.GetAsync(route.Id);

        loaded!.PluginBindings.Should().ContainSingle();
        loaded.PluginBindings[0].Activation.Should().Be(PluginActivation.Disabled);
        loaded.PluginBindings[0].Required.Should().BeFalse();
    }

    [Fact]
    public async Task Service_ShouldRejectUnsupportedLegacyPluginBindingData()
    {
        var repository = NewServices();
        var service = Service.Create("orders");
        await repository.AddAsync(service);

        ReplaceStoredPluginBindings(
            "[{\"plugin\":\"legacy-plugin\",\"required\":true}]");

        var act = () => repository.GetAsync(service.Id);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*Service PluginBindings*PluginId-based format*");
    }

    [Fact]
    public async Task Route_ShouldRejectInvalidPluginBindingActivationInsteadOfDefaultingToInherit()
    {
        var repository = NewRoutes();
        var route = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/legacy-binding"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "legacy-binding-route");
        await repository.AddAsync(route);

        ReplaceStoredPluginBindings(
            "[{\"pluginId\":\"plugin-rate-limiting\",\"required\":true,\"configuration\":null,\"activation\":\"Active\"}]");

        var act = () => repository.GetAsync(route.Id);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*Route PluginBindings*unsupported value*");
    }

    private void ReplaceStoredPluginBindings(string json)
    {
        var key = _store.Keys.Single();
        _store[key] = _store[key]
            .Select(entry => entry.Name.ToString() == "PluginBindings"
                ? new HashEntry("PluginBindings", json)
                : entry)
            .ToArray();
    }

    private RedisServiceRepository NewServices()
    {
        var mux = new Mock<IConnectionMultiplexer>();
        mux.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_db.Object);
        return new RedisServiceRepository(mux.Object, TestEnvironment.Context());
    }

    private RedisRouteRepository NewRoutes()
    {
        var mux = new Mock<IConnectionMultiplexer>();
        mux.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_db.Object);
        return new RedisRouteRepository(mux.Object, TestEnvironment.Context());
    }

    private RedisPluginActivationProfileRepository NewActivationProfile()
    {
        var mux = new Mock<IConnectionMultiplexer>();
        mux.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_db.Object);
        return new RedisPluginActivationProfileRepository(mux.Object, TestEnvironment.Context());
    }

    [Fact]
    public async Task Service_ShouldReturnTheSameIdOnEveryRead()
    {
        var repository = NewServices();
        var created = Service.Create("user-service", "the description");
        created.AddHost("host-a", 5001, weight: 3);
        created.AddHost("host-b", 5002);

        await repository.AddAsync(created);

        var first = await repository.GetAsync(created.Id);
        var second = await repository.GetAsync(created.Id);

        first.Should().NotBeNull();
        first!.Id.Should().Be(created.Id);
        second!.Id.Should().Be(created.Id);
    }

    [Fact]
    public async Task Service_ShouldNotSwapNameAndDescription()
    {
        var repository = NewServices();
        var created = Service.Create("user-service", "the description");

        await repository.AddAsync(created);

        var loaded = await repository.GetAsync(created.Id);

        // Create's first parameter is `name`; passing the id there put a UUID in
        // Name and the real name in Description.
        loaded!.Name.Should().Be("user-service");
        loaded.Description.Should().Be("the description");
    }

    [Fact]
    public async Task Service_ShouldPreserveEndpoints()
    {
        var repository = NewServices();
        var created = Service.Create("svc");
        created.AddHost("host-a", 5001, weight: 3);
        created.AddHost("host-b", 5002);

        await repository.AddAsync(created);

        var loaded = await repository.GetAsync(created.Id);

        // ServiceEndpoint has internal setters, so a direct deserialize produced
        // entries with an empty host and port 0.
        loaded!.Endpoints.Should().HaveCount(2);
        loaded.Endpoints[0].Host.Should().Be("host-a");
        loaded.Endpoints[0].Port.Should().Be(5001);
        loaded.Endpoints[0].Weight.Should().Be(3);
        loaded.Endpoints[1].Host.Should().Be("host-b");
    }

    [Fact]
    public async Task Service_ShouldPreserveTimestamps()
    {
        var repository = NewServices();
        var created = Service.Create("svc");

        await repository.AddAsync(created);
        var loaded = await repository.GetAsync(created.Id);

        loaded!.CreatedAt.Should().Be(created.CreatedAt);
        loaded.UpdatedAt.Should().Be(created.UpdatedAt);
    }

    [Fact]
    public async Task Route_ShouldReturnTheSameIdOnEveryRead()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "user-orders",
            host: "example.com");

        await repository.AddAsync(created);

        var first = await repository.GetAsync(created.Id);
        var second = await repository.GetAsync(created.Id);

        first!.Id.Should().Be(created.Id);
        second!.Id.Should().Be(created.Id);
    }

    [Fact]
    public async Task Route_ShouldPreserveDownstreamTargets()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget>
            {
                DownstreamTarget.Create("http", "host-a", 5001),
                DownstreamTarget.Create("https", "host-b", 5002, "/v2"),
            },
            key: $"route-{Guid.NewGuid():N}");

        await repository.AddAsync(created);
        var loaded = await repository.GetAsync(created.Id);

        // DownstreamTarget has a private constructor, so a direct deserialize
        // threw. GetAllAsync swallowed it, emptying the whole route list.
        loaded!.DownstreamTargets.Should().HaveCount(2);
        loaded.DownstreamTargets[0].Host.Should().Be("host-a");
        loaded.DownstreamTargets[1].Scheme.Should().Be("https");
        loaded.DownstreamTargets[1].Port.Should().Be(5002);
        loaded.DownstreamTargets[1].Path.Should().Be("/v2");
    }

    [Fact]
    public async Task Route_ShouldNotDuplicateDownstreamTargets()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: $"route-{Guid.NewGuid():N}");

        await repository.AddAsync(created);
        var loaded = await repository.GetAsync(created.Id);

        // The old read called Create (which appends) and then appended again.
        loaded!.DownstreamTargets.Should().HaveCount(1);
    }

    [Fact]
    public async Task Route_ShouldPreserveDisabledState()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: $"route-{Guid.NewGuid():N}");
        created.Disable();

        await repository.AddAsync(created);
        var loaded = await repository.GetAsync(created.Id);

        // Create always yields IsEnabled = true, so reloading undid a disable.
        loaded!.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Route_ShouldPreserveTheFriendlyKeyAndHostSeparately()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: "user-orders",
            host: "example.com");

        await repository.AddAsync(created);
        var loaded = await repository.GetAsync(created.Id);

        // The caller-supplied key was never persisted, so the composite RouteKey
        // signature came back in its place. The old read also passed the host
        // into the key parameter slot.
        loaded!.Key.Should().Be("user-orders");
        loaded.Host.Should().Be("example.com");
    }

    [Fact]
    public async Task Route_ShouldPreserveTimestamps()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: $"route-{Guid.NewGuid():N}");

        await repository.AddAsync(created);
        var loaded = await repository.GetAsync(created.Id);

        loaded!.CreatedAt.Should().Be(created.CreatedAt);
        loaded.UpdatedAt.Should().Be(created.UpdatedAt);
    }

    [Fact]
    public async Task Route_ShouldPreserveThePendingCaptureFlag()
    {
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: $"route-{Guid.NewGuid():N}");

        created.MarkAsCaptured();
        await repository.AddAsync(created);

        var loaded = await repository.GetAsync(created.Id);

        loaded!.IsDraft.Should().BeFalse();
    }

    [Fact]
    public async Task Service_ShouldPreserveThePendingCaptureFlag()
    {
        var repository = NewServices();
        var created = Service.Create("user-service");
        created.AddHost("host-a", 5001);

        await repository.AddAsync(created);

        var loaded = await repository.GetAsync(created.Id);

        // A service is created pending capture; if the flag were dropped on the
        // write the page would report nothing pending immediately after a change.
        loaded!.IsDraft.Should().BeTrue();

        created.MarkAsCaptured();
        await repository.UpdateAsync(created);
        loaded = await repository.GetAsync(created.Id);

        loaded!.IsDraft.Should().BeFalse();
    }

    [Fact]
    public async Task ARecordStoredBeforeTheFlagExisted_ReadsAsCaptured()
    {
        // Migration correctness: rows written before the field carries none. They
        // must not read as everything pending, which would claim a change the
        // operator never made after every upgrade.
        var repository = NewRoutes();
        var created = Route.Create(
            HttpMethod.Parse("GET"),
            UpstreamPath.From("/api/users"),
            ServiceId.New(),
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "host-a", 5001) },
            key: $"route-{Guid.NewGuid():N}");

        await repository.AddAsync(created);

        // Drop the field the way an older row would have stored it.
        var key = _store.Keys.Single();
        _store[key] = _store[key].Where(e => e.Name != "IsDraft").ToArray();

        var loaded = await repository.GetAsync(created.Id);

        loaded!.IsDraft.Should().BeFalse();
    }
}
