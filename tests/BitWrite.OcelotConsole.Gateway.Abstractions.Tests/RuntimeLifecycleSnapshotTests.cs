using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeLifecycleSnapshotTests
{
    [Fact]
    public void Snapshot_BeforeConfiguration_ReportsNotRunForEveryPlugin()
    {
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin")]);

        var snapshot = lifecycle.GetLifecycleSnapshot();

        snapshot.Should().ContainSingle()
            .Which.Should().Match<RuntimePluginLifecycleState>(state =>
                state.Configure == RuntimeConfigurePhase.NotRun &&
                state.Start == RuntimeStartPhase.NotRun &&
                state.Diagnostics.Count == 0);
    }

    [Fact]
    public async Task Snapshot_AfterSuccessfulConfigureAndStart_ReportsActualPhases()
    {
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin")]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        var configured = lifecycle.GetLifecycleSnapshot().Single();
        await lifecycle.StartAsync(CancellationToken.None);
        var started = lifecycle.GetLifecycleSnapshot().Single();

        configured.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        configured.Start.Should().Be(RuntimeStartPhase.NotRun);
        started.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        started.Start.Should().Be(RuntimeStartPhase.Started);
    }

    [Fact]
    public async Task Snapshot_AfterConfigureFailure_ReportsFailedAndCorrelatedDiagnostic()
    {
        var plugin = CreatePlugin(
            "com.example.plugin",
            configureResult: RuntimeOperationResult.Failure(
                new PluginDiagnostic(
                    PluginDiagnosticCodes.RuntimeConfigureFailed,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    "configure rejected")));
        var lifecycle = CreateLifecycle([plugin]);

        var act = async () => await lifecycle.ConfigureAsync(CancellationToken.None);
        await act.Should().ThrowAsync<RuntimePluginRegistrationException>();

        var state = lifecycle.GetLifecycleSnapshot().Single();
        state.Configure.Should().Be(RuntimeConfigurePhase.Failed);
        state.Start.Should().Be(RuntimeStartPhase.NotRun);
        state.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.RuntimeConfigureFailed);
    }

    [Fact]
    public async Task Snapshot_AfterStartFailure_ReportsFailedAndRollsBackStartedPlugins()
    {
        var first = CreatePlugin("com.example.first");
        var second = CreatePlugin(
            "com.example.second",
            startResult: RuntimeOperationResult.Failure(
                new PluginDiagnostic(
                    PluginDiagnosticCodes.RuntimeStartupFailed,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Activation,
                    "start rejected")));
        var lifecycle = CreateLifecycle([first, second]);

        var act = async () => await lifecycle.StartAsync(CancellationToken.None);
        await act.Should().ThrowAsync<RuntimePluginRegistrationException>();

        var states = lifecycle.GetLifecycleSnapshot()
            .ToDictionary(state => state.PluginId.Value);
        states["com.example.first"].Start.Should().Be(RuntimeStartPhase.RolledBack);
        states["com.example.second"].Start.Should().Be(RuntimeStartPhase.Failed);
        states["com.example.second"].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.RuntimeStartupFailed);
    }

    [Fact]
    public async Task Snapshot_PluginWithoutRuntimeLifecycle_IsNotApplicableForStart()
    {
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.configure-only", implementsLifecycle: false)]);

        await lifecycle.StartAsync(CancellationToken.None);

        var state = lifecycle.GetLifecycleSnapshot().Single();
        state.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        state.Start.Should().Be(RuntimeStartPhase.NotApplicable);
    }

    [Fact]
    public async Task Snapshot_MultiplePlugins_AreTrackedIndependently()
    {
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.first"), CreatePlugin("com.example.second")]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        var states = lifecycle.GetLifecycleSnapshot();
        states.Should().HaveCount(2);
        states.Should().OnlyContain(state =>
            state.Configure == RuntimeConfigurePhase.Succeeded &&
            state.Start == RuntimeStartPhase.Started);
    }

    [Fact]
    public async Task Snapshot_IsImmutableAcrossLaterLifecycleTransitions()
    {
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin")]);

        var before = lifecycle.GetLifecycleSnapshot().Single();
        await lifecycle.StartAsync(CancellationToken.None);
        var after = lifecycle.GetLifecycleSnapshot().Single();

        before.Start.Should().Be(RuntimeStartPhase.NotRun);
        after.Start.Should().Be(RuntimeStartPhase.Started);
        before.Should().NotBeSameAs(after);
    }

    [Fact]
    public void Snapshot_DiagnosticsCollectionCannotMutateObservation()
    {
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin")]);

        var diagnostics = lifecycle.GetLifecycleSnapshot().Single().Diagnostics;
        var mutable = diagnostics as IList<PluginDiagnostic>;
        mutable?.Invoking(list => list.Add(
            new PluginDiagnostic(
                PluginDiagnosticCodes.RuntimeConfigureFailed,
                DiagnosticSeverity.Error,
                DiagnosticStage.Registration,
                "external"))).Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void PackageMetadata_IsExposedThroughCatalogInterface()
    {
        IRuntimePluginCatalog catalog = RuntimePluginCatalog.Create(
            [CreatePlugin("com.example.plugin")]);

        catalog.Packages.Should().ContainSingle();
        catalog.TryGetPackage(
            PluginId.Create("com.example.plugin"),
            out var package).Should().BeTrue();
        package!.Version.Should().Be(SemanticVersion.Parse("1.0.0"));
    }

    [Fact]
    public void InventoryContract_InstalledIsUnknownAndDeclaredDigestIsNotVerified()
    {
        var plugin = new RuntimePluginInventoryEntry(
            PluginId.Create("com.example.plugin"),
            SemanticVersion.Parse("1.0.0"),
            "Example.Package",
            SemanticVersion.Parse("1.0.0"),
            "declared-digest",
            RuntimePackageDigestEvidence.Declared,
            RuntimeInstallationEvidence.Unknown,
            RuntimeRegistrationState.Registered,
            RuntimeCompatibilityState.NotEvaluated,
            RuntimeInitializationState.NotStarted,
            RuntimeHealthStatus.Unknown,
            null);

        plugin.Installation.Should().Be(RuntimeInstallationEvidence.Unknown);
        plugin.Registration.Should().Be(RuntimeRegistrationState.Registered);
        plugin.DigestEvidence.Should().Be(RuntimePackageDigestEvidence.Declared);
        plugin.PackageDigest.Should().Be("declared-digest");
    }

    [Fact]
    public void InventorySnapshot_CopiesCollectionsAndReportsCollectionOutcome()
    {
        var plugins = new List<RuntimePluginInventoryEntry>();
        var snapshot = new RuntimePluginInventorySnapshot(
            DateTimeOffset.UtcNow,
            RuntimeCollectionOutcome.Partial,
            plugins,
            null);

        plugins.Add(null!);
        snapshot.Plugins.Should().BeEmpty();
        snapshot.Outcome.Should().Be(RuntimeCollectionOutcome.Partial);
        snapshot.Diagnostics.Should().BeEmpty();
    }

    private static RuntimePluginLifecycle CreateLifecycle(
        IReadOnlyList<IRuntimePlugin> plugins) =>
        new(
            TestData.Gateway,
            RuntimeConfiguration.Empty,
            RuntimePluginCatalog.Create(plugins),
            new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider());

    private static IRuntimePlugin CreatePlugin(
        string pluginId,
        bool implementsLifecycle = true,
        RuntimeOperationResult? configureResult = null,
        RuntimeOperationResult? startResult = null) =>
        implementsLifecycle
            ? new LifecycleTestPlugin
            {
                Manifest = Manifest(pluginId),
                ConfigureResult = configureResult,
                StartResult = startResult,
            }
            : new TestPlugin
            {
                Manifest = Manifest(pluginId),
                ConfigureResult = configureResult,
            };

    private static PluginManifest Manifest(string pluginId) =>
        new()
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

    private sealed class TestPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; init; } = new();

        public RuntimeOperationResult? ConfigureResult { get; init; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(ConfigureResult ?? RuntimeOperationResult.NoOp);
    }

    private sealed class LifecycleTestPlugin : IRuntimePlugin, IRuntimeLifecycle
    {
        public PluginManifest Manifest { get; init; } = new();

        public RuntimeOperationResult? ConfigureResult { get; init; }

        public RuntimeOperationResult? StartResult { get; init; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(ConfigureResult ?? RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(StartResult ?? RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
