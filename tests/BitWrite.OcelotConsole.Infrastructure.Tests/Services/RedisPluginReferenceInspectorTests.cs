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
    [Theory]
    [InlineData("True", "Draft", "DraftServiceBinding")]
    [InlineData("False", "Captured", "ServiceBinding")]
    public async Task ServiceBindingsReportTheirActualDraftState(
        string isDraft,
        string expectedState,
        string expectedType)
    {
        var key = $"ocelot:service:{_environment}:{Guid.NewGuid():N}";
        try
        {
            await _redis.GetDatabase().HashSetAsync(key,
            [
                new HashEntry("IsDraft", isDraft),
                new HashEntry("PluginBindings", "[{\\"pluginId\\":\\"plugin-a\\"}]")
            ]);
            var inspector = new RedisPluginReferenceInspector(_redis);

            var references = await inspector.InspectAsync(PluginId.From("plugin-a"));

            references.Should().ContainSingle(reference =>
                reference.Type == expectedType &&
                reference.State == expectedState &&
                reference.Environment == _environment &&
                reference.Location == key);
        }
        finally
        {
            await _redis.GetDatabase().KeyDeleteAsync(key);
        }
    }

    [Fact]
    public async Task PublishedSnapshotReferenceReportsItsSnapshotStatus()
    {
        var key = $"ocelot:snapshot:{_environment}:2";
        try
        {
            await _redis.GetDatabase().StringSetAsync(
                key,
                """{"status":"Published","artifacts":{"manifestJson":"{\\"plugins\\":[{\\"pluginId\\":\\"plugin-a\\"}]}"}}""");
            var inspector = new RedisPluginReferenceInspector(_redis);

            var references = await inspector.InspectAsync(PluginId.From("plugin-a"));

            references.Should().ContainSingle(reference =>
                reference.Type == "Snapshot" &&
                reference.State == "Published" &&
                reference.Environment == _environment &&
                reference.Id == "2");
        }
        finally
        {
            await _redis.GetDatabase().KeyDeleteAsync(key);
        }
    }


}
