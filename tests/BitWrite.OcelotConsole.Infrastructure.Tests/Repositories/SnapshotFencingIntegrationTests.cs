using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Xunit;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public sealed class SnapshotFencingIntegrationTests : IAsyncLifetime
{
    private const string FirstToken = "epoch:1:first";
    private const string SecondToken = "epoch:1:second";
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly EnvironmentName _environment = EnvironmentName.From($"pe0602snap{Guid.NewGuid():N}");
    private readonly string _firstPluginId = $"plugin-a-{Guid.NewGuid():N}";
    private readonly string _secondPluginId = $"plugin-z-{Guid.NewGuid():N}";
    private readonly SnapshotVersion _version = SnapshotVersion.From(Random.Shared.Next(1, int.MaxValue));
    private readonly SnapshotVersion _cloneVersion;
    private readonly RedisSnapshotRepository _repository;
    private readonly IDatabase _database;

    public SnapshotFencingIntegrationTests()
    {
        _cloneVersion = SnapshotVersion.From(_version.Value + 1);
        _database = _redis.GetDatabase();
        _repository = new RedisSnapshotRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
    }

    public async Task InitializeAsync()
    {
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), "1");
        foreach (var pluginId in new[] { _firstPluginId, _secondPluginId })
        {
            await _database.HashSetAsync(
                RedisKeyHelper.Plugin(PluginId.From(pluginId)),
                [
                    new HashEntry("RegistrationIncarnation", "1"),
                    new HashEntry("RegistrationRevision", "1"),
                ]);
        }

        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_firstPluginId}"),
            FirstToken,
            TimeSpan.FromMinutes(1));
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_secondPluginId}"),
            SecondToken,
            TimeSpan.FromMinutes(1));
    }

    public async Task DisposeAsync()
    {
        var keys = new List<RedisKey>
        {
            RedisKeyHelper.Snapshot(_version, _environment),
            RedisKeyHelper.Snapshot(_cloneVersion, _environment),
            RedisKeyHelper.IndexSnapshots(_environment),
            RedisKeyHelper.ConfigurationRevision(_environment),
        };
        foreach (var pluginId in new[] { _firstPluginId, _secondPluginId })
        {
            keys.Add(RedisKeyHelper.Plugin(PluginId.From(pluginId)));
            keys.Add(RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}"));
            keys.Add($"{RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}")}:fence");
        }

        await _database.KeyDeleteAsync(keys.ToArray());
        _redis.Dispose();
    }

    [Fact]
    public async Task ValidMultiPluginFencePersistsDocumentAndIndexAtomically()
    {
        await _repository.AddFencedAsync(NewSnapshot(), Fence());

        (await _repository.GetAsync(_version)).Should().NotBeNull();
        (await _database.SortedSetScoreAsync(
            RedisKeyHelper.IndexSnapshots(_environment), _version.Value.ToString()))
            .Should().Be(_version.Value);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    [Fact]
    public async Task StaleTokenForAnyPluginRejectsWithoutDocumentOrIndexMutation()
    {
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_secondPluginId}"),
            "epoch:2:new-owner");

        var act = () => _repository.AddFencedAsync(NewSnapshot(), Fence());

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedIncarnationRejectsWithoutMutation()
    {
        var act = () => _repository.AddFencedAsync(
            NewSnapshot(),
            Fence(secondIncarnation: 2));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedRegistrationRevisionRejectsWithoutMutation()
    {
        var act = () => _repository.AddFencedAsync(
            NewSnapshot(),
            Fence(secondRegistrationRevision: 2));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedConfigurationRevisionRejectsWithoutMutation()
    {
        var act = () => _repository.AddFencedAsync(
            NewSnapshot(),
            Fence(expectedConfigurationRevision: 2));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task NonCanonicalConfigurationRevisionRejectsWithoutMutation()
    {
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), "01");

        var act = () => _repository.AddFencedAsync(NewSnapshot(), Fence());

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
        (await _repository.GetAsync(_version)).Should().BeNull();
        (await _database.SortedSetScoreAsync(
            RedisKeyHelper.IndexSnapshots(_environment), _version.Value.ToString()))
            .Should().BeNull();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("01");
    }

    [Fact]
    public async Task InvalidRegistrationKeyTypeRejectsWithoutMutation()
    {
        var registrationKey = RedisKeyHelper.Plugin(PluginId.From(_secondPluginId));
        await _database.KeyDeleteAsync(registrationKey);
        await _database.StringSetAsync(registrationKey, "not-a-registration-hash");

        var act = () => _repository.AddFencedAsync(NewSnapshot(), Fence());

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("SNAPSHOT_INVALID_STATE");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MetadataUpdateChangesOnlyStatusAndPreservesArtifacts()
    {
        var snapshot = SnapshotWithArtifacts();
        await _repository.AddFencedAsync(snapshot, Fence());
        var loaded = await _repository.GetAsync(_version);
        var expectedMetadataRevision = loaded!.MetadataRevision;
        var expectedStatus = loaded.Status.Value;
        var expectedArtifactHash = loaded.Artifacts!.AggregateHash.Value;
        loaded.Publish();

        var updated = await _repository.UpdateMetadataAsync(
            loaded,
            expectedMetadataRevision,
            expectedStatus,
            expectedArtifactHash);

        updated.Should().BeTrue();
        var reloaded = await _repository.GetAsync(_version);
        reloaded!.Status.Value.Should().Be("Published");
        reloaded.MetadataRevision.Should().Be(expectedMetadataRevision + 1);
        reloaded.Artifacts!.AggregateHash.Value.Should().Be(expectedArtifactHash);
        reloaded.Artifacts.OcelotJson.Content.Should().Be(snapshot.Artifacts!.OcelotJson.Content);
        reloaded.Artifacts.ExtensionsJson.Content.Should().Be(snapshot.Artifacts.ExtensionsJson.Content);
        reloaded.Artifacts.ManifestJson.Content.Should().Be(snapshot.Artifacts.ManifestJson.Content);
    }

    [Fact]
    public async Task StaleMetadataRevisionIsRejectedWithoutMutation()
    {
        var snapshot = SnapshotWithArtifacts();
        await _repository.AddFencedAsync(snapshot, Fence());
        var loaded = await _repository.GetAsync(_version);
        var expectedMetadataRevision = loaded!.MetadataRevision;
        var expectedStatus = loaded.Status.Value;
        var expectedArtifactHash = loaded.Artifacts!.AggregateHash.Value;
        loaded.Publish();
        (await _repository.UpdateMetadataAsync(
            loaded,
            expectedMetadataRevision,
            expectedStatus,
            expectedArtifactHash)).Should().BeTrue();

        var stale = await _repository.GetAsync(_version);
        stale!.Archive();
        var updated = await _repository.UpdateMetadataAsync(
            stale,
            expectedMetadataRevision,
            expectedStatus,
            expectedArtifactHash);

        updated.Should().BeFalse();
        var reloaded = await _repository.GetAsync(_version);
        reloaded!.Status.Value.Should().Be("Published");
        reloaded.MetadataRevision.Should().Be(expectedMetadataRevision + 1);
        reloaded.Artifacts!.AggregateHash.Value.Should().Be(expectedArtifactHash);
    }

    private DomainSnapshot SnapshotWithArtifacts() =>
        DomainSnapshot.Create(
            "{}",
            ConfigurationHash.FromString(new string('a', 64)),
            _version,
            "tester",
            artifacts: SnapshotArtifactSet.Create(
                1,
                "{}",
                """{"extensions":true}""",
                """{"manifest":true}"""));

    [Fact]
    public async Task ConcurrentPluginMutationRejectsTheStaleSnapshotWriter()
    {
        var pluginId = PluginId.From(_firstPluginId);
        var pluginRepository = new RedisPluginRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
        await _database.KeyDeleteAsync(RedisKeyHelper.Plugin(pluginId));
        await pluginRepository.AddAsync(ValidPlugin(_firstPluginId));

        var configuration = new Mock<IConfiguration>();
        configuration.Setup(candidate => candidate["Fencing:Epoch"]).Returns("test");
        var redisLock = new RedisDistributedLock(
            _redis,
            Mock.Of<ILogger<RedisDistributedLock>>(),
            configuration.Object);
        var resource = $"plugin-reference:{_firstPluginId}";
        await _database.KeyDeleteAsync(RedisKeyHelper.DistributedLock(resource));
        var staleLease = await redisLock.AcquireFencedAsync(
            resource, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2));
        staleLease.Success.Should().BeTrue();

        await _database.KeyDeleteAsync(RedisKeyHelper.DistributedLock(resource));
        var currentLease = await redisLock.AcquireFencedAsync(
            resource, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2));
        currentLease.Success.Should().BeTrue();

        var expectedRevision = await _repository.GetConfigurationRevisionAsync();
        var snapshotTask = _repository.AddFencedAsync(
            NewSnapshot(),
            new FencedPluginWrite(
                [pluginId],
                [staleLease.Token!],
                [1],
                [1],
                expectedRevision));

        var registration = await pluginRepository.GetAsync(pluginId);
        registration!.ReplaceMetadata(registration.Metadata with { Description = "changed" });
        var mutationSucceeded = await pluginRepository.TryUpdateFencedAsync(
            registration, 1, currentLease.Token!);

        mutationSucceeded.Should().BeTrue();
        var act = () => snapshotTask;
        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().BeOneOf(
                "PLUGIN_FENCED_OUT",
                "PLUGIN_REVISION_CONFLICT");
        (await _repository.GetAsync(_version)).Should().BeNull();
        (await _database.SortedSetScoreAsync(
            RedisKeyHelper.IndexSnapshots(_environment), _version.Value.ToString()))
            .Should().BeNull();

        await redisLock.ReleaseAsync(resource, currentLease.Token!);
        (await _database.StringGetAsync(
            RedisKeyHelper.DistributedLock(resource))).IsNull.Should().BeTrue();
    }

    [Fact]
    public async Task ClonePreservesExactArtifactsAndValidatesSourcePluginLock()
    {
        var source = DomainSnapshot.Create(
            "{}",
            ConfigurationHash.FromString(new string('a', 64)),
            _version,
            "tester",
            artifacts: SnapshotArtifactSet.Create(
                1,
                "{}",
                """{"extensions":true}""",
                $$"""{"plugins":[{"pluginId":"{{_firstPluginId}}"}]}"""));
        await _repository.AddAsync(source);

        var pluginRepository = new RedisPluginRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
        await _database.KeyDeleteAsync(RedisKeyHelper.Plugin(PluginId.From(_firstPluginId)));
        await pluginRepository.AddAsync(ValidPlugin(_firstPluginId));
        await _database.KeyDeleteAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_firstPluginId}"));

        var configuration = new Mock<IConfiguration>();
        configuration.Setup(candidate => candidate["Fencing:Epoch"]).Returns("test");
        var redisLock = new RedisDistributedLock(
            _redis,
            Mock.Of<ILogger<RedisDistributedLock>>(),
            configuration.Object);
        var allocator = new Mock<ISnapshotVersionAllocator>();
        allocator.Setup(candidate => candidate.AllocateNext()).Returns(_cloneVersion);
        var events = new Mock<IDomainEventDispatcher>();
        events.Setup(dispatcher => dispatcher.DispatchAsync(
                It.IsAny<DomainEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var handler = new CloneSnapshotCommandHandler(
            _repository,
            allocator.Object,
            new PluginRepositoryAdapter(pluginRepository),
            redisLock,
            events.Object);

        var response = await handler.HandleAsync(
            new CloneSnapshotCommand(_version, "copy", "tester"));

        response.Should().NotBeNull();
        var cloned = await _repository.GetAsync(_cloneVersion);
        cloned.Should().NotBeNull();
        cloned!.Content.Should().Be(source.Content);
        cloned.Artifacts!.AggregateHash.Should().Be(source.Artifacts!.AggregateHash);
        cloned.Artifacts.ManifestJson.Content.Should().Be(source.Artifacts.ManifestJson.Content);
        cloned.Artifacts.ExtensionsJson.Content.Should().Be(source.Artifacts.ExtensionsJson.Content);
        (await _database.StringGetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_firstPluginId}"))).IsNull.Should().BeTrue();
    }

    private static Domain.Aggregates.Plugin.Plugin ValidPlugin(string id)
    {
        var plugin = Domain.Aggregates.Plugin.Plugin.Register(
            PluginId.From(id),
            new PluginRegistrationMetadata(
                "1.0", id, "1.0.0", null, "BitWrite", null, null, null,
                $"{id}.package", "sha256:test", PluginRegistrationGroup.ServiceRoute,
                new PluginCompatibilityMetadata("1.0.0", ["net10.0"], ["20.0.0"]),
                [], [], [], null));
        plugin.AssignRegistrationIncarnation(1);
        return plugin;
    }

    private FencedPluginWrite Fence(
        long secondIncarnation = 1,
        long secondRegistrationRevision = 1,
        long expectedConfigurationRevision = 1) =>
        new(
            [PluginId.From(_firstPluginId), PluginId.From(_secondPluginId)],
            [FirstToken, SecondToken],
            [1, secondIncarnation],
            [1, secondRegistrationRevision],
            expectedConfigurationRevision);

    private DomainSnapshot NewSnapshot() =>
        DomainSnapshot.Create(
            "{}",
            ConfigurationHash.FromString(new string('a', 64)),
            _version,
            "tester");

    private async Task AssertUnchangedAsync()
    {
        (await _repository.GetAsync(_version)).Should().BeNull();
        (await _database.SortedSetScoreAsync(
            RedisKeyHelper.IndexSnapshots(_environment), _version.Value.ToString()))
            .Should().BeNull();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
    }
}
