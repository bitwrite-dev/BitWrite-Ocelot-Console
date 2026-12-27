using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;
using Moq;
using Xunit;
using DomainSystemSettings = BitWrite.OcelotConsole.Domain.Aggregates.SystemSettings.SystemSettings;
using GlobalConfigAggregate = BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration.GlobalConfiguration;
using GlobalConfigParam = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using RouteAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using RouteIdValue = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.RouteId;
using ServiceAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;
using ServiceIdValue = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.ServiceId;
// The test namespace is `...UseCases.Snapshot`, which shadows the aggregate type.
using SnapshotAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using ValidationError = BitWrite.OcelotConsole.Domain.Services.ValidationError;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// Guards the invariant that <c>Snapshot.VerifyIntegrity</c> depends on:
/// <c>sha256(snapshot.Content) == snapshot.Hash</c>.
///
/// The handler used to hash the configuration *object* while storing the
/// canonicalised *string*. Those are different formats — <c>Canonicalize()</c>
/// emits a readable text block, <c>CanonicalizeJson()</c> emits JSON — so the
/// two hashes could never be equal and every snapshot failed its own integrity
/// check, which made <c>POST /api/v1/snapshots</c> impossible.
/// </summary>
public class SnapshotHashIntegrityTests
{
    private static OcelotConfiguration SampleConfiguration() => new()
    {
        GlobalConfiguration = new OcelotGlobalConfiguration
        {
            BaseUrl = "http://localhost:5000",
            RequestIdKey = "X-Request-ID",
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
    };

    private static CreateSnapshotCommandHandler BuildHandler(Mock<ISnapshotRepository> snapshots)
    {
        // The handler takes the Application interfaces; the adapters live in
        // Infrastructure, so the domain services are wrapped to keep this test
        // inside the Application layer's own seams.
        var canonicalizer = new Mock<IConfigurationCanonicalizer>();
        canonicalizer.Setup(c => c.CanonicalizeJson(It.IsAny<OcelotConfiguration>()))
            .Returns<OcelotConfiguration>(c => new ConfigurationCanonicalizer().CanonicalizeJson(c));

        var integrityVerifier = new Mock<ISnapshotIntegrityVerifier>();
        integrityVerifier.Setup(v => v.ComputeHash(It.IsAny<string>()))
            .Returns<string>(content => new SnapshotIntegrityVerifier(new ConfigurationCanonicalizer())
                .ComputeHash(content));

        var configuration = SampleConfiguration();

        var globalConfig = new Mock<IGlobalConfigurationRepository>();
        globalConfig.Setup(r => r.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GlobalConfigAggregate.Create());

        var pluginRepository = new Mock<IPluginRepository>();

        var routes = new Mock<IRouteRepository>();
        routes.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RouteAggregate>());

        var services = new Mock<IServiceRepository>();
        services.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ServiceAggregate>());

        var builder = new Mock<IConfigurationBuilder>();
        builder.Setup(b => b.BuildConfiguration(
                It.IsAny<IReadOnlyList<RouteConfiguration>>(),
                It.IsAny<GlobalConfigParam>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyList<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>>(),
                It.IsAny<IReadOnlyList<BitWrite.OcelotConsole.Domain.Aggregates.Service.Service>?>()))
            .Returns(configuration);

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

        var dispatcher = new Mock<IDomainEventDispatcher>();

        // Snapshot creation now reads the configured Ocelot version from settings
        // rather than assuming one, so the fake has to report a chosen version.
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

        return new CreateSnapshotCommandHandler(
            globalConfig.Object, routes.Object, services.Object, snapshots.Object,
            builder.Object, conflicts.Object, consistency.Object,
            capabilities.Object, canonicalizer.Object, systemSettings.Object,
            integrityVerifier.Object, allocator.Object,
            dispatcher.Object,
            pluginRepository.Object,
            Mock.Of<IPluginActivationProfileRepository>(),
            PendingRevisionStore(),
            CaptureProvider(PendingRevisionStore()),
            ValidSnapshotValidator(),
            FencedLock());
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

    [Fact]
    public async Task CreatedSnapshot_ShouldStoreAHashThatMatchesItsContent()
    {
        var snapshots = new Mock<ISnapshotRepository>();
        var handler = BuildHandler(snapshots);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var persisted = PersistedSnapshot(snapshots);

        // The invariant the repository, RuntimeAdapter and publish flow rely on.
        var verifier = new SnapshotIntegrityVerifier(new ConfigurationCanonicalizer());
        persisted.VerifyIntegrity(verifier.ComputeHash(persisted.Content)).Should().BeTrue();
    }

    [Fact]
    public async Task CreatedSnapshot_ShouldNotStoreTheObjectLevelConfigurationHash()
    {
        var snapshots = new Mock<ISnapshotRepository>();
        var handler = BuildHandler(snapshots);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var persisted = PersistedSnapshot(snapshots);
        var canonicalizer = new ConfigurationCanonicalizer();
        var objectLevelHash = new ConfigurationBuilder(canonicalizer)
            .CalculateConfigurationHash(SampleConfiguration());

        // Guards against the original bug returning: the stored hash must not be
        // the one derived from Canonicalize(object).
        persisted.Hash.Value.Should().NotBe(objectLevelHash.Value);
    }

    [Fact]
    public async Task CreatedSnapshot_ShouldSurviveAJsonRoundTripUnchanged()
    {
        var snapshots = new Mock<ISnapshotRepository>();
        var handler = BuildHandler(snapshots);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var persisted = PersistedSnapshot(snapshots);

        // The repository stores Content as a JSON string, so a round-trip must not
        // alter it — otherwise the stored hash would stop matching.
        var roundTripped = JsonSerializer.Deserialize<JsonElement>(persisted.Content);
        roundTripped.GetRawText().Should().Be(persisted.Content);
    }

    [Fact]
    public async Task CreatedSnapshot_ShouldStoreTheCanonicalisedJsonAsContent()
    {
        var snapshots = new Mock<ISnapshotRepository>();
        var handler = BuildHandler(snapshots);

        await handler.HandleAsync(new CreateSnapshotCommand("admin"));

        var persisted = PersistedSnapshot(snapshots);
        var canonicalizer = new ConfigurationCanonicalizer();
        var expected = canonicalizer.CanonicalizeJson(SampleConfiguration());

        persisted.Content.Should().Be(expected);
    }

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
            validator.ValidateForSealing(
                It.IsAny<BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyDictionary<string, CapturedGatewayPluginValidationMetadata>?>()) ==
            new SnapshotValidationOutcome(true, Array.Empty<SnapshotValidationDiagnostic>()));
}
