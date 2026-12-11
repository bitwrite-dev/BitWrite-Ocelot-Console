using System.Net;
using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ocelot.Configuration.Repository;
using Ocelot.DependencyInjection;
using Ocelot.Middleware;
using Xunit;
using Xunit.Abstractions;
using ConfigBuilder = Microsoft.Extensions.Configuration.ConfigurationBuilder;
using DomainConfigBuilder = BitWrite.OcelotConsole.Domain.Services.ConfigurationBuilder;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Gateway.Tests;

/// <summary>
/// Real Gateway startup and HTTP request-flow integration tests against Ocelot 20.0.0.
/// </summary>
/// <remarks>
/// These tests host a real Ocelot Gateway using BitWrite's
/// <see cref="GatewayOcelotServiceCollectionExtensions.AddBitWriteGateway"/> and verify
/// that requests enter the Gateway, are routed to a controlled downstream endpoint, and
/// the response reaches the caller.
/// </remarks>
public class GatewayStartupIntegrationTests
{
    private static int _offset = -1;

    private static (int Gateway, int Downstream) NextPorts()
    {
        var step = Interlocked.Increment(ref _offset);
        return (15500 + (step * 2), 15501 + (step * 2));
    }

    private readonly ITestOutputHelper _output;
    private readonly HttpListener _downstream = new();
    private int GatewayPort { get; }
    private int DownstreamPort { get; }

