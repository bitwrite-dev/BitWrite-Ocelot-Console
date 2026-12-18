using FluentAssertions;
using Moq;
using ocelot.gateway.node1.Configuration;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Tests.Configuration;

public class CurrentPublicationResolverTests
{
    private const string CurrentKey = "ocelot:runtime:current:production";
    private const string IndexKey = "ocelot:index:publications:production";
    private const string PublicationId = "4a2732a8-dceb-4da3-878a-f3e8290a06ca";
    private const string NewerPublicationId = "5a2732a8-dceb-4da3-878a-f3e8290a06ca";
    private const string SnapshotId = "6a2732a8-dceb-4da3-878a-f3e8290a06ca";

    private readonly Mock<IDatabase> _database = new();
    private readonly CurrentPublicationResolver _resolver;

    public CurrentPublicationResolverTests()
    {
        _database.Setup(database => database.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.IsAny<RedisKey[]>(),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisResult.Create((RedisValue)1));
        _database.Setup(database => database.KeyPersistAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);

        _resolver = new CurrentPublicationResolver(
            _database.Object,
            PublishedEnvironment.For("Production"));
    }

    [Fact]
    public async Task DirectCurrentVersionResolvesTheExactPublicationRatherThanTheLatestOne()
    {
        Current(PublicationId);
        Publication(PublicationId, version: "2");
        Index(NewerPublicationId);

        var resolved = await _resolver.ResolveAsync();

        resolved.Should().NotBeNull();
        resolved!.PublicationId.Should().Be(PublicationId);
        resolved.Version.Should().Be("2");
        _database.Verify(database => database.KeyPersistAsync(
            CurrentKey,
            It.IsAny<CommandFlags>()), Times.Once);
        _database.Verify(database => database.SortedSetRangeByScoreAsync(
            It.IsAny<RedisKey>(),
            It.IsAny<double>(),
            It.IsAny<double>(),
            It.IsAny<Exclude>(),
            It.IsAny<Order>(),
            It.IsAny<long>(),
            It.IsAny<long>(),
            It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task VersionOnlyCurrentVersionMigratesUsingTheExactSnapshotAssociation()
    {
        Current("2");
        Snapshot("2", SnapshotId);
        Uniqueness(SnapshotId, PublicationId);
        Publication(PublicationId, version: "2");

        var resolved = await _resolver.ResolveAsync();

        resolved.Should().NotBeNull();
        resolved!.PublicationId.Should().Be(PublicationId);
        resolved.SnapshotId.Should().Be(SnapshotId);
        resolved.Version.Should().Be("2");
        _database.Verify(database => database.ScriptEvaluateAsync(
            It.IsAny<string>(),
            It.Is<RedisKey[]>(keys => keys.Length == 1 && keys[0] == CurrentKey),
            It.Is<RedisValue[]>(values => values.Length == 2 &&
                values[0] == "2" && values[1] == PublicationId),
            It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task VersionOnlyCurrentVersionFailsClosedWhenPublicationAssociationIsMissing()
    {
        Current("2");
        Snapshot("2", SnapshotId);

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*no unique Publication association*");
        _database.Verify(database => database.ScriptEvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<RedisKey[]>(),
            It.IsAny<RedisValue[]>(),
            It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task VersionOnlyCurrentVersionFailsClosedWhenTheSnapshotRecordIsMissing()
    {
        Current("2");

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Snapshot record is missing*");
        _database.Verify(database => database.ScriptEvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<RedisKey[]>(),
            It.IsAny<RedisValue[]>(),
            It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task VersionOnlyCurrentVersionRejectsANonSuccessfulPublication()
    {
        Current("2");
        Snapshot("2", SnapshotId);
        Uniqueness(SnapshotId, PublicationId);
        Publication(PublicationId, version: "2", status: "Pending");

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*does not match the Snapshot*");
        _database.Verify(database => database.ScriptEvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<RedisKey[]>(),
            It.IsAny<RedisValue[]>(),
            It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task VersionOnlyCurrentVersionRejectsMismatchedSnapshotAndPublicationIdentity()
    {
        Current("2");
        Snapshot("2", SnapshotId);
        Uniqueness(SnapshotId, PublicationId);
        Publication(PublicationId, version: "3");

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*does not match the Snapshot*");
        _database.Verify(database => database.ScriptEvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<RedisKey[]>(),
            It.IsAny<RedisValue[]>(),
            It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task VersionOnlyCurrentVersionDoesNotOverwriteAConcurrentNewerSelection()
    {
        Current("2");
        Snapshot("2", SnapshotId);
        Uniqueness(SnapshotId, PublicationId);
        Publication(PublicationId, version: "2");
        Publication(NewerPublicationId, version: "3");
        _database.Setup(database => database.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.IsAny<RedisKey[]>(),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisResult.Create((RedisValue)0));
        _database.SetupSequence(database => database.StringGetAsync(CurrentKey, It.IsAny<CommandFlags>()))
            .ReturnsAsync("2")
            .ReturnsAsync(NewerPublicationId);

        var resolved = await _resolver.ResolveAsync();

        resolved.Should().NotBeNull();
        resolved!.PublicationId.Should().Be(NewerPublicationId);
        resolved.Version.Should().Be("3");
    }

    [Fact]
    public async Task JsonVersionOnlyCurrentVersionFailsClosed()
    {
        Current("""{"Version":"2","Environment":"production"}""");

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not a direct PublicationId*");
    }

    [Fact]
    public async Task PublicationForAnotherEnvironmentIsRefused()
    {
        Current(PublicationId);
        Publication(PublicationId, version: "2", environment: "staging");

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*staging*production*");
    }

    [Fact]
    public async Task MissingPublicationIsNotActivated()
    {
        Current(PublicationId);

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not readable*");
    }

    private void Current(string value) =>
        _database.Setup(database => database.StringGetAsync(CurrentKey, It.IsAny<CommandFlags>()))
            .ReturnsAsync(value);

    private void Snapshot(string version, string snapshotId) =>
        _database.Setup(database => database.StringGetAsync(
                $"ocelot:snapshot:production:{version}", It.IsAny<CommandFlags>()))
            .ReturnsAsync($$"""{"id":"{{snapshotId}}","version":{{version}},"content":"{}"}""");

    private void Uniqueness(string snapshotId, string publicationId) =>
        _database.Setup(database => database.StringGetAsync(
                $"ocelot:index:publication-snapshot:production:{snapshotId}",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(publicationId);

    private void Publication(
        string publicationId,
        string version,
        string environment = "production",
        string status = "Published")
    {
        _database.Setup(database => database.HashGetAllAsync(
                $"ocelot:publication:{publicationId}",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(
            [
                new HashEntry("Id", publicationId),
                new HashEntry("Environment", environment),
                new HashEntry("SnapshotId", SnapshotId),
                new HashEntry("SnapshotVersion", version),
                new HashEntry("Status", status),
            ]);
        _database.Setup(database => database.HashGetAsync(
                $"ocelot:publication:{publicationId}",
                "Status",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(status);
    }

    private void Index(params string[] publicationIds) =>
        _database.Setup(database => database.SortedSetRangeByScoreAsync(
                IndexKey,
                It.IsAny<double>(),
                It.IsAny<double>(),
                It.IsAny<Exclude>(),
                It.IsAny<Order>(),
                It.IsAny<long>(),
                It.IsAny<long>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(publicationIds.Select(id => (RedisValue)id).ToArray());
}
