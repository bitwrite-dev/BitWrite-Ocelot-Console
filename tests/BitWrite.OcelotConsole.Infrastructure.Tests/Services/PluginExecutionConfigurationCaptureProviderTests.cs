using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Services;
using BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using GatewayAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Services;

/// <summary>
/// The capture provider is the PE-05.02 side of the PE-04.06 port: one
/// immutable capture at one committed revision, with the R0/R1 stability check.
/// </summary>
public class PluginExecutionConfigurationCaptureProviderTests
{
    [Fact]
    public async Task Capture_RetriesWhenTheRevisionChanges()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.SetupSequence(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1))   // R0 attempt 1
            .ReturnsAsync(ConfigurationRevision.From(2))   // R1 attempt 1 - changed
            .ReturnsAsync(ConfigurationRevision.From(2))   // R0 attempt 2
            .ReturnsAsync(ConfigurationRevision.From(2));  // R1 attempt 2 - stable

        var capture = await CreateProvider(revision.Object).CaptureAsync();

        capture.SourceRevision.Should().Be("2");
        revision.Verify(
            store => store.GetCurrentAsync(It.IsAny<CancellationToken>()),
            Times.Exactly(4));
    }

    [Fact]
    public async Task Capture_FailsWithTheRevisionChangedCodeWhenUnstable()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        var sequence = revision.SetupSequence(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()));
        for (var value = 1; value <= PluginExecutionConfigurationCaptureProvider.MaxAttempts * 2; value++)
        {
            sequence = sequence.ReturnsAsync(ConfigurationRevision.From(value));
        }

        var act = () => CreateProvider(revision.Object).CaptureAsync();

        var exception = (await act.Should().ThrowAsync<ConfigurationRevisionChangedException>()).Which;
        exception.Message.Should().Contain("CONFIGURATION_REVISION_CHANGED");
        exception.Attempts.Should().Be(PluginExecutionConfigurationCaptureProvider.MaxAttempts);
    }

    [Fact]
    public async Task Capture_CarriesTheManagementStateAtTheStableRevision()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(7));

        var route = Route.Create(
            HttpMethod.Get,
            UpstreamPath.From("/api/orders"),
            ServiceId.New(),
            [DownstreamTarget.Create("http", "localhost", 5001)],
            "orders-route");
        var service = Service.Create("orders");
        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([route]);
        var services = new Mock<IServiceRepository>();
        services.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([service]);
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([GatewayAggregate.Register("edge")]);

        var capture = await CreateProvider(revision.Object, routes.Object, services.Object, gateways.Object)
            .CaptureAsync();

        capture.SourceRevision.Should().Be("7");
        capture.GatewayDeploymentId.Should().NotBeNullOrWhiteSpace();
        capture.Routes.Should().ContainSingle()
            .Which.RouteKey.Should().Be("orders-route");
        capture.Services.Should().ContainSingle()
            .Which.ServiceId.Should().Be(service.Id.Value.ToString());
        capture.ActivationProfile.Should().NotBeNull();
    }

    [Fact]
    public async Task Capture_CarriesRawBindingsAndOrdering_WithoutResolvingThem()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(3));

        var pluginId = DomainPluginId.From("plugin-a");
        var route = Route.Create(
            HttpMethod.Get,
            UpstreamPath.From("/api/orders"),
            ServiceId.New(),
            [DownstreamTarget.Create("http", "localhost", 5001)],
            "orders-route",
            pluginBindings:
            [
                // A Disabled binding is carried raw; the capture does not resolve it.
                new PluginBinding(pluginId, Required: false, Configuration: """{"limit":5}""", Activation: PluginActivation.Disabled),
            ]);
        var profile = PluginActivationProfile.Create();
        profile.SetActivation(PluginActivationScope.Global, pluginId, PluginActivation.Enabled);
        profile.SetGatewayPluginOrder([pluginId]);
        profile.SetServiceRoutePluginOrder([pluginId]);

        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([route]);

        var capture = await CreateProvider(
                revision.Object,
                routes.Object,
                activationProfile: profile)
            .CaptureAsync();

        capture.SourceRevision.Should().Be("3");
        var binding = capture.Routes.Should().ContainSingle().Subject.PluginBindings.Should().ContainSingle().Subject;
        binding.Activation.Should().Be(PluginActivation.Disabled);
        binding.Required.Should().BeFalse();
        binding.Configuration.Should().Be("""{"limit":5}""");
        capture.ActivationProfile.GatewayPluginOrder.Select(id => id.Value).Should().Equal("plugin-a");
        capture.ActivationProfile.ServiceRoutePluginOrder.Select(id => id.Value).Should().Equal("plugin-a");

        // The capture collections are read-only.
        var routesList = capture.Routes as IList<CapturedRoute>;
        routesList.Should().NotBeNull();
        var add = () => routesList!.Add(capture.Routes[0]);
        add.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public async Task Capture_FailsClosedWhenNoGatewayDeploymentExists()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1));

        var noGateways = new Mock<IGatewayRepository>();
        noGateways.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GatewayAggregate>());

        var act = () => CreateProvider(revision.Object, gateways: noGateways.Object).CaptureAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Capture_ReadsGatewayPluginConfigurationFromTheLogicalGateway()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(4));
        var pluginId = DomainPluginId.From("gateway-plugin");
        var registered = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin.Register(
            pluginId,
            TestPluginRegistration.Metadata("gateway-plugin") with
            {
                Group = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.Gateway,
            });
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([registered]);
        var gateway = GatewayAggregate.Register(
            "edge",
            environment: EnvironmentName.From("development"));
        gateway.SetPluginConfiguration(pluginId, """{"limit":5}""");
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([gateway]);

        var capture = await CreateProvider(
                revision.Object,
                gateways: gateways.Object,
                pluginRepository: plugins.Object)
            .CaptureAsync();

        var captured = capture.Plugins.Should().ContainSingle().Subject;
        captured.Group.Should().Be(BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup.Gateway);
        captured.GatewayConfiguration.Should().Be("""{"limit":5}""");
    }

    private static PluginExecutionConfigurationCaptureProvider CreateProvider(
        IConfigurationRevisionStore revision,
        IRouteRepository? routes = null,
        IServiceRepository? services = null,
        IGatewayRepository? gateways = null,
        PluginActivationProfile? activationProfile = null,
        IPluginRepository? pluginRepository = null)
    {
        var routeRepository = routes ?? Mock.Of<IRouteRepository>(
            repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<Route>()));
        var serviceRepository = services ?? Mock.Of<IServiceRepository>(
            repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<Service>()));
        var gatewayRepository = gateways ?? Mock.Of<IGatewayRepository>(
            repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<GatewayAggregate> { GatewayAggregate.Register("edge") }));

        return new PluginExecutionConfigurationCaptureProvider(
            routeRepository,
            serviceRepository,
            pluginRepository ?? Mock.Of<IPluginRepository>(
                repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>())),
            Mock.Of<IPluginActivationProfileRepository>(
                repository => repository.GetAsync(It.IsAny<CancellationToken>()) == Task.FromResult(activationProfile ?? PluginActivationProfile.Create())),
            Mock.Of<IConfigurationPluginCatalog>(
                catalog => catalog.Manifests == Array.Empty<BitWrite.OcelotConsole.Plugin.Abstractions.PluginManifest>()),
            gatewayRepository,
            revision);
    }
}