    public GatewayStartupIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
        (GatewayPort, DownstreamPort) = NextPorts();
        _downstream.Prefixes.Add($"http://127.0.0.1:{DownstreamPort}/");
    }

    [Fact]
    public async Task GatewayStartsWithValidOcelotConfiguration()
    {
        using var gateway = await StartGatewayAsync(
            new ConfigBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GlobalConfiguration:RequestIdKey"] = "X-Request-Id",
                    ["GlobalConfiguration:HttpHandlerOptions:AllowAutoRedirect"] = "false",
                    ["GlobalConfiguration:HttpHandlerOptions:UseCookieContainer"] = "false",
                    ["GlobalConfiguration:HttpHandlerOptions:UseTracing"] = "false",
                    ["GlobalConfiguration:HttpHandlerOptions:UseProxy"] = "true",
                    ["GlobalConfiguration:HttpHandlerOptions:MaxConnectionsPerServer"] = "2147483647",
                })
                .Build());
        Assert.NotNull(gateway);

        // If the host started, Ocelot 20.0.0 accepted the configuration.
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{GatewayPort}") };
        var response = await client.GetAsync("/");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task HttpRequestRoutesThroughGatewayToDownstream()
    {
        using var gateway = await StartGatewayAsync(
            new ConfigBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Routes:0:UpstreamPathTemplate"] = "/api/test",
                    ["Routes:0:DownstreamPathTemplate"] = "/api/test",
                    ["Routes:0:DownstreamScheme"] = "http",
                    ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                    ["Routes:0:DownstreamHostAndPorts:0:Port"] = DownstreamPort.ToString(),
                    ["GlobalConfiguration:RequestIdKey"] = "X-Request-Id",
                    ["GlobalConfiguration:HttpHandlerOptions:AllowAutoRedirect"] = "false",
                    ["GlobalConfiguration:HttpHandlerOptions:UseCookieContainer"] = "false",
                    ["GlobalConfiguration:HttpHandlerOptions:UseTracing"] = "false",
                    ["GlobalConfiguration:HttpHandlerOptions:UseProxy"] = "true",
                    ["GlobalConfiguration:HttpHandlerOptions:MaxConnectionsPerServer"] = "2147483647",
                })
                .Build());

        using var response = await EventuallyAsync("/api/test");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("downstream");
    }

    [Fact]
    public async Task RouteFromBitWriteGeneratedConfigurationRoutesThroughGateway()
    {
        // Build Ocelot configuration using PE-02.04's ConfigurationBuilder.
        var routeConfiguration = new RouteConfiguration
        {
            Id = RouteId.New(),
            Method = DomainHttpMethod.Get,
            UpstreamPath = UpstreamPath.From("/api/from-bitwrite"),
            Host = "127.0.0.1",
            DownstreamTargets = new[]
            {
                DownstreamTarget.Create("http", "127.0.0.1", DownstreamPort, "/api/from-bitwrite"),
            },
            DownstreamTemplate = DownstreamPathTemplate.From("/api/from-bitwrite"),
        };

        var globalConfiguration = new GlobalConfiguration
        {
            BaseUrl = "http://localhost:5000",
            RequestIdKey = "X-Request-Id",
        };

        var builder = new DomainConfigBuilder(new ConfigurationCanonicalizer());
        var ocelotConfiguration = builder.BuildConfiguration(
            new[] { routeConfiguration },
            globalConfiguration,
            OcelotVersion.V20_0);

        // Serialize the generated Ocelot configuration and flatten into
        // IConfiguration key-value pairs that AddOcelot(IConfiguration) reads.
        var json = JsonSerializer.Serialize(ocelotConfiguration);
        using var parsed = JsonDocument.Parse(json);
        var dict = new Dictionary<string, string?>();
        FlattenJson(parsed.RootElement, dict, string.Empty);
        var configuration = new ConfigBuilder()
            .AddInMemoryCollection(dict)
            .Build();

        using var gateway = await StartGatewayAsync(configuration);

        using var response = await EventuallyAsync("/api/from-bitwrite");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("downstream");
    }

    [Fact]
    public async Task AddBitWriteGatewayRejectsDownstreamHttpVersionPolicy()
    {
        var services = new ServiceCollection();
        var config = new ConfigBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocelot:Routes:0:DownstreamPathTemplate"] = "/api/test",
                ["Ocelot:Routes:0:DownstreamScheme"] = "http",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Port"] = "8080",
                ["Ocelot:Routes:0:DownstreamHttpVersionPolicy"] = "RequestVersionExact",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        var ex = act.Should().Throw<InvalidOperationException>().Which;
        ex.Message.Should().Contain("DownstreamHttpVersionPolicy");
        ex.Message.Should().Contain("Ocelot:Routes[0]:DownstreamHttpVersionPolicy");
    }

    [Fact]
    public async Task AddBitWriteGatewayRejectsPooledConnectionLifetime()
    {
        var services = new ServiceCollection();
        var config = new ConfigBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:PooledConnectionLifetime"] = "300",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        var ex = act.Should().Throw<InvalidOperationException>().Which;
        ex.Message.Should().Contain("PooledConnectionLifetime");
        ex.Message.Should().Contain("Ocelot:GlobalConfiguration:HttpHandlerOptions:PooledConnectionLifetime");
    }

    private async Task AnswerDownstreamAsync()
    {
        while (_downstream.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _downstream.GetContextAsync();
            }
            catch (Exception)
            {
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { servedBy = "downstream" });
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }
    }

    private async Task<HttpResponseMessage> EventuallyAsync(string path)
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{GatewayPort}") };
        HttpResponseMessage? last = null;

        for (var attempt = 0; attempt < 60; attempt++)
        {
            last?.Dispose();
            last = await client.GetAsync(path);

            if ((int)last.StatusCode != 404)
                return last;

            await Task.Delay(250);
        }

        return last!;
    }

    private async Task<IHost> StartGatewayAsync(IConfigurationRoot configuration)
    {
        _downstream.Start();
        _ = AnswerDownstreamAsync();

        var gateway = Host.CreateDefaultBuilder().UseEnvironment("Development")
            .ConfigureWebHostDefaults(web =>
            {
                web.UseUrls($"http://127.0.0.1:{GatewayPort}");

                web.ConfigureServices((context, services) =>
                {
                    services.AddBitWriteGateway(configuration);
                    services.AddHealthChecks();
                });

                web.Configure(app =>
                {
                    app.UseHealthChecks("/health");
                    app.UseRouting();
                    app.UseEndpoints(endpoints =>
                        endpoints.MapGet("/", () => Results.Ok(new { status = "ok" })));
                    app.UseOcelot();
                });
            })
            .ConfigureServices(services => services.AddLogging())
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Debug))
            .Build();

        await gateway.StartAsync();
        return gateway;
    }

    private static void FlattenJson(JsonElement element, Dictionary<string, string?> result, string prefix)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix)
                        ? property.Name
                        : $"{prefix}:{property.Name}";
                    FlattenJson(property.Value, result, key);
                }
                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    var key = string.IsNullOrEmpty(prefix)
                        ? index.ToString()
                        : $"{prefix}:{index}";
                    FlattenJson(item, result, key);
                    index++;
                }
                break;

            case JsonValueKind.String:
                result[prefix] = element.GetString();
                break;

            case JsonValueKind.Number:
                result[prefix] = element.GetRawText();
                break;

            case JsonValueKind.True:
            case JsonValueKind.False:
                result[prefix] = element.GetRawText();
                break;

            // Nulls are omitted rather than flattened to the literal "null".
            // Ocelot binds a string property such as UpstreamHost to "null" as a
            // real value, so a route with no host would only match a request whose
            // Host header was literally "null" — and the generated configuration
            // has many optional fields that are null.
            case JsonValueKind.Null:
                break;
        }
    }
}
