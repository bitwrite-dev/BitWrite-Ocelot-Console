using System.Text.Json;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Services;
using BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Services;

public sealed class GatewayInventoryReadServiceTests : IAsyncLifetime
{
    private IConnectionMultiplexer _redis = null!;
    private IDatabase _database = null!;
    private GatewayInventoryReadService _service = null!;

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
        _service = new GatewayInventoryReadService(_redis, TestEnvironment.Context());
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _redis.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task UnknownGateway_ReturnsNull()
    {
        var result = await _service.GetAsync(GatewayId.From(Guid.NewGuid()), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GatewayWithNoInventory_ReportsNoOutcomeAndNoDocuments()
    {
        var id = await CreateGatewayAsync();
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [
                new HashEntry("ProtocolMode", "Legacy"),
                new HashEntry("LastHeartbeat", DateTimeOffset.UtcNow.ToString("O")),
            ]);

        var result = (await _service.GetAsync(id, CancellationToken.None))!;

        result.CollectionOutcome.Should().BeNull();
        result.LastAcceptedInventory.Should().BeNull();
        result.LastCompleteInventory.Should().BeNull();
        result.LastCollectionAttempt.Should().BeNull();
        result.ProtocolMode.Should().Be("Legacy");
    }

    [Fact]
    public async Task CompleteAndPartialDocuments_AreReturnedSeparately()
    {
        var id = await CreateGatewayAsync();
        const string complete = "{\"outcome\":\"Complete\",\"plugins\":[{\"pluginId\":\"p1\"}]}";
        const string partial = "{\"outcome\":\"Partial\",\"plugins\":[{\"pluginId\":\"p2\"}]}";

        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [
                new HashEntry("ProtocolMode", "SessionAware"),
                new HashEntry("LastCollectionOutcome", "Partial"),
                new HashEntry("LastInventorySequence", "4"),
                new HashEntry("LastReportId", "1:session:4"),
                new HashEntry("LastInventoryCollectedAtUtc", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("LastInventoryAcceptedAtUnixSeconds", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()),
                new HashEntry("LastHeartbeat", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("LastAcceptedInventory", partial),
                new HashEntry("LastCompleteInventory", complete),
                new HashEntry("LastCollectionAttempt", "{\"outcome\":\"Partial\",\"diagnosticCodes\":[\"code.one\"]}"),
            ]);

        var result = (await _service.GetAsync(id, CancellationToken.None))!;

        result.Sequence.Should().Be(4);
        result.ReportId.Should().Be("1:session:4");
        GetString(result.LastAcceptedInventory).Should().Contain("p2");
        GetString(result.LastCompleteInventory).Should().Contain("p1");
        result.DiagnosticCodes.Should().ContainSingle().Which.Should().Be("code.one");
    }

    [Fact]
    public async Task PartialAndCompleteProjectionsFromDifferentReleasesAreNotMerged()
    {
        var id = await CreateGatewayAsync();
        var accepted = new GatewayInventoryProjection(
            "production",
            "4a2732a8-dceb-4da3-878a-f3e8290a06ca",
            "6a2732a8-dceb-4da3-878a-f3e8290a06ca",
            "3",
            "Partial",
            DateTimeOffset.UtcNow,
            [
                new GatewayPluginProjection(
                    "plugin-new", "Unknown", "Registered", "Initialized",
                    "NotEvaluated", "Healthy", "Active", ["orders"], []),
            ]);
        var complete = new GatewayInventoryProjection(
            "production",
            "5a2732a8-dceb-4da3-878a-f3e8290a06ca",
            "7a2732a8-dceb-4da3-878a-f3e8290a06ca",
            "2",
            "Complete",
            DateTimeOffset.UtcNow.AddMinutes(-1),
            [
                new GatewayPluginProjection(
                    "plugin-old", "Unknown", "Registered", "Initialized",
                    "NotEvaluated", "Healthy", "Inactive", [], []),
            ]);

        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [
                new HashEntry("ProtocolMode", "SessionAware"),
                new HashEntry("LastCollectionOutcome", "Partial"),
                new HashEntry("LastHeartbeat", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("LastAcceptedInventory",
                    """{"outcome":"Partial","publicationId":"4a2732a8-dceb-4da3-878a-f3e8290a06ca","plugins":[{"pluginId":"plugin-new"}]}"""),
                new HashEntry("LastCompleteInventory",
                    """{"outcome":"Complete","publicationId":"5a2732a8-dceb-4da3-878a-f3e8290a06ca","plugins":[{"pluginId":"plugin-old"}]}"""),
                new HashEntry("LastInventoryProjection", JsonSerializer.Serialize(accepted)),
                new HashEntry("LastCompleteInventoryProjection", JsonSerializer.Serialize(complete)),
            ]);

        var result = (await _service.GetAsync(id, CancellationToken.None))!;

        result.PublicationId.Should().Be(accepted.PublicationId);
        result.Plugins.Select(plugin => plugin.PluginId.Value)
            .Should().Equal("plugin-new");
        result.DiagnosticCodes.Should().Contain("gateway.inventory.release.identity.mismatch");
    }

    [Fact]
    public async Task AnotherEnvironmentsGatewayIsNotReadable()
    {
        var id = GatewayId.From(Guid.NewGuid());
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [
                new HashEntry("Id", id.Value.ToString()),
                new HashEntry("Environment", "production"),
            ]);

        var result = await _service.GetAsync(id, CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task MissingEnvironmentAssociationFailsClosed()
    {
        var id = GatewayId.From(Guid.NewGuid());
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [new HashEntry("Id", id.Value.ToString())]);

        var act = () => _service.GetAsync(id, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task OldInventory_IsReportedStale()
    {
        var id = await CreateGatewayAsync();
        var old = DateTimeOffset.UtcNow.AddMinutes(-5);

        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [
                new HashEntry("LastHeartbeat", old.ToString("O")),
                new HashEntry("LastInventoryCollectedAtUtc", old.ToString("O")),
                new HashEntry("LastInventoryAcceptedAtUnixSeconds", old.ToUnixTimeSeconds().ToString()),
            ]);

        var result = (await _service.GetAsync(id, CancellationToken.None))!;

        result.IsStale.Should().BeTrue();
    }

    private async Task<GatewayId> CreateGatewayAsync()
    {
        var id = GatewayId.From(Guid.NewGuid());
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [
                new HashEntry("Id", id.Value.ToString()),
                new HashEntry("Name", "query-gateway"),
                new HashEntry("Status", "Active"),
                new HashEntry("Environment", "development"),
            ]);
        return id;
    }

    private static string GetString(JsonElement? element) =>
        element?.GetRawText() ?? string.Empty;
}
