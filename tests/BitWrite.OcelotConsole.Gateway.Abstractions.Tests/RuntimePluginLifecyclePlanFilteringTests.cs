using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

/// <summary>
/// Task 7: when an Execution Plan is applied, only the active Plugin union is
/// configured and started, once per process.
/// </summary>
public sealed class RuntimePluginLifecyclePlanFilteringTests
{
    [Fact]
    public async Task AppliedPlanInitializesEachActivePluginOnce_AndSkipsInactivePlugins()
    {
        var pluginA = new CountingPlugin("plugin-a");
        var pluginB = new CountingPlugin("plugin-b");
        var catalog = RuntimePluginCatalog.Create([pluginA, pluginB]);
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            gatewayPlugins: [Entry("plugin-a")],
            serviceRoutePlans:
            [
                new ServiceRoutePluginPlan("route-1", [Entry("plugin-a")]),
                new ServiceRoutePluginPlan("route-2", [Entry("plugin-a")]),
            ]);

        var lifecycle = new RuntimePluginLifecycle(
            TestData.Gateway,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider(),
            new FixedPlanProvider(plan));

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        pluginA.ConfigureCount.Should().Be(1);
        pluginA.StartCount.Should().Be(1);
        pluginB.ConfigureCount.Should().Be(0);
        pluginB.StartCount.Should().Be(0);
    }

    [Fact]
    public async Task ProductionWithoutAppliedPlan_FailsClosed_AndDoesNotInitializeCatalogPlugins()
    {
        var plugin = new CountingPlugin("plugin-a");
        var catalog = RuntimePluginCatalog.Create([plugin]);
        var production = new GatewayIdentity("gateway", "Production", "1.0.0", "20.0.0");

        var lifecycle = new RuntimePluginLifecycle(
            production,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider(),
            new FixedPlanProvider(null));

        var act = async () => await lifecycle.ConfigureAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Execution Plan*");
        plugin.ConfigureCount.Should().Be(0);
    }

    [Fact]
    public async Task ProductionWithoutPlanProvider_FailsClosed_AndDoesNotInitializeCatalogPlugins()
    {
        var plugin = new CountingPlugin("plugin-a");
        var catalog = RuntimePluginCatalog.Create([plugin]);
        var production = new GatewayIdentity("gateway", "Production", "1.0.0", "20.0.0");

        var lifecycle = new RuntimePluginLifecycle(
            production,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider());

        var act = async () => await lifecycle.ConfigureAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Execution Plan*");
        plugin.ConfigureCount.Should().Be(0);
    }

    [Fact]
    public async Task ProductionWithAppliedPlan_InitializesOnlyPlannedPlugins()
    {
        var planned = new CountingPlugin("plugin-planned");
        var cataloguedOnly = new CountingPlugin("plugin-catalogued-only");
        var catalog = RuntimePluginCatalog.Create([planned, cataloguedOnly]);
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            gatewayPlugins: [],
            serviceRoutePlans: [new ServiceRoutePluginPlan("route-1", [Entry("plugin-planned")])]);
        var production = new GatewayIdentity("gateway", "Production", "1.0.0", "20.0.0");

        var lifecycle = new RuntimePluginLifecycle(
            production,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider(),
            new FixedPlanProvider(plan));

        await lifecycle.ConfigureAsync(CancellationToken.None);

        planned.ConfigureCount.Should().Be(1);
        cataloguedOnly.ConfigureCount.Should().Be(0);
    }

    [Fact]
    public async Task NoAppliedPlan_KeepsTheCatalogBehavior()
    {
        var plugin = new CountingPlugin("plugin-a");
        var catalog = RuntimePluginCatalog.Create([plugin]);

        var lifecycle = new RuntimePluginLifecycle(
            TestData.Gateway,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider(),
            new FixedPlanProvider(null));

        await lifecycle.ConfigureAsync(CancellationToken.None);

        plugin.ConfigureCount.Should().Be(1);
    }

    private static PluginExecutionEntry Entry(string pluginId) =>
        new(
            PluginId.Create(pluginId),
            SemanticVersion.Parse("1.0.0"),
            "sha256:abc",
            RuntimeConfiguration.Empty);

    private sealed class FixedPlanProvider(PluginExecutionPlan? plan) : IPluginExecutionPlanProvider
    {
        public PluginExecutionPlan? Current { get; } = plan;
    }

    private sealed class CountingPlugin(string pluginId) : IRuntimePlugin, IRuntimeLifecycle
    {
        public PluginManifest Manifest { get; } = new()
        {
            ManifestVersion = "1.0",
            Id = pluginId,
            Name = pluginId,
            Version = "1.0.0",
            Publisher = "BitWrite Tests",
            Group = PluginGroup.ServiceRoute,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
        };

        public int ConfigureCount { get; private set; }

        public int StartCount { get; private set; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken)
        {
            ConfigureCount++;
            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            StartCount++;
            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
