using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Services;

public sealed class GatewayActivationProcessorRedisIntegrationTests : IAsyncLifetime
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IDatabase _database;
    private readonly EnvironmentName _environment =
        EnvironmentName.From($"pe0508results{Guid.NewGuid():N}");

    public GatewayActivationProcessorRedisIntegrationTests()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        _redis = ConnectionMultiplexer.Connect(options);

        for (var attempt = 0; attempt < 200 && !_redis.IsConnected; attempt++)
            Thread.Sleep(50);

        if (!_redis.IsConnected)
            throw new InvalidOperationException("Redis is not reachable at localhost:6379.");

        _database = _redis.GetDatabase();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _database.KeyDeleteAsync(
        [
            (RedisKey)RedisKeyHelper.GatewayActivationResults(_environment),
            (RedisKey)RedisKeyHelper.GatewayActivationProcessing(_environment),
            (RedisKey)RedisKeyHelper.GatewayActivationDeadLetter(_environment),
            (RedisKey)RedisKeyHelper.DistributedLock($"activation-results:{_environment.Value}"),
        ]);
        _redis.Dispose();
    }

    [Fact]
    public async Task AClaimedResultSurvivesACrashAndDuplicateRetryIsIdempotent()
    {
        var gatewayId = GatewayId.New();
        var publication = Publication.Start(
            _environment,
            SnapshotId.New(),
            SnapshotVersion.From(2),
            "dashboard");
        publication.Complete();
        publication.ClearDomainEvents();

        var recoveredPublication = Publication.Reconstitute(
            publication.Id,
            publication.SnapshotVersion,
            publication.InitiatedBy,
            publication.StartedAt,
            environment: _environment,
            snapshotId: publication.SnapshotId,
            status: PublicationStatus.Published);
        var claimed = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var holdTerminatedWorker = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var publications = new Mock<IPublicationRepository>();
        publications.Setup(repository => repository.GetAsync(
                publication.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => reads++ == 0 ? publication : recoveredPublication);
        publications.Setup(repository => repository.UpdateIfLockOwnedAsync(
                It.IsAny<Publication>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns((Publication _, string _, string _, CancellationToken _) =>
            {
                if (!claimed.Task.IsCompleted)
                {
                    claimed.TrySetResult(true);
                    return holdTerminatedWorker.Task;
                }

                return Task.FromResult(true);
            });

        var progress = new Mock<IPublicationProgressRepository>();
        progress.Setup(repository => repository.SetProgressIfLockOwnedAsync(
                It.IsAny<PublicationId>(),
                It.IsAny<PublicationProgressData>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(repository => repository.GetAsync(
                gatewayId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway.Register(
                "test-gateway",
                null,
                _environment,
                id: gatewayId));
        gateways.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var runtimeInstances = new Mock<IRuntimeInstanceRepository>();
        runtimeInstances.Setup(repository => repository.GetAsync(
                It.IsAny<GatewayId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance.RuntimeInstance?)null);

        var services = new ServiceCollection();
        services.AddSingleton(publications.Object);
        services.AddSingleton(gateways.Object);
        services.AddSingleton(runtimeInstances.Object);
        services.AddSingleton(Mock.Of<IDomainEventDispatcher>());
        services.AddSingleton(progress.Object);
        services.AddSingleton<IEnvironmentContext>(new FixedEnvironmentContext(_environment));
        var recordingLock = new RecordingLock(
            new RedisDistributedLock(_redis, NullLogger<RedisDistributedLock>.Instance));
        services.AddSingleton<IDistributedLock>(recordingLock);

        using var provider = services.BuildServiceProvider();
        var processorA = new GatewayActivationProcessor(
            provider.GetRequiredService<IServiceScopeFactory>(),
            _redis,
            NullLogger<GatewayActivationProcessor>.Instance);
        var processorB = new GatewayActivationProcessor(
            provider.GetRequiredService<IServiceScopeFactory>(),
            _redis,
            NullLogger<GatewayActivationProcessor>.Instance);

        var result = JsonSerializer.Serialize(new
        {
            GatewayId = gatewayId.Value.ToString(),
            EnvironmentId = _environment.Value,
            SnapshotId = publication.SnapshotId.Value.ToString(),
            PublicationId = publication.Id.Value.ToString(),
            Version = publication.SnapshotVersion.Value.ToString(),
            Success = true,
            Timestamp = DateTimeOffset.UtcNow,
        });

        await _database.ListRightPushAsync(
            RedisKeyHelper.GatewayActivationResults(_environment),
            result);

        var terminatedWorker = processorA.ProcessActivationResultsAsync(CancellationToken.None);
        await claimed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        (await _database.ListRangeAsync(
                RedisKeyHelper.GatewayActivationProcessing(_environment)))
            .Should()
            .ContainSingle();

        await _database.KeyDeleteAsync(
            RedisKeyHelper.DistributedLock($"activation-results:{_environment.Value}"));

        await processorB.ProcessActivationResultsAsync(CancellationToken.None);

        (await _database.ListRangeAsync(
                RedisKeyHelper.GatewayActivationProcessing(_environment)))
            .Should()
            .BeEmpty();
        (await _database.ListRangeAsync(
                RedisKeyHelper.GatewayActivationDeadLetter(_environment)))
            .Should()
            .BeEmpty();
        recoveredPublication.GatewayStates[gatewayId].Status.Should().Be("Healthy");
        recoveredPublication.DomainEvents.Should().BeEmpty();

        terminatedWorker.IsCompleted.Should().BeFalse(
            "the terminated worker is suspended at its commit boundary and never resumes");
        recordingLock.Acquisitions.Should().HaveCount(2);
        recordingLock.Releases.Should().ContainSingle()
            .Which.Should().Be(recordingLock.Acquisitions[1],
                "only the new owner releases its lock");

        await _database.ListRightPushAsync(
            RedisKeyHelper.GatewayActivationResults(_environment),
            result);
        await processorB.ProcessActivationResultsAsync(CancellationToken.None);

        recoveredPublication.GatewayStates[gatewayId].Status.Should().Be("Healthy");
        recoveredPublication.DomainEvents.Should().BeEmpty(
            "a duplicate result is idempotent");
        recordingLock.Releases.Should().HaveCount(2).And.NotContain(
            recordingLock.Acquisitions[0],
            "the terminated owner never releases a lock");
    }

    private sealed class RecordingLock(RedisDistributedLock inner) : IDistributedLock
    {
        public List<string> Acquisitions { get; } = [];
        public List<string> Releases { get; } = [];

        public async Task<LockResult> AcquireAsync(
            string resource,
            TimeSpan expiry,
            TimeSpan? waitTimeout = null,
            TimeSpan? retryInterval = null,
            CancellationToken cancellationToken = default)
        {
            var result = await inner.AcquireAsync(
                resource,
                expiry,
                waitTimeout,
                retryInterval,
                cancellationToken);

            if (result.LockId is not null)
                Acquisitions.Add(result.LockId);

            return result;
        }

        public Task ReleaseAsync(
            string resource,
            string lockId,
            CancellationToken cancellationToken = default)
        {
            Releases.Add(lockId);
            return inner.ReleaseAsync(resource, lockId, cancellationToken);
        }
    }
}
