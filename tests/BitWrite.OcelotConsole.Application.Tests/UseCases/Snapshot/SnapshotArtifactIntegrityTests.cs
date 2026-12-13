using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Moq;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using PluginId = BitWrite.OcelotConsole.Plugin.Abstractions.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// The complete artifact set is the Release identity: a change to the Runtime
/// artifacts must be detectable even when the Ocelot content hash is unchanged.
/// </summary>
public class SnapshotArtifactIntegrityTests
{
    private const string OcelotJson = """{"GlobalConfiguration":{},"Routes":[]}""";

    [Fact]
    public void Verifier_AcceptsAValidArtifactSet()
    {
        var artifacts = ValidArtifacts();

        var result = SnapshotArtifactVerifier.Verify(artifacts);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Verifier_DetectsCorruptedArtifactContent()
    {
        // The manifest still records the original extensions digest, but the
        // extensions artifact was changed afterwards.
        var valid = ValidArtifacts();
        var tampered = SnapshotArtifactSet.Create(
            1,
            valid.OcelotJson.Content,
            valid.ExtensionsJson.Content + " ",
            valid.ManifestJson.Content);

        var result = SnapshotArtifactVerifier.Verify(tampered);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.Contains("bitwrite.extensions.json", StringComparison.Ordinal));
    }

