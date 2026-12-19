using BitWrite.OcelotConsole.Gateway.Abstractions;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class GatewayObservationPolicyTests
{
    [Fact]
    public void FreshnessThresholdsRemainOrderedAndDistinct()
    {
        GatewayObservationPolicy.DefaultHeartbeatSeconds.Should().BePositive();
        GatewayObservationPolicy.InventoryStaleAfterSeconds.Should().BePositive();
        GatewayObservationPolicy.SessionLeaseSeconds.Should().BePositive();

        GatewayObservationPolicy.DefaultHeartbeatSeconds.Should().BeLessThan(
            GatewayObservationPolicy.InventoryStaleAfterSeconds);
        GatewayObservationPolicy.InventoryStaleAfterSeconds.Should().BeLessThan(
            GatewayObservationPolicy.SessionLeaseSeconds);
    }

    [Fact]
    public void NonceRetentionOutlivesTheSessionLease()
    {
        GatewayObservationPolicy.NonceRetentionSeconds.Should().BeGreaterThan(
            GatewayObservationPolicy.SessionLeaseSeconds);
    }
}
