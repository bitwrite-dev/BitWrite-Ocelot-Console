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
            var expiry = DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds().ToString();
            await database.HashSetAsync(
                $"ocelot:gateway:{activeId}",
                [
                    new HashEntry("Environment", "development"),
                    new HashEntry("IsDecommissioned", "false"),
                    new HashEntry("ProtocolMode", "SessionAware"),
                    new HashEntry("ActiveSessionId", "session"),
                    new HashEntry("SessionToken", "1"),
                    new HashEntry("LeaseExpiresAtUnixSeconds", expiry),
                ]);
            await database.HashSetAsync(
                $"ocelot:gateway:{retiredId}",
                [
                    new HashEntry("Environment", "development"),
                    new HashEntry("IsDecommissioned", "true"),
                    new HashEntry("ProtocolMode", "SessionAware"),
                    new HashEntry("ActiveSessionId", "session"),
                    new HashEntry("SessionToken", "1"),
                    new HashEntry("LeaseExpiresAtUnixSeconds", expiry),
                ]);

            var lease = new GatewaySessionLease();
            lease.Update(new GatewaySessionCredentials("session", 1, 1));
            var active = new GatewayLifecycleGate(database, activeId, "development", lease);
            var retired = new GatewayLifecycleGate(database, retiredId, "development", lease);
            var wrongEnvironment = new GatewayLifecycleGate(database, activeId, "production", lease);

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

    [Theory]
    [InlineData("IsDecommissioned", null, GatewayLifecycleState.MalformedRecord)]
    [InlineData("IsDecommissioned", "maybe", GatewayLifecycleState.MalformedRecord)]
    [InlineData("ProtocolMode", null, GatewayLifecycleState.UnsupportedProtocol)]
    [InlineData("ProtocolMode", "Legacy", GatewayLifecycleState.UnsupportedProtocol)]
    [InlineData("SessionToken", null, GatewayLifecycleState.MalformedRecord)]
    public async Task MalformedLifecycleFieldsNeverAuthorizeActivation(
        string field,
        string? value,
        GatewayLifecycleState expected)
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        using var redis = await ConnectionMultiplexer.ConnectAsync(options);
        var database = redis.GetDatabase();
        var gatewayId = Guid.NewGuid().ToString();
        var key = $"ocelot:gateway:{gatewayId}";

        try
        {
            var expiry = DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds().ToString();
            await database.HashSetAsync(
                key,
                [
                    new HashEntry("Environment", "development"),
                    new HashEntry("IsDecommissioned", "false"),
                    new HashEntry("ProtocolMode", "SessionAware"),
                    new HashEntry("ActiveSessionId", "session"),
                    new HashEntry("SessionToken", "1"),
                    new HashEntry("LeaseExpiresAtUnixSeconds", expiry),
                ]);

            if (value is null)
                await database.HashDeleteAsync(key, field);
            else
                await database.HashSetAsync(key, field, value);

            var lease = new GatewaySessionLease();
            lease.Update(new GatewaySessionCredentials("session", 1, 1));
            var gate = new GatewayLifecycleGate(database, gatewayId, "development", lease);

            var state = await gate.CheckAsync(CancellationToken.None);

            state.Should().Be(expected);
            state.Should().NotBe(GatewayLifecycleState.Active);
        }
        finally
        {
            await database.KeyDeleteAsync(key);
        }
    }

    [Fact]
    public async Task SessionFencingPreventsAStaleProcessFromAuthorizingActivation()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        using var redis = await ConnectionMultiplexer.ConnectAsync(options);
        var database = redis.GetDatabase();
        var gatewayId = Guid.NewGuid().ToString();
        var environment = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName.From("development");
        var key = $"ocelot:gateway:{gatewayId}";

        try
        {
            await database.HashSetAsync(
                key,
                [
                    new HashEntry("Environment", environment.Value),
                    new HashEntry("IsDecommissioned", "false"),
                ]);
            var leaseExpiry = DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds().ToString();
            await database.HashSetAsync(
                key,
                [
                    new HashEntry("ProtocolMode", "SessionAware"),
                    new HashEntry("ActiveSessionId", "session-a"),
                    new HashEntry("SessionToken", "1"),
                    new HashEntry("LeaseExpiresAtUnixSeconds", leaseExpiry),
                ]);
            var firstLease = new GatewaySessionLease();
            firstLease.Update(new GatewaySessionCredentials("session-a", 1, 1));
            var firstGate = new GatewayLifecycleGate(database, gatewayId, environment.Value, firstLease);

            (await firstGate.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.Active);

            await database.HashSetAsync(
                key,
                [
                    new HashEntry("ActiveSessionId", "session-b"),
                    new HashEntry("SessionToken", "2"),
                    new HashEntry("LeaseExpiresAtUnixSeconds", leaseExpiry),
                ]);

            (await firstGate.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.SessionLost);

            var secondLease = new GatewaySessionLease();
            secondLease.Update(new GatewaySessionCredentials("session-b", 2, 1));
            var secondGate = new GatewayLifecycleGate(database, gatewayId, environment.Value, secondLease);
            (await secondGate.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.Active);

            await database.HashSetAsync(
                key,
                [new HashEntry("IsDecommissioned", "true")]);
            (await secondGate.CheckAsync(CancellationToken.None))
                .Should().Be(GatewayLifecycleState.Decommissioned);
        }
        finally
        {
            await database.KeyDeleteAsync(key);
        }

    }
}
