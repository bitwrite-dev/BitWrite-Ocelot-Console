using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeLifecycleSnapshotTests
{
    [Fact]
    public void Snapshot_BeforeConfiguration_ReportsNotRunForEveryCapability()
    {
        var capability = new SnapshotCapability("com.example.cap");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

        var snapshot = lifecycle.GetLifecycleSnapshot();

        snapshot.Should().ContainSingle()
            .Which.Should().Match<RuntimeCapabilityLifecycleState>(state =>
                state.Configure == RuntimeConfigurePhase.NotRun &&
                state.Start == RuntimeStartPhase.NotRun &&
                state.Diagnostics.Count == 0);
    }

    [Fact]
    public async Task Snapshot_AfterSuccessfulConfigureAndStart_ReportsActualPhases()
    {
        var capability = new SnapshotCapability("com.example.cap");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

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
        var capability = new SnapshotCapability("com.example.cap")
        {
            ConfigureResult = RuntimeOperationResult.Failure(
                new PluginDiagnostic(
                    PluginDiagnosticCodes.RuntimeConfigureFailed,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    "configure rejected")),
        };
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

        var act = async () => await lifecycle.ConfigureAsync(CancellationToken.None);
        await act.Should().ThrowAsync<RuntimePluginRegistrationException>();

        var state = lifecycle.GetLifecycleSnapshot().Single();
        state.Configure.Should().Be(RuntimeConfigurePhase.Failed);
        state.Start.Should().Be(RuntimeStartPhase.NotRun);
        state.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.RuntimeConfigureFailed);
    }

    [Fact]
    public async Task Snapshot_AfterStartFailure_ReportsFailedAndRollsBackStartedCapabilities()
    {
        var first = new SnapshotCapability("com.example.first");
        var second = new SnapshotCapability("com.example.second")
        {
            StartResult = RuntimeOperationResult.Failure(
                new PluginDiagnostic(
                    PluginDiagnosticCodes.RuntimeStartupFailed,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Activation,
                    "start rejected")),
        };
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.plugin", [first, second])]);

        var act = async () => await lifecycle.StartAsync(CancellationToken.None);
        await act.Should().ThrowAsync<RuntimePluginRegistrationException>();

        var states = lifecycle.GetLifecycleSnapshot()
            .ToDictionary(state => state.CapabilityId.Value);
        states["com.example.first"].Start.Should().Be(RuntimeStartPhase.RolledBack);
        states["com.example.second"].Start.Should().Be(RuntimeStartPhase.Failed);
        states["com.example.second"].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.RuntimeStartupFailed);
    }

    [Fact]
    public async Task Snapshot_CapabilityWithoutRuntimeLifecycle_IsNotApplicableForStart()
    {
        var capability = new ConfigurationOnlyCapability("com.example.configure-only");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

        await lifecycle.StartAsync(CancellationToken.None);

        var state = lifecycle.GetLifecycleSnapshot().Single();
        state.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        state.Start.Should().Be(RuntimeStartPhase.NotApplicable);
    }

    [Fact]
    public async Task Snapshot_MultipleCapabilitiesUnderOnePlugin_AreTrackedIndependently()
    {
        var first = new SnapshotCapability("com.example.first");
        var second = new SnapshotCapability("com.example.second");
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.plugin", [first, second])]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        var states = lifecycle.GetLifecycleSnapshot();
        states.Should().HaveCount(2);
        states.Should().OnlyContain(state =>
            state.Configure == RuntimeConfigurePhase.Succeeded &&
            state.Start == RuntimeStartPhase.Started);
        states.Should().OnlyContain(state => state.PluginId.Value == "com.example.plugin");
    }

    [Fact]
    public async Task Snapshot_IsImmutableAcrossLaterLifecycleTransitions()
    {
        var capability = new SnapshotCapability("com.example.cap");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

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
        var capability = new SnapshotCapability("com.example.cap");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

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
            [CreatePlugin("com.example.plugin", [new SnapshotCapability("com.example.cap")])]);

        catalog.Packages.Should().ContainSingle();
        catalog.TryGetPackage(
            PluginId.Create("com.example.plugin"),
            out var package).Should().BeTrue();
        package!.Version.Should().Be(SemanticVersion.Parse("1.0.0"));
    }

    [Fact]
    public void InventoryContract_DefaultsToIndependentUnknownStates()
    {
        var capability = new RuntimeCapabilityInventoryEntry(
            CapabilityId.Create("com.example.cap"),
            CapabilityType.HostedService,
            "1.0.0",
            RuntimeInitializationState.NotStarted,
            RuntimeHealthStatus.Unknown,
            RuntimeCompatibilityState.NotEvaluated,
            null,
            null);

        capability.Initialization.Should().Be(RuntimeInitializationState.NotStarted);
        capability.Health.Should().Be(RuntimeHealthStatus.Unknown);
        capability.Compatibility.Should().Be(RuntimeCompatibilityState.NotEvaluated);
        capability.Diagnostics.Should().BeEmpty();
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
            [],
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

    private static TestPlugin CreatePlugin(
        string pluginId,
        IReadOnlyList<IRuntimeCapability> capabilities) =>
        new()
        {
            Manifest = new PluginManifest
            {
                ManifestVersion = "1.0",
                Id = pluginId,
                Name = pluginId,
                Version = "1.0.0",
                Publisher = "BitWrite Tests",
                Compatibility = new PluginCompatibility
                {
                    MinimumBitWriteVersion = "1.0.0",
                    SupportedTargetFrameworks = ["net10.0"],
                    SupportedOcelotVersions = ["20.0.0"],
                },
                Capabilities = capabilities
                    .Select(capability => new PluginCapabilityDescriptor
                    {
                        Id = capability.Id.Value,
                        Name = capability.Id.Value,
                        Type = CapabilityType.HostedService,
                        Host = PluginHost.GatewayRuntime,
                        ContractVersion = "1.0.0",
                        ConfigurationRequirement = ConfigurationRequirement.None,
                        ExecutionScope = ExecutionScope.Background,
                    })
                    .ToList(),
            },
            RuntimeCapabilities = capabilities,
        };

    private sealed class TestPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; init; } = new();

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; init; } = [];
    }

    private sealed class SnapshotCapability(string capabilityId)
        : IRuntimeCapability, IRuntimeLifecycle
    {
        public CapabilityId Id { get; } = CapabilityId.Create(capabilityId);

        public RuntimeOperationResult? ConfigureResult { get; init; }

        public RuntimeOperationResult? StartResult { get; init; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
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

    private sealed class ConfigurationOnlyCapability(string capabilityId) : IRuntimeCapability
    {
        public CapabilityId Id { get; } = CapabilityId.Create(capabilityId);

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
