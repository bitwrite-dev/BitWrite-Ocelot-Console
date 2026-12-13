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
    public async Task BareVersionCurrentVersionFailsClosedWithoutMigratingOrSelectingLatest()
    {
        Current("2");
        Publication(PublicationId, version: "2");
        Index(PublicationId);

        var act = () => _resolver.ResolveAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not a direct PublicationId*");
        _database.Verify(database => database.ScriptEvaluateAsync(
            It.IsAny<string>(),
            It.IsAny<RedisKey[]>(),
            It.IsAny<RedisValue[]>(),
            It.IsAny<CommandFlags>()), Times.Never);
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

    private void Publication(
        string publicationId,
        string version,
        string environment = "production") =>
        _database.Setup(database => database.HashGetAllAsync(
                $"ocelot:publication:{publicationId}",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(
            [
                new HashEntry("Environment", environment),
                new HashEntry("SnapshotId", SnapshotId),
                new HashEntry("SnapshotVersion", version),
            ]);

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
