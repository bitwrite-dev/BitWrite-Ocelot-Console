using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using DomainSystemSettings = BitWrite.OcelotConsole.Domain.Aggregates.SystemSettings.SystemSettings;
using GlobalConfigAggregate = BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.GlobalConfiguration;
using GlobalConfigParam = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using HttpMethodValue = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using RouteAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using RouteIdValue = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.RouteId;
using ServiceAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;
using ServiceIdValue = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.ServiceId;
using SnapshotAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using ValidationError = BitWrite.OcelotConsole.Domain.Services.ValidationError;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// The pending-capture flag's one invariant: sealing a snapshot captures
/// everything, so nothing is draft afterwards, and an edit re-flags exactly the
/// entity that moved.
///
/// This is what lets the create page answer "is there anything to capture?" —
/// and without the clearing step, every route, service and the settings would
/// stay draft forever after the first snapshot, so the page would offer a re-seal
/// of an unchanged configuration indefinitely.
/// </summary>
public class SnapshotCreationClearsDraftTests
{
    private static RouteAggregate ARoute(ServiceIdValue serviceId, string path) =>
        RouteAggregate.Create(
            HttpMethodValue.Get,
            UpstreamPath.From(path),
            serviceId,
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "localhost", 5001) },
            key: $"route-{Guid.NewGuid():N}");

    [Fact]
    public async Task CreatingASnapshot_ClearsTheFlagOnEveryRouteServiceAndSetting()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        var service = ServiceAggregate.Create("orders");
        var globalConfig = GlobalConfigAggregate.Create();

        var (handler, routes, services, globalConfigs, snapshots) = BuildHandler(route, service, globalConfig);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        // The aggregates are mutated in place, so what the repositories were
        // handed afterwards is what the next read will return.
        routes.Verify(r => r.MarkCapturedAsync(route.Id, It.IsAny<CancellationToken>()), Times.Once);
        services.Verify(r => r.MarkCapturedAsync(service.Id, It.IsAny<CancellationToken>()), Times.Once);
        globalConfigs.Verify(r => r.MarkCapturedAsync(It.IsAny<CancellationToken>()), Times.Once);

        // And the snapshot itself was stored, so the clearing is a consequence of
        // a real capture rather than of reaching the handler.
        PersistedSnapshot(snapshots).Version.Value.Should().Be(7);
    }

    [Fact]
    public async Task ClearingTheFlag_DoesNotPretendTheStateWasEdited()
    {
        // A stamp here would make the captured entity look modified by the act of
        // sealing it, and anything reading "modified at" beside the snapshot's
        // creation time would then disagree with the flag.
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        var updatedAt = route.UpdatedAt;

        var (handler, _, _, _, _) = BuildHandler(route, ServiceAggregate.Create("orders"), GlobalConfigAggregate.Create());

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        route.UpdatedAt.Should().Be(updatedAt);
    }

    [Fact]
    public async Task AFailedSeal_LeavesTheStateStillPendingCapture()
    {
        // Clearing before the snapshot is stored would claim a capture that does
        // not exist: the operator would be told there is nothing new to capture
        // while no snapshot carried the current configuration.
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        var service = ServiceAggregate.Create("orders");
        var globalConfig = GlobalConfigAggregate.Create();

        var (handler, routes, services, globalConfigs, snapshots) =
            BuildHandler(route, service, globalConfig, snapshotsFail: true);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new CreateSnapshotCommand("admin")));

        routes.Verify(r => r.MarkCapturedAsync(It.IsAny<RouteIdValue>(), It.IsAny<CancellationToken>()), Times.Never);
        services.Verify(r => r.MarkCapturedAsync(It.IsAny<ServiceIdValue>(), It.IsAny<CancellationToken>()), Times.Never);
        globalConfigs.Verify(
            r => r.MarkCapturedAsync(It.IsAny<CancellationToken>()), Times.Never);

        // Still flagged, because nothing captured it.
        route.IsDraft.Should().BeTrue();
    }

    [Fact]
    public async Task AChangeAfterTheCapture_LeavesTheStatePending()
    {
        // The acknowledgement is a compare-and-set: a concurrent edit advanced
        // the revision, so the stale capture must not clear anything.
        var route = ARoute(ServiceIdValue.New(), "/api/orders");

        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(r => r.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(2));
        revision.Setup(r => r.GetLastCapturedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1));
        revision.Setup(r => r.AcknowledgeAsync(It.IsAny<ConfigurationRevision>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (handler, routes, services, globalConfigs, _) = BuildHandler(
            route,
            ServiceAggregate.Create("orders"),
            GlobalConfigAggregate.Create(),
            revision: revision.Object);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        routes.Verify(r => r.MarkCapturedAsync(It.IsAny<RouteIdValue>(), It.IsAny<CancellationToken>()), Times.Never);
        services.Verify(r => r.MarkCapturedAsync(It.IsAny<ServiceIdValue>(), It.IsAny<CancellationToken>()), Times.Never);
        globalConfigs.Verify(r => r.MarkCapturedAsync(It.IsAny<CancellationToken>()), Times.Never);
        // The snapshot itself is still produced.
        route.IsDraft.Should().BeTrue();
    }

    [Fact]
    public async Task APluginOnlyChange_MakesTheSnapshotEligible()
    {
        // Nothing is draft: the pending signal is the revision alone, which is
        // what a Plugin-only change produces even when ocelot.json is unchanged.
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        route.MarkAsCaptured();
        var service = ServiceAggregate.Create("orders");
        service.MarkAsCaptured();
        var globalConfig = GlobalConfigAggregate.Create();
        globalConfig.MarkAsCaptured();

        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(r => r.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(2));
        revision.Setup(r => r.GetLastCapturedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1));
        revision.Setup(r => r.AcknowledgeAsync(It.IsAny<ConfigurationRevision>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var (handler, _, _, _, snapshots) = BuildHandler(
            route, service, globalConfig, revision: revision.Object);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        snapshots.Invocations.Should().Contain(invocation =>
            invocation.Method.Name == nameof(ISnapshotRepository.AddFencedAsync));
    }

    [Fact]
    public async Task WhenTheRevisionIsAlreadyCaptured_NothingIsEligible()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        route.MarkAsCaptured();
        var service = ServiceAggregate.Create("orders");
        service.MarkAsCaptured();
        var globalConfig = GlobalConfigAggregate.Create();
        globalConfig.MarkAsCaptured();

        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(r => r.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1));
        revision.Setup(r => r.GetLastCapturedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1));

        var (handler, _, _, _, _) = BuildHandler(
            route, service, globalConfig, revision: revision.Object);

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*pending*");
    }

    [Fact]
    public async Task LegacyDrafts_WithZeroRevision_RemainEligible()
    {
        // Data written before revision tracking: revision 0 and IsDraft is the
        // only pending signal.
        var route = ARoute(ServiceIdValue.New(), "/api/orders");

        var (handler, _, _, _, snapshots) = BuildHandler(
            route,
            ServiceAggregate.Create("orders"),
            GlobalConfigAggregate.Create(),
            revision: RevisionStore(current: 0, captured: 0).Object);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        snapshots.Invocations.Should().Contain(invocation =>
            invocation.Method.Name == nameof(ISnapshotRepository.AddFencedAsync));
    }

    [Fact]
    public async Task LegacyCapturedState_WithZeroRevision_IsNotEligible()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        route.MarkAsCaptured();
        var service = ServiceAggregate.Create("orders");
        service.MarkAsCaptured();
        var globalConfig = GlobalConfigAggregate.Create();
        globalConfig.MarkAsCaptured();

        var (handler, _, _, _, _) = BuildHandler(
            route, service, globalConfig, revision: RevisionStore(current: 0, captured: 0).Object);

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*pending*");
    }

    [Fact]
    public async Task TheFirstMutationAfterMigration_MakesTheSnapshotEligible()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        route.MarkAsCaptured();
        var service = ServiceAggregate.Create("orders");
        service.MarkAsCaptured();
        var globalConfig = GlobalConfigAggregate.Create();
        globalConfig.MarkAsCaptured();

        // A mutation after the revision started: 1 > 0 even with no draft flags.
        var (handler, _, _, _, snapshots) = BuildHandler(
            route, service, globalConfig, revision: RevisionStore(current: 1, captured: 0).Object);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        snapshots.Invocations.Should().Contain(invocation =>
            invocation.Method.Name == nameof(ISnapshotRepository.AddFencedAsync));
    }

    [Fact]
    public async Task TheFirstSuccessfulSnapshotAfterMigration_AcknowledgesTheZeroRevision()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        var revision = RevisionStore(current: 0, captured: 0);

        var (handler, _, _, _, _) = BuildHandler(
            route,
            ServiceAggregate.Create("orders"),
            GlobalConfigAggregate.Create(),
            revision: revision.Object);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        revision.Verify(
            r => r.AcknowledgeAsync(
                It.Is<ConfigurationRevision>(value => value.Value == 0),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AFailedSnapshotDuringMigration_LeavesPendingChanges()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");

        var (handler, routes, _, _, _) = BuildHandler(
            route,
            ServiceAggregate.Create("orders"),
            GlobalConfigAggregate.Create(),
            snapshotsFail: true,
            revision: RevisionStore(current: 0, captured: 0).Object);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(new CreateSnapshotCommand("admin")));

        routes.Verify(
            r => r.MarkCapturedAsync(It.IsAny<RouteIdValue>(), It.IsAny<CancellationToken>()),
            Times.Never);
        route.IsDraft.Should().BeTrue();
    }

    [Fact]
    public async Task AFailureClearingTheFlag_AfterAcknowledge_DoesNotCaptureANewerRevision()
    {
        var route = ARoute(ServiceIdValue.New(), "/api/orders");
        var revision = RevisionStore(current: 2, captured: 1);

        var (handler, routes, _, _, _) = BuildHandler(
            route,
            ServiceAggregate.Create("orders"),
            GlobalConfigAggregate.Create(),
            revision: revision.Object);
        routes.Setup(r => r.MarkCapturedAsync(It.IsAny<RouteIdValue>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage unavailable"));

        var act = () => handler.HandleAsync(new CreateSnapshotCommand("admin"));

        await act.Should().ThrowAsync<InvalidOperationException>();

        // The acknowledgement happened for the captured revision only; the later
        // revision is not marked captured.
        revision.Verify(
            r => r.AcknowledgeAsync(
                It.Is<ConfigurationRevision>(value => value.Value == 2),
                It.IsAny<CancellationToken>()),
            Times.Once);
        revision.Verify(
            r => r.AcknowledgeAsync(
                It.Is<ConfigurationRevision>(value => value.Value > 2),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static Mock<IConfigurationRevisionStore> RevisionStore(long current, long captured)
    {
        var revision = new Mock<IConfigurationRevisionStore>();
        revision.Setup(r => r.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(current));
        revision.Setup(r => r.GetLastCapturedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(captured));
        revision.Setup(r => r.AcknowledgeAsync(It.IsAny<ConfigurationRevision>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return revision;
    }

    /// <summary>
    /// Builds the handler over the state to seal, with the collaborators the
    /// create flow needs faked at the Application layer's own seams.
    /// </summary>
    /// <param name="snapshotsFail">
    /// Makes the snapshot repository refuse to store, which is how a seal fails.
    /// </param>
    private static (
        CreateSnapshotCommandHandler Handler,
        Mock<IRouteRepository> Routes,
        Mock<IServiceRepository> Services,
        Mock<IGlobalConfigurationRepository> GlobalConfigs,
        Mock<ISnapshotRepository> Snapshots)
        BuildHandler(
            RouteAggregate route,
            ServiceAggregate service,
            GlobalConfigAggregate globalConfig,
            bool snapshotsFail = false,
            IConfigurationRevisionStore? revision = null)
    {
        var snapshots = new Mock<ISnapshotRepository>();
        if (snapshotsFail)
        {
            snapshots.Setup(r => r.AddFencedAsync(
                    It.IsAny<SnapshotAggregate>(),
                    It.IsAny<FencedPluginWrite>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("storage refused the snapshot"));
        }

        var routes = new Mock<IRouteRepository>();
        routes.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<RouteAggregate> { route });

        var services = new Mock<IServiceRepository>();
        services.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceAggregate> { service });

        var globalConfigs = new Mock<IGlobalConfigurationRepository>();
        globalConfigs.Setup(r => r.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(globalConfig);

        var canonicalizer = new Mock<IConfigurationCanonicalizer>();
        canonicalizer.Setup(c => c.CanonicalizeJson(It.IsAny<OcelotConfiguration>()))
            .Returns<OcelotConfiguration>(c => new ConfigurationCanonicalizer().CanonicalizeJson(c));

        var integrityVerifier = new Mock<ISnapshotIntegrityVerifier>();
        integrityVerifier.Setup(v => v.ComputeHash(It.IsAny<string>()))
            .Returns<string>(content => new SnapshotIntegrityVerifier(new ConfigurationCanonicalizer()).ComputeHash(content));

        var builder = new Mock<IConfigurationBuilder>();
        builder.Setup(b => b.BuildConfiguration(
                It.IsAny<IReadOnlyList<RouteConfiguration>>(),
                It.IsAny<GlobalConfigParam>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyList<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>>(),
                It.IsAny<IReadOnlyList<BitWrite.OcelotConsole.Domain.Aggregates.Service.Service>?>()))
            .Returns(new OcelotConfiguration
            {
                GlobalConfiguration = new OcelotGlobalConfiguration
                {
                    BaseUrl = "http://localhost:5000",
                    RequestIdKey = "X-Request-Id",
                },
                Routes = new List<OcelotRouteConfiguration>
                {
                    new()
                    {
                        UpstreamPathTemplate = "/api/orders",
                        UpstreamHttpMethod = new[] { "GET" },
                        DownstreamHostAndPorts = new List<OcelotHostAndPort>
                        {
                            new() { Host = "localhost", Port = 5001 },
                        },
                    },
                },
            });

        var conflicts = new Mock<IRouteConflictDetector>();
        conflicts.Setup(d => d.DetectConflicts(
                It.IsAny<RouteKey>(),
                It.IsAny<IEnumerable<(RouteId Id, RouteKey Key)>>(),
                It.IsAny<RouteIdValue?>()))
            .Returns(Array.Empty<RouteKey>());

        var consistency = new Mock<IConfigurationConsistencyValidator>();
        consistency.Setup(v => v.ValidateServiceReferences(
                It.IsAny<IEnumerable<ServiceIdValue>>(),
                It.IsAny<IEnumerable<ServiceIdValue>>()))
            .Returns(Array.Empty<ValidationError>());
        consistency.Setup(v => v.ValidateDownstreamTargets(It.IsAny<IEnumerable<DownstreamTarget>>()))
            .Returns(Array.Empty<ValidationError>());
        consistency.Setup(v => v.ValidateGlobalConfiguration(
                It.IsAny<OcelotVersion>(), It.IsAny<IEnumerable<string>>()))
            .Returns(Array.Empty<ValidationError>());

        var capabilities = new Mock<IOcelotFeatureResolver>();
        capabilities.Setup(r => r.GetSupportedFeatures(It.IsAny<OcelotVersion>()))
            .Returns(Array.Empty<OcelotFeatureKey>());

        var allocator = new Mock<ISnapshotVersionAllocator>();
        allocator.Setup(a => a.AllocateNext()).Returns(SnapshotVersion.From(7));

        var pluginRepository = new Mock<IPluginRepository>();
        pluginRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>());

        var systemSettings = new Mock<ISystemSettingsRepository>();
        systemSettings.Setup(r => r.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainSystemSettings.Reconstitute(
                OcelotVersion.V18_0,
                DateTimeOffset.UtcNow,
                "test",
                30,
                90,
                0,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));

        var handler = new CreateSnapshotCommandHandler(
            globalConfigs.Object,
            routes.Object,
            services.Object,
            snapshots.Object,
            builder.Object,
            conflicts.Object,
            consistency.Object,
            capabilities.Object,
            canonicalizer.Object,
            systemSettings.Object,
            integrityVerifier.Object,
            allocator.Object,
            new Mock<IDomainEventDispatcher>().Object,
            pluginRepository.Object,
            Mock.Of<IPluginActivationProfileRepository>(),
            revision ?? PendingRevisionStore(),
            CaptureProvider(revision ?? PendingRevisionStore()),
            ValidSnapshotValidator(),
            FencedLock());

        return (handler, routes, services, globalConfigs, snapshots);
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

    private static SnapshotAggregate PersistedSnapshot(Mock<ISnapshotRepository> snapshots) =>
        (SnapshotAggregate)snapshots.Invocations
            .Single(i => i.Method.Name == nameof(ISnapshotRepository.AddFencedAsync))
            .Arguments[0]!;

    private static IConfigurationRevisionStore PendingRevisionStore()
    {
        var store = new Mock<IConfigurationRevisionStore>();
        store.Setup(r => r.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(1));
        store.Setup(r => r.GetLastCapturedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.Initial);
        store.Setup(r => r.AcknowledgeAsync(
                It.IsAny<ConfigurationRevision>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return store.Object;
    }

    /// <summary>
    /// A stable capture whose SourceRevision is the revision the guard saw, so
    /// the acknowledgement under test is the one the capture produced.
    /// </summary>
    private static IPluginExecutionConfigurationCaptureProvider CaptureProvider(
        IConfigurationRevisionStore revision)
    {
        var capture = new Mock<IPluginExecutionConfigurationCaptureProvider>();
        capture.Setup(provider => provider.CaptureAsync(It.IsAny<CancellationToken>()))
            .Returns(async () => new PluginExecutionConfigurationCapture
            {
                SourceRevision = (await revision.GetCurrentAsync(CancellationToken.None)).ToString(),
                GatewayDeploymentId = "gateway-deployment-1",
                ActivationProfile = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginActivationProfile.Create(),
                Routes = [],
                Services = [],
                Plugins = [],
            });
        return capture.Object;
    }

    private static ISnapshotValidator ValidSnapshotValidator() =>
        Mock.Of<ISnapshotValidator>(validator =>
            validator.ValidateForSealing(It.IsAny<BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>?>()) ==
            new SnapshotValidationOutcome(true, Array.Empty<SnapshotValidationDiagnostic>()));
}
