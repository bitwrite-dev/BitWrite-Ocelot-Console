using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Services;

public class GatewayActivationProcessorTests
{
    private static readonly EnvironmentName Environment = EnvironmentName.From("development");
    private static readonly GatewayId GatewayId =
        GatewayId.From("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

    private readonly Mock<IDatabase> _database = new();
    private readonly Mock<IPublicationRepository> _publications = new();
    private readonly Mock<IDistributedLock> _lock = new();
    private readonly List<RedisValue> _processing = [];
    private readonly Queue<RedisValue> _queued = [];
    private readonly List<RedisValue> _deadLetters = [];
    private readonly List<RedisValue> _movedToStaging = [];

    public GatewayActivationProcessorTests()
    {
        _publications.Setup(repository => repository.UpdateIfLockOwnedAsync(
                It.IsAny<Publication>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _lock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, "lock-id", null));
        _lock.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private static RedisKey ResultsKey => RedisKeyHelper.GatewayActivationResults(Environment);
    private static RedisKey ProcessingKey => RedisKeyHelper.GatewayActivationProcessing(Environment);
    private static RedisKey DeadLetterKey => RedisKeyHelper.GatewayActivationDeadLetter(Environment);

    [Fact]
    public async Task AFailedActivationResultDoesNotChangeAnAlreadyPublishedPublication()
    {
        var publication = PublishedPublication();
        _publications.Setup(repository => repository.GetAsync(publication.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(publication);
        Queue(Result(publication, success: false, snapshotId: publication.SnapshotId.Value.ToString()));

        await Processor().ProcessActivationResultsAsync(CancellationToken.None);

        publication.Status.Value.Should().Be("Published");
        publication.GatewayStates[GatewayId].Status.Should().Be("Failed");
        _processing.Should().BeEmpty();
        _deadLetters.Should().BeEmpty();
    }

    [Fact]
    public async Task AClaimedResultSurvivesACrashAndIsProcessedIdempotentlyOnRetry()
    {
        var publication = PublishedPublication();
        var updates = 0;
        _publications.Setup(repository => repository.GetAsync(publication.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(publication);
        _publications.Setup(repository => repository.UpdateIfLockOwnedAsync(
                publication,
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                updates++;
                return updates == 1
                    ? Task.FromException<bool>(new RedisConnectionException(
                        ConnectionFailureType.UnableToConnect, "temporary"))
                    : Task.FromResult(true);
            });
        Queue(Result(publication, success: true, snapshotId: publication.SnapshotId.Value.ToString()));

        var processor = Processor();
        await processor.ProcessActivationResultsAsync(CancellationToken.None);

        _processing.Should().ContainSingle();
        publication.GatewayStates[GatewayId].Status.Should().Be("Healthy");

        await processor.ProcessActivationResultsAsync(CancellationToken.None);

        updates.Should().Be(2);
        _processing.Should().BeEmpty();
        publication.GatewayStates[GatewayId].Status.Should().Be("Healthy");
    }

    [Fact]
    public async Task AResultThatNamesTheWrongSnapshotIsNotAppliedToThePublication()
    {
        var publication = PublishedPublication();
        _publications.Setup(repository => repository.GetAsync(publication.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(publication);
        Queue(Result(publication, success: true, snapshotId: SnapshotId.New().Value.ToString()));

        await Processor().ProcessActivationResultsAsync(CancellationToken.None);

        publication.GatewayStates.Should().BeEmpty();
        _publications.Verify(
            repository => repository.UpdateIfLockOwnedAsync(
                It.IsAny<Publication>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        _processing.Should().BeEmpty();
        _deadLetters.Should().ContainSingle();
    }

    [Fact]
    public async Task LostLockOwnershipStopsTheBatchWithoutRemovingTheClaimedResult()
    {
        var publication = PublishedPublication();
        _publications.Setup(repository => repository.GetAsync(
                publication.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(publication);
        _publications.Setup(repository => repository.UpdateIfLockOwnedAsync(
                It.IsAny<Publication>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Queue(Result(publication, success: true, snapshotId: publication.SnapshotId.Value.ToString()));

        await Processor().ProcessActivationResultsAsync(CancellationToken.None);

        _processing.Should().ContainSingle(
            "the result stays durable for the next owner");
        _deadLetters.Should().BeEmpty();
        _publications.Verify(repository => repository.UpdateIfLockOwnedAsync(
            It.IsAny<Publication>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AResultForAnotherEnvironmentIsMovedToThatEnvironmentNotDeadLettered()
    {
        var publication = PublishedPublication();
        _publications.Setup(repository => repository.GetAsync(publication.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(publication);
        var result = Result(
            publication,
            success: true,
            snapshotId: publication.SnapshotId.Value.ToString(),
            environment: "staging");
        Queue(result);

        await Processor().ProcessActivationResultsAsync(CancellationToken.None);

        _processing.Should().BeEmpty();
        _deadLetters.Should().BeEmpty();
        _movedToStaging.Should().ContainSingle(value => value.ToString() == result);
        _publications.Verify(
            repository => repository.UpdateAsync(It.IsAny<Publication>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task AnotherWorkersEnvironmentLockPreventsClaimingResults()
    {
        _lock.Setup(lockService => lockService.AcquireAsync(
                "activation-results:development",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(false, null, "busy"));
        var publication = PublishedPublication();
        Queue(Result(publication, success: true, snapshotId: publication.SnapshotId.Value.ToString()));

        await Processor().ProcessActivationResultsAsync(CancellationToken.None);

        _processing.Should().BeEmpty();
        _queued.Should().ContainSingle();
        _lock.Verify(lockService => lockService.AcquireAsync(
            "activation-results:development",
            It.IsAny<TimeSpan>(),
            It.IsAny<TimeSpan?>(),
            It.IsAny<TimeSpan?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private GatewayActivationProcessor Processor()
    {
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(repository => repository.GetAsync(
                GatewayId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway.Register(
                "test-gateway",
                null,
                Environment,
                id: GatewayId));
        gateways.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var runtimeInstances = new Mock<IRuntimeInstanceRepository>();
        runtimeInstances.Setup(repository => repository.GetAsync(
                It.IsAny<GatewayId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance.RuntimeInstance?)null);
        var progress = new Mock<IPublicationProgressRepository>();
        progress.Setup(repository => repository.SetProgressIfLockOwnedAsync(
                It.IsAny<PublicationId>(),
                It.IsAny<PublicationProgressData>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var services = new ServiceCollection();
        services.AddSingleton(_publications.Object);
        services.AddSingleton(gateways.Object);
        services.AddSingleton(runtimeInstances.Object);
        services.AddSingleton(Mock.Of<IDomainEventDispatcher>());
        services.AddSingleton(progress.Object);
        services.AddSingleton(_lock.Object);
        services.AddSingleton<IEnvironmentContext>(new FixedEnvironmentContext(Environment));

        var provider = services.BuildServiceProvider();
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_database.Object);

        ConfigureLists();

        return new GatewayActivationProcessor(
            provider.GetRequiredService<IServiceScopeFactory>(),
            multiplexer.Object,
            NullLogger<GatewayActivationProcessor>.Instance);
    }

    private static RedisKey LockKey =>
        RedisKeyHelper.DistributedLock($"activation-results:{Environment.Value}");

    private void ConfigureLists()
    {
        _database.Setup(database => database.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.Is<RedisKey[]>(keys =>
                    keys.Length == 3 &&
                    keys[0] == ResultsKey &&
                    keys[1] == ProcessingKey &&
                    keys[2] == LockKey),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(() =>
            {
                if (_queued.Count == 0)
                    return RedisResult.Create(RedisValue.Null);

                var value = _queued.Dequeue();
                _processing.Add(value);
                return RedisResult.Create(value);
            });

        _database.Setup(database => database.ListRangeAsync(
                ProcessingKey,
                0,
                -1,
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(() => _processing.ToArray());

        _database.Setup(database => database.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.Is<RedisKey[]>(keys =>
                    keys[0] == LockKey &&
                    keys[1] == ProcessingKey),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync((string _, RedisKey[] _, RedisValue[] values, CommandFlags _) =>
            {
                _processing.Remove(values[1]);
                return RedisResult.Create((RedisValue)1);
            });

        _database.Setup(database => database.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.Is<RedisKey[]>(keys =>
                    keys.Length == 3 &&
                    keys[0] == LockKey &&
                    keys[1] == ProcessingKey &&
                    keys[2] == RedisKeyHelper.GatewayActivationResults(
                        EnvironmentName.From("staging"))),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync((string _, RedisKey[] _, RedisValue[] values, CommandFlags _) =>
            {
                _processing.Remove(values[1]);
                _movedToStaging.Add(values[1]);
                return RedisResult.Create((RedisValue)1);
            });

        _database.Setup(database => database.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.Is<RedisKey[]>(keys =>
                    keys.Length == 3 &&
                    keys[0] == LockKey &&
                    keys[1] == DeadLetterKey &&
                    keys[2] == ProcessingKey),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync((string _, RedisKey[] _, RedisValue[] values, CommandFlags _) =>
            {
                _processing.Remove(values[1]);
                _deadLetters.Add(values[1]);
                return RedisResult.Create((RedisValue)1);
            });
    }

    private void Queue(string result) => _queued.Enqueue(result);

    private static Publication PublishedPublication()
    {
        var publication = Publication.Start(
            Environment,
            SnapshotId.New(),
            SnapshotVersion.From(2),
            "dashboard");
        publication.Complete();
        publication.ClearDomainEvents();
        return publication;
    }

    private static string Result(
        Publication publication,
        bool success,
        string snapshotId,
        string environment = "development") =>
        JsonSerializer.Serialize(new
        {
            GatewayId = GatewayId.Value.ToString(),
            EnvironmentId = environment,
            SnapshotId = snapshotId,
            PublicationId = publication.Id.Value.ToString(),
            Version = publication.SnapshotVersion.Value.ToString(),
            Success = success,
            Error = success ? (string?)null : "activation failed",
            Timestamp = DateTimeOffset.UtcNow,
        });
}
