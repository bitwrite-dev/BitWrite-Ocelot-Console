using System.Reflection;
using BitWrite.OcelotConsole.Api.Controllers;
using BitWrite.OcelotConsole.Api.DTOs;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

public sealed class GatewaySessionEndpointContractTests
{
    private static MethodInfo Endpoint(string name) =>
        typeof(GatewaysController).GetMethod(name)!;

    [Fact]
    public void BootstrapRegistration_IsAdministrative()
    {
        var endpoint = Endpoint("RegisterBootstrapSecret");

        endpoint.GetCustomAttributes<HttpPutAttribute>()
            .Should().ContainSingle()
            .Which.Template.Should().Be("{id}/bootstrap-secret");
        endpoint.GetCustomAttributes<AuthorizeAttribute>()
            .Should().ContainSingle()
            .Which.Policy.Should().Be("perm:gateways.manage");
    }

    [Fact]
    public void BootstrapRevocation_IsAdministrative()
    {
        var endpoint = Endpoint("RevokeBootstrapSecret");

        endpoint.GetCustomAttributes<HttpDeleteAttribute>()
            .Should().ContainSingle()
            .Which.Template.Should().Be("{id}/bootstrap-secret");
        endpoint.GetCustomAttributes<AuthorizeAttribute>()
            .Should().ContainSingle()
            .Which.Policy.Should().Be("perm:gateways.manage");
    }

    [Fact]
    public void SessionAcquisition_ReceivesSecretViaHeaderOnly()
    {
        var endpoint = Endpoint("AcquireSession");

        endpoint.GetCustomAttributes<HttpPostAttribute>()
            .Should().ContainSingle()
            .Which.Template.Should().Be("{id}/sessions");
        endpoint.GetCustomAttributes<AllowAnonymousAttribute>().Should().ContainSingle();

        typeof(AcquireGatewaySessionRequest)
            .GetProperties()
            .Select(property => property.Name)
            .Should().NotContain("Secret");
        typeof(GatewaySessionResponse)
            .GetProperties()
            .Select(property => property.Name)
            .Should().Contain("SessionToken");
    }

    [Fact]
    public void SessionAwareHeartbeatFieldsAreAdditive()
    {
        var properties = typeof(UpdateGatewayStatusRequest)
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        properties.Should().Contain(new[] { "Status" });
        properties.Should().Contain(new[]
        {
            "RegistrationGeneration",
            "SessionId",
            "SessionToken",
            "InventorySequence",
            "InventoryCollectedAtUtc",
            "InventoryOutcome",
            "Inventory",
        });
    }

    [Fact]
    public void ResponsesDoNotExposeRawBootstrapSecret()
    {
        var names = typeof(GatewaySessionResponse)
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        names.Should().NotContain("Secret");
        names.Should().NotContain("Fingerprint");
    }
}
