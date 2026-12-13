using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;
using PluginId = BitWrite.OcelotConsole.Plugin.Abstractions.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.Publishing;

public class RollbackSnapshotCommandHandlerTests
{
    private const string OcelotJson = """{"GlobalConfiguration":{},"Routes":[]}""";
    private static readonly EnvironmentName Environment = EnvironmentName.From("production");

    private readonly Mock<ISnapshotRepository> _snapshots = new();
    private readonly Mock<IPublicationRepository> _publications = new();
    private readonly Mock<IRuntimeConfigurationRepository> _runtime = new();
    private readonly RecordingPublisher _publisher = new();
    private readonly RecordingDispatcher _dispatcher = new();
    private readonly IntegrityVerifier _integrity = new();
    private readonly Mock<IDistributedLock> _lock = new();

    [Fact]
    public async Task RollbackSelectsTheHistoricalPublicationAndPreservesItsExactArtifacts()
    {
        var historical = SnapshotWithPlan(
            SnapshotVersion.From(2),
            Plan("1.0.0", "sha256:historical", """{"limit":5}"""));
        var newer = SnapshotWithPlan(
            SnapshotVersion.From(3),
            Plan("2.0.0", "sha256:newer", """{"limit":50}"""));
        var historicalPublication = PublicationFor(historical);
        var newerPublication = PublicationFor(newer);

        _snapshots.Setup(repository => repository.GetAsync(
                historical.Version,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(historical);
        _publications.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([newerPublication, historicalPublication]);
        Current(newerPublication.Id);
        Select(CurrentPublicationSelection.Selected);

        var before = SnapshotReleaseArtifacts.FromSnapshot(historical)!;
        var selected = await CreateHandler().HandleAsync(
            new RollbackSnapshotCommand("2", "dashboard", Environment, Reason: "restore"));

        selected.Should().Be(historicalPublication.Id);
        _dispatcher.Events.Should().ContainSingle(domainEvent => domainEvent is AuditRecorded);
        var after = SnapshotReleaseArtifacts.FromSnapshot(historical)!;
        after.OcelotJson.Should().Be(before.OcelotJson);
        after.ExtensionsJson.Should().Be(before.ExtensionsJson);
        after.ManifestJson.Should().Be(before.ManifestJson);
        after.AggregateHash.Should().Be(before.AggregateHash);
        after.ExtensionsJson.Should().Contain("""{"limit":5}""");
        after.ExtensionsJson.Should().NotContain("""{"limit":50}""");

        using var manifest = JsonDocument.Parse(after.ManifestJson);
        var locked = manifest.RootElement.GetProperty("plugins")[0];
        locked.GetProperty("packageVersion").GetString().Should().Be("1.0.0");
        locked.GetProperty("contentDigest").GetString().Should().Be("sha256:historical");

        _publications.Verify(repository => repository.GetLatestAsync(
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.TryAddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _snapshots.Verify(repository => repository.UpdateAsync(
            It.IsAny<Snapshot>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RollbackRejectsASnapshotNeverPublishedInTheEnvironment()
    {
        var target = SnapshotWithPlan(SnapshotVersion.From(2), Plan("1.0.0", "sha256:a", "{}"));
        var unrelated = PublicationFor(
            SnapshotWithPlan(SnapshotVersion.From(3), Plan("1.0.0", "sha256:b", "{}")));

        _snapshots.Setup(repository => repository.GetAsync(
                target.Version,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _publications.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([unrelated]);

        var act = () => CreateHandler().HandleAsync(
            new RollbackSnapshotCommand("2", "dashboard", Environment));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*never been published*");
        _runtime.Verify(repository => repository.TrySelectCurrentPublicationAsync(
            It.IsAny<string>(),
            It.IsAny<PublicationId?>(),
            It.IsAny<PublicationId>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RollbackRejectsASnapshotWithoutImmutableArtifacts()
    {
        var target = Snapshot.Create(
            OcelotJson,
            _integrity.ComputeHash(OcelotJson),
            SnapshotVersion.From(2),
            "dashboard");
        var publication = PublicationFor(target);

        _snapshots.Setup(repository => repository.GetAsync(
                target.Version,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _publications.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([publication]);

        var act = () => CreateHandler().HandleAsync(
            new RollbackSnapshotCommand("2", "dashboard", Environment));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*no immutable artifact set*");
        _runtime.Verify(repository => repository.TrySelectCurrentPublicationAsync(
            It.IsAny<string>(),
            It.IsAny<PublicationId?>(),
            It.IsAny<PublicationId>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RollbackDoesNotOverwriteAConcurrentCurrentVersionDecision()
    {
        var target = SnapshotWithPlan(SnapshotVersion.From(2), Plan("1.0.0", "sha256:a", "{}"));
        var publication = PublicationFor(target);

        _snapshots.Setup(repository => repository.GetAsync(
                target.Version,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _publications.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([publication]);
        Current(PublicationId.New());
        Select(CurrentPublicationSelection.Conflict);

        var act = () => CreateHandler().HandleAsync(
            new RollbackSnapshotCommand("2", "dashboard", Environment));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*changed while the rollback*");
        _publisher.Messages.Should().BeEmpty();
        _dispatcher.Events.Should().BeEmpty(
            "a conflict is not a successful rollback and must not write a rollback audit event");
    }

    [Fact]
    public async Task RollbackOfANonPluginSnapshotIsIdempotentWhenAlreadyCurrent()
    {
        var target = SnapshotWithPlan(
            SnapshotVersion.From(2),
            PluginExecutionPlan.Create(
                PluginExecutionPlan.CurrentContractVersion,
                "gateway-deployment-1",
                [],
                []));
        var publication = PublicationFor(target);

        _snapshots.Setup(repository => repository.GetAsync(
                target.Version,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _publications.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([publication]);
        Current(publication.Id);
        Select(CurrentPublicationSelection.AlreadyCurrent);

        var selected = await CreateHandler().HandleAsync(
            new RollbackSnapshotCommand("2", "dashboard", Environment));

        selected.Should().Be(publication.Id);
        _publications.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.TryAddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private RollbackSnapshotCommandHandler CreateHandler()
    {
        _lock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, null, null));

        return new RollbackSnapshotCommandHandler(
            _snapshots.Object,
            _publications.Object,
            _integrity,
            _lock.Object,
            _publisher,
            _dispatcher,
            _runtime.Object);
    }

    private void Current(PublicationId publicationId) =>
        _runtime.Setup(repository => repository.GetCurrentPublicationAsync(
                Environment.Value,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(publicationId);

    private void Select(CurrentPublicationSelection selection) =>
        _runtime.Setup(repository => repository.TrySelectCurrentPublicationAsync(
                Environment.Value,
                It.IsAny<PublicationId?>(),
                It.IsAny<PublicationId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(selection);

    private static DomainPublication PublicationFor(Snapshot snapshot)
    {
        var publication = DomainPublication.Start(
            Environment,
            snapshot.Id,
            snapshot.Version,
            "dashboard");
        publication.Complete();
        publication.ClearDomainEvents();
        return publication;
    }

    private static Snapshot SnapshotWithPlan(SnapshotVersion version, PluginExecutionPlan plan)
    {
        var artifacts = SnapshotArtifactFactory.Create(
            OcelotJson,
            plan,
            new SnapshotManifestContext("1", "dashboard"));
        return Snapshot.Reconstitute(
            OcelotJson,
            new IntegrityVerifier().ComputeHash(OcelotJson),
            version,
            SnapshotStatus.Ready,
            "dashboard",
            DateTimeOffset.UnixEpoch,
            artifacts: artifacts,
            id: SnapshotId.New());
    }

    private static PluginExecutionPlan Plan(
        string version,
        string digest,
        string configuration) =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("plugin-a"),
                    SemanticVersion.Parse(version),
                    digest,
                    RuntimeConfiguration.FromJson(configuration)),
            ],
            []);

    private sealed class IntegrityVerifier : ISnapshotIntegrityVerifier
    {
        public ConfigurationHash ComputeHash(string content) =>
            ConfigurationHash.FromBytes(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(content)));

        public bool VerifyHash(string snapshotContent, ConfigurationHash expectedHash) =>
            ComputeHash(snapshotContent) == expectedHash;

        public bool VerifyImmutability(string snapshotContent, ConfigurationHash originalHash) =>
            VerifyHash(snapshotContent, originalHash);

        public void ValidateIntegrity(
            string snapshotContent,
            ConfigurationHash expectedHash,
            SnapshotVersion version)
        {
            if (!VerifyHash(snapshotContent, expectedHash))
                throw new InvalidOperationException($"Snapshot {version} integrity verification failed.");
        }
    }

    private sealed class RecordingPublisher : IRedisPublisher
    {
        public List<string> Messages { get; } = [];

        public Task PublishAsync(
            string channel,
            string message,
            CancellationToken cancellationToken = default)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task PublishAsync<T>(
            string channel,
            T message,
            CancellationToken cancellationToken = default)
            where T : class
        {
            Messages.Add(JsonSerializer.Serialize(message));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDispatcher : IDomainEventDispatcher
    {
        public List<DomainEvent> Events { get; } = [];

        public Task DispatchAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : DomainEvent
        {
            Events.Add(domainEvent);
            return Task.CompletedTask;
        }

        public Task DispatchAsync(
            IEnumerable<DomainEvent> domainEvents,
            CancellationToken cancellationToken = default)
        {
            Events.AddRange(domainEvents);
            return Task.CompletedTask;
        }
    }
}
