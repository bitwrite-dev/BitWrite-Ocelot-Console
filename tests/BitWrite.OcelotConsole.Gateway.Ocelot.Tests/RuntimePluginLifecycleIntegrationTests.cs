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
#pragma warning disable ASPDEPR008, ASPDEPR004

/// <summary>
/// Proves the real Runtime Plugin lifecycle path: a Plugin registered through
/// <see cref="RuntimePluginServiceCollectionExtensions.AddBitWritePlugin{TPlugin}"/>
/// contributes Middleware from its own <c>ConfigureAsync</c>, and the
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

        using var host = Host.CreateDefaultBuilder().UseEnvironment("Development")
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

                web.Configure(app =>
                {
                    // The real lifecycle runs before the release chains are built;
                    // the hosted lifecycle repeats it as an idempotent no-op.
                    app.ApplicationServices.GetRequiredService<RuntimePluginLifecycle>()
                        .ConfigureAsync(CancellationToken.None).GetAwaiter().GetResult();

                    // One release captured per request, as the Request Gate does.
                    var registry = app.ApplicationServices.GetRequiredService<RuntimeExtensionRegistry>();
                    var pluginId = PluginId.Create("com.example.middleware-plugin");
                    var plan = PluginExecutionPlan.Create(
                        PluginExecutionPlan.CurrentContractVersion,
                        "gateway-deployment-1",
                        [
                            new PluginExecutionEntry(
                                pluginId,
                                SemanticVersion.Parse("1.0.0"),
                                "sha256:abc",
                                RuntimeConfiguration.Empty),
                        ],
                        [new ServiceRoutePluginPlan("orders", [])]);
                    registry.Middleware.Select(m => m.OwnerPluginId?.Value).Should()
                        .Contain("com.example.middleware-plugin", "the lifecycle must have registered it");
                    registry.Middleware
                        .Where(m => m.OwnerPluginId is { } owner &&
                                    owner.Value == "com.example.middleware-plugin" &&
                                    m.Stage == GatewayPipelineStage.PreErrorResponder)
                        .Should().ContainSingle();

                    var release = ActiveGatewayRelease.Create("1", "{}", plan);
                    var execution = new ActiveReleaseExecution(
                        release,
                        new PluginDispatchChainFactory(app.ApplicationServices, registry.Middleware).Create(release));

                    app.Use((context, next) =>
                    {
                        context.RequestServices.GetRequiredService<RequestReleaseScope>().Assign(execution);
                        return next(context);
                    });

                    app.UseBitWriteRuntimePipeline().GetAwaiter().GetResult();
                });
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
            Group = PluginGroup.Gateway,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
        };

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken)
        {
            // PreErrorResponder runs before Ocelot builds the downstream request,
            // so the header this sets is the one the downstream receives.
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
            var host = new WebHostBuilder().UseEnvironment("Development")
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
