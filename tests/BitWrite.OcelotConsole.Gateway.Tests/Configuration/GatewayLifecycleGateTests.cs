using FluentAssertions;
using ocelot.gateway.node1.Configuration;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Tests.Configuration;

public sealed class GatewayLifecycleGateTests
{
    [Fact]
    public async Task LifecycleIsScopedToTheGatewayAndEnvironment()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        using var redis = await ConnectionMultiplexer.ConnectAsync(options);
        var database = redis.GetDatabase();
        var activeId = Guid.NewGuid().ToString();
        var retiredId = Guid.NewGuid().ToString();

        try
        {
            await database.HashSetAsync(
                $"ocelot:gateway:{activeId}",
                [
                    new HashEntry("Environment", "development"),
                    new HashEntry("IsDecommissioned", "false"),
                ]);
            await database.HashSetAsync(
                $"ocelot:gateway:{retiredId}",
                [
                    new HashEntry("Environment", "development"),
                    new HashEntry("IsDecommissioned", "true"),
                ]);

            var active = new GatewayLifecycleGate(database, activeId, "development");
            var retired = new GatewayLifecycleGate(database, retiredId, "development");
            var wrongEnvironment = new GatewayLifecycleGate(database, activeId, "production");

            (await active.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.Active);
            (await retired.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.Decommissioned);
            (await wrongEnvironment.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.EnvironmentMismatch);
        }
        finally
        {
            await database.KeyDeleteAsync(
            [
                (RedisKey)$"ocelot:gateway:{activeId}",
                (RedisKey)$"ocelot:gateway:{retiredId}",
            ]);
        }
    }
}
