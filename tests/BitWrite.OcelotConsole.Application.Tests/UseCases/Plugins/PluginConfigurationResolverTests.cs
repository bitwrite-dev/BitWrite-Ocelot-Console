using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using ConfigurationRequirement = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationRequirement;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginConfigurationResolverTests
{
    private static readonly PluginId Plugin = PluginId.From("plugin-rate-limiting");

    [Fact]
    public void Resolve_RouteConfigurationWinsAndIsNotMerged()
    {
        const string serviceConfig = """{"limit":10,"period":"Minute"}""";
        const string routeConfig = """{"limit":5}""";

        var result = Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            Schema(),
            serviceBindings: [new PluginBinding(Plugin, Configuration: serviceConfig)],
            routeBindings: [new PluginBinding(Plugin, Configuration: routeConfig)]);

        result.Source.Should().Be(PluginConfigurationSource.Route);
        // The exact Route document, not a field merge with the Service document.
        result.Json.Should().Be(routeConfig);
    }

    [Fact]
    public void Resolve_AbsentRouteConfigurationFallsBackToService()
    {
        var result = Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            Schema(),
            serviceBindings: [new PluginBinding(Plugin, Configuration: """{"limit":10}""")],
            routeBindings: [new PluginBinding(Plugin, Configuration: null)]);

        result.Source.Should().Be(PluginConfigurationSource.Service);
        result.Json.Should().Be("""{"limit":10}""");
    }

    [Fact]
    public void Resolve_ExplicitEmptyObjectReplacesServiceConfiguration()
    {
        var result = Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            Schema(),
            serviceBindings: [new PluginBinding(Plugin, Configuration: """{"limit":10}""")],
            routeBindings: [new PluginBinding(Plugin, Configuration: "{}")]);

        result.Source.Should().Be(PluginConfigurationSource.Route);
        result.Json.Should().Be("{}");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_WhitespaceIsAbsence(string configuration)
    {
        var result = Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            Schema(),
            routeBindings: [new PluginBinding(Plugin, Configuration: configuration)]);

        result.Source.Should().Be(PluginConfigurationSource.SchemaDefault);
        result.Json.Should().Be("""{"limit":100}""");
    }

    [Fact]
    public void Resolve_NoConfigurationAnywhereUsesSchemaDefault()
    {
        var result = Resolve(
            PluginGroup.ServiceRoute, Plugin, Schema());

        result.Source.Should().Be(PluginConfigurationSource.SchemaDefault);
        result.Json.Should().Be("""{"limit":100}""");
    }

    [Fact]
    public void Resolve_UsesEditablePluginDefaultAfterRouteAndServiceBindings()
    {
        const string pluginDefault = """{"statusCode":202}""";

        var result = PluginConfigurationResolver.Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            gatewaySchema: null,
            serviceSchema: Schema() with { Scope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope.Service },
            routeSchema: Schema(),
            pluginDefaultConfiguration: pluginDefault);

        result.Source.Should().Be(PluginConfigurationSource.PluginDefaultConfiguration);
        result.Json.Should().Be(pluginDefault);
        result.Schema!.Scope.Should().Be(BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope.Service);
    }

    [Fact]
    public void Resolve_RouteConfigurationOverridesEditablePluginDefault()
    {
        const string pluginDefault = """{"statusCode":202}""";
        const string routeConfiguration = """{"statusCode":204}""";

        var result = PluginConfigurationResolver.Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            gatewaySchema: null,
            serviceSchema: Schema() with { Scope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope.Service },
            routeSchema: Schema(),
            routeBindings: [new PluginBinding(Plugin, Configuration: routeConfiguration)],
            pluginDefaultConfiguration: pluginDefault);

        result.Source.Should().Be(PluginConfigurationSource.Route);
        result.Json.Should().Be(routeConfiguration);
    }

    [Fact]
    public void Resolve_NoConfigurationAndNoDefaultIsNone()
    {
        var schema = Schema() with { DefaultConfiguration = null };

        var result = Resolve(
            PluginGroup.ServiceRoute, Plugin, schema);

        result.Source.Should().Be(PluginConfigurationSource.None);
        result.Json.Should().BeNull();
        result.HasConfiguration.Should().BeFalse();
    }

    [Fact]
    public void Resolve_ServiceRouteIgnoresThePluginWideConfiguration()
    {
        var result = Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            Schema(),
            gatewayConfiguration: """{"limit":42}""");

        result.Source.Should().Be(PluginConfigurationSource.SchemaDefault);
        result.Json.Should().Be("""{"limit":100}""");
    }

    [Fact]
    public void Resolve_GatewayPluginUsesGatewaySettingsOnly()
    {
        var result = Resolve(
            PluginGroup.Gateway,
            Plugin,
            Schema(),
            gatewayConfiguration: """{"limit":42}""",
            serviceBindings: [new PluginBinding(Plugin, Configuration: """{"limit":7}""")],
            routeBindings: [new PluginBinding(Plugin, Configuration: """{"limit":3}""")]);

        result.Source.Should().Be(PluginConfigurationSource.GatewaySettings);
        result.Json.Should().Be("""{"limit":42}""");
    }

    [Fact]
    public void Resolve_GatewayPluginFallsBackToSchemaDefault()
    {
        var result = Resolve(
            PluginGroup.Gateway, Plugin, Schema());

        result.Source.Should().Be(PluginConfigurationSource.SchemaDefault);
    }

    [Fact]
    public void Resolve_MissingSchemaIsDiagnosed()
    {
        var result = Resolve(
            PluginGroup.ServiceRoute, Plugin, schema: null);

        result.Source.Should().Be(PluginConfigurationSource.None);
        result.Requirement.Should().Be(ConfigurationRequirement.None);
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_ExplicitConfigurationWithoutSchemaIsRejected()
    {
        var result = PluginConfigurationResolver.Resolve(
            PluginGroup.Gateway,
            Plugin,
            gatewaySchema: null,
            serviceSchema: null,
            routeSchema: null,
            gatewayConfiguration: """{"limit":5}""");

        result.Schema.Should().BeNull();
        result.Requirement.Should().Be(ConfigurationRequirement.Unspecified);
        result.Json.Should().Be("""{"limit":5}""");
        result.Diagnostics.Should().Contain(PluginConfigurationResolver.SchemaUnavailable);
    }

    [Fact]
    public void Resolve_UnspecifiedRequirementIsDiagnosed()
    {
        var schema = Schema() with { ConfigurationRequirement = ConfigurationRequirement.Unspecified };

        var result = Resolve(
            PluginGroup.ServiceRoute, Plugin, schema);

        result.Diagnostics.Should().Contain(PluginConfigurationResolver.InvalidRequirement);
    }

    [Theory]
    [InlineData(ConfigurationRequirement.None)]
    [InlineData(ConfigurationRequirement.Optional)]
    [InlineData(ConfigurationRequirement.Required)]
    public void Resolve_PreservesTheConfigurationRequirement(ConfigurationRequirement requirement)
    {
        var schema = Schema() with { ConfigurationRequirement = requirement };

        var result = Resolve(
            PluginGroup.ServiceRoute, Plugin, schema);

        result.Requirement.Should().Be(requirement);
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_IgnoresActivationState()
    {
        // A Disabled binding still resolves its configuration: activation and
        // configuration are independent.
        var result = Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            Schema(),
            routeBindings:
            [
                new PluginBinding(
                    Plugin,
                    Configuration: """{"limit":5}""",
                    Activation: BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginActivation.Disabled),
            ]);

        result.Source.Should().Be(PluginConfigurationSource.Route);
        result.Json.Should().Be("""{"limit":5}""");
    }

    private static BitWrite.OcelotConsole.Plugin.Configuration.ConfigurationSchema Schema() => new()
    {
        Scope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope.Route,
        SchemaVersion = "1.0",
        JsonSchema = """{"type":"object"}""",
        DefaultConfiguration = """{"limit":100}""",
        ConfigurationRequirement = ConfigurationRequirement.Optional,
    };

    private static EffectivePluginConfiguration Resolve(
        PluginGroup group,
        PluginId pluginId,
        ConfigurationSchema? schema = null,
        string? gatewayConfiguration = null,
        IReadOnlyList<PluginBinding>? serviceBindings = null,
        IReadOnlyList<PluginBinding>? routeBindings = null) =>
        PluginConfigurationResolver.Resolve(
            group,
            pluginId,
            group == PluginGroup.Gateway ? schema : null,
            group == PluginGroup.ServiceRoute ? schema : null,
            group == PluginGroup.ServiceRoute ? schema : null,
            gatewayConfiguration,
            serviceBindings,
            routeBindings);
}
