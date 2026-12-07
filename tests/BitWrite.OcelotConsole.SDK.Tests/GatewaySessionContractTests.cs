using System.Reflection;
using BitWrite.OcelotConsole.SDK.Clients;
using BitWrite.OcelotConsole.SDK.Models.Requests;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.SDK.Tests;

public sealed class GatewaySessionContractTests
{
    [Fact]
    public void SessionAcquisitionIsAvailableOnGatewayClient()
    {
        typeof(IGatewaysClient)
            .GetMethod("AcquireSessionAsync")
            .Should().NotBeNull();

        typeof(AcquireGatewaySessionRequest)
            .GetProperties()
            .Select(property => property.Name)
            .Should().Contain(new[] { "RegistrationGeneration", "Nonce", "SessionId" })
            .And.NotContain("Secret");
    }
}
