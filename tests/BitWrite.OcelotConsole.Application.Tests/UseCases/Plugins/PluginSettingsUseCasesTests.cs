using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginSettingsUseCasesTests
{
    private readonly Mock<IPluginRepository> _plugins = new();
    private readonly Mock<IPluginActivationProfileRepository> _profiles = new();
    private readonly Mock<IConfigurationPluginCatalog> _catalog = new();
    private readonly Mock<IDomainEventDispatcher> _events = new();
    private readonly Mock<IFencedDistributedLock> _fencedLock = new();

    public PluginSettingsUseCasesTests()
    {
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:owner", null));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                "epoch:1:owner",
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _events.Setup(dispatcher => dispatcher.DispatchAsync(
                It.IsAny<DomainEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _profiles.Setup(repository => repository.TryUpdateAsync(
                It.IsAny<PluginActivationProfile>(),
                It.IsAny<long>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _profiles.Setup(repository => repository.TryUpdateFencedAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<PluginActivationProfile>(),
                It.IsAny<long>(),
                It.IsAny<string>(),
                It.IsAny<long>(),
                It.IsAny<long>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _profiles.Setup(repository => repository.TryUpdateGatewayConfigurationFencedAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<PluginActivationProfile>(),
                It.IsAny<long>(),
                It.IsAny<string>(),
                It.IsAny<long>(),
                It.IsAny<long>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _profiles.Setup(repository => repository.TryUpdateGatewayOrderFencedAsync(
                It.IsAny<IReadOnlyList<DomainPluginId>>(),
                It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<IReadOnlyList<long>>(),
                It.IsAny<IReadOnlyList<long>>(),
                It.IsAny<PluginActivationProfile>(),
                It.IsAny<long>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    [Fact]
    public async Task EffectiveActivationMutation_IncrementsRevisionOnce()
    {
        var profile = PluginActivationProfile.Create();
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a"));
        var handler = Handler();

        var result = await handler.HandleAsync(new SetPluginActivationCommand(
            PluginActivationScope.Gateway,
            DomainPluginId.From("plugin-a"),
            PluginActivation.Enabled,
            ExpectedRevision: 1));

        result.Revision.Should().Be(2);
        _profiles.Verify(repository => repository.TryUpdateFencedAsync(
            DomainPluginId.From("plugin-a"),
            profile,
            1,
            "epoch:1:owner",
            1,
            1,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NoOpActivation_DoesNotWrite()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetActivation(
            PluginActivationScope.Gateway,
            DomainPluginId.From("plugin-a"),
            PluginActivation.Enabled);
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a"));
        var handler = Handler();

        var result = await handler.HandleAsync(new SetPluginActivationCommand(
            PluginActivationScope.Gateway,
            DomainPluginId.From("plugin-a"),
            PluginActivation.Enabled,
            ExpectedRevision: profile.Revision));

        result.Revision.Should().Be(profile.Revision);
        _profiles.Verify(repository => repository.TryUpdateAsync(
            It.IsAny<PluginActivationProfile>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StaleRevision_IsRejectedBeforeMutation()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetActivation(
            PluginActivationScope.Gateway,
            DomainPluginId.From("plugin-a"),
            PluginActivation.Enabled);
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a"));
        var handler = Handler();

        var act = () => handler.HandleAsync(new SetPluginActivationCommand(
            PluginActivationScope.Gateway,
            DomainPluginId.From("plugin-a"),
            PluginActivation.Disabled,
            ExpectedRevision: 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        _profiles.Verify(repository => repository.TryUpdateFencedAsync(
            It.IsAny<DomainPluginId>(),
            It.IsAny<PluginActivationProfile>(),
            It.IsAny<long>(),
            It.IsAny<string>(),
            It.IsAny<long>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GatewayConfigurationRejectsAServiceRoutePlugin()
    {
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a"));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginActivationProfile.Create());
        var handler = Handler();

        var act = () => handler.HandleAsync(new SetGatewayPluginConfigurationCommand(
            DomainPluginId.From("plugin-a"),
            """{"limit":5}""",
            ExpectedRevision: 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("GATEWAY_PLUGIN_CONFIGURATION_SCOPE_INVALID");
    }

    [Fact]
    public async Task GatewayConfigurationUsesFencedRepositoryAndReleasesLock()
    {
        var pluginId = DomainPluginId.From("plugin-a");
        var profile = PluginActivationProfile.Create();
        profile.SetGatewayPluginConfiguration(pluginId, """{"limit":1}""");
        var expectedRevision = profile.Revision;
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a", PluginRegistrationGroup.Gateway));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        var handler = Handler();

        var result = await handler.HandleAsync(new SetGatewayPluginConfigurationCommand(
            pluginId,
            null,
            expectedRevision));

        result.Revision.Should().Be(expectedRevision + 1);
        _profiles.Verify(repository => repository.TryUpdateGatewayConfigurationFencedAsync(
            pluginId,
            profile,
            expectedRevision,
            "epoch:1:owner",
            1,
            1,
            It.IsAny<CancellationToken>()), Times.Once);
        _fencedLock.Verify(lockService => lockService.ReleaseAsync(
            "plugin-reference:plugin-a",
            "epoch:1:owner",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GatewayConfigurationReleasesLockWhenRevisionIsStale()
    {
        var pluginId = DomainPluginId.From("plugin-a");
        var profile = PluginActivationProfile.Create();
        profile.SetGatewayPluginConfiguration(pluginId, """{"limit":1}""");
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a", PluginRegistrationGroup.Gateway));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        var handler = Handler();

        var act = () => handler.HandleAsync(new SetGatewayPluginConfigurationCommand(
            pluginId,
            null,
            ExpectedRevision: 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        _profiles.Verify(repository => repository.TryUpdateGatewayConfigurationFencedAsync(
            It.IsAny<DomainPluginId>(),
            It.IsAny<PluginActivationProfile>(),
            It.IsAny<long>(),
            It.IsAny<string>(),
            It.IsAny<long>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _fencedLock.Verify(lockService => lockService.ReleaseAsync(
            "plugin-reference:plugin-a",
            "epoch:1:owner",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(PluginOrderList.Gateway, PluginRegistrationGroup.ServiceRoute)]
    [InlineData(PluginOrderList.ServiceRoute, PluginRegistrationGroup.Gateway)]
    public async Task OrderingRejectsAPluginFromTheWrongGroup(
        PluginOrderList list,
        PluginRegistrationGroup group)
    {
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a", group));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginActivationProfile.Create());
        var handler = Handler();

        var act = () => handler.HandleAsync(new SetPluginOrderCommand(
            list,
            [DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_ORDER_GROUP_INVALID");
    }

    [Fact]
    public async Task GatewayOrderAcquiresLocksInOrdinalOrderAndUsesFencedRepository()
    {
        var acquiredResources = new List<string>();
        var releasedResources = new List<string>();
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string resource, TimeSpan _, TimeSpan? __, CancellationToken ___) =>
            {
                acquiredResources.Add(resource);
                var token = resource == "plugin-reference:plugin-a" ? "epoch:1:a" : "epoch:1:b";
                return new FencedLockResult(true, token, null);
            });
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => releasedResources.Add(resource))
            .Returns(Task.CompletedTask);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPluginId id, CancellationToken _) =>
                Registered(id.Value, PluginRegistrationGroup.Gateway));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginActivationProfile.Create());
        var handler = Handler();

        var result = await handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.Gateway,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1));

        result.Revision.Should().Be(2);
        acquiredResources.Should().Equal("plugin-reference:plugin-a", "plugin-reference:plugin-b");
        releasedResources.Should().Equal("plugin-reference:plugin-b", "plugin-reference:plugin-a");
        _profiles.Verify(repository => repository.TryUpdateGatewayOrderFencedAsync(
            It.Is<IReadOnlyList<DomainPluginId>>(ids =>
                ids.Select(id => id.Value).SequenceEqual(new[] { "plugin-a", "plugin-b" })),
            It.Is<IReadOnlyList<string>>(tokens => tokens.SequenceEqual(new[] { "epoch:1:a", "epoch:1:b" })),
            It.Is<IReadOnlyList<long>>(incarnations => incarnations.SequenceEqual(new[] { 1L, 1L })),
            It.Is<IReadOnlyList<long>>(revisions => revisions.SequenceEqual(new[] { 1L, 1L })),
            It.IsAny<PluginActivationProfile>(),
            1,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GatewayOrderNoOpDoesNotWriteButReleasesLocks()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetGatewayPluginOrder([DomainPluginId.From("plugin-a")]);
        var releasedResources = new List<string>();
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:a", null));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => releasedResources.Add(resource))
            .Returns(Task.CompletedTask);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a", PluginRegistrationGroup.Gateway));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        var handler = Handler();

        var result = await handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.Gateway,
            [DomainPluginId.From("plugin-a")],
            profile.Revision));

        result.Revision.Should().Be(profile.Revision);
        _profiles.Verify(repository => repository.TryUpdateGatewayOrderFencedAsync(
            It.IsAny<IReadOnlyList<DomainPluginId>>(),
            It.IsAny<IReadOnlyList<string>>(),
            It.IsAny<IReadOnlyList<long>>(),
            It.IsAny<IReadOnlyList<long>>(),
            It.IsAny<PluginActivationProfile>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);
        releasedResources.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task ServiceRouteOrderRemainsUnfenced()
    {
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Registered("plugin-a", PluginRegistrationGroup.ServiceRoute));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginActivationProfile.Create());
        var handler = Handler();

        await handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.ServiceRoute,
            [DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1));

        _fencedLock.Verify(lockService => lockService.AcquireFencedAsync(
            It.IsAny<string>(),
            It.IsAny<TimeSpan>(),
            It.IsAny<TimeSpan?>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _profiles.Verify(repository => repository.TryUpdateAsync(
            It.IsAny<PluginActivationProfile>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GatewayOrderPartialAcquisitionReleasesAcquiredLocks()
    {
        var released = new List<(string Resource, string Token)>();
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:plugin-a",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:a", null));
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:plugin-b",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(false, null, "Lock acquisition timeout"));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string token, CancellationToken _) => released.Add((resource, token)))
            .Returns(Task.CompletedTask);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPluginId id, CancellationToken _) =>
                Registered(id.Value, PluginRegistrationGroup.Gateway));
        var handler = Handler();

        var act = () => handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.Gateway,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_LOCK_UNAVAILABLE");
        released.Should().Equal(("plugin-reference:plugin-a", "epoch:1:a"));
    }

    [Fact]
    public async Task GatewayOrderReleaseFailureStillReleasesRemainingLocks()
    {
        var attempts = new List<(string Resource, string Token)>();
        var logger = new Mock<ILogger<PluginSettingsCommandHandler>>();
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string resource, TimeSpan _, TimeSpan? __, CancellationToken ___) =>
                new FencedLockResult(
                    true,
                    resource == "plugin-reference:plugin-a" ? "epoch:1:a" : "epoch:1:b",
                    null));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-b",
                "epoch:1:b",
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string token, CancellationToken _) => attempts.Add((resource, token)))
            .ThrowsAsync(new InvalidOperationException("Release failed"));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-a",
                "epoch:1:a",
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string token, CancellationToken _) => attempts.Add((resource, token)))
            .Returns(Task.CompletedTask);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPluginId id, CancellationToken _) =>
                Registered(id.Value, PluginRegistrationGroup.Gateway));
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginActivationProfile.Create());
        var handler = Handler(logger.Object);

        var result = await handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.Gateway,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1));

        result.Revision.Should().Be(2);
        attempts.Should().Equal(
            ("plugin-reference:plugin-b", "epoch:1:b"),
            ("plugin-reference:plugin-a", "epoch:1:a"));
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
    public async Task GatewayOrderCleanupFailureDoesNotReplaceOperationFailure()
    {
        var attempts = new List<(string Resource, string Token)>();
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string resource, TimeSpan _, TimeSpan? __, CancellationToken ___) =>
                new FencedLockResult(
                    true,
                    resource == "plugin-reference:plugin-a" ? "epoch:1:a" : "epoch:1:b",
                    null));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-b",
                "epoch:1:b",
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string token, CancellationToken _) => attempts.Add((resource, token)))
            .ThrowsAsync(new InvalidOperationException("Release failed"));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:plugin-a",
                "epoch:1:a",
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string token, CancellationToken _) => attempts.Add((resource, token)))
            .Returns(Task.CompletedTask);
        _plugins.Setup(repository => repository.GetAsync(
                It.IsAny<DomainPluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPluginId id, CancellationToken _) =>
                Registered(id.Value, PluginRegistrationGroup.Gateway));
        var profile = PluginActivationProfile.Create();
        profile.SetGatewayPluginOrder([DomainPluginId.From("plugin-a")]);
        _profiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        var handler = Handler();

        var act = () => handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.Gateway,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        attempts.Should().Equal(
            ("plugin-reference:plugin-b", "epoch:1:b"),
            ("plugin-reference:plugin-a", "epoch:1:a"));
    }

    [Fact]
    public async Task GatewayOrderCancellationDuringAcquisitionReleasesAcquiredLocks()
    {
        using var cancellation = new CancellationTokenSource();
        var released = new List<string>();
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:plugin-a",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:a", null));
        _fencedLock.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:plugin-b",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));
        _fencedLock.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => released.Add(resource))
            .Returns(Task.CompletedTask);
        var handler = Handler();
        cancellation.Cancel();

        var act = () => handler.HandleAsync(new SetPluginOrderCommand(
            PluginOrderList.Gateway,
            [DomainPluginId.From("plugin-b"), DomainPluginId.From("plugin-a")],
            ExpectedRevision: 1),
            cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task ConfigurationSchemaQuery_UsesExactRegisteredPackageMetadata()
    {
        var registered = Registered("plugin-consumers", PluginRegistrationGroup.Gateway);
        _plugins.Setup(repository => repository.GetAsync(
                DomainPluginId.From("plugin-consumers"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(registered);
        var schemaProvider = new Mock<IPluginConfigurationSchemaProvider>();
        schemaProvider.Setup(provider => provider.GetSchemaAsync(
                "plugin-consumers",
                "plugin-consumers.package",
                "1.0.0",
                "sha256:test",
                ConfigurationScope.Gateway,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConfigurationSchema
            {
                Scope = ConfigurationScope.Gateway,
                SchemaVersion = "1.0",
                JsonSchema = """{"type":"object","properties":{"source":{"type":"string"}}}""",
                DefaultConfiguration = """{"source":"Header"}""",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
            });

        var handler = new GetPluginConfigurationSchemaQueryHandler(
            _catalog.Object, _plugins.Object, schemaProvider.Object);

        var result = await handler.HandleAsync(new GetPluginConfigurationSchemaQuery(
            "plugin-consumers", ConfigurationScope.Gateway));

        result.PluginId.Should().Be("plugin-consumers");
        result.Scope.Should().Be("Gateway");
        result.JsonSchema.Should().Contain("\"source\"");
        result.DefaultConfiguration.Should().Be("""{"source":"Header"}""");
        result.IsValid.Should().BeTrue();
        schemaProvider.Verify(provider => provider.GetSchemaAsync(
            "plugin-consumers",
            "plugin-consumers.package",
            "1.0.0",
            "sha256:test",
            ConfigurationScope.Gateway,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private PluginSettingsCommandHandler Handler(ILogger<PluginSettingsCommandHandler>? logger = null) =>
        new(_plugins.Object, _profiles.Object, _catalog.Object, _events.Object, _fencedLock.Object, logger);

    private static DomainPlugin Registered(
        string id,
        PluginRegistrationGroup group = PluginRegistrationGroup.ServiceRoute)
    {
        var plugin = DomainPlugin.Register(
            DomainPluginId.From(id),
            new PluginRegistrationMetadata(
                "1.0",
                id,
                "1.0.0",
                null,
                "BitWrite",
                null,
                null,
                null,
                $"{id}.package",
                "sha256:test",
                group,
                new PluginCompatibilityMetadata("1.0.0", ["net10.0"], ["20.0.0"]),
                [],
                [],
                [],
                null));
        plugin.AssignRegistrationIncarnation(1);
        return plugin;
    }
}
