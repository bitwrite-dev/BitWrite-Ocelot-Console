using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Services;
using BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using ConfigurationRequirement = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationRequirement;
using ConfigurationScope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope;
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
        var capture = await CreateProvider(revision.Object, routes.Object, services.Object)
            .CaptureAsync();

        capture.SourceRevision.Should().Be("7");
        capture.GatewayDeploymentId.Should().Be("development");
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
        profile.SetActivation(PluginActivationScope.Gateway, pluginId, PluginActivation.Enabled);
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
    public async Task Capture_ReadsGatewayPluginConfigurationFromTheEnvironmentProfile()
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(4));
        var pluginId = DomainPluginId.From("gateway-plugin");
        var registered = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin.Register(
            pluginId,
            TestPluginRegistration.Metadata("gateway-plugin") with
            {
                PackageId = null,
                PackageDigest = null,
                Group = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.Gateway,
            });
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([registered]);
        var profile = PluginActivationProfile.Create();
        profile.SetGatewayPluginConfiguration(pluginId, """{"limit":5}""");

        var capture = await CreateProvider(
                revision.Object,
                activationProfile: profile,
                pluginRepository: plugins.Object)
            .CaptureAsync();

        var captured = capture.Plugins.Should().ContainSingle().Subject;
        captured.Group.Should().Be(BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup.Gateway);
        captured.GatewayConfiguration.Should().Be("""{"limit":5}""");
    }

    [Fact]
    public async Task Capture_DoesNotResolvePackageSchemaForDisabledGatewayPlugin()
    {
        const string pluginIdValue = "plugin-consumers";
        const string packageId = "BitWrite.OcelotConsole.Plugin.Consumers";
        const string packageDigest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(9));

        var pluginId = DomainPluginId.From(pluginIdValue);
        var metadata = TestPluginRegistration.Metadata(pluginIdValue) with
        {
            PackageId = packageId,
            PackageDigest = packageDigest,
            Group = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.Gateway,
        };
        var registered = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin.Register(pluginId, metadata);
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([registered]);

        var capture = await CreateProvider(
                revision.Object,
                pluginRepository: plugins.Object)
            .CaptureAsync();

        capture.Plugins.Should().ContainSingle()
            .Which.GatewaySchema.Should().BeNull();

        var build = PluginExecutionPlanBuilder.Build(capture);
        build.IsValid.Should().BeTrue();
        build.Plan!.GatewayPlugins.Should().BeEmpty();
    }

    [Fact]
    public async Task Capture_UsesExactRegisteredPackageGatewaySchemaAndDefaultInTheExecutionPlan()
    {
        const string pluginIdValue = "plugin-consumers";
        const string packageId = "BitWrite.OcelotConsole.Plugin.Consumers";
        const string packageDigest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string defaultConfiguration = """{"source":"Header","headerName":"X-Consumer-Id"}""";

        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(9));

        var pluginId = DomainPluginId.From(pluginIdValue);
        var metadata = TestPluginRegistration.Metadata(pluginIdValue) with
        {
            PackageId = packageId,
            PackageDigest = packageDigest,
            Group = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.Gateway,
        };
        var registered = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin.Register(pluginId, metadata);
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([registered]);

        var profile = PluginActivationProfile.Create();
        profile.SetActivation(PluginActivationScope.Gateway, pluginId, PluginActivation.Enabled);
        profile.SetGatewayPluginOrder([pluginId]);

        var schema = new ConfigurationSchema
        {
            Scope = ConfigurationScope.Gateway,
            SchemaVersion = "1.0",
            JsonSchema = """
                {
                  "type": "object",
                  "properties": {
                    "source": { "type": "string", "enum": ["Header", "Claim"] },
                    "headerName": { "type": "string" },
                    "claimType": { "type": "string" }
                  },
                  "required": ["source"],
                  "additionalProperties": false
                }
                """,
            DefaultConfiguration = defaultConfiguration,
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        };
        var packageSchemas = new Mock<IPluginConfigurationSchemaProvider>();
        packageSchemas.Setup(provider => provider.GetSchemaAsync(
                pluginIdValue,
                packageId,
                "1.0.0",
                packageDigest,
                ConfigurationScope.Gateway,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(schema);

        var capture = await CreateProvider(
                revision.Object,
                activationProfile: profile,
                pluginRepository: plugins.Object,
                packageSchemas: packageSchemas.Object)
            .CaptureAsync();

        var capturedPlugin = capture.Plugins.Should().ContainSingle().Subject;
        capturedPlugin.GatewaySchema.Should().BeSameAs(schema);
        capturedPlugin.SupportedOcelotVersions.Should().Equal("20.0.0");

        var build = PluginExecutionPlanBuilder.Build(capture);
        build.IsValid.Should().BeTrue(
            string.Join("; ", build.Diagnostics.Select(diagnostic => diagnostic.Message)));
        var entry = build.Plan!.GatewayPlugins.Should().ContainSingle().Subject;
        entry.PackageVersion.ToString().Should().Be("1.0.0");
        entry.ContentDigest.Should().Be(packageDigest);
        entry.Configuration.Json.Should().Be(defaultConfiguration);

        packageSchemas.Verify(provider => provider.GetSchemaAsync(
            pluginIdValue,
            packageId,
            "1.0.0",
            packageDigest,
            ConfigurationScope.Gateway,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Capture_UsesExactServiceRoutePackageSchemasAndRegistrationDefaultInTheExecutionPlan()
    {
        const string pluginIdValue = "plugin-response-modifier";
        const string packageId = "BitWrite.OcelotConsole.Plugin.ResponseModifier";
        const string packageDigest = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string defaultConfiguration = """{"statusCode":202,"headers":{"X-Processed":"true"}}""";

        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(12));

        var pluginId = DomainPluginId.From(pluginIdValue);
        var metadata = TestPluginRegistration.Metadata(pluginIdValue) with
        {
            PackageId = packageId,
            PackageDigest = packageDigest,
            Group = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.ServiceRoute,
        };
        var registered = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin.Reconstitute(
            pluginId,
            metadata,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            registrationIncarnation: 7);
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([registered]);

        var route = Route.Create(
            HttpMethod.Get,
            UpstreamPath.From("/api/orders"),
            ServiceId.New(),
            [DownstreamTarget.Create("http", "localhost", 5001)],
            "orders-route",
            pluginBindings: [new PluginBinding(pluginId, Required: true, Activation: PluginActivation.Enabled)]);
        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([route]);

        var profile = PluginActivationProfile.Create();
        profile.SetServiceRoutePluginOrder([pluginId]);

        var routeSchema = new ConfigurationSchema
        {
            Scope = ConfigurationScope.Route,
            SchemaVersion = "1.0",
            JsonSchema = """{"type":"object"}""",
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        };
        var serviceSchema = new ConfigurationSchema
        {
            Scope = ConfigurationScope.Service,
            SchemaVersion = "1.0",
            JsonSchema = """
                {
                  "type": "object",
                  "properties": {
                    "statusCode": { "type": "integer", "minimum": 200, "maximum": 599 },
                    "headers": { "type": "object" }
                  },
                  "required": ["statusCode"],
                  "additionalProperties": false
                }
                """,
            ConfigurationRequirement = ConfigurationRequirement.Required,
        };
        var packageSchemas = new Mock<IPluginConfigurationSchemaProvider>();
        packageSchemas.Setup(provider => provider.GetSchemaAsync(
                pluginIdValue, packageId, "1.0.0", packageDigest,
                ConfigurationScope.Route, It.IsAny<CancellationToken>()))
            .ReturnsAsync(routeSchema);
        packageSchemas.Setup(provider => provider.GetSchemaAsync(
                pluginIdValue, packageId, "1.0.0", packageDigest,
                ConfigurationScope.Service, It.IsAny<CancellationToken>()))
            .ReturnsAsync(serviceSchema);

        var defaults = new Mock<IPluginDefaultConfigurationRepository>();
        defaults.Setup(repository => repository.GetAsync(pluginIdValue, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PluginDefaultConfigurationRecord(
                1,
                registered.RegistrationIncarnation!.Value,
                1,
                defaultConfiguration));

        var capture = await CreateProvider(
                revision.Object,
                routes: routes.Object,
                activationProfile: profile,
                pluginRepository: plugins.Object,
                packageSchemas: packageSchemas.Object,
                defaultConfigurations: defaults.Object)
            .CaptureAsync();

        var capturedPlugin = capture.Plugins.Should().ContainSingle().Subject;
        capturedPlugin.RouteSchema.Should().BeSameAs(routeSchema);
        capturedPlugin.ServiceSchema.Should().BeSameAs(serviceSchema);
        capturedPlugin.PluginDefaultConfiguration.Should().Be(defaultConfiguration);

        var build = PluginExecutionPlanBuilder.Build(capture);
        build.IsValid.Should().BeTrue(
            string.Join("; ", build.Diagnostics.Select(diagnostic => diagnostic.Message)));
        build.Plan!.ServiceRoutePlans["orders-route"].Plugins.Should().ContainSingle()
            .Which.Configuration.Json.Should().Be(defaultConfiguration);

        packageSchemas.Verify(provider => provider.GetSchemaAsync(
            pluginIdValue, packageId, "1.0.0", packageDigest,
            ConfigurationScope.Route, It.IsAny<CancellationToken>()), Times.Once);
        packageSchemas.Verify(provider => provider.GetSchemaAsync(
            pluginIdValue, packageId, "1.0.0", packageDigest,
            ConfigurationScope.Service, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static PluginExecutionConfigurationCaptureProvider CreateProvider(
        IConfigurationRevisionStore revision,
        IRouteRepository? routes = null,
        IServiceRepository? services = null,
        PluginActivationProfile? activationProfile = null,
        IPluginRepository? pluginRepository = null,
        IEnvironmentContext? environmentContext = null,
        IPluginConfigurationSchemaProvider? packageSchemas = null,
        IPluginDefaultConfigurationRepository? defaultConfigurations = null)
    {
        var routeRepository = routes ?? Mock.Of<IRouteRepository>(
            repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<Route>()));
        var serviceRepository = services ?? Mock.Of<IServiceRepository>(
            repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<Service>()));
        var defaults = defaultConfigurations ?? Mock.Of<IPluginDefaultConfigurationRepository>(
            repository => repository.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()) ==
                Task.FromResult<PluginDefaultConfigurationRecord?>(null));
        return new PluginExecutionConfigurationCaptureProvider(
            routeRepository,
            serviceRepository,
            pluginRepository ?? Mock.Of<IPluginRepository>(
                repository => repository.GetAllAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new List<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>())),
            Mock.Of<IPluginActivationProfileRepository>(
                repository => repository.GetAsync(It.IsAny<CancellationToken>()) == Task.FromResult(activationProfile ?? PluginActivationProfile.Create())),
            Mock.Of<IConfigurationPluginCatalog>(
                catalog => catalog.Manifests == Array.Empty<BitWrite.OcelotConsole.Plugin.Abstractions.PluginManifest>()),
            environmentContext ?? new FixedEnvironmentContext(EnvironmentName.From("development")),
            revision,
            defaults,
            packageSchemas);
    }
}
