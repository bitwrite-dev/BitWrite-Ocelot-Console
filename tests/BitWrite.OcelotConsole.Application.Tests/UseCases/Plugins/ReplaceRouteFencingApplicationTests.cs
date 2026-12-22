using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Moq;
using Xunit;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public sealed class ReplaceRouteFencingApplicationTests
{
    [Fact]
    public async Task ChangedLockSetAfterInitialReadIsRetriedWithUpdatedLocks()
    {
        var initial = StoredRoute("plugin-a");
        var authoritative = StoredRoute("plugin-c");
        var routes = new Mock<IRouteRepository>();
        routes.SetupSequence(repository => repository.GetAsync(
                It.IsAny<RouteId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(initial)
            .ReturnsAsync(authoritative)
            .ReturnsAsync(authoritative);
        routes.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);
        var (locks, acquired, released) = LockMock();
        var handler = Handler(routes, PluginMock(
            ("plugin-a", 1, 1),
            ("plugin-b", 1, 1),
            ("plugin-c", 1, 1)), locks);

        await handler.HandleAsync(Command(initial, "plugin-b"));

        acquired.Should().Equal(
            "plugin-reference:plugin-a",
            "plugin-reference:plugin-b",
            "plugin-reference:plugin-b",
            "plugin-reference:plugin-c");
        released.Should().Equal(
            "plugin-reference:plugin-b",
            "plugin-reference:plugin-a",
            "plugin-reference:plugin-c",
            "plugin-reference:plugin-b");
        routes.Verify(repository => repository.UpdateFencedAsync(
            It.IsAny<DomainRoute>(),
            It.Is<FencedPluginWrite>(fence =>
                fence.PluginIds.Select(id => id.Value).SequenceEqual(new[] { "plugin-b", "plugin-c" }) &&
                fence.LockTokens.SequenceEqual(new[] { "epoch:1:plugin-b", "epoch:1:plugin-c" }) &&
                fence.ExpectedConfigurationRevision == 5),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RepeatedLockSetInstabilityFailsWithoutMutation()
    {
        var initial = StoredRoute("plugin-a");
        var routes = new Mock<IRouteRepository>();
        routes.SetupSequence(repository => repository.GetAsync(
                It.IsAny<RouteId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(initial)
            .ReturnsAsync(StoredRoute("plugin-c"))
            .ReturnsAsync(StoredRoute("plugin-d"))
            .ReturnsAsync(StoredRoute("plugin-e"));
        var (locks, _, released) = LockMock();
        var handler = Handler(routes, PluginMock(
            ("plugin-a", 1, 1),
            ("plugin-b", 1, 1),
            ("plugin-c", 1, 1),
            ("plugin-d", 1, 1),
            ("plugin-e", 1, 1)), locks);

        var act = () => handler.HandleAsync(Command(initial, "plugin-b"));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        routes.Verify(repository => repository.UpdateFencedAsync(
            It.IsAny<DomainRoute>(),
            It.IsAny<FencedPluginWrite>(),
            It.IsAny<CancellationToken>()), Times.Never);
        released.Should().Equal(
            "plugin-reference:plugin-b",
            "plugin-reference:plugin-a",
            "plugin-reference:plugin-c",
            "plugin-reference:plugin-b",
            "plugin-reference:plugin-d",
            "plugin-reference:plugin-b");
    }

    [Fact]
    public async Task FencedReplacePropagatesTokensAndLifecycleAndReleasesLocks()
    {
        var route = StoredRoute("plugin-a");
        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAsync(
                It.IsAny<RouteId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(route);
        routes.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(9);
        var (locks, _, released) = LockMock();
        var handler = Handler(routes, PluginMock(
            ("plugin-a", 3, 4),
            ("plugin-b", 5, 6)), locks);

        await handler.HandleAsync(Command(route, "plugin-b"));

        routes.Verify(repository => repository.UpdateFencedAsync(
            route,
            It.Is<FencedPluginWrite>(fence =>
                fence.PluginIds.Select(id => id.Value).SequenceEqual(new[] { "plugin-a", "plugin-b" }) &&
                fence.LockTokens.SequenceEqual(new[] { "epoch:1:plugin-a", "epoch:1:plugin-b" }) &&
                fence.Incarnations.SequenceEqual(new long[] { 3, 5 }) &&
                fence.RegistrationRevisions.SequenceEqual(new long[] { 4, 6 }) &&
                fence.ExpectedConfigurationRevision == 9),
            It.IsAny<CancellationToken>()), Times.Once);
        released.Should().Equal("plugin-reference:plugin-b", "plugin-reference:plugin-a");
    }

    [Fact]
    public async Task EmptyLockSetUsesRevisionValidatedPersistence()
    {
        var route = StoredRoute();
        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAsync(
                It.IsAny<RouteId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(route);
        routes.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(12);
        var (locks, _, _) = LockMock();
        var handler = Handler(routes, new Mock<IPluginRepository>(), locks);

        await handler.HandleAsync(Command(route, null));

        routes.Verify(repository => repository.UpdateFencedAsync(
            route,
            It.Is<FencedPluginWrite>(fence =>
                fence.PluginIds.Count == 0 &&
                fence.ExpectedConfigurationRevision == 12),
            It.IsAny<CancellationToken>()), Times.Once);
        routes.Verify(repository => repository.UpdateAsync(
            It.IsAny<DomainRoute>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EmptyLockSetCasConflictIsPropagatedAndRouteIsNotUpdated()
    {
        var route = StoredRoute();
        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAsync(
                It.IsAny<RouteId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(route);
        routes.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(12);
        routes.Setup(repository => repository.UpdateFencedAsync(
                It.IsAny<DomainRoute>(),
                It.IsAny<FencedPluginWrite>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DomainException("stale", "PLUGIN_REVISION_CONFLICT"));
        var (locks, _, _) = LockMock();
        var handler = Handler(routes, new Mock<IPluginRepository>(), locks);

        var act = () => handler.HandleAsync(Command(route, null));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        routes.Verify(repository => repository.UpdateAsync(
            It.IsAny<DomainRoute>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static ReplaceRouteCommandHandler Handler(
        Mock<IRouteRepository> routes,
        Mock<IPluginRepository> plugins,
        Mock<IFencedDistributedLock> locks)
    {
        var services = new Mock<IServiceRepository>();
        var events = new Mock<IDomainEventDispatcher>();
        events.Setup(dispatcher => dispatcher.DispatchAsync(
                It.IsAny<DomainEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return new ReplaceRouteCommandHandler(
            routes.Object,
            services.Object,
            plugins.Object,
            locks.Object,
            events.Object);
    }

    private static ReplaceRouteCommand Command(DomainRoute route, string? pluginId)
    {
        var bindings = pluginId is null
            ? Array.Empty<PluginBinding>()
            : new[]
            {
                new PluginBinding(
                    DomainPluginId.From(pluginId), true, null, PluginActivation.Inherit),
            };
        return new ReplaceRouteCommand(
            route.Id,
            DomainHttpMethod.Get,
            UpstreamPath.From("/replacement"),
            route.ServiceId,
            [DownstreamTarget.Create("http", "localhost", 5001)],
            Key: route.Key,
            PluginBindings: bindings);
    }

    private static DomainRoute StoredRoute(params string[] pluginIds) =>
        DomainRoute.Create(
            DomainHttpMethod.Get,
            UpstreamPath.From("/stored"),
            ServiceId.New(),
            [DownstreamTarget.Create("http", "localhost", 5001)],
            $"stored-{Guid.NewGuid():N}",
            null,
            pluginBindings: pluginIds
                .Select(pluginId => new PluginBinding(
                    DomainPluginId.From(pluginId), true, null, PluginActivation.Inherit))
                .ToArray());

    private static Mock<IPluginRepository> PluginMock(
        params (string Id, long Incarnation, long Revision)[] plugins)
    {
        var byId = plugins.ToDictionary(
            plugin => plugin.Id,
            plugin => DomainPlugin.Reconstitute(
                DomainPluginId.From(plugin.Id),
                new PluginRegistrationMetadata(
                    "1.0", plugin.Id, "1.0.0", null, "BitWrite", null, null, null,
                    $"{plugin.Id}.package", "sha256:test", PluginRegistrationGroup.ServiceRoute,
                    new PluginCompatibilityMetadata("1.0.0", ["net10.0"], ["20.0.0"]),
                    [], [], [], null),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                plugin.Incarnation,
                plugin.Revision),
            StringComparer.Ordinal);
        var repository = new Mock<IPluginRepository>();
        repository.Setup(candidate => candidate.GetAsync(
                It.IsAny<DomainPluginId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPluginId id, CancellationToken _) => byId.GetValueOrDefault(id.Value));
        return repository;
    }

    private static (Mock<IFencedDistributedLock> Locks, List<string> Acquired, List<string> Released) LockMock()
    {
        var acquired = new List<string>();
        var released = new List<string>();
        var locks = new Mock<IFencedDistributedLock>();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string resource, TimeSpan _, TimeSpan? __, CancellationToken ___) =>
            {
                acquired.Add(resource);
                return new FencedLockResult(
                    true,
                    $"epoch:1:{resource["plugin-reference:".Length..]}",
                    null);
            });
        locks.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => released.Add(resource))
            .Returns(Task.CompletedTask);
        return (locks, acquired, released);
    }
}
