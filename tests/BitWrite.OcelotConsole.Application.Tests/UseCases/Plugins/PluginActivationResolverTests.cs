using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginActivationResolverTests
{
    private static readonly PluginId Plugin = PluginId.From("plugin-rate-limiting");

    [Fact]
    public void Resolve_NoExplicitActivationAnywhere_IsDisabled()
    {
        var result = PluginActivationResolver.Resolve(
            PluginGroup.ServiceRoute, Plugin, PluginActivationProfile.Create());

        result.Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void Resolve_GatewayPlugin_UsesGatewayRootActivation()
    {
        var profile = PluginActivationProfile.Create();

        PluginActivationResolver.Resolve(PluginGroup.Gateway, Plugin, profile)
            .Should().Be(PluginActivation.Disabled);

        profile.SetActivation(PluginActivationScope.Gateway, Plugin, PluginActivation.Enabled);

        PluginActivationResolver.Resolve(PluginGroup.Gateway, Plugin, profile)
            .Should().Be(PluginActivation.Enabled);

        profile.SetActivation(PluginActivationScope.Gateway, Plugin, PluginActivation.Disabled);

        PluginActivationResolver.Resolve(PluginGroup.Gateway, Plugin, profile)
            .Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void Resolve_GatewayPlugin_IgnoresServiceAndRouteBindings()
    {
        var serviceBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Enabled) };
        var routeBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Enabled) };

        var result = PluginActivationResolver.Resolve(
            PluginGroup.Gateway,
            Plugin,
            PluginActivationProfile.Create(),
            serviceBindings,
            routeBindings);

        result.Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void Resolve_ServiceRoutePlugin_RouteReEnablesAfterServiceDisable()
    {
        var serviceBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Disabled) };
        var routeBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Enabled) };

        var result = PluginActivationResolver.Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            PluginActivationProfile.Create(),
            serviceBindings,
            routeBindings);

        result.Should().Be(PluginActivation.Enabled);
    }

    [Fact]
    public void Resolve_ServiceRoutePlugin_RouteDisableWinsOverServiceEnable()
    {
        var serviceBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Enabled) };
        var routeBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Disabled) };

        var result = PluginActivationResolver.Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            PluginActivationProfile.Create(),
            serviceBindings,
            routeBindings);

        result.Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void Resolve_ServiceRoutePlugin_RouteInheritFallsBackToService()
    {
        var serviceBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Enabled) };
        var routeBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Inherit) };

        var result = PluginActivationResolver.Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            PluginActivationProfile.Create(),
            serviceBindings,
            routeBindings);

        result.Should().Be(PluginActivation.Enabled);
    }

    [Fact]
    public void Resolve_ServiceRoutePlugin_ServiceEnableWinsOverGatewayDisable()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetActivation(PluginActivationScope.Gateway, Plugin, PluginActivation.Disabled);
        var serviceBindings = new[] { new PluginBinding(Plugin, Activation: PluginActivation.Enabled) };

        var result = PluginActivationResolver.Resolve(
            PluginGroup.ServiceRoute, Plugin, profile, serviceBindings);

        result.Should().Be(PluginActivation.Enabled);
    }

    [Fact]
    public void Resolve_ServiceRoutePlugin_AllInheritFallsBackToGateway()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetActivation(PluginActivationScope.Gateway, Plugin, PluginActivation.Enabled);

        var result = PluginActivationResolver.Resolve(
            PluginGroup.ServiceRoute,
            Plugin,
            profile,
            [new PluginBinding(Plugin, Activation: PluginActivation.Inherit)],
            [new PluginBinding(Plugin, Activation: PluginActivation.Inherit)]);

        result.Should().Be(PluginActivation.Enabled);
    }

    [Fact]
    public void Resolve_RequiredIsIndependentOfActivation()
    {
        var optionalButEnabled = new[] { new PluginBinding(Plugin, Required: false, Activation: PluginActivation.Enabled) };
        var requiredButInheriting = new[] { new PluginBinding(Plugin, Required: true, Activation: PluginActivation.Inherit) };

        PluginActivationResolver.Resolve(PluginGroup.ServiceRoute, Plugin, PluginActivationProfile.Create(), routeBindings: optionalButEnabled)
            .Should().Be(PluginActivation.Enabled);
        PluginActivationResolver.Resolve(PluginGroup.ServiceRoute, Plugin, PluginActivationProfile.Create(), routeBindings: requiredButInheriting)
            .Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void IsScopeSupported_EnforcesGroupRestrictions()
    {
        PluginActivationResolver.IsScopeSupported(PluginGroup.Gateway, PluginActivationScope.Gateway).Should().BeTrue();
        PluginActivationResolver.IsScopeSupported(PluginGroup.Gateway, PluginActivationScope.Service).Should().BeFalse();
        PluginActivationResolver.IsScopeSupported(PluginGroup.Gateway, PluginActivationScope.Route).Should().BeFalse();
        PluginActivationResolver.IsScopeSupported(PluginGroup.ServiceRoute, PluginActivationScope.Route).Should().BeTrue();
    }

    [Fact]
    public void EnsureScopeSupported_ThrowsForGatewayPluginAtRouteScope()
    {
        var act = () => PluginActivationResolver.EnsureScopeSupported(
            PluginGroup.Gateway,
            PluginActivationScope.Route);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("UNSUPPORTED_ACTIVATION_SCOPE");
    }
}
