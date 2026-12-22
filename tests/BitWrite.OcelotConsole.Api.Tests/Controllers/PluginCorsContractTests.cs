using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

public class PluginCorsContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public PluginCorsContractTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PreflightAllowsIfMatchAndActualResponsesExposeEtag()
    {
        using var client = _factory.CreateClient();

        using var preflight = new HttpRequestMessage(
            HttpMethod.Options,
            "/api/v1/plugin-registrations");
        preflight.Headers.Add("Origin", "http://localhost:5173");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "If-Match");

        using var preflightResponse = await client.SendAsync(preflight);
        preflightResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        preflightResponse.Headers.GetValues("Access-Control-Allow-Headers")
            .Should().Contain(value => value.Contains("If-Match", StringComparison.OrdinalIgnoreCase));

        using var actual = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/v1/plugin-registrations");
        actual.Headers.Add("Origin", "http://localhost:5173");
        using var response = await client.SendAsync(actual);

        response.Headers.GetValues("Access-Control-Expose-Headers")
            .Should().Contain(value =>
                value.Contains("ETag", StringComparison.OrdinalIgnoreCase) &&
                value.Contains("Deprecation", StringComparison.OrdinalIgnoreCase) &&
                value.Contains("Sunset", StringComparison.OrdinalIgnoreCase));
    }
}
