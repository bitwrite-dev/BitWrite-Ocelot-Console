using System.Globalization;
using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

/// <summary>
/// Real-Redis proof of Stage 4 inventory acceptance, sequencing and fencing.
/// </summary>
public sealed class RedisGatewayInventoryAcceptanceTests : IAsyncLifetime
{
    private IConnectionMultiplexer _redis = null!;
    private IDatabase _database = null!;
    private RedisGatewaySessionRepository _repository = null!;
    private readonly GatewayNodeId _nodeId = GatewayNodeId.New();

    public Task InitializeAsync()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = 2000;
        _redis = ConnectionMultiplexer.Connect(options);

        for (var attempt = 0; attempt < 100 && !_redis.IsConnected; attempt++)
        {
            Thread.Sleep(50);
        }

        if (!_redis.IsConnected)
        {
            throw new InvalidOperationException("Redis is not reachable at localhost:6379.");
        }

        _database = _redis.GetDatabase();
        _repository = new RedisGatewaySessionRepository(_redis);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _redis.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CompleteInventory_ReplacesAcceptedAndComplete()
    {
        var fixture = await NewSessionAsync();
        var report = Inventory("Complete", 1, "[{\"pluginId\":\"com.example.one\"}]");

        var result = await HeartbeatAsync(fixture, report);

        result.Accepted.Should().BeTrue();
        (await FieldAsync(fixture.Id, "LastAcceptedInventory"))
            .Should().Be(report.Json);
        (await FieldAsync(fixture.Id, "LastCompleteInventory"))
            .Should().Be(report.Json);
        (await FieldAsync(fixture.Id, "LastCollectionOutcome")).Should().Be("Complete");
    }

    [Fact]
    public async Task PartialInventory_UpdatesAcceptedAndPreservesComplete()
    {
        var fixture = await NewSessionAsync();
        await HeartbeatAsync(fixture, Inventory("Complete", 1, "[{\"pluginId\":\"first\"}]"));
        var partial = Inventory("Partial", 2, "[{\"pluginId\":\"second\"}]");

        await HeartbeatAsync(fixture, partial);

        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Be(partial.Json);
        (await FieldAsync(fixture.Id, "LastCompleteInventory"))
            .Should().Contain("first");
        (await FieldAsync(fixture.Id, "LastCollectionOutcome")).Should().Be("Partial");
    }

    [Fact]
    public async Task FailedInventory_PreservesAcceptedAndComplete()
    {
        var fixture = await NewSessionAsync();
        var complete = Inventory("Complete", 1, "[{\"pluginId\":\"first\"}]");
        await HeartbeatAsync(fixture, complete);
        var acceptedBefore = await FieldAsync(fixture.Id, "LastAcceptedInventory");
        var completeBefore = await FieldAsync(fixture.Id, "LastCompleteInventory");

        await HeartbeatAsync(fixture, Inventory("Failed", 2, "[]", "plugin.inventory.failed"));

        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Be(acceptedBefore);
        (await FieldAsync(fixture.Id, "LastCompleteInventory")).Should().Be(completeBefore);
        (await FieldAsync(fixture.Id, "LastCollectionAttempt")).Should().Contain("plugin.inventory.failed");
    }

