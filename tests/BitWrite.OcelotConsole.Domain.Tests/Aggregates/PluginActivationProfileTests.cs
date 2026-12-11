using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;

namespace BitWrite.OcelotConsole.Domain.Tests.Aggregates;

/// <summary>
/// The activation profile is the Control Plane owner of Global/Gateway
/// activation and both administrator order lists. It is not GlobalConfiguration.
/// </summary>
public class PluginActivationProfileTests
{
    private static readonly PluginId RateLimiting = PluginId.From("plugin-rate-limiting");
    private static readonly PluginId Audit = PluginId.From("plugin-audit");

    [Fact]
    public void Create_StartsEmptyAndPendingCapture()
    {
        var profile = PluginActivationProfile.Create();

        profile.GlobalBindings.Should().BeEmpty();
        profile.GatewayBindings.Should().BeEmpty();
        profile.GatewayPluginOrder.Should().BeEmpty();
        profile.ServiceRoutePluginOrder.Should().BeEmpty();
        profile.IsDraft.Should().BeTrue();
    }

    [Fact]
    public void SetActivation_StoresGlobalAndGatewayDecisionsSeparately()
    {
        var profile = PluginActivationProfile.Create();

        profile.SetActivation(PluginActivationScope.Global, RateLimiting, PluginActivation.Enabled);
        profile.SetActivation(PluginActivationScope.Gateway, RateLimiting, PluginActivation.Disabled);

        profile.Find(PluginActivationScope.Global, RateLimiting)!.Activation
            .Should().Be(PluginActivation.Enabled);
        profile.Find(PluginActivationScope.Gateway, RateLimiting)!.Activation
            .Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void SetActivation_ReplacesAnExistingDecisionAtTheSameScope()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetActivation(PluginActivationScope.Global, RateLimiting, PluginActivation.Enabled);

        profile.SetActivation(PluginActivationScope.Global, RateLimiting, PluginActivation.Disabled);

        profile.GlobalBindings.Should().ContainSingle()
            .Which.Activation.Should().Be(PluginActivation.Disabled);
    }

    [Fact]
    public void SetActivation_RejectsInheritAtGlobal()
    {
        var profile = PluginActivationProfile.Create();

        var act = () => profile.SetActivation(
            PluginActivationScope.Global,
            RateLimiting,
            PluginActivation.Inherit);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("INVALID_GLOBAL_ACTIVATION");
    }

    [Fact]
    public void SetActivation_AllowsInheritAtGateway()
    {
        var profile = PluginActivationProfile.Create();

        profile.SetActivation(PluginActivationScope.Gateway, RateLimiting, PluginActivation.Inherit);

        profile.Find(PluginActivationScope.Gateway, RateLimiting)!.Activation
            .Should().Be(PluginActivation.Inherit);
    }

    [Theory]
    [InlineData(PluginActivationScope.Service)]
    [InlineData(PluginActivationScope.Route)]
    public void SetActivation_RejectsScopesOwnedByOtherAggregates(PluginActivationScope scope)
    {
        var profile = PluginActivationProfile.Create();

        var act = () => profile.SetActivation(scope, RateLimiting, PluginActivation.Enabled);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("UNSUPPORTED_ACTIVATION_SCOPE");
    }

    [Fact]
    public void SetGatewayPluginOrder_RejectsDuplicates()
    {
        var profile = PluginActivationProfile.Create();

        var act = () => profile.SetGatewayPluginOrder([RateLimiting, RateLimiting]);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("DUPLICATE_PLUGIN_ORDER_ENTRY");
    }

    [Fact]
    public void SetServiceRoutePluginOrder_PreservesOrder()
    {
        var profile = PluginActivationProfile.Create();

        profile.SetServiceRoutePluginOrder([Audit, RateLimiting]);

        profile.ServiceRoutePluginOrder.Select(id => id.Value)
            .Should().Equal("plugin-audit", "plugin-rate-limiting");
    }

    [Fact]
    public void Reconstitute_RejectsInheritAtGlobal()
    {
        var act = () => PluginActivationProfile.Reconstitute(
            [new PluginActivationBinding(RateLimiting, PluginActivation.Inherit)],
            null,
            null,
            null,
            isDraft: false,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("INVALID_GLOBAL_ACTIVATION");
    }

    [Fact]
    public void MarkAsCaptured_ClearsTheDraftFlag()
    {
        var profile = PluginActivationProfile.Create();

        profile.MarkAsCaptured();

        profile.IsDraft.Should().BeFalse();
    }

    [Fact]
    public void ServiceBindingsAreStoredOnTheServiceAggregate()
    {
        var service = Service.Create("orders");

        service.SetPluginBindings(
        [
            new PluginBinding(RateLimiting, Required: true, Activation: PluginActivation.Enabled),
            new PluginBinding(Audit, Required: false, Activation: PluginActivation.Inherit),
        ]);

        service.PluginBindings.Should().HaveCount(2);
        service.PluginBindings[0].Activation.Should().Be(PluginActivation.Enabled);
        service.PluginBindings[1].Required.Should().BeFalse();
    }

    [Fact]
    public void ServiceBindingsRejectDuplicates()
    {
        var service = Service.Create("orders");

        var act = () => service.SetPluginBindings(
        [
            new PluginBinding(RateLimiting),
            new PluginBinding(RateLimiting),
        ]);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("DUPLICATE_PLUGIN_BINDING");
    }
}
