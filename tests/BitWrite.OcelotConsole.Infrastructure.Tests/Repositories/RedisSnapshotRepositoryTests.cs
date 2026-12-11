using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public class RedisSnapshotRepositoryTests
{
    private const string Content = "{\"globalConfiguration\":{},\"routes\":[]}";
    private const string Hash = "d563657ba64f0047febc03b2b4162f831a9ceb5fdac714e5e5c947a2dff6a063";
    private static readonly DateTimeOffset CreatedAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset PublishedAt = new(2026, 1, 2, 8, 4, 5, TimeSpan.Zero);

    private readonly Mock<IDatabase> _mockDatabase = new();
    private readonly RedisSnapshotRepository _repository;
    private RedisValue _writtenValue = default;
    private bool _hashWriteCalled;

    public RedisSnapshotRepositoryTests()
    {
        var mockMultiplexer = new Mock<IConnectionMultiplexer>();
        mockMultiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_mockDatabase.Object);
        _repository = new RedisSnapshotRepository(mockMultiplexer.Object, TestEnvironment.Context());
    }

    [Fact]
    public async Task AddAsync_ShouldStoreSnapshotAsJsonString_NotAsHash()
    {
        SetupWrites();

        await _repository.AddAsync(BuildSnapshot());

        _hashWriteCalled.Should().BeFalse("snapshots are stored as a JSON string, not a Redis hash");

        var json = _writtenValue.ToString();
        json.Should().Contain("\"version\":1");
        json.Should().Contain("\"status\":\"Published\"");
        json.Should().Contain($"\"hash\":\"{Hash}\"");
        json.Should().Contain("\"createdBy\":\"admin\"");
        json.Should().Contain($"\"content\":{System.Text.Json.JsonSerializer.Serialize(Content)}");
        json.Should().Contain("\"createdAt\":\"2026-01-02T03:04:05+00:00\"");
        json.Should().Contain("\"publishedAt\":\"2026-01-02T08:04:05+00:00\"");
    }

    [Fact]
    public async Task GetAsync_ShouldReturnNull_WhenKeyMissing()
    {
        _mockDatabase.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisValue.Null);

        var result = await _repository.GetAsync(SnapshotVersion.From(1));

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetAsync_ShouldRoundTripJsonString_PreservingStatusAndTimestamps()
    {
        SetupWrites();
        await _repository.AddAsync(BuildSnapshot());

        var result = await _repository.GetAsync(SnapshotVersion.From(1));

        result.Should().NotBeNull();
        result!.Version.Should().Be(SnapshotVersion.From(1));
        result.Hash.Value.Should().Be(Hash);
        result.Content.Should().Be(Content);
        result.Status.Should().Be(SnapshotStatus.Published);
        result.CreatedBy.Should().Be("admin");
        result.CreatedAt.Should().Be(CreatedAt);
        result.PublishedAt.Should().Be(PublishedAt);
        result.ArchivedAt.Should().BeNull();
    }

    [Fact]
    public async Task AddAsync_ShouldIndexTheVersionInTheSnapshotsIndex()
    {
        SetupWrites();

        await _repository.AddAsync(BuildSnapshot());

        _mockDatabase.Verify(d => d.SortedSetAddAsync(
            RedisKeyHelper.IndexSnapshots(TestEnvironment.Of("development")), It.IsAny<RedisValue>(), It.IsAny<double>(),
            It.IsAny<SortedSetWhen>(), It.IsAny<CommandFlags>()),
            Times.Once);
    }

    [Fact]
    public async Task ValidationResults_ShouldSurviveAWriteAndARead()
    {
        // The half that was missing. The rules were computed and attached to the
        // aggregate, and this document had no field for them — so every read rebuilt
        // a snapshot with nothing recorded, which is what the validation column has
        // always displayed.
        SetupWrites();

        await _repository.AddAsync(BuildSnapshotWithResults());
        _writtenValue.ToString().Should().Contain("RouteConflicts");

        var read = await _repository.GetAsync(SnapshotVersion.From(1));

        read.Should().NotBeNull();
        read!.ValidationResults.Should().HaveCount(2);
        read.ValidationResults[0].Rule.Should().Be("RouteConflicts");
        read.ValidationResults[1].Message.Should().Be("Unknown service s-1");
    }

    [Fact]
    public async Task GetAsync_ShouldRestoreASnapshotStoredBeforeResultsWereRecorded()
    {
        // Documents written before the field existed have none. Reading one has to
        // keep working, and it is reported as unchecked rather than as checked.
        SetupWrites();
        await _repository.AddAsync(BuildSnapshot());

        var read = await _repository.GetAsync(SnapshotVersion.From(1));

        read.Should().NotBeNull();
        read!.ValidationResults.Should().BeEmpty();
    }

    private void SetupWrites()
    {
        _mockDatabase.Setup(d => d.StringSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(),
                It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .Callback<RedisKey, RedisValue, TimeSpan?, bool, When, CommandFlags>((_, v, _, _, _, _) => _writtenValue = v)
            .ReturnsAsync(true);

        _mockDatabase.Setup(d => d.SortedSetAddAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<double>(),
                It.IsAny<SortedSetWhen>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);

        _mockDatabase.Setup(d => d.HashSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<HashEntry[]>(), It.IsAny<CommandFlags>()))
            .Callback(() => _hashWriteCalled = true)
            .Returns(Task.CompletedTask);

        _mockDatabase.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(() => _writtenValue);
    }

    private static Snapshot BuildSnapshotWithResults() =>
        Snapshot.Reconstitute(
            Content,
            ConfigurationHash.FromString(Hash),
            SnapshotVersion.From(1),
            SnapshotStatus.Published,
            "admin",
            CreatedAt,
            PublishedAt,
            validationResults:
            [
                new ValidationResult { Rule = "RouteConflicts", IsValid = true },
                new ValidationResult
                {
                    Rule = "References",
                    IsValid = false,
                    Message = "Unknown service s-1",
                },
            ]);

    [Fact]
    public async Task Artifacts_ShouldSurviveAWriteAndARead()
    {
        SetupWrites();
        var artifacts = SnapshotArtifactSet.Create(
            1,
            Content,
            """{"kind":"bitwrite.extensions","plan":{}}""",
            """{"kind":"bitwrite.manifest","plugins":[]}""");
        var snapshot = Snapshot.Reconstitute(
            Content,
            ConfigurationHash.FromString(Hash),
            SnapshotVersion.From(1),
            SnapshotStatus.Published,
            "admin",
            CreatedAt,
            PublishedAt,
            artifacts: artifacts);

        await _repository.AddAsync(snapshot);
        var loaded = await _repository.GetAsync(SnapshotVersion.From(1));

        loaded.Should().NotBeNull();
        loaded!.Artifacts.Should().NotBeNull();
        loaded.Artifacts!.FormatVersion.Should().Be(1);
        loaded.Artifacts.OcelotJson.Content.Should().Be(artifacts.OcelotJson.Content);
        loaded.Artifacts.ExtensionsJson.Content.Should().Be(artifacts.ExtensionsJson.Content);
        loaded.Artifacts.ManifestJson.Content.Should().Be(artifacts.ManifestJson.Content);
        loaded.Artifacts.AggregateHash.Should().Be(artifacts.AggregateHash);
        loaded.Artifacts.VerifyAggregateHash().Should().BeTrue();
    }

    [Fact]
    public async Task GetAsync_ShouldRejectATamperedArtifactAggregateHash()
    {
        SetupWrites();
        await _repository.AddAsync(BuildSnapshotWithArtifacts());

        var json = _writtenValue.ToString();
        var tampered = System.Text.RegularExpressions.Regex.Replace(
            json,
            "\"aggregateHash\":\"[0-9a-f]+\"",
            "\"aggregateHash\":\"" + new string('0', 64) + "\"");
        tampered.Should().NotBe(json);
        _writtenValue = tampered;

        var act = () => _repository.GetAsync(SnapshotVersion.From(1));

        await act.Should().ThrowAsync<BitWrite.OcelotConsole.Domain.Exceptions.DomainException>();
    }

    [Fact]
    public async Task GetAsync_ShouldRejectAPersistedOcelotArtifactMismatch()
    {
        SetupWrites();
        await _repository.AddAsync(BuildSnapshotWithArtifacts());
        var json = _writtenValue.ToString();

        // Change only the artifact's Ocelot content, then update the aggregate
        // hash so the artifact set is internally consistent and the Ocelot
        // mismatch is the only remaining defect.
        var tamperedOcelot = Content + " ";
        var tamperedSet = SnapshotArtifactSet.Create(
            1,
            tamperedOcelot,
            """{"kind":"bitwrite.extensions","plan":{}}""",
            """{"kind":"bitwrite.manifest","plugins":[]}""");

        var token = System.Text.Json.JsonSerializer.Serialize(Content);
        var first = json.IndexOf(token, StringComparison.Ordinal);
        var second = json.IndexOf(token, first + token.Length, StringComparison.Ordinal);
        second.Should().BeGreaterThan(0);
        json = json[..second]
               + System.Text.Json.JsonSerializer.Serialize(tamperedOcelot)
               + json[(second + token.Length)..];
        json = System.Text.RegularExpressions.Regex.Replace(
            json,
            "\"aggregateHash\":\"[0-9a-f]+\"",
            "\"aggregateHash\":\"" + tamperedSet.AggregateHash.Value + "\"");
        _writtenValue = json;

        var act = () => _repository.GetAsync(SnapshotVersion.From(1));

        (await act.Should().ThrowAsync<BitWrite.OcelotConsole.Domain.Exceptions.DomainException>())
            .Which.ErrorCode.Should().Be("SNAPSHOT_ARTIFACT_OCELOT_MISMATCH");
    }

    [Fact]
    public async Task SnapshotsWithoutArtifacts_ShouldStillRead()
    {
        SetupWrites();
        await _repository.AddAsync(BuildSnapshot());

        var loaded = await _repository.GetAsync(SnapshotVersion.From(1));

        loaded.Should().NotBeNull();
        loaded!.Artifacts.Should().BeNull();
    }

    private static Snapshot BuildSnapshotWithArtifacts() =>
        Snapshot.Reconstitute(
            Content,
            ConfigurationHash.FromString(Hash),
            SnapshotVersion.From(1),
            SnapshotStatus.Published,
            "admin",
            CreatedAt,
            PublishedAt,
            artifacts: SnapshotArtifactSet.Create(
                1,
                Content,
                """{"kind":"bitwrite.extensions","plan":{}}""",
                """{"kind":"bitwrite.manifest","plugins":[]}"""));

    private static Snapshot BuildSnapshot() =>
        Snapshot.Reconstitute(
            Content,
            ConfigurationHash.FromString(Hash),
            SnapshotVersion.From(1),
            SnapshotStatus.Published,
            "admin",
            CreatedAt,
            PublishedAt);
}
