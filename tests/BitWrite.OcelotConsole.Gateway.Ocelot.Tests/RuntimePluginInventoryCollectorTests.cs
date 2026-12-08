using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class RuntimePluginInventoryCollectorTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(20);

    private static readonly GatewayIdentity TestGateway =
        new("test-gateway", "Production", ocelotVersion: "20.0.0");

    [Fact]
    public async Task Collect_AfterLifecycleStart_ProducesCompleteInventoryForMultiplePlugins()
    {
        var first = new HealthCapability("com.example.first");
        var second = new HealthCapability("com.example.second");
        var collector = CreateCollector(
            [CreatePlugin("com.alpha", [first]), CreatePlugin("com.beta", [second])],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Complete);
        snapshot.Plugins.Should().HaveCount(2);
        snapshot.Plugins.Should().OnlyContain(plugin =>
            plugin.Registration == RuntimeRegistrationState.Registered &&
            plugin.Installation == RuntimeInstallationEvidence.Unknown &&
            plugin.Compatibility == RuntimeCompatibilityState.NotEvaluated);
    }

    [Fact]
    public async Task Collect_MultipleCapabilitiesUnderOnePlugin_AreReportedIndependently()
    {
        var first = new HealthCapability("com.example.first");
        var second = new HealthCapability("com.example.second");
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [first, second])],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var plugin = snapshot.Plugins.Single();
        plugin.Capabilities.Should().HaveCount(2);
        plugin.Capabilities.Should().OnlyContain(capability =>
            capability.Initialization == RuntimeInitializationState.Initialized &&
            capability.Health == RuntimeHealthStatus.Healthy);
    }

    [Fact]
    public async Task Collect_MapsStageOneLifecycleObservationsOntoInventory()
    {
        var capability = new HealthCapability("com.example.cap");
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [capability])],
            out var lifecycle);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        var beforeStart = await collector.CollectAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);
        var afterStart = await collector.CollectAsync(CancellationToken.None);

        beforeStart.Plugins.Single().Capabilities.Single().Lifecycle!
            .Should().Match<RuntimeCapabilityLifecycleState>(state =>
                state.Configure == RuntimeConfigurePhase.Succeeded &&
                state.Start == RuntimeStartPhase.NotRun);
        afterStart.Plugins.Single().Capabilities.Single().Lifecycle!
            .Should().Match<RuntimeCapabilityLifecycleState>(state =>
                state.Configure == RuntimeConfigurePhase.Succeeded &&
                state.Start == RuntimeStartPhase.Started);
    }

    [Fact]
    public async Task Collect_WithHealthContributorResults_ReportsHealthyUnhealthyAndUnknown()
    {
        var healthy = new HealthCapability("com.example.healthy")
        {
            Status = RuntimeHealthStatus.Healthy,
        };
        var unhealthy = new HealthCapability("com.example.unhealthy")
        {
            Status = RuntimeHealthStatus.Unhealthy,
        };
        var withoutContributor = new ConfigurationOnlyCapability("com.example.no-contributor");
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [healthy, unhealthy, withoutContributor])],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var capabilities = snapshot.Plugins.Single().Capabilities
            .ToDictionary(item => item.CapabilityId.Value);
        capabilities["com.example.healthy"].Health.Should().Be(RuntimeHealthStatus.Healthy);
        capabilities["com.example.unhealthy"].Health.Should().Be(RuntimeHealthStatus.Unhealthy);
        capabilities["com.example.no-contributor"].Health.Should().Be(RuntimeHealthStatus.Unknown);
    }

    [Fact]
    public async Task Collect_BeforeLifecycleStart_SkipsHealthEvaluation()
    {
        var capability = new HealthCapability("com.example.cap");
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [capability])],
            out _);

        var snapshot = await collector.CollectAsync(CancellationToken.None);

        capability.Evaluations.Should().Be(0);
        snapshot.Plugins.Single().Capabilities.Single().Health
            .Should().Be(RuntimeHealthStatus.Unknown);
    }

    [Fact]
    public async Task Collect_HealthTimeout_ReportsUnknownAndDiagnostic()
    {
        var capability = new HealthCapability("com.example.cap")
        {
            Delay = TimeSpan.FromMilliseconds(500),
        };
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [capability])],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var entry = snapshot.Plugins.Single().Capabilities.Single();
        entry.Health.Should().Be(RuntimeHealthStatus.Unknown);
        entry.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.RuntimeHealthEvaluationTimedOut);
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
    }

    [Fact]
    public async Task Collect_HealthFailure_DoesNotPreventOtherPluginCollection()
    {
        var failing = new ThrowingHealthCapability("com.example.failing");
        var healthy = new HealthCapability("com.example.healthy");
        var collector = CreateCollector(
            [CreatePlugin("com.alpha", [failing]), CreatePlugin("com.beta", [healthy])],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        snapshot.Plugins.Should().HaveCount(2);
        snapshot.Plugins.Single(plugin => plugin.PluginId.Value == "com.beta")
            .Capabilities.Single().Health.Should().Be(RuntimeHealthStatus.Healthy);
        snapshot.Plugins.Single(plugin => plugin.PluginId.Value == "com.alpha")
            .Capabilities.Single().Health.Should().Be(RuntimeHealthStatus.Unknown);
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
    }

    [Fact]
    public async Task Collect_DeclaredDigestIsNeverVerifiedAndInstallationIsUnknown()
    {
        var capability = new HealthCapability("com.example.cap");
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [capability], "declared-digest")],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var plugin = snapshot.Plugins.Single();
        plugin.PackageDigest.Should().Be("declared-digest");
        plugin.DigestEvidence.Should().Be(RuntimePackageDigestEvidence.Declared);
        plugin.Installation.Should().Be(RuntimeInstallationEvidence.Unknown);
    }

    [Fact]
    public async Task Collect_EmptyCatalog_ProducesCompleteEmptyInventory()
    {
        var collector = CreateCollector([], out var lifecycle);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Complete);
        snapshot.Plugins.Should().BeEmpty();
    }

    [Fact]
    public async Task Collect_MissingImplementation_IsReportedAsMissingNotInferredFromAbsence()
    {
        var plugin = CreatePlugin(
            "com.example.plugin",
            [new HealthCapability("com.example.implemented")],
            descriptors:
            [
                CreateDescriptor("com.example.implemented"),
                CreateDescriptor("com.example.missing"),
            ]);
        var pluginId = PluginId.Create(plugin.Manifest.Id!);
        var catalog = new IncompleteCatalog(
            plugin.Manifest,
            plugin.RuntimeCapabilities.ToDictionary(
                item => (pluginId.Value, item.Id.Value)));
        var lifecycle = new RuntimePluginLifecycle(
            TestGateway,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new NullServiceProvider());
        var collector = new RuntimePluginInventoryCollector(
            catalog,
            lifecycle,
            TestGateway,
            new NullServiceProvider(),
            TimeProvider.System,
            ShortTimeout);

        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var capabilities = snapshot.Plugins.Single().Capabilities
            .ToDictionary(item => item.CapabilityId.Value);
        capabilities["com.example.implemented"].Initialization
            .Should().Be(RuntimeInitializationState.NotStarted);
        capabilities["com.example.missing"].Initialization
            .Should().Be(RuntimeInitializationState.MissingImplementation);
        capabilities["com.example.missing"].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeCapabilityImplementation);
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
    }

    [Fact]
    public async Task Collect_HealthIsEvaluatedOnlyWhenExplicitlyRequested()
    {
        var capability = new HealthCapability("com.example.cap");
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", [capability])],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        capability.Evaluations.Should().Be(0);

        await collector.CollectAsync(CancellationToken.None);
        await collector.CollectAsync(CancellationToken.None);

        capability.Evaluations.Should().Be(2);
    }

    private static RuntimePluginInventoryCollector CreateCollector(
        IReadOnlyList<IRuntimePlugin> plugins,
        out RuntimePluginLifecycle lifecycle)
    {
        var catalog = RuntimePluginCatalog.Create(plugins);
        lifecycle = new RuntimePluginLifecycle(
            TestGateway,
            RuntimeConfiguration.Empty,
            catalog,
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new NullServiceProvider());

        return new RuntimePluginInventoryCollector(
            catalog,
            lifecycle,
            TestGateway,
            new NullServiceProvider(),
            TimeProvider.System,
            ShortTimeout);
    }

    private static TestPlugin CreatePlugin(
        string pluginId,
        IReadOnlyList<IRuntimeCapability> capabilities,
        string? digest = null,
        IReadOnlyList<PluginCapabilityDescriptor>? descriptors = null) =>
        new()
        {
            Manifest = new PluginManifest
            {
                ManifestVersion = "1.0",
                Id = pluginId,
                Name = pluginId,
                Version = "2.1.0",
                Publisher = "BitWrite Tests",
                PackageId = $"{pluginId}.Package",
                PackageDigest = digest,
                Compatibility = new PluginCompatibility
                {
                    MinimumBitWriteVersion = "1.0.0",
                    SupportedTargetFrameworks = ["net10.0"],
                    SupportedOcelotVersions = ["20.0.0"],
                },
                Capabilities = descriptors ?? capabilities
                    .Select(capability => CreateDescriptor(capability.Id.Value))
                    .ToList(),
            },
            RuntimeCapabilities = capabilities,
        };

    private static PluginCapabilityDescriptor CreateDescriptor(string capabilityId) =>
        new()
        {
            Id = capabilityId,
            Name = capabilityId,
            Type = CapabilityType.HostedService,
            Host = PluginHost.GatewayRuntime,
            ContractVersion = "1.0.0",
            ConfigurationRequirement = ConfigurationRequirement.None,
            ExecutionScope = ExecutionScope.Background,
        };

    private sealed class TestPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; init; } = new();

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; init; } = [];
    }

    private sealed class HealthCapability(string capabilityId)
        : IRuntimeCapability, IRuntimeLifecycle, IRuntimeHealthContributor
    {
        public CapabilityId Id { get; } = CapabilityId.Create(capabilityId);

        public RuntimeHealthStatus Status { get; init; } = RuntimeHealthStatus.Healthy;

        public TimeSpan Delay { get; init; }

        public int Evaluations { get; private set; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

        public async ValueTask<RuntimeHealthReport> GetHealthAsync(
            RuntimeHealthContext context,
            CancellationToken cancellationToken)
        {
            Evaluations++;
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            return new RuntimeHealthReport(Status);
        }
    }

    private sealed class ThrowingHealthCapability(string capabilityId)
        : IRuntimeCapability, IRuntimeLifecycle, IRuntimeHealthContributor
    {
        public CapabilityId Id { get; } = CapabilityId.Create(capabilityId);

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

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
            throw new InvalidOperationException("secret must not be exposed");
    }

    private sealed class ConfigurationOnlyCapability(string capabilityId) : IRuntimeCapability
    {
        public CapabilityId Id { get; } = CapabilityId.Create(capabilityId);

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

    private sealed class IncompleteCatalog : IRuntimePluginCatalog
    {
        private readonly PluginManifest _manifest;
        private readonly Dictionary<(string PluginId, string CapabilityId), IRuntimeCapability> _capabilities;
        private readonly CapabilityDependencyValidationResult _composition;

        public IncompleteCatalog(
            PluginManifest manifest,
            Dictionary<(string PluginId, string CapabilityId), IRuntimeCapability> capabilities)
        {
            _manifest = manifest;
            _capabilities = capabilities;

            // Create a composition with both declared capabilities
            var pluginId = PluginId.Create(manifest.Id!);
            var capabilityIds = manifest.Capabilities?
                .Where(d => d is not null && d.Id is not null && (d.Host & PluginHost.GatewayRuntime) != 0)
                .Select(d => CapabilityId.Create(d.Id!))
                .ToArray() ?? [];

            var nodes = capabilityIds.Select(capId => new CapabilityDependencyNode(
                pluginId, capId, SemanticVersion.Parse("1.0.0"))).ToArray();

            _composition = new CapabilityDependencyValidationResult([], nodes);
        }

        public IReadOnlyList<PluginManifest> Manifests => [_manifest];

        public IReadOnlyList<RuntimePluginPackageInfo> Packages => [];

        public CapabilityDependencyValidationResult? CapabilityComposition => _composition;

        public bool TryGetManifest(
            PluginId pluginId,
            out PluginManifest? manifest)
        {
            manifest = pluginId.Value == _manifest.Id ? _manifest : null;
            return manifest is not null;
        }

        public bool TryGetCapability(
            PluginId pluginId,
            CapabilityId capabilityId,
            out IRuntimeCapability? capability) =>
            _capabilities.TryGetValue((pluginId.Value, capabilityId.Value), out capability);

        public bool TryGetPackage(
            PluginId pluginId,
            out RuntimePluginPackageInfo? package)
        {
            package = null;
            return false;
        }
    }

    private sealed class NullServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
