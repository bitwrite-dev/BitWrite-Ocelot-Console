using System.Collections.Immutable;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class PluginExecutionPlanTests
{
    private static PluginExecutionEntry Entry(
        string pluginId,
        string version = "1.0.0",
        string digest = "sha256:abc",
        string? configuration = """{"limit":100}""") =>
        new(
            PluginId.Create(pluginId),
            SemanticVersion.Parse(version),
            digest,
            RuntimeConfiguration.FromJson(configuration));

    [Fact]
    public void Create_EmptyPlan_IsValid()
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);

        plan.ContractVersion.Should().Be(1);
        plan.GatewayPlugins.Should().BeEmpty();
        plan.ServiceRoutePlans.Should().BeEmpty();
    }

    [Fact]
    public void Create_KeepsRouteKeyedPlans_IncludingEmptyPlans()
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [Entry("gateway-plugin")],
            [
                new ServiceRoutePluginPlan("route-empty", []),
                new ServiceRoutePluginPlan("route-full", [Entry("plugin-a")]),
            ]);

        plan.ServiceRoutePlans.Keys.Should().BeEquivalentTo("route-empty", "route-full");
        plan.ServiceRoutePlans["route-empty"].Plugins.Should().BeEmpty();
        plan.ServiceRoutePlans["route-full"].Plugins.Should().ContainSingle();
    }

    [Fact]
    public void Create_RejectsDuplicateRouteKeys()
    {
        var act = () => PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            [
                new ServiceRoutePluginPlan("route-a", []),
                new ServiceRoutePluginPlan("route-a", []),
            ]);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_RejectsEmptyRouteKey()
    {
        var act = () => PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            [new ServiceRoutePluginPlan("  ", [])]);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_RejectsDuplicatePluginsInOneSection()
    {
        var act = () => PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [Entry("plugin-a"), Entry("plugin-a")],
            []);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_RejectsUnsupportedContractVersion()
    {
        var act = () => PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion + 1,
            "gateway-deployment-1",
            [],
            []);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Create_RejectsEmptyDeploymentIdentity()
    {
        var act = () => PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            " ",
            [],
            []);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Plans_AreStructurallyEqual_WhenIndependentlyConstructed()
    {
        PluginExecutionPlan Build() => PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [Entry("gateway-plugin", configuration: """{"a":1}""")],
            [new ServiceRoutePluginPlan("route-a", [Entry("plugin-a", configuration: """{"b":2}""")])]);

        var first = Build();
        var second = Build();

        first.Should().NotBeSameAs(second);
        first.Equals(second).Should().BeTrue();
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    [Fact]
    public void Entry_EqualityComparesConfigurationSemantically()
    {
        // Two separately parsed but identical JSON documents are equal.
        Entry("plugin-a", configuration: """{"limit":100}""")
            .Equals(Entry("plugin-a", configuration: """{"limit":100}"""))
            .Should().BeTrue();

        Entry("plugin-a", configuration: """{"limit":100}""")
            .Equals(Entry("plugin-a", configuration: """{"limit":5}"""))
            .Should().BeFalse();
    }

    [Fact]
    public void Plan_IsDeeplyImmutable()
    {
        var source = new List<ServiceRoutePluginPlan>
        {
            new("route-a", [Entry("plugin-a")]),
        };
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [Entry("gateway-plugin")],
            source);

        // Later mutation of the source does not affect the plan.
        source.Clear();
        plan.ServiceRoutePlans.Should().ContainKey("route-a");

        var plugins = plan.ServiceRoutePlans["route-a"].Plugins;
        plugins.IsDefaultOrEmpty.Should().BeFalse();
        plugins.Should().BeAssignableTo<IEnumerable<PluginExecutionEntry>>();

        // Immutable collections return a new instance; the plan never changes.
        var map = plan.ServiceRoutePlans;
        var extendedMap = map.Add("route-b", new ServiceRoutePluginPlan("route-b", []));
        extendedMap.Should().ContainKey("route-b");
        map.Should().NotContainKey("route-b");
        plan.ServiceRoutePlans.Should().NotContainKey("route-b");

        var extendedPlugins = plugins.Add(Entry("plugin-b"));
        extendedPlugins.Should().HaveCount(plugins.Length + 1);
        plugins.Should().HaveCount(1);
    }
}
