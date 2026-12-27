using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginExecutionPlanBuilderTests
{
    [Fact]
    public void Build_ValidCapture_ProducesCompletePlan()
    {
        var profile = Profile();
        EnableAt(profile, PluginActivationScope.Gateway, "plugin-gateway");
        profile.SetGatewayPluginOrder([DomainPluginId.From("plugin-gateway")]);
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute(
                    "route-a",
                    "service-1",
                    [Binding("plugin-a", PluginActivation.Enabled, """{"limit":5}""")]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins:
            [
                Plugin("plugin-gateway", PluginGroup.Gateway, gatewayConfiguration: """{"log":true}"""),
                Plugin("plugin-a", PluginGroup.ServiceRoute),
            ]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeTrue();
        result.SourceRevision.Should().Be("rev-1");
        result.Plan.Should().NotBeNull();
        result.Plan!.GatewayPlugins.Should().ContainSingle()
            .Which.PluginId.Value.Should().Be("plugin-gateway");
        result.Plan.ServiceRoutePlans.Should().ContainKey("route-a");
        result.Plan.ServiceRoutePlans["route-a"].Plugins.Should().ContainSingle()
            .Which.Configuration.Json.Should().Be("""{"limit":5}""");
    }

    [Fact]
    public void Build_InactivePluginIsAbsentButRoutePlanExists()
    {
        var profile = Profile();
        var capture = Capture(
            profile,
            routes: [new CapturedRoute("route-a", "service-1", [])],
            services: [new CapturedService("service-1", [])],
            plugins: [Plugin("plugin-a", PluginGroup.ServiceRoute)]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeTrue();
        result.Plan!.GatewayPlugins.Should().BeEmpty();
        result.Plan.ServiceRoutePlans.Should().ContainKey("route-a");
        result.Plan.ServiceRoutePlans["route-a"].Plugins.Should().BeEmpty();
    }

    [Fact]
    public void Build_ServiceRoutePluginIsOnlyInTheRouteThatEnablesIt()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute("route-a", "service-1", [Binding("plugin-a", PluginActivation.Enabled)]),
                new CapturedRoute("route-b", "service-1", []),
            ],
            services: [new CapturedService("service-1", [])],
            plugins: [Plugin("plugin-a", PluginGroup.ServiceRoute)]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeTrue();
        result.Plan!.ServiceRoutePlans["route-a"].Plugins.Should().ContainSingle();
        result.Plan.ServiceRoutePlans["route-b"].Plugins.Should().BeEmpty();
    }

    [Fact]
    public void Build_RouteReEnablesAfterServiceDisable_AndUsesRouteConfiguration()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute(
                    "route-a",
                    "service-1",
                    [Binding("plugin-a", PluginActivation.Enabled, """{"limit":5}""")]),
            ],
            services:
            [
                new CapturedService(
                    "service-1",
                    [Binding("plugin-a", PluginActivation.Disabled, """{"limit":10,"period":"Minute"}""")]),
            ],
            plugins: [Plugin("plugin-a", PluginGroup.ServiceRoute)]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeTrue();
        var entry = result.Plan!.ServiceRoutePlans["route-a"].Plugins.Should().ContainSingle().Subject;
        // Route configuration fully replaces the Service configuration.
        entry.Configuration.Json.Should().Be("""{"limit":5}""");
    }

    [Fact]
    public void Build_GatewayPluginsNeverJoinRoutePlans()
    {
        var profile = Profile();
        EnableAt(profile, PluginActivationScope.Gateway, "plugin-gateway");
        profile.SetGatewayPluginOrder([DomainPluginId.From("plugin-gateway")]);

        var capture = Capture(
            profile,
            routes: [new CapturedRoute("route-a", "service-1", [])],
            services: [new CapturedService("service-1", [])],
            plugins: [Plugin("plugin-gateway", PluginGroup.Gateway)]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeTrue();
        result.Plan!.GatewayPlugins.Should().ContainSingle();
        result.Plan.ServiceRoutePlans["route-a"].Plugins.Should().BeEmpty();
    }

    [Fact]
    public void Build_DuplicateRouteKey_FailsWithoutPlan()
    {
        var capture = Capture(
            Profile(),
            routes:
            [
                new CapturedRoute("route-a", "service-1", []),
                new CapturedRoute("route-a", "service-1", []),
            ],
            services: [new CapturedService("service-1", [])],
            plugins: []);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanBuildDiagnosticCodes.RouteKeyDuplicate);
    }

    [Fact]
    public void Build_ActivePluginMissingFromOrder_FailsWithoutPlan()
    {
        var profile = Profile();

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute("route-a", "service-1", [Binding("plugin-a", PluginActivation.Enabled)]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins: [Plugin("plugin-a", PluginGroup.ServiceRoute)]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.OrderMissingActive);
    }

    [Fact]
    public void Build_ProviderAfterConsumer_FailsWithoutPlan()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder(
            [DomainPluginId.From("consumer"), DomainPluginId.From("provider")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute(
                    "route-a",
                    "service-1",
                    [
                        Binding("provider", PluginActivation.Enabled),
                        Binding("consumer", PluginActivation.Enabled),
                    ]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins:
            [
                Plugin("provider", PluginGroup.ServiceRoute, provides: ["fact.x"]),
                Plugin("consumer", PluginGroup.ServiceRoute, requires: ["fact.x"]),
            ]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.ProviderAfterConsumer);
    }

    [Fact]
    public void Build_MissingPackageDigest_FailsWithoutPlan()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute("route-a", "service-1", [Binding("plugin-a", PluginActivation.Enabled)]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins: [Plugin("plugin-a", PluginGroup.ServiceRoute, digest: null)]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanBuildDiagnosticCodes.ContentDigestMissing);
    }

    [Fact]
    public void Build_RuntimeOnlyGatewayPluginWithoutConfigurationSchema_ProducesEmptyConfiguration()
    {
        var profile = Profile();
        EnableAt(profile, PluginActivationScope.Gateway, "runtime-only-plugin");
        profile.SetGatewayPluginOrder([DomainPluginId.From("runtime-only-plugin")]);

        const string digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var capture = Capture(
            profile,
            routes: [],
            services: [],
            plugins:
            [
                new CapturedPlugin(
                    PluginId.Create("runtime-only-plugin"),
                    PluginGroup.Gateway,
                    "1.0.0-preview.1",
                    digest,
                    null,
                    null,
                    null,
                    null,
                    [],
                    [],
                    ["20.0.0"]),
            ]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeTrue();
        result.Plan.Should().NotBeNull();
        result.Plan!.GatewayPlugins.Should().ContainSingle();
        result.Plan.GatewayPlugins[0].PackageVersion.ToString().Should().Be("1.0.0-preview.1");
        result.Plan.GatewayPlugins[0].ContentDigest.Should().Be(digest);
        result.Plan.GatewayPlugins[0].Configuration.Should().Be(RuntimeConfiguration.Empty);
    }

    [Fact]
    public void Build_RequiredConfigurationMissing_FailsWithoutPlan()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute("route-a", "service-1", [Binding("plugin-a", PluginActivation.Enabled)]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins:
            [
                Plugin(
                    "plugin-a",
                    PluginGroup.ServiceRoute,
                    schema: Schema(ConfigurationRequirement.Required, defaultConfiguration: null)),
            ]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanBuildDiagnosticCodes.ConfigurationRequired);
    }

    [Fact]
    public void Build_InvalidConfigurationAgainstSchema_FailsWithoutPlan()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);

        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute(
                    "route-a",
                    "service-1",
                    [Binding("plugin-a", PluginActivation.Enabled, """{"limit":0}""")]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins:
            [
                Plugin(
                    "plugin-a",
                    PluginGroup.ServiceRoute,
                    schema: Schema(
                        ConfigurationRequirement.Optional,
                        jsonSchema: """{"type":"object","properties":{"limit":{"type":"integer","minimum":1}}}""")),
            ]);

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationValue);
    }

    [Fact]
    public void Build_MissingSourceRevision_FailsWithoutPlan()
    {
        var capture = Capture(Profile(), [], [], []) with { SourceRevision = " " };

        var result = PluginExecutionPlanBuilder.Build(capture);

        result.IsValid.Should().BeFalse();
        result.Plan.Should().BeNull();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanBuildDiagnosticCodes.SourceRevisionMissing);
    }

    [Fact]
    public void Build_IsDeterministic()
    {
        var profile = Profile();
        profile.SetServiceRoutePluginOrder([DomainPluginId.From("plugin-a")]);
        var capture = Capture(
            profile,
            routes:
            [
                new CapturedRoute("route-a", "service-1", [Binding("plugin-a", PluginActivation.Enabled)]),
            ],
            services: [new CapturedService("service-1", [])],
            plugins: [Plugin("plugin-a", PluginGroup.ServiceRoute)]);

        var first = PluginExecutionPlanBuilder.Build(capture);
        var second = PluginExecutionPlanBuilder.Build(capture);

        first.IsValid.Should().BeTrue();
        first.Plan!.Equals(second.Plan).Should().BeTrue();
    }

    private static PluginActivationProfile Profile() => PluginActivationProfile.Create();

    private static void EnableAt(
        PluginActivationProfile profile,
        PluginActivationScope scope,
        string pluginId) =>
        profile.SetActivation(scope, DomainPluginId.From(pluginId), PluginActivation.Enabled);

    private static PluginBinding Binding(
        string pluginId,
        PluginActivation activation,
        string? configuration = null) =>
        new(DomainPluginId.From(pluginId), Required: true, configuration, activation);

    private static CapturedPlugin Plugin(
        string pluginId,
        PluginGroup group,
        string? version = "1.0.0",
        string? digest = "sha256:abc",
        string? gatewayConfiguration = null,
        string[]? provides = null,
        string[]? requires = null,
        ConfigurationSchema? schema = null,
        string[]? supportedOcelotVersions = null) =>
        new(
            PluginId.Create(pluginId),
            group,
            version,
            digest,
            gatewayConfiguration,
            schema ?? Schema(),
            (schema ?? Schema()) with { Scope = ConfigurationScope.Service },
            (schema ?? Schema()) with { Scope = ConfigurationScope.Gateway },
            provides ?? [],
            requires ?? [],
            supportedOcelotVersions ?? ["20.0.0"]);

    private static ConfigurationSchema Schema(
        ConfigurationRequirement requirement = ConfigurationRequirement.Optional,
        string jsonSchema = """{"type":"object"}""",
        string? defaultConfiguration = null) =>
        new()
        {
            Scope = ConfigurationScope.Route,
            SchemaVersion = "1.0",
            JsonSchema = jsonSchema,
            DefaultConfiguration = defaultConfiguration,
            ConfigurationRequirement = requirement,
        };

    private static PluginExecutionConfigurationCapture Capture(
        PluginActivationProfile profile,
        CapturedRoute[] routes,
        CapturedService[] services,
        CapturedPlugin[] plugins) =>
        new()
        {
            SourceRevision = "rev-1",
            GatewayDeploymentId = "gateway-deployment-1",
            ActivationProfile = profile,
            Routes = routes,
            Services = services,
            Plugins = plugins,
        };
}
