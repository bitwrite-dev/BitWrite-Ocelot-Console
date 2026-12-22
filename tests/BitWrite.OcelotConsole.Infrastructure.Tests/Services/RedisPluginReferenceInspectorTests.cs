using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Services;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Services;

public sealed class RedisPluginReferenceInspectorTests : IAsyncLifetime
{
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly string _environment = $"pe0602ref{Guid.NewGuid():N}";

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _redis.GetDatabase().KeyDeleteAsync($"ocelot:snapshot:{_environment}:1");
        _redis.Dispose();
    }

    [Fact]
    public async Task MalformedSnapshotFailsClosedInsteadOfReportingNoReference()
    {
        await _redis.GetDatabase().StringSetAsync(
            $"ocelot:snapshot:{_environment}:1",
            "{ not-json");
        var inspector = new RedisPluginReferenceInspector(_redis);

        var act = () => inspector.InspectAsync(PluginId.From("plugin-a"));

        await act.Should().ThrowAsync<InvalidDataException>();
    }
}
