using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimePluginLifecycleTests
{
    [Fact]
    public async Task Phases_RunInDeterministicOrder_AndStopReverses()
    {
        var log = new List<string>();
        var zulu = CreatePlugin("com.example.zulu", [CreateCapability("com.example.zulu.cap", log)]);
        var alpha = CreatePlugin("com.example.alpha", [CreateCapability("com.example.alpha.cap", log)]);
        var lifecycle = CreateLifecycle([zulu, alpha]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.alpha.cap",
            "configure:com.example.zulu.cap",
            "start:com.example.alpha.cap",
            "start:com.example.zulu.cap",
            "stop:com.example.zulu.cap",
            "stop:com.example.alpha.cap");
    }

    [Fact]
    public async Task Start_HonorsDeclaredCapabilityOrdering()
    {
        var log = new List<string>();
        var first = CreateCapability("com.example.first.cap", log);
        var second = CreateCapability("com.example.second.cap", log);

        // Despite 'first' sorting before 'second' by ID, its declared
        // After constraint forces it to activate later.
        var firstPlugin = CreatePlugin(
            "com.example.first",
            [first],
            descriptors:
            [
                CreateDescriptor(
                    "com.example.first.cap",
                    afterPluginId: "com.example.second",
                    afterCapabilityId: "com.example.second.cap"),
            ]);
        var secondPlugin = CreatePlugin(
            "com.example.second",
            [second],
            descriptors: [CreateDescriptor("com.example.second.cap")]);

        var lifecycle = CreateLifecycle([firstPlugin, secondPlugin]);

        await lifecycle.StartAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.second.cap",
            "configure:com.example.first.cap",
            "start:com.example.second.cap",
            "start:com.example.first.cap");
    }

    [Fact]
    public async Task Start_HonorsRequiredCapabilityDependencies()
    {
        var log = new List<string>();
        var dependent = CreateCapability("com.example.aaa.cap", log);
        var dependency = CreateCapability("com.example.bbb.cap", log);

        // 'com.example.aaa' depends on 'com.example.bbb' via explicit Capability dependency
        var dependentPlugin = CreatePlugin(
            "com.example.aaa",
            [dependent],
            dependencies: null,
            descriptors:
            [
                CreateDescriptor(
                    "com.example.aaa.cap",
                    dependsOnPluginId: "com.example.bbb",
                    dependsOnCapabilityId: "com.example.bbb.cap"),
            ]);
        var dependencyPlugin = CreatePlugin("com.example.bbb", [dependency]);

        var lifecycle = CreateLifecycle([dependentPlugin, dependencyPlugin]);

        await lifecycle.StartAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.bbb.cap",
            "configure:com.example.aaa.cap",
            "start:com.example.bbb.cap",
            "start:com.example.aaa.cap");
    }

    [Fact]
    public async Task Configure_IsIdempotent()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.single", [CreateCapability("com.example.single.cap", log)])]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.ConfigureAsync(CancellationToken.None);

        log.Should().Equal("configure:com.example.single.cap");
    }

    [Fact]
    public async Task Start_WithoutExplicitConfigure_RunsConfigureFirst_AndIsIdempotent()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.single", [CreateCapability("com.example.single.cap", log)])]);

        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.single.cap",
            "start:com.example.single.cap");
    }

    [Fact]
    public async Task Stop_WithoutStart_IsNoOp_AndStopIsIdempotent()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.single", [CreateCapability("com.example.single.cap", log)])]);

        await lifecycle.StopAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);
        log.Should().BeEmpty();

        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.single.cap",
            "start:com.example.single.cap",
            "stop:com.example.single.cap");
    }

    [Fact]
    public async Task Start_Failure_ReportsStructuredDiagnostic_AndRollsBack()
    {
        var log = new List<string>();
        var healthy = CreateCapability("com.example.aaa.cap", log);
        var failing = CreateCapability("com.example.bbb.cap", log);
        failing.OnStart = () => throw new InvalidOperationException("start exploded");
        var diagnostics = new RuntimeDiagnostics();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.plugin", [healthy, failing])],
            diagnostics);

        var act = async () => await lifecycle.StartAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.RuntimeStartupFailed &&
                diagnostic.Stage == DiagnosticStage.Activation &&
                diagnostic.Message.Contains("InvalidOperationException") &&
                diagnostic.Message.Contains("start exploded"));
        diagnostics.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.RuntimeStartupFailed);

        log.Should().Contain("start:com.example.aaa.cap");
        log.Should().Contain("stop:com.example.aaa.cap");
        log.Should().NotContain("stop:com.example.bbb.cap");

        var afterFailure = async () => await lifecycle.StartAsync(CancellationToken.None);
        (await afterFailure.Should().ThrowAsync<InvalidOperationException>()).Which.Message
            .Should().Contain("cannot start again");
    }

    [Fact]
    public async Task Configure_Failure_IsTerminal()
    {
        var log = new List<string>();
        var failing = CreateCapability("com.example.failing.cap", log);
        failing.OnConfigure = _ => throw new InvalidOperationException("configure exploded");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [failing])]);

        var configure = async () => await lifecycle.ConfigureAsync(CancellationToken.None);
        (await configure.Should().ThrowAsync<RuntimePluginRegistrationException>()).Which.Diagnostics
            .Should().Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.RuntimeConfigureFailed);

        var configureAgain = async () => await lifecycle.ConfigureAsync(CancellationToken.None);
        (await configureAgain.Should().ThrowAsync<InvalidOperationException>()).Which.Message
            .Should().Contain("cannot configure again");

        var start = async () => await lifecycle.StartAsync(CancellationToken.None);
        await start.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task FailedResultWithoutDiagnostics_ProducesValidationDiagnostic()
    {
        var log = new List<string>();
        var capability = CreateCapability("com.example.failing.cap", log);
        capability.StartResult = RuntimeOperationResult.Failure();
        var diagnostics = new RuntimeDiagnostics();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.plugin", [capability])],
            diagnostics);

        var act = async () => await lifecycle.StartAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeOperationFailureDiagnostic);
        diagnostics.Diagnostics.Should().Contain(
            diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeOperationFailureDiagnostic);
    }

    [Fact]
    public async Task FailedResultWithDiagnostics_IsAggregated()
    {
        var log = new List<string>();
        var capability = CreateCapability("com.example.failing.cap", log);
        capability.StartResult = RuntimeOperationResult.Failure(
            new PluginDiagnostic(
                "plugin.test.failure",
                DiagnosticSeverity.Error,
                DiagnosticStage.Runtime,
                "The capability refused to start."));
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [capability])]);

        var act = async () => await lifecycle.StartAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == "plugin.test.failure");
    }

    [Fact]
    public async Task Stop_AttemptsEveryStartedCapabilityAfterAFailure()
    {
        var log = new List<string>();
        var first = CreateCapability("com.example.aaa.cap", log);
        var second = CreateCapability("com.example.bbb.cap", log);
        second.OnStop = () => throw new InvalidOperationException("stop exploded");
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.plugin", [first, second])]);
        await lifecycle.StartAsync(CancellationToken.None);
        log.Clear();

        var act = async () => await lifecycle.StopAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.RuntimeShutdownFailed);
        log.Should().Contain("stop:com.example.bbb.cap");
        log.Should().Contain("stop:com.example.aaa.cap");

        var stopAgain = async () => await lifecycle.StopAsync(CancellationToken.None);
        await stopAgain.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Configure_Cancellation_IsObserved_AndTerminal()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.single", [CreateCapability("com.example.single.cap", log)])]);

        var act = async () => await lifecycle.ConfigureAsync(
            new CancellationToken(canceled: true));

        await act.Should().ThrowAsync<OperationCanceledException>();

        var again = async () => await lifecycle.ConfigureAsync(CancellationToken.None);
        await again.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Stop_Cancellation_StopsFurtherAttempts_WithoutThrowing()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.single", [CreateCapability("com.example.single.cap", log)])]);
        await lifecycle.StartAsync(CancellationToken.None);
        log.Clear();

        await lifecycle.StopAsync(new CancellationToken(canceled: true));

        log.Should().BeEmpty();
        var stopAgain = async () => await lifecycle.StopAsync(CancellationToken.None);
        await stopAgain.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Configure_RejectsDuplicateServiceAcrossCapabilities()
    {
        var log = new List<string>();
        var first = CreateCapability("com.example.aaa.cap", log);
        var second = CreateCapability("com.example.bbb.cap", log);
        first.OnConfigure = context => context.Services.AddSingleton<SharedState>();
        second.OnConfigure = context => context.Services.AddSingleton<SharedState>();
        var lifecycle = CreateLifecycle(
            [CreatePlugin("com.example.plugin", [first, second])]);

        var act = async () => await lifecycle.ConfigureAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.DuplicateRuntimeService &&
                diagnostic.PluginId != null &&
                diagnostic.PluginId.Value == "com.example.plugin" &&
                diagnostic.CapabilityId != null &&
                diagnostic.CapabilityId.Value == "com.example.bbb.cap");
    }

    [Fact]
    public async Task Configure_ExposesControlledContexts()
    {
        var log = new List<string>();
        var services = new RuntimeServiceRegistry();
        var extensions = new RuntimeExtensionRegistry();
        var capability = CreateCapability("com.example.single.cap", log);
        var lifecycle = new RuntimePluginLifecycle(
            TestData.Gateway,
            RuntimeConfiguration.Empty,
            RuntimePluginCatalog.Create(
                [CreatePlugin("com.example.single", [capability])]),
            new RuntimeDiagnostics(),
            services,
            extensions,
            new FakeServiceProvider());

        await lifecycle.ConfigureAsync(CancellationToken.None);

        capability.LastContext.Should().NotBeNull();
        capability.LastContext!.Services.Should().BeSameAs(services);
        capability.LastContext.Extensions.Should().BeSameAs(extensions);
        capability.LastContext.Catalog.Should().NotBeNull();
        capability.LastContext.Gateway.Should().Be(TestData.Gateway);
    }

    [Fact]
    public async Task EmptyCatalog_PhasesAreNoOps()
    {
        var lifecycle = CreateLifecycle([]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task OrderingCycle_IsRejected()
    {
        // Cycle should be detected at Catalog creation time via CapabilityDependencyValidator
        var first = CreateCapability("com.example.cycle-one.cap", new List<string>());
        var second = CreateCapability("com.example.cycle-two.cap", new List<string>());

        var plugin = CreatePlugin(
            "com.example.plugin",
            [first, second],
            descriptors:
            [
                CreateDescriptor(
                    "com.example.cycle-one.cap",
                    afterPluginId: "com.example.plugin",
                    afterCapabilityId: "com.example.cycle-two.cap"),
                CreateDescriptor(
                    "com.example.cycle-two.cap",
                    afterPluginId: "com.example.plugin",
                    afterCapabilityId: "com.example.cycle-one.cap"),
            ]);

        var act = () => RuntimePluginCatalog.Create([plugin]);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.CapabilityCompositionCycle);
    }

    private static RuntimePluginLifecycle CreateLifecycle(
        IReadOnlyList<IRuntimePlugin> plugins,
        RuntimeDiagnostics? diagnostics = null) =>
        new(
            TestData.Gateway,
            RuntimeConfiguration.Empty,
            RuntimePluginCatalog.Create(plugins),
            diagnostics ?? new RuntimeDiagnostics(),
            new RuntimeServiceRegistry(),
            new RuntimeExtensionRegistry(),
            new FakeServiceProvider());

    private static RecordingCapability CreateCapability(string capabilityId, List<string> log) =>
        new(capabilityId, log);

    private static TestPlugin CreatePlugin(
        string pluginId,
        IReadOnlyList<IRuntimeCapability> capabilities,
        IReadOnlyList<PluginDependency>? dependencies = null,
        IReadOnlyList<PluginCapabilityDescriptor>? descriptors = null) =>
        new()
        {
            Manifest = CreateManifest(
                pluginId,
                descriptors ?? capabilities
                    .Select(capability => CreateDescriptor(capability.Id.Value))
                    .ToList(),
                dependencies),
            RuntimeCapabilities = capabilities,
        };

    private static PluginCapabilityDescriptor CreateDescriptor(
        string capabilityId,
        string? afterPluginId = null,
        string? afterCapabilityId = null,
        string? beforePluginId = null,
        string? beforeCapabilityId = null,
        string? dependsOnPluginId = null,
        string? dependsOnCapabilityId = null)
    {
        var ordering = afterCapabilityId is null && beforeCapabilityId is null
            ? null
            : new CapabilityOrdering
            {
                After = afterCapabilityId is null
                    ? null
                    :
                    [
                        new CapabilityReference
                        {
                            PluginId = afterPluginId,
                            CapabilityId = afterCapabilityId,
                        },
                    ],
                Before = beforeCapabilityId is null
                    ? null
                    :
                    [
                        new CapabilityReference
                        {
                            PluginId = beforePluginId,
                            CapabilityId = beforeCapabilityId,
                        },
                    ],
            };

        var dependencies = dependsOnPluginId is null || dependsOnCapabilityId is null
            ? null
            : new List<CapabilityDependency>
            {
                new()
                {
                    Capability = new CapabilityReference
                    {
                        PluginId = dependsOnPluginId,
                        CapabilityId = dependsOnCapabilityId,
                    },
                    MinimumContractVersion = "1.0.0",
                    IsOptional = false,
                },
            };

        return new PluginCapabilityDescriptor
        {
            Id = capabilityId,
            Name = capabilityId,
            Type = CapabilityType.HostedService,
            Host = PluginHost.GatewayRuntime,
            ContractVersion = "1.0.0",
            ConfigurationRequirement = ConfigurationRequirement.None,
            ExecutionScope = ExecutionScope.Background,
            Ordering = ordering,
            Dependencies = dependencies,
        };
    }

    private static PluginManifest CreateManifest(
        string pluginId,
        IReadOnlyList<PluginCapabilityDescriptor> descriptors,
        IReadOnlyList<PluginDependency>? dependencies = null) =>
        new()
        {
            ManifestVersion = "1.0",
            Id = pluginId,
            Name = pluginId,
            Version = "1.0.0",
            Publisher = "BitWrite Tests",
            Dependencies = dependencies,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
            Capabilities = descriptors.ToList(),
        };

    private sealed class TestPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; init; } = new();

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; init; } = [];
    }

    private sealed class SharedState
    {
    }

    private sealed class RecordingCapability : IRuntimeCapability, IRuntimeLifecycle
    {
        private readonly List<string> _log;

        public RecordingCapability(string capabilityId, List<string> log)
        {
            Id = CapabilityId.Create(capabilityId);
            _log = log;
        }

        public CapabilityId Id { get; }

        public RuntimeOperationResult? ConfigureResult { get; set; }

        public RuntimeOperationResult? StartResult { get; set; }

        public RuntimeOperationResult? StopResult { get; set; }

        public Action<RuntimeCapabilityRegistrationContext>? OnConfigure { get; set; }

        public Action? OnStart { get; set; }

        public Action? OnStop { get; set; }

        public RuntimeCapabilityRegistrationContext? LastContext { get; private set; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken)
        {
            _log.Add($"configure:{Id.Value}");
            LastContext = context;
            OnConfigure?.Invoke(context);
            return ValueTask.FromResult(ConfigureResult ?? RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            _log.Add($"start:{Id.Value}");
            OnStart?.Invoke();
            return ValueTask.FromResult(StartResult ?? RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            _log.Add($"stop:{Id.Value}");
            OnStop?.Invoke();
            return ValueTask.FromResult(StopResult ?? RuntimeOperationResult.NoOp);
        }
    }

    [Fact]
    public async Task CompositeIdentity_TrackingIsIndependentAcrossPlugins()
    {
        var log = new List<string>();
        var sharedCapabilityId = "com.example.shared.cap";

        var pluginA = CreatePlugin(
            "com.example.plugin-a",
            [new RecordingCapability(sharedCapabilityId, log)]);
        var pluginB = CreatePlugin(
            "com.example.plugin-b",
            [new RecordingCapability(sharedCapabilityId, log)]);

        var lifecycle = CreateLifecycle([pluginA, pluginB]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        log.Should().Contain("configure:com.example.shared.cap");
        log.Should().Contain("start:com.example.shared.cap");

        var snapshot = lifecycle.GetLifecycleSnapshot();
        snapshot.Should().HaveCount(2);

        var pluginACap = snapshot.Single(s => s.PluginId.Value == "com.example.plugin-a");
        var pluginBCap = snapshot.Single(s => s.PluginId.Value == "com.example.plugin-b");

        pluginACap.CapabilityId.Value.Should().Be(sharedCapabilityId);
        pluginBCap.CapabilityId.Value.Should().Be(sharedCapabilityId);
        pluginACap.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        pluginBCap.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        pluginACap.Start.Should().Be(RuntimeStartPhase.Started);
        pluginBCap.Start.Should().Be(RuntimeStartPhase.Started);

        pluginACap.Diagnostics.Should().BeEmpty();
        pluginBCap.Diagnostics.Should().BeEmpty();
    }
}
