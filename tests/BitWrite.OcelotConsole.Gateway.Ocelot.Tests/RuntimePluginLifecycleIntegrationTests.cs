using System.Net;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

/// <summary>
/// Proves the real Runtime Plugin lifecycle path: a Plugin registered through
/// <see cref="RuntimePluginServiceCollectionExtensions.AddBitWritePlugin{TPlugin}"/>
/// contributes Middleware from its Capability's <c>ConfigureAsync</c>, and the
/// first Gateway pipeline executes it. The registry is never populated
/// manually.
/// </summary>
public sealed class RuntimePluginLifecycleIntegrationTests
{
    [Fact]
    public async Task RealPlugin_MiddlewareContribution_ExecutesInFirstRequest()
    {
        using var downstream = await DownstreamServer.StartAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Routes:0:UpstreamPathTemplate"] = "/orders",
                ["Routes:0:DownstreamPathTemplate"] = "/",
                ["Routes:0:DownstreamScheme"] = "http",
                ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Routes:0:DownstreamHostAndPorts:0:Port"] = downstream.Port.ToString(),
                ["Routes:0:Key"] = "orders",
            })
            .Build();

        using var host = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(web =>
            {
                web.UseTestServer();

                web.ConfigureServices(services =>
                {
                    services.AddSingleton<IConfiguration>(configuration);
                    services.AddBitWriteGateway(configuration);
                    services.AddBitWritePlugin<MiddlewareRuntimePlugin>();
                    services.AddLogging();
                });

                web.Configure(app => app.UseBitWriteRuntimePipeline());
            })
            .Build();

        await host.StartAsync();

        var response = await host.GetTestClient().GetAsync("/orders");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        // The downstream echoes the request header set by the Plugin
        // middleware, proving the middleware ran before the downstream call.
        (await response.Content.ReadAsStringAsync()).Should().Be(PluginHeaderMiddleware.Marker);
        response.Headers.GetValues(PluginHeaderMiddleware.ResponseHeader)
            .Should().ContainSingle().Which.Should().Be(PluginHeaderMiddleware.Marker);
    }

    public sealed class MiddlewareRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            ManifestVersion = "1.0",
            Id = "com.example.middleware-plugin",
            Name = "Middleware Runtime Plugin",
            Version = "1.0.0",
            Publisher = "BitWrite Tests",
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
            Capabilities =
            [
                new PluginCapabilityDescriptor
                {
                    Id = "com.example.middleware-plugin.cap",
                    Name = "Plugin middleware",
                    Type = CapabilityType.Middleware,
                    Host = PluginHost.GatewayRuntime,
                    ContractVersion = "1.0.0",
                    ConfigurationRequirement = ConfigurationRequirement.None,
                    ExecutionScope = ExecutionScope.Request,
                },
            ],
        };

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            [new MiddlewareCapability()];
    }

    private sealed class MiddlewareCapability : IRuntimeCapability
    {
        public CapabilityId Id { get; } =
            CapabilityId.Create("com.example.middleware-plugin.cap");

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken)
        {
            context.Extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
                GatewayPipelineStage.PreErrorResponder,
                typeof(PluginHeaderMiddleware)));

            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }
    }

    public sealed class PluginHeaderMiddleware
    {
        public const string Marker = "plugin-middleware-ran";
        public const string ResponseHeader = "X-Plugin-Middleware";

        private readonly RequestDelegate _next;

        public PluginHeaderMiddleware(RequestDelegate next) => _next = next;

        public Task InvokeAsync(HttpContext context)
        {
            context.Request.Headers[ResponseHeader] = Marker;
            context.Response.Headers[ResponseHeader] = Marker;
            return _next(context);
        }
    }

    private sealed class DownstreamServer : IDisposable
    {
        private DownstreamServer(IWebHost host, int port)
        {
            Host = host;
            Port = port;
        }

        public IWebHost Host { get; }

        public int Port { get; }

        public static async Task<DownstreamServer> StartAsync()
        {
            var host = new WebHostBuilder()
                .UseKestrel(options => options.Listen(IPAddress.Loopback, 0))
                .Configure(app => app.Run(async context =>
                {
                    var marker = context.Request.Headers[
                        PluginHeaderMiddleware.ResponseHeader].ToString();
                    await context.Response.WriteAsync(
                        string.IsNullOrEmpty(marker) ? "downstream-ok" : marker);
                }))
                .Build();

            await host.StartAsync();

            var port = new Uri(host.Services
                .GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First()).Port;

            return new DownstreamServer(host, port);
        }

        public void Dispose()
        {
            Host.StopAsync().GetAwaiter().GetResult();
            Host.Dispose();
        }
    }
}
