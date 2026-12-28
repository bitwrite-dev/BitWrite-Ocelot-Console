using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using ConfigurationRequirement = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationRequirement;
using ConfigurationScope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainService = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;
using GlobalConfigAggregate = BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.GlobalConfiguration;
using HttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;
using PluginId = BitWrite.OcelotConsole.Plugin.Abstractions.PluginId;
using SnapshotAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// PE-05.03: one stable capture feeds the plan, which feeds the artifacts, which
/// are persisted with the Snapshot.
/// </summary>
public class SnapshotCompositionWorkflowTests
{
    [Fact]
    public async Task SuccessfulCompositionPersistsTheCompleteRelease()
    {
        var (handler, snapshots, revision, _, _) = BuildHandler(ActiveCapture());

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var snapshot = Persisted(snapshots);
        snapshot.Artifacts.Should().NotBeNull();
        snapshot.Content.Should().Be(snapshot.Artifacts!.OcelotJson.Content);
        snapshot.Artifacts.VerifyAggregateHash().Should().BeTrue();

        // Runtime extension artifact carries the active Plugin.
        snapshot.Artifacts.ExtensionsJson.Content.Should().Contain("plugin-a");
        // Manifest locks it with exact version and digest.
        using var manifest = JsonDocument.Parse(snapshot.Artifacts.ManifestJson.Content);
        var locked = manifest.RootElement.GetProperty("plugins").EnumerateArray().Single();
        locked.GetProperty("pluginId").GetString().Should().Be("plugin-a");
        locked.GetProperty("packageVersion").GetString().Should().Be("1.0.0");
        locked.GetProperty("contentDigest").GetString().Should().Be("sha256:abc");
        manifest.RootElement.GetProperty("sourceRevision").GetString().Should().Be("1");
        manifest.RootElement.GetProperty("createdBy").GetString().Should().Be("admin");
        // No wall-clock timestamp is injected, so composition stays reproducible.
        manifest.RootElement.TryGetProperty("createdAt", out _).Should().BeFalse();
        // The artifact digests are recorded and match.
        foreach (var artifact in manifest.RootElement.GetProperty("artifacts").EnumerateArray())
        {
            var fileName = artifact.GetProperty("fileName").GetString();
            var digest = artifact.GetProperty("sha256").GetString();
            var actual = fileName switch
            {
                "ocelot.json" => snapshot.Artifacts.OcelotJson.Hash.Value,
                "bitwrite.extensions.json" => snapshot.Artifacts.ExtensionsJson.Hash.Value,
                _ => null,
            };
            digest.Should().Be(actual);
        }

        revision.Verify(r => r.AcknowledgeAsync(
            It.Is<ConfigurationRevision>(value => value.Value == 1),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task IdenticalCompositionInputsProduceIdenticalManifestsAndAggregateHashes()
    {
        var first = await ComposeAsync();
        var second = await ComposeAsync();

        first.Artifacts!.ManifestJson.Content.Should().Be(second.Artifacts!.ManifestJson.Content);
        first.Artifacts.AggregateHash.Should().Be(second.Artifacts.AggregateHash);
        first.Artifacts.ExtensionsJson.Content.Should().Be(second.Artifacts.ExtensionsJson.Content);
    }

    [Fact]
    public async Task OcelotArtifactContainsNoBitWriteMetadata()
    {
        var (handler, snapshots, _, _, _) = BuildHandler(ActiveCapture());

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var ocelot = Persisted(snapshots).Artifacts!.OcelotJson.Content;
        ocelot.ToLowerInvariant().Should().NotContain("bitwrite");
        ocelot.ToLowerInvariant().Should().NotContain("plugin-a");

        using var document = JsonDocument.Parse(ocelot);
        document.RootElement.TryGetProperty("routes", out _).Should().BeTrue();
        document.RootElement.TryGetProperty("globalConfiguration", out _).Should().BeTrue();
    }

    [Fact]
    public async Task InactiveInstalledPluginsAreNotIncluded()
    {
        var capture = ActiveCapture(
            extraPlugin: Plugin("plugin-b", activation: null));
        var (handler, snapshots, _, _, _) = BuildHandler(capture);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var snapshot = Persisted(snapshots);
        snapshot.Artifacts!.ExtensionsJson.Content.Should().Contain("plugin-a");
        snapshot.Artifacts.ExtensionsJson.Content.Should().NotContain("plugin-b");
        snapshot.Artifacts.ManifestJson.Content.Should().NotContain("plugin-b");
    }

    [Fact]
    public async Task CompositionFailureLeavesPendingChangesAndStoresNothing()
    {
        // plugin-a is active but missing from the administrator order.
        var capture = ActiveCapture(order: []);
        var (handler, snapshots, revision, _, _) = BuildHandler(capture);

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("composition failed");
        snapshots.Invocations.Should().NotContain(invocation =>
            invocation.Method.Name == nameof(ISnapshotRepository.AddFencedAsync));
        revision.Verify(r => r.AcknowledgeAsync(
            It.IsAny<ConfigurationRevision>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PluginOnlyChangeProducesASnapshotWhenTheOcelotDocumentIsUnchanged()
    {
        var route = ARoute(out _);
        route.MarkAsCaptured();
        var service = DomainService.Create("orders");
        service.MarkAsCaptured();
        var global = GlobalConfigAggregate.Create();
        global.MarkAsCaptured();

        var (handler, snapshots, _, _, _) = BuildHandler(
            ActiveCapture(route),
            route: route,
            service: service,
            global: global,
            currentRevision: 2,
            capturedRevision: 1);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        Persisted(snapshots).Artifacts.Should().NotBeNull();
    }

    private static (CreateSnapshotCommandHandler Handler,
        Mock<ISnapshotRepository> Snapshots,
        Mock<IConfigurationRevisionStore> Revision,
        Mock<IRouteRepository> Routes,
        Mock<IPluginActivationProfileRepository> Profile) BuildHandler(
            PluginExecutionConfigurationCapture capture,
            DomainRoute? route = null,
            DomainService? service = null,
            GlobalConfigAggregate? global = null,
            long currentRevision = 1,
            long capturedRevision = 0,
            Mock<ISnapshotRepository>? snapshotRepository = null,
            IFencedDistributedLock? fencedLock = null)
    {
        route ??= ARoute(out _);
        service ??= DomainService.Create("orders");
        global ??= GlobalConfigAggregate.Create();

        var globalConfigs = new Mock<IGlobalConfigurationRepository>();
        globalConfigs.Setup(r => r.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(global);

        var routes = new Mock<IRouteRepository>();
        routes.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRoute> { route });

        var services = new Mock<IServiceRepository>();
        services.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainService> { service });

        snapshotRepository ??= new Mock<ISnapshotRepository>();
        var snapshots = snapshotRepository;

        var ocelotBuilder = new Mock<IConfigurationBuilder>();
        ocelotBuilder.Setup(b => b.BuildConfiguration(
                It.IsAny<IReadOnlyList<RouteConfiguration>>(),
                It.IsAny<BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyList<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>?>(),
                It.IsAny<IReadOnlyList<DomainService>?>()))
            .Returns(new OcelotConfiguration());

        var canonicalizer = new Mock<IConfigurationCanonicalizer>();
        canonicalizer.Setup(c => c.CanonicalizeJson(It.IsAny<OcelotConfiguration>()))
            .Returns<OcelotConfiguration>(c => new ConfigurationCanonicalizer().CanonicalizeJson(c));

        var systemSettings = new Mock<ISystemSettingsRepository>();
        systemSettings.Setup(r => r.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BitWrite.OcelotConsole.Domain.Aggregates.SystemSettings.SystemSettings.Reconstitute(
                OcelotVersion.V20_0,
                DateTimeOffset.UtcNow,
                "test",
                30,
                90,
                0,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));

        var allocator = new Mock<ISnapshotVersionAllocator>();
        allocator.Setup(a => a.AllocateNext()).Returns(SnapshotVersion.From(1));

        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(r => r.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(currentRevision));
        revision.Setup(r => r.GetLastCapturedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(capturedRevision));
        revision.Setup(r => r.AcknowledgeAsync(It.IsAny<ConfigurationRevision>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var captureProvider = new Mock<IPluginExecutionConfigurationCaptureProvider>();
        captureProvider.Setup(p => p.CaptureAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(capture);

        var profile = new Mock<IPluginActivationProfileRepository>();
        profile.Setup(r => r.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PluginActivationProfile.Create());

        var handler = new CreateSnapshotCommandHandler(
            globalConfigs.Object,
            routes.Object,
            services.Object,
            snapshots.Object,
            ocelotBuilder.Object,
            ConflictDetector(),
            ConsistencyValidator(),
            Mock.Of<IOcelotFeatureResolver>(),
            canonicalizer.Object,
            systemSettings.Object,
            new IntegrityVerifierAdapter(),
            allocator.Object,
            Mock.Of<IDomainEventDispatcher>(),
            PluginRepository().Object,
            profile.Object,
            revision.Object,
            captureProvider.Object,
            ValidSnapshotValidator(),
            fencedLock ?? FencedLock());

        return (handler, snapshots, revision, routes, profile);
    }

    [Fact]
    public async Task CancellationDuringLockAcquisitionPreventsSnapshotPersistence()
    {
        var locks = new Mock<IFencedDistributedLock>();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var snapshots = new Mock<ISnapshotRepository>();
        var (handler, _, _, _, _) = BuildHandler(
            ActiveCapture(),
            snapshotRepository: snapshots,
            fencedLock: locks.Object);

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        await act.Should().ThrowAsync<OperationCanceledException>();
        snapshots.Verify(repository => repository.AddFencedAsync(
            It.IsAny<SnapshotAggregate>(),
            It.IsAny<FencedPluginWrite>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancellationAfterLockAcquisitionReleasesSnapshotLocks()
    {
        var released = new List<string>();
        var locks = new Mock<IFencedDistributedLock>();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:test", null));
        locks.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback((string resource, string _, CancellationToken __) => released.Add(resource))
            .Returns(Task.CompletedTask);
        var snapshots = new Mock<ISnapshotRepository>();
        snapshots.Setup(repository => repository.AddFencedAsync(
                It.IsAny<SnapshotAggregate>(),
                It.IsAny<FencedPluginWrite>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var (handler, _, _, _, _) = BuildHandler(
            ActiveCapture(),
            snapshotRepository: snapshots,
            fencedLock: locks.Object);

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        await act.Should().ThrowAsync<OperationCanceledException>();
        released.Should().Equal("plugin-reference:plugin-a");
    }

    [Fact]
    public async Task ReleaseFailureDoesNotHideCancellation()
    {
        var locks = new Mock<IFencedDistributedLock>();
        locks.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:test", null));
        locks.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("release failed"));
        var snapshots = new Mock<ISnapshotRepository>();
        snapshots.Setup(repository => repository.AddFencedAsync(
                It.IsAny<SnapshotAggregate>(),
                It.IsAny<FencedPluginWrite>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var (handler, _, _, _, _) = BuildHandler(
            ActiveCapture(),
            snapshotRepository: snapshots,
            fencedLock: locks.Object);

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        await act.Should().ThrowAsync<OperationCanceledException>();
        locks.Verify(lockService => lockService.ReleaseAsync(
            "plugin-reference:plugin-a",
            "epoch:1:test",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private static Mock<IPluginRepository> PluginRepository()
    {
        var repository = new Mock<IPluginRepository>();
        repository.Setup(candidate => candidate.GetAsync(
                It.IsAny<DomainPluginId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPluginId id, CancellationToken _) =>
                BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin.Reconstitute(
                    id,
                    new PluginRegistrationMetadata(
                        "1.0", id.Value, "1.0.0", null, "BitWrite", null, null, null,
                        $"{id.Value}.package", "sha256:abc", PluginRegistrationGroup.ServiceRoute,
                        new PluginCompatibilityMetadata("1.0.0", ["net10.0"], ["20.0.0"]),
                        [], [], [], null),
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    1,
                    1));
        return repository;
    }

    private static IFencedDistributedLock FencedLock()
    {
        var fenced = new Mock<IFencedDistributedLock>();
        fenced.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:test", null));
        fenced.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return fenced.Object;
    }

    private static DomainRoute ARoute(out ServiceId serviceId)
    {
        serviceId = ServiceId.New();
        return DomainRoute.Create(
            HttpMethod.Get,
            UpstreamPath.From("/api/orders"),
            serviceId,
            [DownstreamTarget.Create("http", "localhost", 5001)],
            "orders-route");
    }

    private static PluginExecutionConfigurationCapture ActiveCapture(
        DomainRoute? route = null,
        CapturedPlugin? extraPlugin = null,
        DomainPluginId[]? order = null)
    {
        route ??= ARoute(out _);
        var pluginId = PluginId.Create("plugin-a");
        var domainPluginId = DomainPluginId.From("plugin-a");

        var profile = PluginActivationProfile.Create();
        profile.SetActivation(PluginActivationScope.Gateway, domainPluginId, PluginActivation.Enabled);
        profile.SetServiceRoutePluginOrder(order ?? [domainPluginId]);

        var plugins = new List<CapturedPlugin> { Plugin("plugin-a", activation: PluginActivation.Enabled) };
        if (extraPlugin is not null)
        {
            plugins.Add(extraPlugin);
        }

        return new PluginExecutionConfigurationCapture
        {
            SourceRevision = "1",
            GatewayDeploymentId = "gateway-deployment-1",
            ActivationProfile = profile,
            Routes =
            [
                new CapturedRoute(
                    route.Key,
                    route.ServiceId.Value.ToString(),
                    [new PluginBinding(domainPluginId, Required: true, """{"limit":5}""", PluginActivation.Enabled)]),
            ],
            Services =
            [
                new CapturedService(route.ServiceId.Value.ToString(), []),
            ],
            Plugins = plugins,
        };
    }

    private static CapturedPlugin Plugin(string pluginId, PluginActivation? activation) =>
        new(
            PluginId.Create(pluginId),
            PluginGroup.ServiceRoute,
            "1.0.0",
            "sha256:abc",
            null,
            Schema(ConfigurationScope.Route),
            Schema(ConfigurationScope.Service),
            Schema(ConfigurationScope.Gateway),
            [],
            [],
            ["20.0.0"]);

    private static ConfigurationSchema Schema(ConfigurationScope scope) => new()
    {
        Scope = scope,
        SchemaVersion = "1.0",
        JsonSchema = """{"type":"object"}""",
        ConfigurationRequirement = ConfigurationRequirement.Optional,
    };

    private static SnapshotAggregate Persisted(Mock<ISnapshotRepository> snapshots) =>
        (SnapshotAggregate)snapshots.Invocations
            .Single(invocation => invocation.Method.Name == nameof(ISnapshotRepository.AddFencedAsync))
            .Arguments[0]!;

    private sealed class IntegrityVerifierAdapter : ISnapshotIntegrityVerifier
    {
        private readonly BitWrite.OcelotConsole.Domain.Services.SnapshotIntegrityVerifier _inner =
            new(new ConfigurationCanonicalizer());

        public bool VerifyHash(string snapshotContent, ConfigurationHash expectedHash) =>
            _inner.VerifyHash(snapshotContent, expectedHash);

        public ConfigurationHash ComputeHash(string snapshotContent) =>
            _inner.ComputeHash(snapshotContent);

        public bool VerifyImmutability(string snapshotContent, ConfigurationHash originalHash) =>
            _inner.VerifyImmutability(snapshotContent, originalHash);

        public void ValidateIntegrity(string snapshotContent, ConfigurationHash expectedHash, SnapshotVersion version) =>
            _inner.ValidateIntegrity(snapshotContent, expectedHash, version);
    }

    private static IRouteConflictDetector ConflictDetector()
    {
        var detector = new Mock<IRouteConflictDetector>();
        detector.Setup(d => d.DetectConflicts(
                It.IsAny<RouteKey>(),
                It.IsAny<IEnumerable<(RouteId Id, RouteKey Key)>>(),
                It.IsAny<RouteId?>()))
            .Returns(new List<RouteKey>());
        return detector.Object;
    }

    private static IConfigurationConsistencyValidator ConsistencyValidator()
    {
        var validator = new Mock<IConfigurationConsistencyValidator>();
        validator.Setup(v => v.ValidateServiceReferences(
                It.IsAny<IEnumerable<ServiceId>>(), It.IsAny<IEnumerable<ServiceId>>()))
            .Returns(new List<BitWrite.OcelotConsole.Domain.Services.ValidationError>());
        validator.Setup(v => v.ValidateDownstreamTargets(It.IsAny<IEnumerable<DownstreamTarget>>()))
            .Returns(new List<BitWrite.OcelotConsole.Domain.Services.ValidationError>());
        validator.Setup(v => v.ValidateGlobalConfiguration(
                It.IsAny<OcelotVersion>(), It.IsAny<IEnumerable<string>>()))
            .Returns(new List<BitWrite.OcelotConsole.Domain.Services.ValidationError>());
        return validator.Object;
    }

    private static async Task<SnapshotAggregate> ComposeAsync()
    {
        var (handler, snapshots, _, _, _) = BuildHandler(ActiveCapture());
        await handler.HandleAsync(new CreateSnapshotCommand("admin"));
        return Persisted(snapshots);
    }

    private static ISnapshotValidator ValidSnapshotValidator() =>
        Mock.Of<ISnapshotValidator>(validator =>
            validator.ValidateForSealing(It.IsAny<BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>?>()) ==
            new SnapshotValidationOutcome(true, Array.Empty<SnapshotValidationDiagnostic>()));
}
