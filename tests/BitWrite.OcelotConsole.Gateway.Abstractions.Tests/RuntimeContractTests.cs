using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeContractTests
{
    [Fact]
    public void ThirdPartyPlugin_CanImplementRuntimeContracts()
    {
        IRuntimePlugin plugin = new SampleRuntimePlugin();

        plugin.Manifest.Id.Should().Be(TestData.PluginId.Value);
        plugin.RuntimeCapabilities.Should().ContainSingle();
        plugin.RuntimeCapabilities[0].Id.Should().Be(TestData.CapabilityId);
    }

    [Fact]
    public async Task Capability_CanRegisterServicesAndExtensions()
    {
        var capability = new SampleRuntimeCapability();
        var services = new FakeRuntimeServiceRegistry();
        var extensions = new FakeRuntimeExtensionRegistry();
        var context = TestData.CreateRegistrationContext(services, extensions);

        var result = await capability.ConfigureAsync(context, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        services.Descriptors.Should().ContainSingle(
            descriptor => descriptor.ServiceType == typeof(SampleRuntimeState));
        extensions.DelegatingHandlers.Should().ContainSingle(
            registration => registration.HandlerType == typeof(TestDelegatingHandler));
    }

    [Fact]
    public async Task Capability_CanStartAndStop()
    {
        var capability = new SampleRuntimeCapability();
        var context = TestData.CreateLifecycleContext();

        var started = await capability.StartAsync(context, CancellationToken.None);
        var stopped = await capability.StopAsync(context, CancellationToken.None);

        started.Succeeded.Should().BeTrue();
        stopped.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Capability_CanReportHealth()
    {
        var capability = new SampleRuntimeCapability();

        var report = await capability.GetHealthAsync(
            TestData.CreateHealthContext(),
            CancellationToken.None);

        report.Status.Should().Be(RuntimeHealthStatus.Healthy);
    }

    [Fact]
    public void Catalog_ExposesManifestAndCapability()
    {
        var capability = new SampleRuntimeCapability();
        var catalog = new FakeRuntimePluginCatalog();
        catalog.AddManifest(new SampleRuntimePlugin().Manifest);
        catalog.AddCapability(TestData.PluginId, TestData.CapabilityId, capability);

        catalog.TryGetManifest(TestData.PluginId, out var manifest).Should().BeTrue();
        catalog.TryGetCapability(TestData.PluginId, TestData.CapabilityId, out var found).Should().BeTrue();

        manifest!.Id.Should().Be(TestData.PluginId.Value);
        found.Should().BeSameAs(capability);
    }

    [Fact]
    public void RegistrationContext_RejectsNullArguments()
    {
        Action act = () => new RuntimeCapabilityRegistrationContext(
            null!,
            TestData.PluginId,
            TestData.CapabilityId,
            RuntimeConfiguration.Empty,
            new FakeRuntimePluginCatalog(),
            new FakeRuntimeDiagnostics(),
            new FakeRuntimeServiceRegistry(),
            new FakeRuntimeExtensionRegistry());

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void LifecycleContext_RejectsNullArguments()
    {
        Action act = () => new RuntimeLifecycleContext(
            TestData.Gateway,
            TestData.PluginId,
            TestData.CapabilityId,
            RuntimeConfiguration.Empty,
            new FakeRuntimePluginCatalog(),
            new FakeRuntimeDiagnostics(),
            null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void HealthContext_RejectsNullArguments()
    {
        Action act = () => new RuntimeHealthContext(
            TestData.Gateway,
            TestData.PluginId,
            TestData.CapabilityId,
            null!);

        act.Should().Throw<ArgumentNullException>();
    }

    private sealed class SampleRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            Id = TestData.PluginId.Value,
            Name = "Sample Runtime Plugin",
            Capabilities =
            [
                new PluginCapabilityDescriptor
                {
                    Id = TestData.CapabilityId.Value,
                    Host = PluginHost.GatewayRuntime,
                },
            ],
        };

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            [new SampleRuntimeCapability()];
    }

    private sealed class SampleRuntimeCapability :
        IRuntimeCapability,
        IRuntimeLifecycle,
        IRuntimeHealthContributor
    {
        public CapabilityId Id => TestData.CapabilityId;

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken)
        {
            context.Services.AddSingleton<SampleRuntimeState>();
            context.Extensions.AddDelegatingHandler(
                RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(TestDelegatingHandler)));

            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeHealthReport> GetHealthAsync(
            RuntimeHealthContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeHealthReport.Healthy);
    }

    private sealed class SampleRuntimeState
    {
    }
}
