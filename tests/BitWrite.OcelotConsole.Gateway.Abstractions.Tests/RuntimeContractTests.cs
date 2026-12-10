using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeContractTests
{
    [Fact]
    public void ThirdPartyPlugin_CanImplementRuntimeContracts()
    {
        IRuntimePlugin plugin = new SampleRuntimePlugin();

        plugin.Manifest.Id.Should().Be(TestData.PluginId.Value);
    }

    [Fact]
    public async Task Plugin_CanRegisterServicesAndExtensions()
    {
        var plugin = new SampleRuntimePlugin();
        var services = new FakeRuntimeServiceRegistry();
        var extensions = new FakeRuntimeExtensionRegistry();
        var context = TestData.CreateRegistrationContext(services, extensions);

        var result = await plugin.ConfigureAsync(context, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        services.Descriptors.Should().ContainSingle(
            descriptor => descriptor.ServiceType == typeof(SampleRuntimeState));
        extensions.DelegatingHandlers.Should().ContainSingle(
            registration => registration.HandlerType == typeof(TestDelegatingHandler));
    }

    [Fact]
    public async Task Plugin_CanStartAndStop()
    {
        var plugin = new SampleRuntimePlugin();
        var context = TestData.CreateLifecycleContext();

        var started = await plugin.StartAsync(context, CancellationToken.None);
        var stopped = await plugin.StopAsync(context, CancellationToken.None);

        started.Succeeded.Should().BeTrue();
        stopped.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Plugin_CanReportHealth()
    {
        var plugin = new SampleRuntimePlugin();

        var report = await plugin.GetHealthAsync(
            TestData.CreateHealthContext(),
            CancellationToken.None);

        report.Status.Should().Be(RuntimeHealthStatus.Healthy);
    }

    [Fact]
    public void Catalog_ExposesManifestAndPlugin()
    {
        var plugin = new SampleRuntimePlugin();
        var catalog = new FakeRuntimePluginCatalog();
        catalog.AddManifest(plugin.Manifest);
        catalog.AddPlugin(TestData.PluginId, plugin);

        catalog.TryGetManifest(TestData.PluginId, out var manifest).Should().BeTrue();
        catalog.TryGetPlugin(TestData.PluginId, out var found).Should().BeTrue();

        manifest!.Id.Should().Be(TestData.PluginId.Value);
        found.Should().BeSameAs(plugin);
    }

    [Fact]
    public void RegistrationContext_RejectsNullArguments()
    {
        Action act = () => new RuntimePluginRegistrationContext(
            null!,
            TestData.PluginId,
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
            null!);

        act.Should().Throw<ArgumentNullException>();
    }

    private sealed class SampleRuntimePlugin :
        IRuntimePlugin,
        IRuntimeLifecycle,
        IRuntimeHealthContributor
    {
        public PluginManifest Manifest { get; } = new()
        {
            Id = TestData.PluginId.Value,
            Name = "Sample Runtime Plugin",
            Group = PluginGroup.ServiceRoute,
        };

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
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
