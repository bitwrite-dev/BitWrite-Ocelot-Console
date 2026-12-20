using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;
using Moq;
using StackExchange.Redis;
using Xunit;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Runtime;

/// <summary>
/// Reading gateway runtime data for the overview page.
/// </summary>
/// <remarks>
/// A gateway record is stored as a JSON string — that is what the runtime writes on
/// every beat, and what <c>RuntimeInstanceRepository</c> writes and reads. These
/// handlers asked Redis for a hash at the same key, so a real Redis answered
/// WRONGTYPE, the gateway endpoint returned 500, and the overview page had nothing
/// to show.
///
/// The mock here answers the way Redis does rather than the way the code hoped:
/// HGETALL on a string key throws.
/// </remarks>
public class GetAllGatewaysQueryHandlerTests
{
    private static readonly Guid GatewayGuid = Guid.Parse("3ba143db-8ee4-40f0-a428-3bbf941f37d2");

    private readonly Mock<IDatabase> _database = new();
    private readonly Mock<IRuntimeInstanceRepository> _instances = new();
    private readonly Mock<IGatewayRepository> _gateways = new();
    private readonly GetAllGatewaysQueryHandler _handler;

    public GetAllGatewaysQueryHandlerTests()
    {
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_database.Object);

        _database
            .Setup(d => d.HashGetAllAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisServerException(
                "WRONGTYPE Operation against a key holding the wrong kind of value"));

        _database
            .Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(HeartbeatJson());

        _database
            .Setup(d => d.SetMembersAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync([]);

        _instances
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Registered()]);
        _gateways
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([DomainGateway.Register(
                "Test Gateway",
                null,
                EnvironmentName.From("development"),
                id: GatewayId.From(GatewayGuid))]);

        _handler = new GetAllGatewaysQueryHandler(_instances.Object, multiplexer.Object, _gateways.Object);
    }

    private static RuntimeInstance Registered() =>
        RuntimeInstance.Register(
            GatewayId.From(GatewayGuid),
            "Test Gateway");

    private static RedisValue HeartbeatJson() =>
        JsonSerializer.Serialize(new
        {
            GatewayId = GatewayGuid.ToString(),
            Version = 4,
            Timestamp = "2026-10-01T23:39:08.4389277+00:00",
        });

    [Fact]
    public async Task ReadsRuntimeInfoFromTheStoredDocument()
    {
        var result = await _handler.HandleAsync(new GetAllGatewaysQuery());

        result.Gateways.Should().ContainSingle();
        result.Gateways[0].RuntimeInfo.Should().ContainKey("Version");
    }

    [Fact]
    public async Task ReportsTheGatewayRatherThanFailingTheWholeList()
    {
        // One unreadable gateway must not cost the overview every other gateway.
        var act = () => _handler.HandleAsync(new GetAllGatewaysQuery());

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task TreatsAGatewayThatHasNeverReportedAsHavingNoRuntimeInfo()
    {
        _database
            .Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisValue.Null);

        var result = await _handler.HandleAsync(new GetAllGatewaysQuery());

        result.Gateways.Should().ContainSingle();
        result.Gateways[0].RuntimeInfo.Should().BeEmpty();
    }

    [Fact]
    public async Task DoesNotReadTheGatewayRecordAsAHash()
    {
        // The regression in one line: the record is a string, and HGETALL on a
        // string key is an error, not an empty result.
        var hashReads = 0;
        _database
            .Setup(d => d.HashGetAllAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .Callback(() => hashReads++)
            .ThrowsAsync(new RedisServerException("WRONGTYPE"));

        await _handler.HandleAsync(new GetAllGatewaysQuery());

        hashReads.Should().Be(0);
    }

    [Fact]
    public async Task ReportsAStaleGatewayAsDisconnected()
    {
        var stale = RuntimeInstance.Reconstitute(
            GatewayId.From(GatewayGuid),
            "Stale Gateway",
            RuntimeStatus.Synchronized,
            DateTimeOffset.UtcNow.AddMinutes(-5));
        _instances
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([stale]);

        var result = await _handler.HandleAsync(new GetAllGatewaysQuery());

        result.Gateways.Should().ContainSingle();
        result.Gateways[0].Status.Should().Be(RuntimeStatus.Disconnected);
    }

    [Fact]
    public async Task KeepsTheSynchronizedStatusWhileTheHeartbeatIsFresh()
    {
        var fresh = RuntimeInstance.Reconstitute(
            GatewayId.From(GatewayGuid),
            "Fresh Gateway",
            RuntimeStatus.Synchronized,
            DateTimeOffset.UtcNow.AddSeconds(-10));
        _instances
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([fresh]);

        var result = await _handler.HandleAsync(new GetAllGatewaysQuery());

        result.Gateways[0].Status.Should().Be(RuntimeStatus.Synchronized);
    }

    [Fact]
    public async Task UsesTheNodesHeartbeatWhenTheRuntimeRecordIsOlder()
    {
        var staleRuntime = RuntimeInstance.Reconstitute(
            GatewayId.From(GatewayGuid),
            "Gateway",
            RuntimeStatus.Synchronized,
            DateTimeOffset.UtcNow.AddMinutes(-5));
        var node = DomainGateway.Reconstitute(
            GatewayId.From(GatewayGuid),
            "Gateway",
            null,
            RuntimeStatus.Connecting,
            EnvironmentName.From("development"),
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        _instances
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([staleRuntime]);
        _gateways
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([node]);

        var result = await _handler.HandleAsync(new GetAllGatewaysQuery());

        result.Gateways[0].Status.Should().Be(RuntimeStatus.Synchronized);
        result.Gateways[0].LastHeartbeat.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }
}
