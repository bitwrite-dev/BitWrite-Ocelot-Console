using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimePluginLifecycleTests
{
    [Fact]
    public async Task Phases_RunInDeterministicOrder_AndStopReverses()
    {
        var log = new List<string>();
        var zulu = CreatePlugin("com.example.zulu", log);
        var alpha = CreatePlugin("com.example.alpha", log);
        var lifecycle = CreateLifecycle([zulu, alpha]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.alpha",
            "configure:com.example.zulu",
            "start:com.example.alpha",
            "start:com.example.zulu",
            "stop:com.example.zulu",
            "stop:com.example.alpha");
    }

    [Fact]
    public async Task Start_DoesNotDeriveExecutionOrderFromPluginDependencies()
    {
        var log = new List<string>();

        // 'com.example.aaa' depends on 'com.example.zzz'. Package dependencies
        // are a separate concern: execution order stays ordinal Plugin ID order.
        var dependent = CreatePlugin(
            "com.example.aaa",
            log,
            dependencies: [new PluginDependency { PluginId = "com.example.zzz" }]);
        var dependency = CreatePlugin("com.example.zzz", log);

        var lifecycle = CreateLifecycle([dependent, dependency]);

        await lifecycle.StartAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.aaa",
            "configure:com.example.zzz",
            "start:com.example.aaa",
            "start:com.example.zzz");
    }

    [Fact]
    public async Task Configure_IsIdempotent()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.single", log)]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.ConfigureAsync(CancellationToken.None);

        log.Should().Equal("configure:com.example.single");
    }

    [Fact]
    public async Task Start_WithoutExplicitConfigure_RunsConfigureFirst_AndIsIdempotent()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.single", log)]);

        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.single",
            "start:com.example.single");
    }

    [Fact]
    public async Task Stop_WithoutStart_IsNoOp_AndStopIsIdempotent()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.single", log)]);

        await lifecycle.StopAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);
        log.Should().BeEmpty();

        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);

        log.Should().Equal(
            "configure:com.example.single",
            "start:com.example.single",
            "stop:com.example.single");
    }

    [Fact]
    public async Task Start_Failure_ReportsStructuredDiagnostic_AndRollsBack()
    {
        var log = new List<string>();
        var healthy = CreatePlugin("com.example.aaa", log);
        var failing = CreatePlugin("com.example.bbb", log);
        failing.OnStart = () => throw new InvalidOperationException("start exploded");
        var diagnostics = new RuntimeDiagnostics();
        var lifecycle = CreateLifecycle([healthy, failing], diagnostics);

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

        log.Should().Contain("start:com.example.aaa");
        log.Should().Contain("stop:com.example.aaa");
        log.Should().NotContain("stop:com.example.bbb");

        var afterFailure = async () => await lifecycle.StartAsync(CancellationToken.None);
        (await afterFailure.Should().ThrowAsync<InvalidOperationException>()).Which.Message
            .Should().Contain("cannot start again");
    }

    [Fact]
    public async Task Configure_Failure_IsTerminal()
    {
        var log = new List<string>();
        var failing = CreatePlugin("com.example.failing", log);
        failing.OnConfigure = _ => throw new InvalidOperationException("configure exploded");
        var lifecycle = CreateLifecycle([failing]);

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
        var plugin = CreatePlugin("com.example.failing", log);
        plugin.StartResult = RuntimeOperationResult.Failure();
        var diagnostics = new RuntimeDiagnostics();
        var lifecycle = CreateLifecycle([plugin], diagnostics);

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
        var plugin = CreatePlugin("com.example.failing", log);
        plugin.StartResult = RuntimeOperationResult.Failure(
            new PluginDiagnostic(
                "plugin.test.failure",
                DiagnosticSeverity.Error,
                DiagnosticStage.Runtime,
                "The plugin refused to start."));
        var lifecycle = CreateLifecycle([plugin]);

        var act = async () => await lifecycle.StartAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == "plugin.test.failure");
    }

    [Fact]
    public async Task Stop_AttemptsEveryStartedPluginAfterAFailure()
    {
        var log = new List<string>();
        var first = CreatePlugin("com.example.aaa", log);
        var second = CreatePlugin("com.example.bbb", log);
        second.OnStop = () => throw new InvalidOperationException("stop exploded");
        var lifecycle = CreateLifecycle([first, second]);
        await lifecycle.StartAsync(CancellationToken.None);
        log.Clear();

        var act = async () => await lifecycle.StopAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.RuntimeShutdownFailed);
        log.Should().Contain("stop:com.example.bbb");
        log.Should().Contain("stop:com.example.aaa");

        var stopAgain = async () => await lifecycle.StopAsync(CancellationToken.None);
        await stopAgain.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Configure_Cancellation_IsObserved_AndTerminal()
    {
        var log = new List<string>();
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.single", log)]);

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
        var lifecycle = CreateLifecycle([CreatePlugin("com.example.single", log)]);
        await lifecycle.StartAsync(CancellationToken.None);
        log.Clear();

        await lifecycle.StopAsync(new CancellationToken(canceled: true));

        log.Should().BeEmpty();
        var stopAgain = async () => await lifecycle.StopAsync(CancellationToken.None);
        await stopAgain.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Configure_RejectsDuplicateServiceAcrossPlugins()
    {
        var log = new List<string>();
        var first = CreatePlugin("com.example.aaa", log);
        var second = CreatePlugin("com.example.bbb", log);
        first.OnConfigure = context => context.Services.AddSingleton<SharedState>();
        second.OnConfigure = context => context.Services.AddSingleton<SharedState>();
        var lifecycle = CreateLifecycle([first, second]);

        var act = async () => await lifecycle.ConfigureAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.DuplicateRuntimeService &&
                diagnostic.PluginId != null &&
                diagnostic.PluginId.Value == "com.example.bbb");
    }

    [Fact]
    public async Task Configure_ExposesControlledContexts()
    {
        var log = new List<string>();
        var services = new RuntimeServiceRegistry();
        var extensions = new RuntimeExtensionRegistry();
        var plugin = CreatePlugin("com.example.single", log);
        var lifecycle = new RuntimePluginLifecycle(
            TestData.Gateway,
            RuntimeConfiguration.Empty,
            RuntimePluginCatalog.Create([plugin]),
            new RuntimeDiagnostics(),
            services,
            extensions,
            new FakeServiceProvider());

        await lifecycle.ConfigureAsync(CancellationToken.None);

        plugin.LastContext.Should().NotBeNull();
        plugin.LastContext!.Catalog.Should().NotBeNull();
        plugin.LastContext.Gateway.Should().Be(TestData.Gateway);

        // The Plugin receives owner-stamping facades, not the host registries.
        plugin.LastContext.Services.Should().NotBeSameAs(services);
        plugin.LastContext.Extensions.Should().NotBeSameAs(extensions);

        plugin.LastContext.Extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreErrorResponder,
            typeof(RuntimeMiddlewareRegistration)));

        var registration = extensions.Middleware.Should().ContainSingle().Subject;
        registration.OwnerPluginId!.Value.Should().Be(plugin.Manifest.Id);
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
    public void DependencyCycle_IsRejected()
    {
        var log = new List<string>();
        var first = CreatePlugin(
            "com.example.cycle-one",
            log,
            dependencies: [new PluginDependency { PluginId = "com.example.cycle-two" }]);
        var second = CreatePlugin(
            "com.example.cycle-two",
            log,
            dependencies: [new PluginDependency { PluginId = "com.example.cycle-one" }]);

        var act = () => RuntimePluginCatalog.Create([first, second]);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.PluginCompositionCycle);
    }

    [Fact]
    public async Task Tracking_IsIndependentAcrossPlugins()
    {
        var log = new List<string>();
        var pluginA = CreatePlugin("com.example.plugin-a", log);
        var pluginB = CreatePlugin("com.example.plugin-b", log);

        var lifecycle = CreateLifecycle([pluginA, pluginB]);

        await lifecycle.ConfigureAsync(CancellationToken.None);
        await lifecycle.StartAsync(CancellationToken.None);

        var snapshot = lifecycle.GetLifecycleSnapshot();
        snapshot.Should().HaveCount(2);

        var a = snapshot.Single(s => s.PluginId.Value == "com.example.plugin-a");
        var b = snapshot.Single(s => s.PluginId.Value == "com.example.plugin-b");

        a.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        b.Configure.Should().Be(RuntimeConfigurePhase.Succeeded);
        a.Start.Should().Be(RuntimeStartPhase.Started);
        b.Start.Should().Be(RuntimeStartPhase.Started);
        a.Diagnostics.Should().BeEmpty();
        b.Diagnostics.Should().BeEmpty();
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

    private static RecordingPlugin CreatePlugin(
        string pluginId,
        List<string> log,
        IReadOnlyList<PluginDependency>? dependencies = null) =>
        new(pluginId, log)
        {
            Manifest = CreateManifest(pluginId, dependencies),
        };

    private static PluginManifest CreateManifest(
        string pluginId,
        IReadOnlyList<PluginDependency>? dependencies = null) =>
        new()
        {
            ManifestVersion = "1.0",
            Id = pluginId,
            Name = pluginId,
            Version = "1.0.0",
            Publisher = "BitWrite Tests",
            Group = PluginGroup.ServiceRoute,
            Dependencies = dependencies,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
        };

    private sealed class SharedState
    {
    }

    private sealed class RecordingPlugin : IRuntimePlugin, IRuntimeLifecycle
    {
        private readonly List<string> _log;

        public RecordingPlugin(string pluginId, List<string> log)
        {
            Manifest = new PluginManifest { Id = pluginId };
            _log = log;
        }

        public PluginManifest Manifest { get; set; }

        public RuntimeOperationResult? ConfigureResult { get; set; }

        public RuntimeOperationResult? StartResult { get; set; }

        public RuntimeOperationResult? StopResult { get; set; }

        public Action<RuntimePluginRegistrationContext>? OnConfigure { get; set; }

        public Action? OnStart { get; set; }

        public Action? OnStop { get; set; }

        public RuntimePluginRegistrationContext? LastContext { get; private set; }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken)
        {
            _log.Add($"configure:{Manifest.Id}");
            LastContext = context;
            OnConfigure?.Invoke(context);
            return ValueTask.FromResult(ConfigureResult ?? RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            _log.Add($"start:{Manifest.Id}");
            OnStart?.Invoke();
            return ValueTask.FromResult(StartResult ?? RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            _log.Add($"stop:{Manifest.Id}");
            OnStop?.Invoke();
            return ValueTask.FromResult(StopResult ?? RuntimeOperationResult.NoOp);
        }
    }
}
