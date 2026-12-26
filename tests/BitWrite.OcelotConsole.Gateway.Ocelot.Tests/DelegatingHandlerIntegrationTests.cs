using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

public sealed class DelegatingHandlerIntegrationTests
{
    [Fact]
    public async Task GlobalHandler_ExecutesForRouteWithoutHandlerConfiguration()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(
            downstream.Port,
            [RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(GlobalRecordingHandler))],
            [new RouteDefinition("/orders", "orders", Handlers: null)]);

        var response = await server.CreateClient().GetAsync("/orders");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        server.Services.GetRequiredService<HandlerLog>().Entries
            .Should().Equal(nameof(GlobalRecordingHandler));
        server.Services.GetRequiredService<IRuntimeDiagnostics>().Diagnostics
            .Should().NotContain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.UnregisteredDelegatingHandlerContribution);
    }

    [Fact]
    public async Task RouteHandler_ExecutesOnlyForIntendedRoute()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(
            downstream.Port,
            [RuntimeDelegatingHandlerRegistration.ForRoute(typeof(RouteRecordingHandler), "orders")],
            [
                new RouteDefinition("/orders", "orders", [nameof(RouteRecordingHandler)]),
                new RouteDefinition("/public", "public", Handlers: null),
            ]);

        await server.CreateClient().GetAsync("/orders");
        await server.CreateClient().GetAsync("/public");

        server.Services.GetRequiredService<HandlerLog>().Entries
            .Should().Equal(nameof(RouteRecordingHandler));
    }

    [Fact]
    public async Task MultipleRouteHandlers_FollowOcelotRouteConfigurationOrder()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(
            downstream.Port,
            [
                // BitWrite Order is deliberately the opposite of the Ocelot
                // route list: Ocelot order must win.
                RuntimeDelegatingHandlerRegistration.ForRoute(
                    typeof(FirstRecordingHandler), "orders", order: 0),
                RuntimeDelegatingHandlerRegistration.ForRoute(
                    typeof(SecondRecordingHandler), "orders", order: 100),
            ],
            [
                new RouteDefinition(
                    "/orders",
                    "orders",
                    [nameof(SecondRecordingHandler), nameof(FirstRecordingHandler)]),
            ]);

        await server.CreateClient().GetAsync("/orders");

        server.Services.GetRequiredService<HandlerLog>().Entries
            .Should().Equal(nameof(SecondRecordingHandler), nameof(FirstRecordingHandler));
    }

    [Fact]
    public void DuplicateRouteHandlerNames_AreRejectedBeforeRequestsExecute()
    {
        var configuration = BuildConfiguration(
            [new RouteDefinition("/orders", "orders", [nameof(RouteRecordingHandler)])],
            downstreamPort: 1);

        Action act = () => new WebHostBuilder().UseEnvironment("Development")
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(configuration);
                services.AddBitWriteGateway(
                    configuration,
                    RuntimeDelegatingHandlerRegistration.ForRoute(
                        typeof(RouteRecordingHandler), "orders"),
                    RuntimeDelegatingHandlerRegistration.ForRoute(
                        typeof(RouteRecordingHandler), "orders"));
            })
            .Build();

        act.Should().Throw<RuntimePluginRegistrationException>();
    }

    [Fact]
    public void RouteHandlerForUnknownRoute_FailsAtPipelineComposition()
    {
        Action act = () => CreateServer(
            downstreamPort: 1,
            [RuntimeDelegatingHandlerRegistration.ForRoute(
                typeof(RouteRecordingHandler), "missing-route")],
            [new RouteDefinition("/orders", "orders", [nameof(RouteRecordingHandler)])]);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics
                    .PluginDiagnosticCodes.UnknownDelegatingHandlerRoute);
    }

    [Fact]
    public void RouteHandlerNotListedOnItsRoute_FailsAtPipelineComposition()
    {
        Action act = () => CreateServer(
            downstreamPort: 1,
            [RuntimeDelegatingHandlerRegistration.ForRoute(typeof(RouteRecordingHandler), "orders")],
            [new RouteDefinition("/orders", "orders", Handlers: null)]);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics
                    .PluginDiagnosticCodes.DelegatingHandlerRouteMismatch);
    }

    [Fact]
    public void RouteListingHandlerDeclaredForAnotherRoute_FailsAtPipelineComposition()
    {
        Action act = () => CreateServer(
            downstreamPort: 1,
            [RuntimeDelegatingHandlerRegistration.ForRoute(typeof(RouteRecordingHandler), "orders")],
            [
                new RouteDefinition("/orders", "orders", [nameof(RouteRecordingHandler)]),
                new RouteDefinition("/other", "other", [nameof(RouteRecordingHandler)]),
            ]);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics
                    .PluginDiagnosticCodes.DelegatingHandlerRouteMismatch);
    }

    private static TestServer CreateServer(
        int downstreamPort,
        RuntimeDelegatingHandlerRegistration[] handlers,
        RouteDefinition[] routes)
    {
        var configuration = BuildConfiguration(routes, downstreamPort);

        var hostBuilder = new WebHostBuilder().UseEnvironment("Development")
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(configuration);
                services.AddBitWriteGateway(configuration, handlers);
                services.AddLogging();
                services.AddSingleton<HandlerLog>();
            })
            .Configure(app => app.UseBitWriteRuntimePipeline().GetAwaiter().GetResult());

        return new TestServer(hostBuilder);
    }

    private static IConfiguration BuildConfiguration(
        RouteDefinition[] routes,
        int downstreamPort)
    {
        var values = new Dictionary<string, string?>();
        for (var index = 0; index < routes.Length; index++)
        {
            var route = routes[index];
            values[$"Routes:{index}:UpstreamPathTemplate"] = route.Upstream;
            values[$"Routes:{index}:DownstreamPathTemplate"] = "/";
            values[$"Routes:{index}:DownstreamScheme"] = "http";
            values[$"Routes:{index}:DownstreamHostAndPorts:0:Host"] = "127.0.0.1";
            values[$"Routes:{index}:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString();
            values[$"Routes:{index}:Key"] = route.Key;

            if (route.Handlers is not null)
            {
                for (var handlerIndex = 0; handlerIndex < route.Handlers.Length; handlerIndex++)
                {
                    values[$"Routes:{index}:DelegatingHandlers:{handlerIndex}"] =
                        route.Handlers[handlerIndex];
                }
            }
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private sealed record RouteDefinition(string Upstream, string Key, string[]? Handlers);

    private sealed class HandlerLog
    {
        public ConcurrentQueue<string> Entries { get; } = new();
    }

    private sealed class GlobalRecordingHandler : DelegatingHandler
    {
        private readonly HandlerLog _log;

        public GlobalRecordingHandler(HandlerLog log) => _log = log;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _log.Entries.Enqueue(nameof(GlobalRecordingHandler));
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class RouteRecordingHandler : DelegatingHandler
    {
        private readonly HandlerLog _log;

        public RouteRecordingHandler(HandlerLog log) => _log = log;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _log.Entries.Enqueue(nameof(RouteRecordingHandler));
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class FirstRecordingHandler : DelegatingHandler
    {
        private readonly HandlerLog _log;

        public FirstRecordingHandler(HandlerLog log) => _log = log;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _log.Entries.Enqueue(nameof(FirstRecordingHandler));
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class SecondRecordingHandler : DelegatingHandler
    {
        private readonly HandlerLog _log;

        public SecondRecordingHandler(HandlerLog log) => _log = log;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _log.Entries.Enqueue(nameof(SecondRecordingHandler));
            return base.SendAsync(request, cancellationToken);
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
                .Configure(app => app.Run(context => context.Response.WriteAsync("downstream-ok")))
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
