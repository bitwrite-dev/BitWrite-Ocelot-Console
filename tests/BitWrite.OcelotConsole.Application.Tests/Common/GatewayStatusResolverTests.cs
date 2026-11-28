using BitWrite.OcelotConsole.Application.Common;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Application.Tests.Common;

public class GatewayStatusResolverTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-28T12:00:00Z");

    [Fact]
    public void FreshHeartbeat_KeepsTheRecordedStatus()
    {
        var status = GatewayStatusResolver.Resolve(
            RuntimeStatus.Synchronized, Now.AddSeconds(-30), Now);

        status.Should().Be(RuntimeStatus.Synchronized);
    }

    [Fact]
    public void StaleHeartbeat_ReportsDisconnected()
    {
        var status = GatewayStatusResolver.Resolve(
            RuntimeStatus.Active,
            Now - GatewayStatusResolver.HeartbeatStaleAfter - TimeSpan.FromSeconds(1),
            Now);

        status.Should().Be(RuntimeStatus.Disconnected);
    }

    [Fact]
    public void HeartbeatExactlyAtTheThreshold_KeepsTheRecordedStatus()
    {
        var status = GatewayStatusResolver.Resolve(
            RuntimeStatus.Synchronized, Now - GatewayStatusResolver.HeartbeatStaleAfter, Now);

        status.Should().Be(RuntimeStatus.Synchronized);
    }

    [Fact]
    public void NeverReported_ReportsDisconnected()
    {
        GatewayStatusResolver.Resolve(RuntimeStatus.Active, null, Now)
            .Should().Be(RuntimeStatus.Disconnected);
    }

    [Fact]
    public void FreshHeartbeat_DoesNotTurnADisconnectedGatewayBackOn()
    {
        GatewayStatusResolver.Resolve(RuntimeStatus.Disconnected, Now, Now)
            .Should().Be(RuntimeStatus.Disconnected);
    }
}
