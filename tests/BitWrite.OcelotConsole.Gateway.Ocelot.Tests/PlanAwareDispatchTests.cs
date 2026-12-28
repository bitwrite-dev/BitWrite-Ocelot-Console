using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.ResponseModifier;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ocelot.Middleware;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

/// <summary>
/// Task 7: owner-tagged registrations and Route.Key-based dispatch from the
/// immutable Execution Plan.
/// </summary>
public sealed class PlanAwareDispatchTests
{
    [Fact]
    public async Task EachRouteExecutesOnlyItsOwnPlan()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a"), KeyedRoute("branch-b", "route-b")],
            plan: Plan(
                routePlans:
                [
                    RoutePlan("route-a", Entry("plugin-a", """{"limit":5}""")),
                    RoutePlan("route-b", Entry("plugin-b", """{"limit":9}""")),
                ]),
            register: registry =>
            {
                Register(registry, "plugin-a");
                Register(registry, "plugin-b");
            });

        var client = gateway.CreateClient();
        (await client.GetAsync("/branch-a")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/branch-b")).StatusCode.Should().Be(HttpStatusCode.OK);

        recorder.Observations.Should().HaveCount(2);
        recorder.Observations.Should().Contain(o => o.PluginId == "plugin-a" && o.RouteKey == "route-a");
        recorder.Observations.Should().Contain(o => o.PluginId == "plugin-b" && o.RouteKey == "route-b");
        recorder.Observations.Should().NotContain(o => o.PluginId == "plugin-a" && o.RouteKey == "route-b");
        recorder.Observations.Should().NotContain(o => o.PluginId == "plugin-b" && o.RouteKey == "route-a");
    }

    [Fact]
    public async Task ResponseModifierAppliesOnlyToItsConfiguredServiceRoute()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        const string pluginId = ResponseModifierPlugin.StablePluginId;
        const string configuration = """{"statusCode":202,"headers":{"X-Response-Modified":"route-a"}}""";

        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a"), KeyedRoute("branch-b", "route-b")],
            plan: Plan(
                routePlans:
                [
                    RoutePlan("route-a", Entry(pluginId, configuration)),
                    RoutePlan("route-b"),
                ]),
            register: registry =>
            {
                var extensions = new RuntimePluginExtensionRegistry(registry, PluginId.Create(pluginId));
                extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreQueryStringBuilder,
                    typeof(ResponseModifierMiddleware)));
                extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreQueryStringBuilder,
                    typeof(RouteRecordingMiddleware)));
            });

        var client = gateway.CreateClient();
        using var responseA = await client.GetAsync("/branch-a");
        using var responseB = await client.GetAsync("/branch-b");

        recorder.Observations.Should().ContainSingle()
            .Which.Should().Match<DispatchObservation>(observation =>
                observation.PluginId == pluginId && observation.RouteKey == "route-a");

        responseA.StatusCode.Should().Be(HttpStatusCode.Accepted);
        responseA.Headers.GetValues("X-Response-Modified").Should().ContainSingle()
            .Which.Should().Be("route-a");
        (await responseA.Content.ReadAsStringAsync()).Should().Be("""{"branch":"ok"}""");

        responseB.StatusCode.Should().Be(HttpStatusCode.OK);
        responseB.Headers.Contains("X-Response-Modified").Should().BeFalse();
        (await responseB.Content.ReadAsStringAsync()).Should().Be("""{"branch":"ok"}""");
    }

    [Fact]
    public async Task SamePluginOnTwoRoutesReceivesEachRoutesConfiguration()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a"), KeyedRoute("branch-b", "route-b")],
            plan: Plan(
                routePlans:
                [
                    RoutePlan("route-a", Entry("plugin-a", """{"limit":5}""")),
                    RoutePlan("route-b", Entry("plugin-a", """{"limit":50}""")),
                ]),
            register: registry => Register(registry, "plugin-a"));

        var client = gateway.CreateClient();
        await client.GetAsync("/branch-a");
        await client.GetAsync("/branch-b");

        recorder.Observations.Single(o => o.RouteKey == "route-a").ConfigurationJson
            .Should().Be("""{"limit":5}""");
        recorder.Observations.Single(o => o.RouteKey == "route-b").ConfigurationJson
            .Should().Be("""{"limit":50}""");
    }

    [Fact]
    public async Task GatewayPluginChainRunsBeforeTheRouteChain()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a")],
            plan: Plan(
                gatewayPlugins: [Entry("plugin-gateway", """{"scope":"gateway"}""")],
                routePlans: [RoutePlan("route-a", Entry("plugin-a", """{"scope":"route"}"""))]),
            register: registry =>
            {
                Register(registry, "plugin-gateway");
                Register(registry, "plugin-a");
            });

        (await gateway.CreateClient().GetAsync("/branch-a")).StatusCode
            .Should().Be(HttpStatusCode.OK);

        recorder.Observations.Select(o => o.PluginId)
            .Should().Equal("plugin-gateway", "plugin-a");
    }

    [Fact]
    public async Task RouteMissingFromThePlanFailsClosed()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a"), KeyedRoute("branch-b", "route-b")],
            plan: Plan(routePlans: [RoutePlan("route-a", Entry("plugin-a", null))]),
            register: registry => Register(registry, "plugin-a"));

        var response = await gateway.CreateClient().GetAsync("/branch-b");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        recorder.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task MissingRouteKeyFailsClosed()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        var keyless = new Dictionary<string, string?>
        {
            ["Routes:0:UpstreamPathTemplate"] = "/no-key",
            ["Routes:0:DownstreamPathTemplate"] = "/a",
            ["Routes:0:DownstreamScheme"] = "http",
            ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
            ["Routes:0:DownstreamHostAndPorts:0:Port"] = downstream.Port.ToString(),
            ["Routes:0:UpstreamHttpMethod:0"] = "Get",
        };

        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [],
            plan: Plan(routePlans: []),
            register: registry => Register(registry, "plugin-a"),
            extraConfiguration: keyless);

        var response = await gateway.CreateClient().GetAsync("/no-key");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        recorder.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyRoutePlanIsValidAndExecutesNoRoutePlugin()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a")],
            plan: Plan(routePlans: [RoutePlan("route-a")]),
            register: registry => Register(registry, "plugin-a"));

        var response = await gateway.CreateClient().GetAsync("/branch-a");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        recorder.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task AggregateBranchesSelectOnlyTheirOwnPlan()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a"), KeyedRoute("branch-b", "route-b")],
            plan: Plan(
                routePlans:
                [
                    RoutePlan("route-a", Entry("plugin-a", """{"limit":5}""")),
                    RoutePlan("route-b", Entry("plugin-b", """{"limit":9}""")),
                ]),
            register: registry =>
            {
                Register(registry, "plugin-a");
                Register(registry, "plugin-b");
            },
            aggregate: true);

        var response = await gateway.CreateClient().GetAsync("/aggregate");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        recorder.Observations.Should().HaveCount(2);
        recorder.Observations.Should().Contain(o => o.PluginId == "plugin-a" && o.RouteKey == "route-a");
        recorder.Observations.Should().Contain(o => o.PluginId == "plugin-b" && o.RouteKey == "route-b");
    }

    [Fact]
    public async Task ConcurrentAggregateRequestsRemainIsolated()
    {
        var recorder = new DispatchRecorder();
        using var downstream = await StartDownstreamAsync();
        using var gateway = CreateGateway(
            downstream.Port,
            recorder,
            routes: [KeyedRoute("branch-a", "route-a"), KeyedRoute("branch-b", "route-b")],
            plan: Plan(
                routePlans:
                [
                    RoutePlan("route-a", Entry("plugin-a", """{"limit":5}""")),
                    RoutePlan("route-b", Entry("plugin-b", """{"limit":9}""")),
                ]),
            register: registry =>
            {
                Register(registry, "plugin-a");
                Register(registry, "plugin-b");
            },
            aggregate: true);

        var client = gateway.CreateClient();
        const int requests = 10;
        var responses = await Task.WhenAll(
            Enumerable.Range(0, requests).Select(_ => client.GetAsync("/aggregate")));

        responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.OK);
        recorder.Observations.Should().HaveCount(requests * 2);
        recorder.Observations.Count(o => o.PluginId == "plugin-a" && o.RouteKey == "route-a")
            .Should().Be(requests);
        recorder.Observations.Count(o => o.PluginId == "plugin-b" && o.RouteKey == "route-b")
            .Should().Be(requests);
        recorder.Observations.Should().NotContain(o =>
            (o.PluginId == "plugin-a" && o.RouteKey == "route-b") ||
            (o.PluginId == "plugin-b" && o.RouteKey == "route-a"));
    }

    // --- helpers ---------------------------------------------------------

    private static (string Upstream, string Key) KeyedRoute(string upstream, string key) => (upstream, key);

    private static void Register(RuntimeExtensionRegistry registry, string pluginId)
    {
        var facade = new RuntimePluginExtensionRegistry(registry, PluginId.Create(pluginId));
        facade.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            typeof(RouteRecordingMiddleware)));
    }

    private static PluginExecutionEntry Entry(string pluginId, string? configuration) =>
        new(
            PluginId.Create(pluginId),
            SemanticVersion.Parse("1.0.0"),
            "sha256:abc",
            RuntimeConfiguration.FromJson(configuration));

    private static ServiceRoutePluginPlan RoutePlan(string routeKey, params PluginExecutionEntry[] entries) =>
        new(routeKey, entries);

    private static PluginExecutionPlan Plan(
        PluginExecutionEntry[]? gatewayPlugins = null,
        ServiceRoutePluginPlan[]? routePlans = null) =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            gatewayPlugins ?? [],
            routePlans ?? []);

    private static TestServer CreateGateway(
        int downstreamPort,
        DispatchRecorder recorder,
        (string Upstream, string Key)[] routes,
        PluginExecutionPlan plan,
        Action<RuntimeExtensionRegistry> register,
        Dictionary<string, string?>? extraConfiguration = null,
        bool aggregate = false)
    {
        var settings = new Dictionary<string, string?>
        {
            ["GlobalConfiguration:BaseUrl"] = "http://localhost",
        };

        for (var index = 0; index < routes.Length; index++)
        {
            var (upstream, key) = routes[index];
            settings[$"Routes:{index}:UpstreamPathTemplate"] = $"/{upstream}";
            settings[$"Routes:{index}:DownstreamPathTemplate"] = $"/{upstream}";
            settings[$"Routes:{index}:DownstreamScheme"] = "http";
            settings[$"Routes:{index}:DownstreamHostAndPorts:0:Host"] = "127.0.0.1";
            settings[$"Routes:{index}:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString();
            settings[$"Routes:{index}:UpstreamHttpMethod:0"] = "Get";
            settings[$"Routes:{index}:Key"] = key;
        }

        if (aggregate)
        {
            settings["Aggregates:0:UpstreamPathTemplate"] = "/aggregate";
            settings["Aggregates:0:UpstreamHttpMethod:0"] = "Get";
            settings["Aggregates:0:RouteKeys:0"] = "route-a";
            settings["Aggregates:0:RouteKeys:1"] = "route-b";
        }

        if (extraConfiguration is not null)
        {
            var offset = routes.Length;
            foreach (var pair in extraConfiguration)
            {
                var adjusted = pair.Key.Replace("Routes:0:", $"Routes:{offset}:");
                settings[adjusted] = pair.Value;
            }
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return new TestServer(new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(configuration);
                services.AddBitWriteGateway(configuration);
                services.AddLogging();
                services.AddSingleton(recorder);
            })
            .Configure(app =>
            {
                var registry = app.ApplicationServices.GetRequiredService<RuntimeExtensionRegistry>();
                register(registry);

                // The request-scoped execution is what dispatch reads.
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
            }));
    }

    private static async Task<DownstreamHost> StartDownstreamAsync()
    {
        var host = new WebHostBuilder()
            .UseKestrel(options => options.Listen(IPAddress.Loopback, 0))
            .Configure(app => app.Run(async context =>
            {
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("""{"branch":"ok"}""");
            }))
            .Build();

        await host.StartAsync();
        var port = new Uri(host.Services
            .GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.First()).Port;

        return new DownstreamHost(host, port);
    }

    private sealed class DownstreamHost(IWebHost host, int port) : IDisposable
    {
        public int Port { get; } = port;

        public void Dispose()
        {
            host.StopAsync().GetAwaiter().GetResult();
            host.Dispose();
        }
    }

    public sealed class DispatchRecorder
    {
        private readonly ConcurrentQueue<DispatchObservation> _observations = new();

        public IReadOnlyList<DispatchObservation> Observations => _observations.ToArray();

        public void Add(DispatchObservation observation) => _observations.Enqueue(observation);
    }

    public sealed record DispatchObservation(string PluginId, string? ConfigurationJson, string? RouteKey);

    /// <summary>
    /// Records the plan entry context it was constructed with, together with the
    /// branch-local Route key it observes at request time.
    /// </summary>
    public sealed class RouteRecordingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly RuntimePluginExecutionContext _context;
        private readonly DispatchRecorder _recorder;

        public RouteRecordingMiddleware(
            RequestDelegate next,
            RuntimePluginExecutionContext context,
            DispatchRecorder recorder)
        {
            _next = next;
            _context = context;
            _recorder = recorder;
        }

        public Task InvokeAsync(HttpContext context)
        {
            _recorder.Add(new DispatchObservation(
                _context.PluginId.Value,
                _context.Configuration.Json,
                context.Items.DownstreamRoute()?.Key));

            return _next(context);
        }
    }
}
