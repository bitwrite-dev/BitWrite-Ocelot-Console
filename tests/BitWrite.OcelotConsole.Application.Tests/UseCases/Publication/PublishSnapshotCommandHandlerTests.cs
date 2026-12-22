using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using FluentAssertions;
using Moq;
using StackExchange.Redis;
using Xunit;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;

namespace BitWrite.OcelotConsole.Application.Tests.Publishing;

public class PublishSnapshotCommandHandlerTests
{
    private readonly Mock<ISnapshotRepository> _snapshots = new();
    private readonly Mock<IPublicationRepository> _publications = new();
    private readonly Mock<IGatewayRepository> _gateways = new();
    private readonly Mock<IDatabase> _database = new();
    private readonly RecordingPublisher _publisher = new();
    private readonly RecordingDispatcher _dispatcher = new();

    [Fact]
    public async Task PublicationIsEnvironmentWideAndDoesNotConsultGatewayInventory()
    {
        var environment = EnvironmentName.From("production");
        var verifier = new IntegrityVerifier();
        const string content = """{"GlobalConfiguration":{},"Routes":[]}""";
        var snapshot = Snapshot.Create(
            content,
            verifier.ComputeHash(content),
            SnapshotVersion.From(2),
            "dashboard");
        _snapshots.Setup(repository => repository.GetAsync(SnapshotVersion.From(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);
        _snapshots.Setup(repository => repository.UpdateMetadataAsync(
                snapshot,
                It.IsAny<long>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _publications.Setup(repository => repository.RegisterCurrentAsync(
                It.IsAny<DomainPublication>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Registered));
        _publications.Setup(repository => repository.UpdateAsync(
                It.IsAny<DomainPublication>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _database.Setup(database => database.StringSetAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<RedisValue>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<bool>(),
                It.IsAny<When>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_database.Object);

        var distributedLock = new Mock<IDistributedLock>();
        distributedLock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, null, null));

        var handler = new PublishSnapshotCommandHandler(
            _snapshots.Object,
            _publications.Object,
            _gateways.Object,
            verifier,
            distributedLock.Object,
            _publisher,
            _dispatcher,
            multiplexer.Object);

        var publicationId = await handler.HandleAsync(
            new PublishSnapshotCommand("2", "dashboard", environment));

        _gateways.Verify(repository => repository.GetAllAsync(
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.RegisterCurrentAsync(
            It.Is<DomainPublication>(publication =>
                publication.Environment == environment &&
                publication.SnapshotId == snapshot.Id &&
                publication.SnapshotVersion == SnapshotVersion.From(2) &&
                publication.Status.Value == "Published"),
            It.IsAny<CancellationToken>()), Times.Once);
        _publisher.Messages.Should().ContainSingle(message =>
            message.Contains(publicationId.Value.ToString(), StringComparison.Ordinal) &&
            message.Contains(snapshot.Id.Value.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task RollbackSelectsAnOlderExistingPublicationAsCurrentVersionWithoutCreatingAnother()
    {
        var environment = EnvironmentName.From("production");
        var verifier = new IntegrityVerifier();
        const string content = """{"GlobalConfiguration":{},"Routes":[]}""";
        var artifacts = SnapshotArtifactFactory.Create(
            content,
            PluginExecutionPlan.Create(
                PluginExecutionPlan.CurrentContractVersion,
                "gateway-deployment-1",
                [],
                []),
            new SnapshotManifestContext("1", "dashboard"));
        var target = Snapshot.Create(
            content,
            verifier.ComputeHash(content),
            SnapshotVersion.From(2),
            "dashboard",
            artifacts: artifacts);
        var older = DomainPublication.Start(
            environment,
            target.Id,
            target.Version,
            "dashboard");
        older.Complete();
        var newer = DomainPublication.Start(
            environment,
            SnapshotId.New(),
            SnapshotVersion.From(3),
            "dashboard");
        newer.Complete();

        _snapshots.Setup(repository => repository.GetAsync(target.Version, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _publications.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([newer, older]);
        var runtime = new Mock<IRuntimeConfigurationRepository>();
        runtime.Setup(repository => repository.GetCurrentPublicationAsync(
                environment.Value,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(newer.Id);
        runtime.Setup(repository => repository.TrySelectCurrentPublicationAsync(
                environment.Value,
                newer.Id,
                older.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CurrentPublicationSelection.Selected);
        var distributedLock = new Mock<IDistributedLock>();
        distributedLock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, null, null));

        var handler = new RollbackSnapshotCommandHandler(
            _snapshots.Object,
            _publications.Object,
            verifier,
            distributedLock.Object,
            _publisher,
            _dispatcher,
            runtime.Object);

        var selected = await handler.HandleAsync(
            new RollbackSnapshotCommand("2", "dashboard", environment, Reason: "restore"));

        selected.Should().Be(older.Id);
        runtime.Verify(repository => repository.TrySelectCurrentPublicationAsync(
            environment.Value,
            newer.Id,
            older.Id,
            It.IsAny<CancellationToken>()), Times.Once);
        _snapshots.Verify(repository => repository.UpdateAsync(
            It.IsAny<Snapshot>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _publications.Verify(repository => repository.TryAddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AnInterruptedRegistrationIsCompletedByRetryingTheSamePublication()
    {
        var environment = EnvironmentName.From("production");
        var verifier = new IntegrityVerifier();
        const string content = """{"GlobalConfiguration":{},"Routes":[]}""";
        var snapshot = Snapshot.Create(
            content,
            verifier.ComputeHash(content),
            SnapshotVersion.From(2),
            "dashboard");
        var existing = PublicationId.New();

        _snapshots.Setup(repository => repository.GetAsync(SnapshotVersion.From(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);
        _snapshots.Setup(repository => repository.UpdateMetadataAsync(
                snapshot,
                It.IsAny<long>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _publications.Setup(repository => repository.RegisterCurrentAsync(
                It.IsAny<DomainPublication>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                existing));
        _publications.Setup(repository => repository.RecoverCurrentAsync(
                existing,
                environment,
                snapshot.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Recovered,
                existing));

        var distributedLock = new Mock<IDistributedLock>();
        distributedLock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, null, null));

        var handler = new PublishSnapshotCommandHandler(
            _snapshots.Object,
            _publications.Object,
            _gateways.Object,
            verifier,
            distributedLock.Object,
            _publisher,
            _dispatcher,
            Mock.Of<IConnectionMultiplexer>());

        var publicationId = await handler.HandleAsync(
            new PublishSnapshotCommand("2", "dashboard", environment));

        publicationId.Should().Be(existing);
        _publications.Verify(repository => repository.RegisterCurrentAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Once);
        _publications.Verify(repository => repository.RecoverCurrentAsync(
            existing,
            environment,
            snapshot.Id,
            It.IsAny<CancellationToken>()), Times.Once);
        _publications.Verify(repository => repository.TryAddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ADuplicateThatIsAlreadyCurrentIsRejectedRatherThanRegisteredAgain()
    {
        var environment = EnvironmentName.From("production");
        var verifier = new IntegrityVerifier();
        const string content = """{"GlobalConfiguration":{},"Routes":[]}""";
        var snapshot = Snapshot.Create(
            content,
            verifier.ComputeHash(content),
            SnapshotVersion.From(2),
            "dashboard");
        var existing = PublicationId.New();

        _snapshots.Setup(repository => repository.GetAsync(SnapshotVersion.From(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);
        _publications.Setup(repository => repository.RegisterCurrentAsync(
                It.IsAny<DomainPublication>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                existing));
        _publications.Setup(repository => repository.RecoverCurrentAsync(
                existing,
                environment,
                snapshot.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                existing,
                "The Publication is already CurrentVersion."));

        var distributedLock = new Mock<IDistributedLock>();
        distributedLock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, null, null));

        var handler = new PublishSnapshotCommandHandler(
            _snapshots.Object,
            _publications.Object,
            _gateways.Object,
            verifier,
            distributedLock.Object,
            _publisher,
            _dispatcher,
            Mock.Of<IConnectionMultiplexer>());

        var act = () => handler.HandleAsync(
            new PublishSnapshotCommand("2", "dashboard", environment));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain(existing.Value.ToString());
        _publications.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPublication>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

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
        public Task DispatchAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : DomainEvent =>
            Task.CompletedTask;

        public Task DispatchAsync(
            IEnumerable<DomainEvent> domainEvents,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