    [Fact]
    public async Task CompleteEmptyInventory_ReplacesPreviousInventory()
    {
        var fixture = await NewSessionAsync();
        await HeartbeatAsync(fixture, Inventory("Complete", 1, "[{\"pluginId\":\"first\"}]"));

        var empty = Inventory("Complete", 2, "[]");
        await HeartbeatAsync(fixture, empty);

        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Be(empty.Json);
        (await FieldAsync(fixture.Id, "LastCompleteInventory")).Should().Be(empty.Json);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task DuplicateOrLowerSequence_IsHeartbeatAcceptedButIgnoredForInventory(long sequence)
    {
        var fixture = await NewSessionAsync();
        var first = Inventory("Complete", 1, "[{\"pluginId\":\"first\"}]");
        await HeartbeatAsync(fixture, first);
        var acceptedBefore = await FieldAsync(fixture.Id, "LastAcceptedInventory");

        var result = await HeartbeatAsync(
            fixture,
            Inventory("Complete", sequence, "[{\"pluginId\":\"replacement\"}]"));

        result.Accepted.Should().BeTrue();
        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Be(acceptedBefore);
        (await FieldAsync(fixture.Id, "LastAttemptSequence")).Should().BeNull();
    }

    [Fact]
    public async Task StructurallyInvalidInventory_DoesNotRejectValidHeartbeat()
    {
        var fixture = await NewSessionAsync();
        var invalid = new GatewayInventoryReport(
            "{\"plugins\":\"not-an-array\",\"outcome\":0}",
            "Complete",
            1,
            DateTimeOffset.UtcNow,
            [Plugin.Abstractions.Diagnostics.PluginDiagnosticCodes.GatewayInventoryInvalid]);

        var result = await _repository.RecordHeartbeatAsync(
            fixture.Id,
            _nodeId,
            RuntimeStatus.Active.Value,
            fixture.Generation,
            fixture.SessionId,
            fixture.Token,
            invalid,
            true,
            CancellationToken.None);

        result.Accepted.Should().BeTrue();
        (await FieldAsync(fixture.Id, "LastCollectionOutcome")).Should().Be("Invalid");
        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().BeNull();
    }

    [Fact]
    public async Task InvalidSession_RejectsEntireHeartbeatWithoutStateMutation()
    {
        var fixture = await NewSessionAsync();
        var before = await HashAsync(fixture.Id);

        var result = await _repository.RecordHeartbeatAsync(
            fixture.Id,
            _nodeId,
            RuntimeStatus.Active.Value,
            fixture.Generation,
            fixture.SessionId,
            fixture.Token + 99,
            Inventory("Complete", 1, "[]"),
            false,
            CancellationToken.None);

        result.Accepted.Should().BeFalse();
        result.RejectedCode.Should().Be("GATEWAY_SESSION_NOT_ACTIVE_CONFLICT");
        (await HashAsync(fixture.Id)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task StaleSession_CannotOverwriteCurrentSessionInventory()
    {
        var fixture = await NewSessionAsync();
        var first = await HeartbeatAsync(fixture, Inventory("Complete", 1, "[{\"pluginId\":\"current\"}]"));
        first.Accepted.Should().BeTrue();

        var stale = await _repository.RecordHeartbeatAsync(
            fixture.Id,
            _nodeId,
            RuntimeStatus.Active.Value,
            fixture.Generation,
            "stale-session",
            1,
            Inventory("Complete", 99, "[{\"pluginId\":\"stale\"}]"),
            false,
            CancellationToken.None);

        stale.Accepted.Should().BeFalse();
        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Contain("current");
    }

    [Fact]
    public async Task NewSession_ResetsInventorySequenceStream_AndPreservesLastComplete()
    {
        var fixture = await NewSessionAsync();
        await HeartbeatAsync(fixture, Inventory("Complete", 7, "[{\"pluginId\":\"old-session\"}]"));

        var now = await ServerUnixSecondsAsync();
        await _database.HashSetAsync(
            RedisKeyHelper.GatewayNode(fixture.Id, _nodeId),
            [new HashEntry("LeaseExpiresAtUnixSeconds", (now - 1).ToString(CultureInfo.InvariantCulture))]);
        var second = await _repository.AcquireSessionAsync(
            fixture.Id,
            _nodeId,
            "fingerprint",
            fixture.Generation,
            "nonce-2",
            "session-2",
            CancellationToken.None);
        second.Succeeded.Should().BeTrue();

        var result = await _repository.RecordHeartbeatAsync(
            fixture.Id,
            _nodeId,
            RuntimeStatus.Active.Value,
            second.RegistrationGeneration,
            second.SessionId!,
            second.SessionToken,
            Inventory("Partial", 1, "[{\"pluginId\":\"new-session\"}]"),
            false,
            CancellationToken.None);

        result.Accepted.Should().BeTrue();
        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Contain("new-session");
        (await FieldAsync(fixture.Id, "LastCompleteInventory")).Should().Contain("old-session");
        (await FieldAsync(fixture.Id, "LastInventorySequence")).Should().Be("1");
    }

    [Fact]
    public async Task AcceptedInventoryPersistsItsTypedProjectionAtomically()
    {
        var fixture = await NewSessionAsync();
        const string projection = "{\"outcome\":\"Complete\",\"plugins\":[]}";
        var report = Inventory("Complete", 1, "[]", projection: projection);

        await HeartbeatAsync(fixture, report);

        (await FieldAsync(fixture.Id, "LastInventoryProjection")).Should().Be(projection);
        (await FieldAsync(fixture.Id, "LastCompleteInventoryProjection")).Should().Be(projection);
    }

    [Fact]
    public async Task MissingInventory_DoesNotReplacePriorInventory()
    {
        var fixture = await NewSessionAsync();
        await HeartbeatAsync(fixture, Inventory("Complete", 1, "[{\"pluginId\":\"first\"}]"));
        var before = await FieldAsync(fixture.Id, "LastAcceptedInventory");

        var result = await _repository.RecordHeartbeatAsync(
            fixture.Id,
            _nodeId,
            RuntimeStatus.Active.Value,
            fixture.Generation,
            fixture.SessionId,
            fixture.Token,
            CancellationToken.None);

        result.Accepted.Should().BeTrue();
        (await FieldAsync(fixture.Id, "LastAcceptedInventory")).Should().Be(before);
        (await FieldAsync(fixture.Id, "LastCollectionOutcome")).Should().Be("Complete");
    }

    [Fact]
    public async Task ConcurrentHeartbeats_WithSameSessionAndDifferentSequences_AcceptHighestOnly()
    {
        var fixture = await NewSessionAsync();

        var tasks = Enumerable.Range(1, 12)
            .Select(sequence => HeartbeatAsync(fixture, Inventory("Complete", sequence, $"[{{\"pluginId\":\"p{sequence}\"}}]")))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        results.Should().OnlyContain(result => result.Accepted);
        (await FieldAsync(fixture.Id, "LastInventorySequence")).Should().Be("12");
        (await FieldAsync(fixture.Id, "LastReportId"))
            .Should().Be($"{fixture.Generation}:{fixture.SessionId}:12");
    }

    [Fact]
    public async Task AcceptedInventory_RecordsReportIdAndTimestamps()
    {
        var fixture = await NewSessionAsync();
        var collected = DateTimeOffset.UtcNow.AddSeconds(-3);
        var report = new GatewayInventoryReport(
            "{\"plugins\":[],\"outcome\":\"Complete\"}",
            "Complete",
            4,
            collected,
            []);

        await HeartbeatAsync(fixture, report);

        (await FieldAsync(fixture.Id, "LastReportId"))
            .Should().Be($"{fixture.Generation}:{fixture.SessionId}:4");
        (await FieldAsync(fixture.Id, "LastInventoryCollectedAtUtc"))
            .Should().Be(collected.ToString("O", CultureInfo.InvariantCulture));
        long.Parse((await FieldAsync(fixture.Id, "LastInventoryAcceptedAtUnixSeconds"))!)
            .Should().BeGreaterThan(0);
        (await FieldAsync(fixture.Id, "LastHeartbeat")).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task LegacyHeartbeat_RemainsUnchangedAndIgnoresInventory()
    {
        var id = GatewayId.From(Guid.NewGuid());
        await CreateGatewayAsync(id);
        await _repository.InitializeRegistrationAsync(id, _nodeId, CancellationToken.None);

        var result = await _repository.RecordHeartbeatAsync(
            id,
            _nodeId,
            RuntimeStatus.Active.Value,
            null,
            null,
            null,
            Inventory("Complete", 1, "[]"),
            false,
            CancellationToken.None);

        result.Accepted.Should().BeTrue();
        result.ProtocolMode.Should().Be(GatewayProtocolMode.Legacy);
        (await FieldAsync(id, "LastAcceptedInventory")).Should().BeNull();
        (await FieldAsync(id, "LastInventorySequence")).Should().BeNull();
    }

    [Fact]
    public async Task RemovingANodeDoesNotRemoveTheLogicalGateway()
    {
        var gatewayId = GatewayId.From(Guid.NewGuid());
        var nodeId = GatewayNodeId.New();
        await CreateNodeAsync(gatewayId, nodeId);
        await _repository.InitializeRegistrationAsync(gatewayId, nodeId, CancellationToken.None);
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(gatewayId),
            [new HashEntry("Id", gatewayId.Value.ToString())]);

        await _repository.RemoveNodeAsync(gatewayId, nodeId, CancellationToken.None);

        (await _database.KeyExistsAsync(RedisKeyHelper.GatewayNode(gatewayId, nodeId)))
            .Should()
            .BeFalse();
        (await _repository.GetNodeIdsAsync(gatewayId, CancellationToken.None))
            .Should()
            .BeEmpty();
        (await _database.KeyExistsAsync(RedisKeyHelper.Gateway(gatewayId)))
            .Should()
            .BeTrue();
    }

    [Fact]
    public async Task TwoNodesUnderOneGatewayKeepIndependentSessionsAndInventory()
    {
        var gatewayId = GatewayId.From(Guid.NewGuid());
        var nodeA = GatewayNodeId.New();
        var nodeB = GatewayNodeId.New();

        await CreateNodeAsync(gatewayId, nodeA);
        await CreateNodeAsync(gatewayId, nodeB);
        await _repository.InitializeRegistrationAsync(gatewayId, nodeA, CancellationToken.None);
        await _repository.InitializeRegistrationAsync(gatewayId, nodeB, CancellationToken.None);
        (await _repository.GetNodeIdsAsync(gatewayId, CancellationToken.None))
            .Should()
            .BeEquivalentTo([nodeA, nodeB]);
        await _database.HashSetAsync(
            RedisKeyHelper.GatewayNode(gatewayId, nodeA),
            [new HashEntry("BootstrapFingerprint", "fingerprint")]);
        await _database.HashSetAsync(
            RedisKeyHelper.GatewayNode(gatewayId, nodeB),
            [new HashEntry("BootstrapFingerprint", "fingerprint")]);

        var sessionA = await _repository.AcquireSessionAsync(
            gatewayId, nodeA, "fingerprint", 1, "nonce-a", "session-a", CancellationToken.None);
        var sessionB = await _repository.AcquireSessionAsync(
            gatewayId, nodeB, "fingerprint", 1, "nonce-b", "session-b", CancellationToken.None);

        sessionA.Succeeded.Should().BeTrue();
        sessionB.Succeeded.Should().BeTrue();
        sessionA.SessionId.Should().NotBe(sessionB.SessionId);

        await _repository.RecordHeartbeatAsync(
            gatewayId,
            nodeA,
            RuntimeStatus.Active.Value,
            sessionA.RegistrationGeneration,
            sessionA.SessionId,
            sessionA.SessionToken,
            Inventory("Complete", 1, "[{\"pluginId\":\"node-a-plugin\"}]"),
            false,
            CancellationToken.None);

        (await _database.HashGetAsync(
                RedisKeyHelper.GatewayNode(gatewayId, nodeA),
                "LastAcceptedInventory"))
            .ToString()
            .Should()
            .Contain("node-a-plugin");
        (await _database.HashGetAsync(
                RedisKeyHelper.GatewayNode(gatewayId, nodeB),
                "LastAcceptedInventory"))
            .IsNullOrEmpty
            .Should()
            .BeTrue();
    }

    private async Task CreateNodeAsync(GatewayId gatewayId, GatewayNodeId nodeId)
    {
        await _database.HashSetAsync(
            RedisKeyHelper.GatewayNode(gatewayId, nodeId),
            [
                new HashEntry("Id", gatewayId.Value.ToString()),
                new HashEntry("GatewayNodeId", nodeId.Value.ToString()),
                new HashEntry("Name", "inventory-gateway"),
                new HashEntry("Status", "Disconnected"),
                new HashEntry("Environment", "development"),
                new HashEntry("CreatedAt", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("UpdatedAt", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("LastHeartbeat", ""),
            ]);
    }

    private Task<GatewayHeartbeatResult> HeartbeatAsync(
        (GatewayId Id, long Generation, string SessionId, long Token) fixture,
        GatewayInventoryReport report) =>
        _repository.RecordHeartbeatAsync(
            fixture.Id,
            _nodeId,
            RuntimeStatus.Active.Value,
            fixture.Generation,
            fixture.SessionId,
            fixture.Token,
            report,
            false,
            CancellationToken.None);

    private async Task<(GatewayId Id, long Generation, string SessionId, long Token)> NewSessionAsync()
    {
        var id = GatewayId.From(Guid.NewGuid());
        await CreateGatewayAsync(id);
        await _repository.InitializeRegistrationAsync(id, _nodeId, CancellationToken.None);
        await _database.HashSetAsync(
            RedisKeyHelper.GatewayNode(id, _nodeId),
            [new HashEntry("BootstrapFingerprint", "fingerprint")]);

        var acquisition = await _repository.AcquireSessionAsync(
            id,
            _nodeId,
            "fingerprint",
            1,
            Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"),
            CancellationToken.None);

        acquisition.Succeeded.Should().BeTrue();
        return (id, acquisition.RegistrationGeneration, acquisition.SessionId!, acquisition.SessionToken);
    }

    private static GatewayInventoryReport Inventory(
        string outcome,
        long sequence,
        string plugins,
        string? diagnostic = null,
        string? projection = null)
    {
        var diagnostics = diagnostic is null
            ? "[]"
            : $"[{{\"code\":\"{diagnostic}\"}}]";

        return new GatewayInventoryReport(
            $"{{\"outcome\":\"{outcome}\",\"plugins\":{plugins},\"diagnostics\":{diagnostics}}}",
            outcome,
            sequence,
            DateTimeOffset.UtcNow,
            diagnostic is null ? [] : [diagnostic],
            projection);
    }

    private async Task CreateGatewayAsync(GatewayId id)
    {
        await _database.HashSetAsync(
            RedisKeyHelper.GatewayNode(id, _nodeId),
            [
                new HashEntry("Id", id.Value.ToString()),
                new HashEntry("Name", "inventory-gateway"),
                new HashEntry("Description", ""),
                new HashEntry("Status", "Disconnected"),
                new HashEntry("Environment", "development"),
                new HashEntry("CreatedAt", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("UpdatedAt", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("LastHeartbeat", ""),
            ]);
    }

    private async Task<string?> FieldAsync(GatewayId id, string field)
    {
        var value = await _database.HashGetAsync(RedisKeyHelper.GatewayNode(id, _nodeId), field);
        return value.IsNullOrEmpty ? null : value.ToString();
    }

    private async Task<Dictionary<string, string>> HashAsync(GatewayId id)
    {
        var entries = await _database.HashGetAllAsync(RedisKeyHelper.GatewayNode(id, _nodeId));
        return entries.ToDictionary(
            entry => entry.Name.ToString(),
            entry => entry.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);
    }

    private async Task<long> ServerUnixSecondsAsync()
    {
        var result = await _database.ExecuteAsync("TIME");
        var values = (RedisResult[])result!;
        return (long)values[0]!;
    }
}
