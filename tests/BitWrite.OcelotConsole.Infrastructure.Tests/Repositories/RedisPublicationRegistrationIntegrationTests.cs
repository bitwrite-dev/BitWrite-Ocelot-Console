using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public class RedisPublicationRegistrationIntegrationTests : IAsyncLifetime
{
    private readonly IConnectionMultiplexer _redis;
    private readonly EnvironmentName _environment;
    private readonly RedisPublicationRepository _repository;
    private readonly HashSet<EnvironmentName> _environments = [];
    private readonly HashSet<PublicationId> _publications = [];
    private readonly HashSet<SnapshotId> _snapshots = [];
    private readonly IDatabase _database;

    public RedisPublicationRegistrationIntegrationTests()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        _redis = ConnectionMultiplexer.Connect(options);

        for (var attempt = 0; attempt < 200 && !_redis.IsConnected; attempt++)
            Thread.Sleep(50);

        if (!_redis.IsConnected)
            throw new InvalidOperationException("Redis is not reachable at localhost:6379.");

        _database = _redis.GetDatabase();
        _environment = NewEnvironment();
        _repository = new RedisPublicationRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var environment in _environments)
        {
            await _database.KeyDeleteAsync(RedisKeyHelper.IndexPublications(environment));
            await _database.KeyDeleteAsync(RedisKeyHelper.RuntimeCurrent(environment));
            await _database.KeyDeleteAsync(
                RedisKeyHelper.DistributedLock($"activation-results:{environment.Value}"));
        }

        foreach (var snapshot in _snapshots)
        {
            foreach (var environment in _environments)
            {
                await _database.KeyDeleteAsync(
                    RedisKeyHelper.PublicationSnapshotUniqueness(environment, snapshot));
            }
        }

        foreach (var publication in _publications)
            await _database.KeyDeleteAsync(RedisKeyHelper.Publication(publication));

        _redis.Dispose();
    }

    [Fact]
    public async Task ConcurrentDuplicateAttemptsRegisterOnlyOnePublication()
    {
        var snapshotId = Track(SnapshotId.New());
        var first = Track(NewPublication(snapshotId));
        var second = Track(NewPublication(snapshotId));

        var results = await Task.WhenAll(
            _repository.TryAddAsync(first),
            _repository.TryAddAsync(second));

        results.Count(result => result is null).Should().Be(1);
        var winner = results[0] is null ? first.Id : second.Id;
        results.Should().BeEquivalentTo(new PublicationId?[] { null, winner });
        (await _database.StringGetAsync(
                RedisKeyHelper.PublicationSnapshotUniqueness(_environment, snapshotId)))
            .ToString()
            .Should()
            .Be(winner.Value.ToString());
    }

    [Fact]
    public async Task TheSameSnapshotCanBeRegisteredInAnotherEnvironment()
    {
        var snapshotId = Track(SnapshotId.New());
        var first = Track(NewPublication(snapshotId));
        var otherEnvironment = NewEnvironment();
        var otherRepository = new RedisPublicationRepository(
            _redis,
            new FixedEnvironmentContext(otherEnvironment));
        var second = Track(NewPublication(snapshotId, otherEnvironment));

        (await _repository.TryAddAsync(first)).Should().BeNull();
        (await otherRepository.TryAddAsync(second)).Should().BeNull();

        (await _database.StringGetAsync(
                RedisKeyHelper.PublicationSnapshotUniqueness(_environment, snapshotId)))
            .ToString()
            .Should()
            .Be(first.Id.Value.ToString());
        (await _database.StringGetAsync(
                RedisKeyHelper.PublicationSnapshotUniqueness(otherEnvironment, snapshotId)))
            .ToString()
            .Should()
            .Be(second.Id.Value.ToString());
    }

    [Fact]
    public async Task HistoricalDetailsCanBeRemovedWithoutFreeingTheSnapshotAssociation()
    {
        var snapshotId = Track(SnapshotId.New());
        var publication = Track(NewPublication(snapshotId));

        (await _repository.TryAddAsync(publication)).Should().BeNull();
        await _database.KeyDeleteAsync(RedisKeyHelper.Publication(publication.Id));
        await _database.KeyDeleteAsync(RedisKeyHelper.IndexPublications(_environment));

        var retry = Track(NewPublication(snapshotId));
        var existing = await _repository.TryAddAsync(retry);

        existing.Should().Be(publication.Id);
        (await _database.KeyTimeToLiveAsync(
                RedisKeyHelper.PublicationSnapshotUniqueness(_environment, snapshotId)))
            .Should()
            .BeNull("the permanent association has no expiry");
    }

    [Fact]
    public async Task CurrentVersionIsReadableAsADirectPointerAndNeverExpires()
    {
        var currentKey = RedisKeyHelper.RuntimeCurrent(_environment);
        await _database.StringSetAsync(currentKey, "7", TimeSpan.FromMinutes(5));

        (await _repository.GetAllAsync()).Should().BeEmpty();

        var runtime = new RedisRuntimeConfigurationRepository(_redis);
        (await runtime.GetCurrentPublicationAsync(_environment.Value)).Should().BeNull();
        (await _database.KeyTimeToLiveAsync(currentKey)).Should().BeNull();

        var publicationId = Track(PublicationId.New());
        await runtime.SetCurrentPublicationAsync(_environment.Value, publicationId);

        (await runtime.GetCurrentPublicationAsync(_environment.Value)).Should().Be(publicationId);
        (await _database.KeyTimeToLiveAsync(currentKey)).Should().BeNull();
    }

    [Fact]
    public async Task AnInterruptedRegistrationIsRecoveredAndASecondRetryIsNotDuplicated()
    {
        var snapshotId = Track(SnapshotId.New());
        var publicationId = Track(PublicationId.New());
        var uniquenessKey = RedisKeyHelper.PublicationSnapshotUniqueness(_environment, snapshotId);
        var publicationKey = RedisKeyHelper.Publication(publicationId);

        await _database.StringSetAsync(uniquenessKey, publicationId.Value.ToString());
        await _database.HashSetAsync(
            publicationKey,
            [
                new HashEntry("Id", publicationId.Value.ToString()),
                new HashEntry("Environment", _environment.Value),
                new HashEntry("SnapshotId", snapshotId.Value.ToString()),
                new HashEntry("SnapshotVersion", "2"),
                new HashEntry("Status", "Pending"),
            ]);

        var recovered = await _repository.RecoverCurrentAsync(
            publicationId,
            _environment,
            snapshotId);

        recovered.Outcome.Should().Be(PublicationRegistrationOutcome.Recovered);
        (await _database.StringGetAsync(RedisKeyHelper.RuntimeCurrent(_environment)))
            .ToString()
            .Should()
            .Be(publicationId.Value.ToString());
        (await _database.HashGetAsync(publicationKey, "Status")).ToString().Should().Be("Published");
        (await _database.KeyTimeToLiveAsync(RedisKeyHelper.RuntimeCurrent(_environment)))
            .Should()
            .BeNull();

        var retry = await _repository.RecoverCurrentAsync(
            publicationId,
            _environment,
            snapshotId);

        retry.Outcome.Should().Be(PublicationRegistrationOutcome.Conflict);
        (await _repository.GetAllAsync()).Should().BeEmpty(
            "recovery does not invent an index entry or a second Publication");
    }

    [Fact]
    public async Task AnExpiredOwnerCannotCommitAfterANewOwnerAcquiresTheEnvironmentLock()
    {
        var snapshotId = Track(SnapshotId.New());
        var publication = Track(NewPublication(snapshotId));
        (await _repository.RegisterCurrentAsync(publication)).Outcome
            .Should().Be(PublicationRegistrationOutcome.Registered);

        var gatewayId = GatewayId.New();
        var resource = $"activation-results:{_environment.Value}";
        var lockKey = RedisKeyHelper.DistributedLock(resource);
        var locks = new RedisDistributedLock(
            _redis,
            NullLogger<RedisDistributedLock>.Instance);

        var workerA = await locks.AcquireAsync(
            resource,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(1));
        workerA.Success.Should().BeTrue();

        var stale = await _repository.GetAsync(publication.Id);
        stale!.RecordGatewayActivationFailed(gatewayId, "stale result");

        await _database.KeyDeleteAsync(lockKey);

        var workerB = await locks.AcquireAsync(
            resource,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(1));
        workerB.Success.Should().BeTrue();
        workerB.LockId.Should().NotBe(workerA.LockId);

        var current = await _repository.GetAsync(publication.Id);
        current!.RecordGatewayActivationSucceeded(gatewayId);
        (await _repository.UpdateIfLockOwnedAsync(
            current,
            lockKey,
            workerB.LockId!)).Should().BeTrue();

        (await _repository.UpdateIfLockOwnedAsync(
            stale,
            lockKey,
            workerA.LockId!)).Should().BeFalse(
                "the expired owner is fenced out at the state-mutation boundary");

        var reloaded = await _repository.GetAsync(publication.Id);
        reloaded!.GatewayStates[gatewayId].Status.Should().Be("Healthy");

        await locks.ReleaseAsync(resource, workerA.LockId!);
        (await _database.StringGetAsync(lockKey)).ToString()
            .Should().Be(workerB.LockId);

        await locks.ReleaseAsync(resource, workerB.LockId!);
    }

    [Fact]
    public async Task ConcurrentCurrentVersionSelectionsCannotBothCommit()
    {
        var runtime = new RedisRuntimeConfigurationRepository(_redis);
        var original = Track(PublicationId.New());
        var first = Track(PublicationId.New());
        var second = Track(PublicationId.New());
        await runtime.SetCurrentPublicationAsync(_environment.Value, original);

        var results = await Task.WhenAll(
            runtime.TrySelectCurrentPublicationAsync(_environment.Value, original, first),
            runtime.TrySelectCurrentPublicationAsync(_environment.Value, original, second));

        results.Should().ContainSingle(result => result == CurrentPublicationSelection.Selected);
        results.Should().ContainSingle(result => result == CurrentPublicationSelection.Conflict);
        var current = await runtime.GetCurrentPublicationAsync(_environment.Value);
        current.Should().BeOneOf(first, second);

        var stale = await runtime.TrySelectCurrentPublicationAsync(
            _environment.Value,
            original,
            current == first ? second : first);
        stale.Should().Be(CurrentPublicationSelection.Conflict);
        (await runtime.GetCurrentPublicationAsync(_environment.Value)).Should().Be(current);
    }

    [Fact]
    public async Task RegisteringCurrentIsAtomicAndRepeatedRegistrationConflicts()
    {
        var snapshotId = Track(SnapshotId.New());
        var publication = Track(NewPublication(snapshotId));

        var registered = await _repository.RegisterCurrentAsync(publication);

        registered.Outcome.Should().Be(PublicationRegistrationOutcome.Registered);
        (await _database.StringGetAsync(RedisKeyHelper.RuntimeCurrent(_environment)))
            .ToString()
            .Should()
            .Be(publication.Id.Value.ToString());
        (await _database.HashGetAsync(
                RedisKeyHelper.Publication(publication.Id), "Status"))
            .ToString()
            .Should()
            .Be("Published");

        var duplicate = Track(NewPublication(snapshotId));
        var conflict = await _repository.RegisterCurrentAsync(duplicate);

        conflict.Outcome.Should().Be(PublicationRegistrationOutcome.Conflict);
        conflict.PublicationId.Should().Be(publication.Id);
    }

    private EnvironmentName NewEnvironment()
    {
        var environment = EnvironmentName.From($"pe0506review{Guid.NewGuid():N}");
        _environments.Add(environment);
        return environment;
    }

    private Publication NewPublication(
        SnapshotId snapshotId,
        EnvironmentName? environment = null)
    {
        var publication = Publication.Start(
            environment ?? _environment,
            snapshotId,
            SnapshotVersion.From(2),
            "review");
        publication.Complete();
        return publication;
    }

    private SnapshotId Track(SnapshotId snapshotId)
    {
        _snapshots.Add(snapshotId);
        return snapshotId;
    }

    private PublicationId Track(PublicationId publicationId)
    {
        _publications.Add(publicationId);
        return publicationId;
    }

    private Publication Track(Publication publication)
    {
        _publications.Add(publication.Id);
        return publication;
    }
}
