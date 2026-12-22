using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BitWrite.OcelotConsole.SDK;
using BitWrite.OcelotConsole.SDK.Authentication;
using BitWrite.OcelotConsole.SDK.Clients;
using BitWrite.OcelotConsole.SDK.Models.Requests;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace BitWrite.OcelotConsole.SDK.Tests.Clients;

public class PluginsClientTests
{
    [Fact]
    public async Task GetCatalogAsync_SendsQueryEnvironmentAndAuthorization()
    {
        var handler = new CapturingHandler(Json("""{"plugins":[],"totalCount":0,"page":2,"pageSize":10}"""));
        var client = Client(handler);
        var plugins = new PluginsClient(client);

        var response = await plugins.GetCatalogAsync(
            page: 2,
            pageSize: 10,
            state: "Available",
            registered: true);

        response.Page.Should().Be(2);
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Get);
        request.RequestUri!.PathAndQuery.Should().Be(
            "/api/v1/plugin-catalog?page=2&pageSize=10&state=Available&registered=true");
        request.Headers.GetValues("X-Environment").Single().Should().Be("development");
        request.Headers.Authorization!.ToString().Should().Be("Bearer token");
    }

    [Fact]
    public async Task ReplacePluginRegistrationAsync_SendsLifecycleIfMatchAndBody()
    {
        var handler = new CapturingHandler(Json("""
            {"pluginId":"plugin-a","registrationIncarnation":3,"registrationRevision":4,
             "manifest":{},"registeredAt":"2026-01-01T00:00:00Z",
             "updatedAt":"2026-01-01T00:00:00Z","catalogAvailability":"Available","deprecated":false}
            """));
        var plugins = new PluginsClient(Client(handler));

        await plugins.ReplacePluginRegistrationAsync("plugin-a", 3, 4);

        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Put);
        request.RequestUri!.PathAndQuery.Should().Be("/api/v1/plugin-registrations/plugin-a");
        request.Headers.GetValues("If-Match").Single().Should().Be("\"inc-3:rev-4\"");
        handler.Bodies.Single().Should().Be("""{"pluginId":"plugin-a"}""");
    }

    [Fact]
    public async Task SetGatewayOrderAsync_SendsRevisionIfMatchAndOrderBody()
    {
        var handler = new CapturingHandler(Json(SettingsJson(revision: 8)));
        var plugins = new PluginsClient(Client(handler));

        await plugins.SetGatewayOrderAsync(["plugin-a", "plugin-b"], expectedRevision: 7);

        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Put);
        request.RequestUri!.PathAndQuery.Should().Be("/api/v1/plugin-settings/order/gateway");
        request.Headers.GetValues("If-Match").Single().Should().Be("\"rev-7\"");
        handler.Bodies.Single().Should().Be("""{"pluginIds":["plugin-a","plugin-b"]}""");
    }

    [Fact]
    public async Task UnregisterPluginAsync_SendsDeleteWithLifecycleIfMatch()
    {
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.NoContent));
        var plugins = new PluginsClient(Client(handler));

        await plugins.UnregisterPluginAsync("plugin-a", 3, 4);

        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Delete);
        request.RequestUri!.PathAndQuery.Should().Be("/api/v1/plugin-registrations/plugin-a");
        request.Headers.GetValues("If-Match").Single().Should().Be("\"inc-3:rev-4\"");
    }

    [Fact]
    public async Task RemoveGatewayConfigurationAsync_UsesDeleteIfMatchAndReturnsSettings()
    {
        var handler = new CapturingHandler(Json(SettingsJson(revision: 9)));
        var plugins = new PluginsClient(Client(handler));

        var response = await plugins.RemoveGatewayConfigurationAsync("plugin-a", expectedRevision: 8);

        response.Revision.Should().Be(9);
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Delete);
        request.RequestUri!.PathAndQuery.Should().Be(
            "/api/v1/plugin-settings/configuration/gateway/plugin-a");
        request.Headers.GetValues("If-Match").Single().Should().Be("\"rev-8\"");
    }

    [Fact]
    public async Task GetServiceBindingsAsync_UsesServiceBindingRoute()
    {
        var handler = new CapturingHandler(Json("""
            [{"pluginId":"plugin-a","required":true,"configuration":null,"activation":"Inherit"}]
            """));
        var plugins = new PluginsClient(Client(handler));

        var bindings = await plugins.GetServiceBindingsAsync("service-1");

        bindings.Should().ContainSingle().Which.PluginId.Should().Be("plugin-a");
        handler.Requests.Single().RequestUri!.PathAndQuery.Should().Be(
            "/api/v1/services/service-1/plugins");
    }

    private static OcelotConsoleClient Client(CapturingHandler handler)
    {
        var token = new Mock<IJwtTokenProvider>();
        token.Setup(provider => provider.GetAccessTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync("token");
        return new OcelotConsoleClient(
            new HttpClient(handler),
            token.Object,
            Mock.Of<ILogger<OcelotConsoleClient>>(),
            new OcelotConsoleClientOptions
            {
                BaseAddress = "https://api.example.com",
                Environment = "development",
            });
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static string SettingsJson(long revision) =>
        $$"""
        {"revision":{{revision}},"globalActivation":[],"gatewayActivation":[],
         "gatewayConfiguration":[],"gatewayPluginOrder":[],"serviceRoutePluginOrder":[],
         "isDraft":false,"updatedAt":"2026-01-01T00:00:00Z"}
        """;

    private sealed class CapturingHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;

        public CapturingHandler(HttpResponseMessage response) => _response = response;

        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string?> Bodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken));
            return _response;
        }
    }
}
