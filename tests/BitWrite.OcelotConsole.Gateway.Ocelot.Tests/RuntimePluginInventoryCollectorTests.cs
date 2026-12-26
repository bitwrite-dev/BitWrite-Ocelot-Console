using System.Diagnostics.CodeAnalysis;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

public sealed class RuntimePluginInventoryCollectorTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(20);

    private static readonly GatewayIdentity TestGateway =
        new("test-gateway", "Development", ocelotVersion: "20.0.0");

    [Fact]
    public async Task Collect_AfterLifecycleStart_ProducesCompleteInventoryForMultiplePlugins()
    {
        var collector = CreateCollector(
            [CreatePlugin("com.alpha"), CreatePlugin("com.beta")],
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
    public async Task Collect_MapsLifecycleObservationsOntoInventory()
    {
        var collector = CreateCollector(
            [new HealthPlugin("com.example.plugin")],
            out var lifecycle);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        var beforeStart = await collector.CollectAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);
        var afterStart = await collector.CollectAsync(CancellationToken.None);

        beforeStart.Plugins.Single().Initialization
            .Should().Be(RuntimeInitializationState.NotStarted);
        afterStart.Plugins.Single().Initialization
            .Should().Be(RuntimeInitializationState.Initialized);
    }

    [Fact]
    public async Task Collect_WithHealthContributorResults_ReportsHealthyUnhealthyAndUnknown()
    {
        var healthy = new HealthPlugin("com.example.healthy")
        {
            Status = RuntimeHealthStatus.Healthy,
        };
        var unhealthy = new HealthPlugin("com.example.unhealthy")
        {
            Status = RuntimeHealthStatus.Unhealthy,
        };
        var withoutContributor = CreatePlugin("com.example.no-contributor");
        var collector = CreateCollector(
            [healthy, unhealthy, withoutContributor],
            out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var plugins = snapshot.Plugins.ToDictionary(item => item.PluginId.Value);
        plugins["com.example.healthy"].Health.Should().Be(RuntimeHealthStatus.Healthy);
        plugins["com.example.unhealthy"].Health.Should().Be(RuntimeHealthStatus.Unhealthy);
        plugins["com.example.no-contributor"].Health.Should().Be(RuntimeHealthStatus.Unknown);
    }

    [Fact]
    public async Task Collect_BeforeLifecycleStart_SkipsHealthEvaluation()
    {
        var plugin = new HealthPlugin("com.example.plugin");
        var collector = CreateCollector([plugin], out _);

        await collector.CollectAsync(CancellationToken.None);

        plugin.Evaluations.Should().Be(0);
    }

    [Fact]
    public async Task Collect_HealthTimeout_ReportsUnknownAndDiagnostic()
    {
        var plugin = new HealthPlugin("com.example.plugin")
        {
            WaitForCancellation = true,
        };
        var collector = CreateCollector([plugin], out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        var entry = snapshot.Plugins.Single();
        entry.Health.Should().Be(RuntimeHealthStatus.Unknown);
        entry.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.RuntimeHealthEvaluationTimedOut);
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
    }

    [Fact]
    public async Task Collect_HealthFailure_DoesNotPreventOtherPluginCollection()
    {
        var failing = new ThrowingHealthPlugin("com.example.failing");
        var healthy = new HealthPlugin("com.example.healthy");
        var collector = CreateCollector([failing, healthy], out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        var snapshot = await collector.CollectAsync(CancellationToken.None);

        snapshot.Plugins.Should().HaveCount(2);
        snapshot.Plugins.Single(plugin => plugin.PluginId.Value == "com.example.healthy")
            .Health.Should().Be(RuntimeHealthStatus.Healthy);
        snapshot.Plugins.Single(plugin => plugin.PluginId.Value == "com.example.failing")
            .Health.Should().Be(RuntimeHealthStatus.Unknown);
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
    }

    [Fact]
    public async Task Collect_DeclaredDigestIsNeverVerifiedAndInstallationIsUnknown()
    {
        var collector = CreateCollector(
            [CreatePlugin("com.example.plugin", digest: "declared-digest")],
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
        var manifest = CreatePlugin("com.example.plugin").Manifest;
        var catalog = new IncompleteCatalog(manifest);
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

        var entry = snapshot.Plugins.Single();
        entry.Initialization.Should().Be(RuntimeInitializationState.MissingImplementation);
        entry.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.MissingRuntimePluginImplementation);
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
    }

    [Fact]
    public async Task Collect_HealthIsEvaluatedOnlyWhenExplicitlyRequested()
    {
        var plugin = new HealthPlugin("com.example.plugin");
        var collector = CreateCollector([plugin], out var lifecycle);

        await lifecycle.StartAsync(CancellationToken.None);
        plugin.Evaluations.Should().Be(0);

        await collector.CollectAsync(CancellationToken.None);
        await collector.CollectAsync(CancellationToken.None);

        plugin.Evaluations.Should().Be(2);
    }

    [Fact]
    public async Task Collect_CorrelatesActiveStateWithExactReleaseAndRouteKeys()
    {
        var plugin = new HealthPlugin("com.example.plugin");
        var gatewayPlugin = new HealthPlugin("com.example.gateway");
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment",
            [
                new PluginExecutionEntry(
                    PluginId.Create("com.example.gateway"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:g",
                    RuntimeConfiguration.Empty),
            ],
            [
                new ServiceRoutePluginPlan(
                    "orders",
                    [
                        new PluginExecutionEntry(
                            PluginId.Create("com.example.plugin"),
                            SemanticVersion.Parse("1.0.0"),
                            "sha256:a",
                            RuntimeConfiguration.Empty),
                    ]),
            ]);
        var publicationId = Guid.NewGuid().ToString();
        var snapshotId = Guid.NewGuid().ToString();
        var release = ActiveGatewayRelease.Create(
            "2",
            """{"Routes":[]}""",
            plan,
            "production",
            publicationId,
            snapshotId);
        var collector = CreateCollector(
            [plugin, gatewayPlugin],
            out var lifecycle,
            new FixedActiveReleaseProvider(release));

        await lifecycle.StartAsync(CancellationToken.None);
        var inventory = await collector.CollectAsync(CancellationToken.None);

        inventory.EnvironmentId.Should().Be("production");
        inventory.PublicationId.Should().Be(publicationId);
        inventory.SnapshotId.Should().Be(snapshotId);
        var serviceRoute = inventory.Plugins.Single(
            entry => entry.PluginId.Value == "com.example.plugin");
        serviceRoute.Active.Should().Be(RuntimeActiveState.Active);
        serviceRoute.ActiveRouteKeys.Should().Equal("orders");

        var gateway = inventory.Plugins.Single(
            entry => entry.PluginId.Value == "com.example.gateway");
        gateway.Active.Should().Be(RuntimeActiveState.Active);
        gateway.ActiveRouteKeys.Should().BeEmpty();
    }

    private static RuntimePluginInventoryCollector CreateCollector(
        IReadOnlyList<IRuntimePlugin> plugins,
        out RuntimePluginLifecycle lifecycle,
        IActiveGatewayReleaseProvider? activeRelease = null)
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
            activeRelease is null
                ? new NullServiceProvider()
                : new ActiveReleaseServiceProvider(activeRelease),
            TimeProvider.System,
            ShortTimeout);
    }

    private static TestPlugin CreatePlugin(
        string pluginId,
        string? digest = null) =>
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
                Group = PluginGroup.ServiceRoute,
                Compatibility = new PluginCompatibility
                {
                    MinimumBitWriteVersion = "1.0.0",
                    SupportedTargetFrameworks = ["net10.0"],
                    SupportedOcelotVersions = ["20.0.0"],
                },
            },
        };

    private sealed class TestPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; init; } = new();

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

    private sealed class HealthPlugin(string pluginId)
        : IRuntimePlugin, IRuntimeLifecycle, IRuntimeHealthContributor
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

        public RuntimeHealthStatus Status { get; init; } = RuntimeHealthStatus.Healthy;

        public TimeSpan Delay { get; init; }

        public bool WaitForCancellation { get; init; }

        public int Evaluations { get; private set; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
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
            if (WaitForCancellation)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            else if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            return new RuntimeHealthReport(Status);
        }
    }

    private sealed class ThrowingHealthPlugin(string pluginId)
        : IRuntimePlugin, IRuntimeLifecycle, IRuntimeHealthContributor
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

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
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

    private sealed class IncompleteCatalog(PluginManifest manifest) : IRuntimePluginCatalog
    {
        public IReadOnlyList<PluginManifest> Manifests => [manifest];

        public IReadOnlyList<RuntimePluginPackageInfo> Packages => [];

        public IReadOnlyList<IRuntimePlugin> Plugins => [];

        public bool TryGetPackage(
            PluginId pluginId,
            [NotNullWhen(true)] out RuntimePluginPackageInfo? package)
        {
            package = null;
            return false;
        }

        public bool TryGetManifest(
            PluginId pluginId,
            [NotNullWhen(true)] out PluginManifest? found)
        {
            found = pluginId.Value == manifest.Id ? manifest : null;
            return found is not null;
        }

        public bool TryGetPlugin(
            PluginId pluginId,
            [NotNullWhen(true)] out IRuntimePlugin? plugin)
        {
            plugin = null;
            return false;
        }
    }

    private sealed class NullServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}

internal sealed class FixedActiveReleaseProvider(ActiveGatewayRelease release)
    : IActiveGatewayReleaseProvider
{
    public ActiveGatewayRelease? Current { get; } = release;
}

internal sealed class ActiveReleaseServiceProvider(IActiveGatewayReleaseProvider provider)
    : IServiceProvider
{
    public object? GetService(Type serviceType) =>
        serviceType == typeof(IActiveGatewayReleaseProvider) ? provider : null;
}
