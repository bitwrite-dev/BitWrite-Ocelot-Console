using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainService = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public sealed class PluginBindingFencingApplicationTests
{
    [Fact]
    public async Task CoordinatorAcquiresInOrdinalOrderAndReleasesInReverse()
    {
        var (locks, acquired, released) = LockMock();
        var lease = await PluginFenceCoordinator.AcquireAsync(
            locks.Object,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            CancellationToken.None);

        await PluginFenceCoordinator.ReleaseAsync(locks.Object, lease.HeldLocks, null);

        lease.PluginIds.Select(id => id.Value).Should().Equal("plugin-a", "plugin-b");
        acquired.Should().Equal("plugin-reference:plugin-a", "plugin-reference:plugin-b");
        released.Should().Equal("plugin-reference:plugin-b", "plugin-reference:plugin-a");
    }

    [Fact]
    public async Task CoordinatorReleasesAcquiredLocksWhenLaterAcquisitionFails()
    {
        var (locks, _, released) = LockMock();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:plugin-b",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(false, null, "timeout"));

        var act = () => PluginFenceCoordinator.AcquireAsync(
            locks.Object,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            CancellationToken.None);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_LOCK_UNAVAILABLE");
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task CoordinatorReleasesAcquiredLocksOnCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var (locks, _, released) = LockMock();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:plugin-b",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));
        cancellation.Cancel();

        var act = () => PluginFenceCoordinator.AcquireAsync(
            locks.Object,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task CoordinatorAttemptsEveryReleaseAfterOneFails()
    {
        var (locks, _, released) = LockMock();
        var logger = new Mock<ILogger>();
        var lease = await PluginFenceCoordinator.AcquireAsync(
            locks.Object,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            CancellationToken.None);
        locks.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-b",
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => released.Add(resource))
            .ThrowsAsync(new InvalidOperationException("release failed"));

        await PluginFenceCoordinator.ReleaseAsync(locks.Object, lease.HeldLocks, logger.Object);

        released.Should().Equal("plugin-reference:plugin-b", "plugin-reference:plugin-a");
        logger.Verify(
            log => log.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task CoordinatorLogsCleanupFailureDuringPartialAcquisitionAndReleasesRemainingLocks()
    {
        var released = new List<string>();
        var logger = new Mock<ILogger>();
        var locks = new Mock<IFencedDistributedLock>();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string resource, TimeSpan _, TimeSpan? __, CancellationToken ___) =>
                resource == "plugin-reference:plugin-c"
                    ? new FencedLockResult(false, null, "timeout")
                    : new FencedLockResult(true, $"epoch:1:{resource}", null));
        locks.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-b",
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("release failed"));
        locks.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-a",
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => released.Add(resource))
            .Returns(Task.CompletedTask);

        var act = () => PluginFenceCoordinator.AcquireAsync(
            locks.Object,
            [DomainPluginId.From("plugin-c"), DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            CancellationToken.None,
            logger.Object);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_LOCK_UNAVAILABLE");
        released.Should().Equal("plugin-reference:plugin-a");
        logger.Verify(
            log => log.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task ServiceBindingHandlerPassesFenceAndReleasesLock()
    {
        var services = new Mock<IServiceRepository>();
        var plugins = PluginMock();
        var catalog = new Mock<IConfigurationPluginCatalog>();
        var (locks, _, released) = LockMock();
        var service = DomainService.Create("svc");
        services.Setup(repository => repository.GetAsync(
                It.IsAny<ServiceId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(service);
        services.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(11);
        var handler = new ServicePluginBindingCommandHandler(
            services.Object, plugins.Object, catalog.Object, locks.Object);

        await handler.HandleAsync(new SetServicePluginBindingCommand(
            service.Id,
            DomainPluginId.From("plugin-a"),
            true,
            null,
            PluginActivation.Inherit));

        services.Verify(repository => repository.UpdateFencedAsync(
            service,
            It.Is<FencedPluginWrite>(fence =>
                fence.PluginIds.Select(id => id.Value).SequenceEqual(new[] { "plugin-a" }) &&
                fence.LockTokens.SequenceEqual(new[] { "epoch:1:plugin-a" }) &&
                fence.Incarnations.SequenceEqual(new long[] { 3 }) &&
                fence.RegistrationRevisions.SequenceEqual(new long[] { 4 }) &&
                fence.ExpectedConfigurationRevision == 11),
            It.IsAny<CancellationToken>()), Times.Once);
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task ServiceBindingHandlerPropagatesRevisionConflictAndReleasesLock()
    {
        var services = new Mock<IServiceRepository>();
        var plugins = PluginMock();
        var catalog = new Mock<IConfigurationPluginCatalog>();
        var (locks, _, released) = LockMock();
        var service = DomainService.Create("svc");
        services.Setup(repository => repository.GetAsync(
                It.IsAny<ServiceId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(service);
        services.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(11);
        services.Setup(repository => repository.UpdateFencedAsync(
                It.IsAny<DomainService>(),
                It.IsAny<FencedPluginWrite>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DomainException("stale", "PLUGIN_REVISION_CONFLICT"));
        var handler = new ServicePluginBindingCommandHandler(
            services.Object, plugins.Object, catalog.Object, locks.Object);

        var act = () => handler.HandleAsync(new SetServicePluginBindingCommand(
            service.Id,
            DomainPluginId.From("plugin-a"),
            true,
            null,
            PluginActivation.Inherit));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task RemoveServiceBindingFailsClosedWhenRegistrationIsMissing()
    {
        var services = new Mock<IServiceRepository>();
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPlugin?)null);
        var catalog = new Mock<IConfigurationPluginCatalog>();
        var (locks, _, released) = LockMock();
        var handler = new ServicePluginBindingCommandHandler(
            services.Object, plugins.Object, catalog.Object, locks.Object);

        var act = () => handler.HandleAsync(new RemoveServicePluginBindingCommand(
            ServiceId.New(), DomainPluginId.From("plugin-a")));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_NOT_REGISTERED");
        services.Verify(repository => repository.UpdateFencedAsync(
            It.IsAny<DomainService>(),
            It.IsAny<FencedPluginWrite>(),
            It.IsAny<CancellationToken>()), Times.Never);
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task RouteBindingHandlerPassesFenceAndReleasesLock()
    {
        var routes = new Mock<IRouteRepository>();
        var plugins = PluginMock();
        var catalog = new Mock<IConfigurationPluginCatalog>();
        var (locks, _, released) = LockMock();
        var route = StoredRoute();
        routes.Setup(repository => repository.GetAsync(It.IsAny<RouteId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(route);
        routes.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(7);
        var handler = new RoutePluginBindingCommandHandler(
            routes.Object, plugins.Object, catalog.Object, locks.Object);

        await handler.HandleAsync(new SetRoutePluginBindingCommand(
            route.Id,
            DomainPluginId.From("plugin-a"),
            true,
            null,
            PluginActivation.Inherit));

        routes.Verify(repository => repository.UpdateFencedAsync(
            route,
            It.Is<FencedPluginWrite>(fence =>
                fence.LockTokens.SequenceEqual(new[] { "epoch:1:plugin-a" }) &&
                fence.Incarnations.SequenceEqual(new long[] { 3 }) &&
                fence.RegistrationRevisions.SequenceEqual(new long[] { 4 }) &&
                fence.ExpectedConfigurationRevision == 7),
            It.IsAny<CancellationToken>()), Times.Once);
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task CreateRouteWithBindingsUsesFencedAdd()
    {
        var routes = new Mock<IRouteRepository>();
        var services = new Mock<IServiceRepository>();
        var plugins = PluginMock();
        var events = new Mock<IDomainEventDispatcher>();
        var (locks, _, released) = LockMock();
        var service = DomainService.Create("svc");
        services.Setup(repository => repository.GetAsync(service.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(service);
        routes.Setup(repository => repository.GetConfigurationRevisionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);
        events.Setup(dispatcher => dispatcher.DispatchAsync(
                It.IsAny<DomainEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var handler = new CreateRouteCommandHandler(
            routes.Object, services.Object, plugins.Object, locks.Object, events.Object);

        await handler.HandleAsync(new CreateRouteCommand(
            "route-key",
            DomainHttpMethod.Get,
            UpstreamPath.From("/created"),
            service.Id,
            [DownstreamTarget.Create("http", "localhost", 5001)],
            PluginBindings: [new PluginBinding(
                DomainPluginId.From("plugin-a"), true, null, PluginActivation.Inherit)]));

        routes.Verify(repository => repository.AddFencedAsync(
            It.IsAny<DomainRoute>(),
            It.Is<FencedPluginWrite>(fence =>
                fence.LockTokens.SequenceEqual(new[] { "epoch:1:plugin-a" }) &&
                fence.ExpectedConfigurationRevision == 5),
            It.IsAny<CancellationToken>()), Times.Once);
        routes.Verify(repository => repository.AddAsync(
            It.IsAny<DomainRoute>(), It.IsAny<CancellationToken>()), Times.Never);
        released.Should().Equal("plugin-reference:plugin-a");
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
                var token = resource == "plugin-reference:plugin-a"
                    ? "epoch:1:plugin-a"
                    : "epoch:1:plugin-b";
                return new FencedLockResult(true, token, null);
            });
        locks.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => released.Add(resource))
            .Returns(Task.CompletedTask);
        return (locks, acquired, released);
    }

    private static Mock<IPluginRepository> PluginMock()
    {
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainPlugin.Reconstitute(
                DomainPluginId.From("plugin-a"),
                new PluginRegistrationMetadata(
                    "1.0", "plugin-a", "1.0.0", null, "BitWrite", null, null, null,
                    "plugin-a.package", "sha256:test", PluginRegistrationGroup.ServiceRoute,
                    new PluginCompatibilityMetadata("1.0.0", ["net10.0"], ["20.0.0"]),
                    [], [], [], null),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                3,
                4));
        return plugins;
    }

    private static DomainRoute StoredRoute() =>
        DomainRoute.Create(
            DomainHttpMethod.Get,
            UpstreamPath.From("/stored"),
            ServiceId.New(),
            [DownstreamTarget.Create("http", "localhost", 5001)],
            $"stored-{Guid.NewGuid():N}",
            null,
            pluginBindings: []);
}
