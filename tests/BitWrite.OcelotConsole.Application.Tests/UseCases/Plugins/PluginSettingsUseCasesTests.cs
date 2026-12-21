using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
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

    private PluginSettingsCommandHandler Handler() =>
        new(_plugins.Object, _profiles.Object, _catalog.Object, _events.Object, _fencedLock.Object);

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
