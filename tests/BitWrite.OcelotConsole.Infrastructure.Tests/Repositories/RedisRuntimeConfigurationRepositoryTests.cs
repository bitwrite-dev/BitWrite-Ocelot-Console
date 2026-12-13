using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using FluentAssertions;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public class RedisRuntimeConfigurationRepositoryTests
{
    private readonly Mock<IDatabase> _database = new();
    private readonly RedisRuntimeConfigurationRepository _repository;

    public RedisRuntimeConfigurationRepositoryTests()
    {
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_database.Object);
        _repository = new RedisRuntimeConfigurationRepository(multiplexer.Object);
    }

    [Fact]
    public async Task CurrentVersionStoresADirectPublicationIdWithoutAnExpiry()
    {
        var publicationId = PublicationId.New();

        await _repository.SetCurrentPublicationAsync("production", publicationId);

        _database.Verify(database => database.StringSetAsync(
            "ocelot:runtime:current:production",
            publicationId.Value.ToString(),
            null,
            It.IsAny<bool>(),
            It.IsAny<When>(),
            It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task CurrentVersionReadsThePublicationIdItStores()
    {
        var publicationId = PublicationId.New();
        _database.Setup(database => database.StringGetAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(publicationId.Value.ToString());
        _database.Setup(database => database.KeyPersistAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);

        var current = await _repository.GetCurrentPublicationAsync("production");

        current.Should().Be(publicationId);
        _database.Verify(database => database.KeyPersistAsync(
            "ocelot:runtime:current:production",
            It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task LegacyVersionOnlyValueIsNotReportedAsAPublication()
    {
        _database.Setup(database => database.StringGetAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync("7");
        _database.Setup(database => database.KeyPersistAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);

        var current = await _repository.GetCurrentPublicationAsync("production");

        current.Should().BeNull();
        _database.Verify(database => database.KeyPersistAsync(
            "ocelot:runtime:current:production",
            It.IsAny<CommandFlags>()), Times.Once);
    }
}
