using System.Net;
using BitWrite.OcelotConsole.Api.Tests.Middleware;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

/// <summary>
/// The X-Environment header contract: every non-auth request must name its
/// environment, and a gateway request naming an environment succeeds.
/// </summary>
[Collection("fresh-install")]
public class EnvironmentHeaderContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public EnvironmentHeaderContractTests(WebApplicationFactory<Program> factory) =>
        _factory = factory;

    [Fact]
    public async Task GatewayListWithoutEnvironmentHeaderIsRejected()
    {
        // Non-auth requests must name their environment; otherwise they are rejected
        // rather than served one environment's rows under another's name.
        var client = _factory.CreateClient();
        // Deliberately no X-Environment header.

        var response = await client.GetAsync("/api/v1/gateways?page=1&pageSize=10");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GatewayListWithEnvironmentHeaderSucceeds()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Environment", "development");

        var response = await client.GetAsync("/api/v1/gateways?page=1&pageSize=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