    [Fact]
    public void Verifier_DetectsAnIncorrectAggregateHash()
    {
        var artifacts = ValidArtifacts();

        var result = SnapshotArtifactVerifier.Verify(
            artifacts,
            expectedAggregateHash: new string('0', 64));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error => error.Contains("aggregate hash", StringComparison.Ordinal));
    }

    [Fact]
    public void Verifier_RejectsAManifestThatOmitsAnArtifact()
    {
        var manifest = """{"formatVersion":1,"artifacts":[{"fileName":"ocelot.json","sha256":"00","byteLength":1}],"plugins":[]}""";
        var artifacts = SnapshotArtifactSet.Create(1, OcelotJson, """{"kind":"bitwrite.extensions"}""", manifest);

        var result = SnapshotArtifactVerifier.Verify(artifacts);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.Contains("does not record artifact", StringComparison.Ordinal));
    }

    [Fact]
    public void Verifier_RejectsADuplicatePluginLock()
    {
        var extensions = """{"kind":"bitwrite.extensions"}""";
        var manifest =
            $$"""
            {"formatVersion":1,
             "artifacts":[
               {"fileName":"ocelot.json","sha256":"{{SnapshotArtifact.HashContent(OcelotJson).Value}}","byteLength":{{System.Text.Encoding.UTF8.GetByteCount(OcelotJson)}}},
               {"fileName":"bitwrite.extensions.json","sha256":"{{SnapshotArtifact.HashContent(extensions).Value}}","byteLength":{{System.Text.Encoding.UTF8.GetByteCount(extensions)}}}],
             "plugins":[{"pluginId":"plugin-a","packageVersion":"1.0.0"},{"pluginId":"plugin-a","packageVersion":"2.0.0"}]}
            """;
        var artifacts = SnapshotArtifactSet.Create(1, OcelotJson, extensions, manifest);

        var result = SnapshotArtifactVerifier.Verify(artifacts);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error => error.Contains("more than once", StringComparison.Ordinal));
    }

    [Fact]
    public void Verifier_TreatsAnAbsentArtifactSetAsTheCallersBoundary()
    {
        SnapshotArtifactVerifier.Verify(null).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Compare_DetectsAChangeOnlyInTheExtensionsArtifact()
    {
        var withPlan = SnapshotWithArtifacts(Version(1), SnapshotArtifactFactory.Create(OcelotJson, Plan("""{"limit":5}""")));
        var changedPlan = SnapshotWithArtifacts(Version(2), SnapshotArtifactFactory.Create(OcelotJson, Plan("""{"limit":50}""")));

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(withPlan);
        repository.Setup(r => r.GetAsync(Version(2), It.IsAny<CancellationToken>())).ReturnsAsync(changedPlan);
        var handler = new CompareSnapshotsQueryHandler(repository.Object);

        var result = await handler.HandleAsync(new CompareSnapshotsQuery(Version(1), Version(2)));

        result.Should().NotBeNull();
        // Same Ocelot content and hash...
        result!.Differences.Should().NotContain(difference => difference.StartsWith("Content differs"));
        result.Differences.Should().NotContain(difference => difference.StartsWith("Hash differs"));
        // ...but the Release differs.
        result.Differences.Should().Contain(difference => difference.Contains("Artifact", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Compare_DistinguishesMissingArtifactsFromPresentOnes()
    {
        var without = SnapshotWithArtifacts(Version(1), artifacts: null);
        var with = SnapshotWithArtifacts(Version(2), ValidArtifacts());

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(without);
        repository.Setup(r => r.GetAsync(Version(2), It.IsAny<CancellationToken>())).ReturnsAsync(with);
        var handler = new CompareSnapshotsQueryHandler(repository.Object);

        var result = await handler.HandleAsync(new CompareSnapshotsQuery(Version(1), Version(2)));

        result!.Differences.Should().Contain(difference => difference.Contains("A does not", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Publication_RejectsACorruptedArtifactSet()
    {
        var valid = ValidArtifacts();
        var tampered = SnapshotArtifactSet.Create(
            1,
            valid.OcelotJson.Content,
            valid.ExtensionsJson.Content + " ",
            valid.ManifestJson.Content);
        var snapshot = SnapshotWithArtifacts(Version(1), tampered);

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);

        var handler = new PublishSnapshotCommandHandler(
            repository.Object,
            Mock.Of<IPublicationRepository>(),
            Mock.Of<IGatewayRepository>(),
            new DomainIntegrityVerifierAdapter(),
            FailedLock(),
            Mock.Of<IRedisPublisher>(),
            Mock.Of<IDomainEventDispatcher>(),
            Mock.Of<StackExchange.Redis.IConnectionMultiplexer>());

        var act = () => handler.HandleAsync(new PublishSnapshotCommand(
            "1", "tester", EnvironmentName.From("development")));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("artifact verification failed");
    }

    [Fact]
    public void Verifier_DetectsOcelotContentMismatch()
    {
        var artifacts = ValidArtifacts();

        var result = SnapshotArtifactVerifier.Verify(
            artifacts,
            expectedOcelotContent: OcelotJson + " ");

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.Contains("Ocelot content", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Publication_AcceptsAValidArtifactSet_PastTheArtifactGuard()
    {
        var snapshot = SnapshotWithArtifacts(Version(1), ValidArtifacts());

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(g => g.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway>());

        var handler = new PublishSnapshotCommandHandler(
            repository.Object,
            Mock.Of<IPublicationRepository>(),
            gateways.Object,
            new DomainIntegrityVerifierAdapter(),
            FailedLock(),
            Mock.Of<IRedisPublisher>(),
            Mock.Of<IDomainEventDispatcher>(),
            Mock.Of<StackExchange.Redis.IConnectionMultiplexer>());

        var act = () => handler.HandleAsync(new PublishSnapshotCommand(
            "1", "tester", EnvironmentName.From("development")));

        // The artifact guard accepted it; the flow stops at the next step.
        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("lock");
    }

    [Fact]
    public async Task ExecutePublication_RejectsACorruptedArtifactSet()
    {
        var valid = ValidArtifacts();
        var tampered = SnapshotArtifactSet.Create(
            1,
            valid.OcelotJson.Content,
            valid.ExtensionsJson.Content + " ",
            valid.ManifestJson.Content);
        var snapshot = SnapshotWithArtifacts(Version(1), tampered);
        var publication = DomainPublication.Start(
            Version(1),
            "tester",
            [GatewayId.New()]);

        var snapshotRepository = new Mock<ISnapshotRepository>();
        snapshotRepository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);
        var publicationRepository = new Mock<IPublicationRepository>();
        publicationRepository.Setup(r => r.GetAsync(publication.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(publication);

        var handler = new ExecutePublicationCommandHandler(
            snapshotRepository.Object,
            publicationRepository.Object,
            Mock.Of<IGatewayRepository>(),
            new DomainIntegrityVerifierAdapter(),
            FailedLock(),
            Mock.Of<IRedisPublisher>(),
            Mock.Of<IDomainEventDispatcher>(),
            Mock.Of<IPublicationProgressRepository>(),
            Mock.Of<IRuntimeConfigurationRepository>());

        var act = () => handler.HandleAsync(new ExecutePublicationCommand(
            publication.Id.Value.ToString(),
            "tester",
            EnvironmentName.From("development")));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("artifact verification failed");
    }

    [Fact]
    public async Task Rollback_RejectsACorruptedArtifactSet()
    {
        var valid = ValidArtifacts();
        var tampered = SnapshotArtifactSet.Create(
            1,
            valid.OcelotJson.Content,
            valid.ExtensionsJson.Content + " ",
            valid.ManifestJson.Content);
        var snapshot = SnapshotWithArtifacts(Version(1), tampered);

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);

        var handler = new RollbackSnapshotCommandHandler(
            repository.Object,
            Mock.Of<IPublicationRepository>(),
            Mock.Of<IGatewayRepository>(),
            new DomainIntegrityVerifierAdapter(),
            FailedLock(),
            Mock.Of<IRedisPublisher>(),
            Mock.Of<IDomainEventDispatcher>(),
            Mock.Of<StackExchange.Redis.IConnectionMultiplexer>());

        var act = () => handler.HandleAsync(new RollbackSnapshotCommand(
            "1", "tester", EnvironmentName.From("development")));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("artifact verification failed");
    }

    [Fact]
    public async Task Rollback_AcceptsAValidArtifactSet_PastTheArtifactGuard()
    {
        var snapshot = SnapshotWithArtifacts(Version(1), ValidArtifacts());

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(g => g.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway>());

        var handler = new RollbackSnapshotCommandHandler(
            repository.Object,
            Mock.Of<IPublicationRepository>(),
            gateways.Object,
            new DomainIntegrityVerifierAdapter(),
            FailedLock(),
            Mock.Of<IRedisPublisher>(),
            Mock.Of<IDomainEventDispatcher>(),
            Mock.Of<StackExchange.Redis.IConnectionMultiplexer>());

        var act = () => handler.HandleAsync(new RollbackSnapshotCommand(
            "1", "tester", EnvironmentName.From("development")));

        // The artifact guard accepted it; the flow stops at the next step.
        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("lock");
    }

    [Fact]
    public async Task Publication_StillAcceptsASnapshotWithoutArtifacts_ForNow()
    {
        var snapshot = SnapshotWithArtifacts(Version(1), artifacts: null);

        var repository = new Mock<ISnapshotRepository>();
        repository.Setup(r => r.GetAsync(Version(1), It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(g => g.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway>());

        var handler = new PublishSnapshotCommandHandler(
            repository.Object,
            Mock.Of<IPublicationRepository>(),
            gateways.Object,
            new DomainIntegrityVerifierAdapter(),
            FailedLock(),
            Mock.Of<IRedisPublisher>(),
            Mock.Of<IDomainEventDispatcher>(),
            Mock.Of<StackExchange.Redis.IConnectionMultiplexer>());

        var act = () => handler.HandleAsync(new PublishSnapshotCommand(
            "1", "tester", EnvironmentName.From("development")));

        // The artifact guard did not reject it; the flow stops at the next step.
        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("lock");
    }

    private static IDistributedLock FailedLock()
    {
        var distributedLock = new Mock<IDistributedLock>();
        distributedLock
            .Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(false, null, "test lock unavailable"));
        return distributedLock.Object;
    }

    private static SnapshotArtifactSet ValidArtifacts() =>
        SnapshotArtifactFactory.Create(
            OcelotJson,
            PluginExecutionPlan.Create(
                1,
                "gateway-deployment-1",
                [
                    new PluginExecutionEntry(
                        PluginId.Create("plugin-a"),
                        SemanticVersion.Parse("1.0.0"),
                        "sha256:a",
                        RuntimeConfiguration.FromJson("""{"limit":5}""")),
                ],
                [new ServiceRoutePluginPlan("orders", [])]));

    private static PluginExecutionPlan Plan(string configuration) =>
        PluginExecutionPlan.Create(
            1,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("plugin-a"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:a",
                    RuntimeConfiguration.FromJson(configuration)),
            ],
            [new ServiceRoutePluginPlan("orders", [])]);

    private static SnapshotVersion Version(int value) => SnapshotVersion.From(value);

    /// <summary>
    /// The Application port over the Domain verifier, which lives in
    /// Infrastructure and is out of reach from this test project.
    /// </summary>
    private sealed class DomainIntegrityVerifierAdapter : ISnapshotIntegrityVerifier
    {
        private readonly SnapshotIntegrityVerifier _inner = new(new ConfigurationCanonicalizer());

        public bool VerifyHash(string snapshotContent, ConfigurationHash expectedHash) =>
            _inner.VerifyHash(snapshotContent, expectedHash);

        public ConfigurationHash ComputeHash(string snapshotContent) =>
            _inner.ComputeHash(snapshotContent);

        public bool VerifyImmutability(string snapshotContent, ConfigurationHash originalHash) =>
            _inner.VerifyImmutability(snapshotContent, originalHash);

        public void ValidateIntegrity(string snapshotContent, ConfigurationHash expectedHash, SnapshotVersion version) =>
            _inner.ValidateIntegrity(snapshotContent, expectedHash, version);
    }

    private static DomainSnapshot SnapshotWithArtifacts(SnapshotVersion version, SnapshotArtifactSet? artifacts)
    {
        var verifier = new DomainIntegrityVerifierAdapter();
        return DomainSnapshot.Reconstitute(
            OcelotJson,
            new DomainIntegrityVerifierAdapter().ComputeHash(OcelotJson),
            version,
            SnapshotStatus.Ready,
            "admin",
            DateTimeOffset.UnixEpoch,
            artifacts: artifacts);
    }
}
