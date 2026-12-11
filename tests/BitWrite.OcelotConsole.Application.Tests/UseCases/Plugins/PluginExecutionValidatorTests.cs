using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginExecutionValidatorTests
{
    [Fact]
    public void Validate_ValidOrder_ReturnsEffectiveOrder()
    {
        var result = Validate(
            PluginGroup.Gateway,
            order: ["plugin-a", "plugin-b"],
            active: [Entry("plugin-a"), Entry("plugin-b")],
            known: [Known("plugin-a", PluginGroup.Gateway), Known("plugin-b", PluginGroup.Gateway)]);

        result.IsValid.Should().BeTrue();
        result.EffectiveOrder.Select(id => id.Value).Should().Equal("plugin-a", "plugin-b");
    }

    [Fact]
    public void Validate_DuplicateIncludingInactive_IsRejected()
    {
        var result = Validate(
            PluginGroup.Gateway,
            order: ["plugin-a", "plugin-b", "plugin-b"],
            active: [Entry("plugin-a")],
            known: [Known("plugin-a", PluginGroup.Gateway), Known("plugin-b", PluginGroup.Gateway)]);

        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.OrderDuplicate);
    }

    [Fact]
    public void Validate_UnknownEntry_IsRejected()
    {
        var result = Validate(
            PluginGroup.Gateway,
            order: ["plugin-a", "plugin-ghost"],
            active: [Entry("plugin-a")],
            known: [Known("plugin-a", PluginGroup.Gateway)]);

        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.OrderUnknown);
    }

    [Fact]
    public void Validate_WrongGroupEntry_IsRejected()
    {
        var result = Validate(
            PluginGroup.Gateway,
            order: ["plugin-a", "plugin-service-route"],
            active: [Entry("plugin-a")],
            known:
            [
                Known("plugin-a", PluginGroup.Gateway),
                Known("plugin-service-route", PluginGroup.ServiceRoute),
            ]);

        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.OrderWrongGroup);
    }

    [Fact]
    public void Validate_ActivePluginMissingFromOrder_IsRejected()
    {
        var result = Validate(
            PluginGroup.Gateway,
            order: ["plugin-a"],
            active: [Entry("plugin-a"), Entry("plugin-b")],
            known: [Known("plugin-a", PluginGroup.Gateway), Known("plugin-b", PluginGroup.Gateway)]);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == PluginPlanDiagnosticCodes.OrderMissingActive)
            .Which.PluginId!.Value.Should().Be("plugin-b");
    }

    [Fact]
    public void Validate_KnownInactiveEntriesAreFilteredButKeepRelativeOrder()
    {
        var result = Validate(
            PluginGroup.Gateway,
            order: ["plugin-x", "plugin-b", "plugin-a"],
            active: [Entry("plugin-a"), Entry("plugin-b")],
            known:
            [
                Known("plugin-x", PluginGroup.Gateway),
                Known("plugin-b", PluginGroup.Gateway),
                Known("plugin-a", PluginGroup.Gateway),
            ]);

        result.IsValid.Should().BeTrue();
        result.EffectiveOrder.Select(id => id.Value).Should().Equal("plugin-b", "plugin-a");
    }

    [Fact]
    public void Validate_EmptyOrderWithNoActivePlugins_IsValid()
    {
        var result = Validate(PluginGroup.Gateway, order: [], active: [], known: []);

        result.IsValid.Should().BeTrue();
        result.EffectiveOrder.Should().BeEmpty();
    }

    [Fact]
    public void Validate_ProviderBeforeConsumer_IsValid()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["provider", "consumer"],
            active: [Entry("provider", provides: ["fact.x"]), Entry("consumer", requires: ["fact.x"])],
            known: [Known("provider", PluginGroup.ServiceRoute), Known("consumer", PluginGroup.ServiceRoute)]);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_ProviderAfterConsumer_IsRejected()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["consumer", "provider"],
            active: [Entry("provider", provides: ["fact.x"]), Entry("consumer", requires: ["fact.x"])],
            known: [Known("provider", PluginGroup.ServiceRoute), Known("consumer", PluginGroup.ServiceRoute)]);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == PluginPlanDiagnosticCodes.ProviderAfterConsumer)
            .Which.PluginId!.Value.Should().Be("consumer");
    }

    [Fact]
    public void Validate_MissingProvider_IsRejected()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["consumer"],
            active: [Entry("consumer", requires: ["fact.x"])],
            known: [Known("consumer", PluginGroup.ServiceRoute)]);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == PluginPlanDiagnosticCodes.ProviderMissing)
            .Which.PluginId!.Value.Should().Be("consumer");
    }

    [Fact]
    public void Validate_AmbiguousProvider_IsRejected()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["provider-a", "provider-b", "consumer"],
            active:
            [
                Entry("provider-a", provides: ["fact.x"]),
                Entry("provider-b", provides: ["fact.x"]),
                Entry("consumer", requires: ["fact.x"]),
            ],
            known:
            [
                Known("provider-a", PluginGroup.ServiceRoute),
                Known("provider-b", PluginGroup.ServiceRoute),
                Known("consumer", PluginGroup.ServiceRoute),
            ]);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == PluginPlanDiagnosticCodes.ProviderAmbiguous)
            .Which.PluginId!.Value.Should().Be("consumer");
    }

    [Fact]
    public void Validate_SelfProvider_IsRejected()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["self"],
            active: [Entry("self", provides: ["fact.x"], requires: ["fact.x"])],
            known: [Known("self", PluginGroup.ServiceRoute)]);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == PluginPlanDiagnosticCodes.ProviderSelf)
            .Which.PluginId!.Value.Should().Be("self");
    }

    [Fact]
    public void Validate_OneProviderSatisfiesMultipleConsumers()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["provider", "consumer-1", "consumer-2"],
            active:
            [
                Entry("provider", provides: ["fact.x"]),
                Entry("consumer-1", requires: ["fact.x"]),
                Entry("consumer-2", requires: ["fact.x"]),
            ],
            known:
            [
                Known("provider", PluginGroup.ServiceRoute),
                Known("consumer-1", PluginGroup.ServiceRoute),
                Known("consumer-2", PluginGroup.ServiceRoute),
            ]);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_ProviderInAnotherSectionDoesNotSatisfy()
    {
        // The Gateway plan has the provider; the Route plan is validated alone.
        var gateway = Validate(
            PluginGroup.Gateway,
            order: ["provider"],
            active: [Entry("provider", provides: ["fact.x"])],
            known: [Known("provider", PluginGroup.Gateway)]);

        var route = Validate(
            PluginGroup.ServiceRoute,
            order: ["consumer"],
            active: [Entry("consumer", requires: ["fact.x"])],
            known: [Known("consumer", PluginGroup.ServiceRoute)]);

        gateway.IsValid.Should().BeTrue();
        route.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.ProviderMissing);
    }

    [Fact]
    public void Validate_ProviderInAnotherRoutePlanDoesNotSatisfy()
    {
        var routeA = Validate(
            PluginGroup.ServiceRoute,
            order: ["provider"],
            active: [Entry("provider", provides: ["fact.x"])],
            known: [Known("provider", PluginGroup.ServiceRoute)]);

        var routeB = Validate(
            PluginGroup.ServiceRoute,
            order: ["consumer"],
            active: [Entry("consumer", requires: ["fact.x"])],
            known: [Known("consumer", PluginGroup.ServiceRoute)]);

        routeA.IsValid.Should().BeTrue();
        routeB.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.ProviderMissing);
    }

    [Fact]
    public void Validate_FactMatchingIsOrdinalAndCaseSensitive()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["provider", "consumer"],
            active: [Entry("provider", provides: ["Fact.X"]), Entry("consumer", requires: ["fact.x"])],
            known: [Known("provider", PluginGroup.ServiceRoute), Known("consumer", PluginGroup.ServiceRoute)]);

        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginPlanDiagnosticCodes.ProviderMissing);
    }

    [Fact]
    public void Validate_DoesNotReorderPlugins()
    {
        var result = Validate(
            PluginGroup.ServiceRoute,
            order: ["consumer", "provider"],
            active: [Entry("provider", provides: ["fact.x"]), Entry("consumer", requires: ["fact.x"])],
            known: [Known("provider", PluginGroup.ServiceRoute), Known("consumer", PluginGroup.ServiceRoute)]);

        result.IsValid.Should().BeFalse();
        result.EffectiveOrder.Select(id => id.Value).Should().Equal("consumer", "provider");
    }

    private static PluginPlanValidationResult Validate(
        PluginGroup section,
        string[] order,
        PluginPlanEntry[] active,
        KnownPlugin[] known) =>
        PluginExecutionValidator.Validate(
            section,
            order.Select(PluginId.Create).ToList(),
            active,
            known);

    private static PluginPlanEntry Entry(
        string pluginId,
        string[]? provides = null,
        string[]? requires = null) =>
        new(PluginId.Create(pluginId), provides ?? [], requires ?? []);

    private static KnownPlugin Known(string pluginId, PluginGroup group) =>
        new(PluginId.Create(pluginId), group);
}
