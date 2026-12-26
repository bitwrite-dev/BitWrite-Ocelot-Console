using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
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
#pragma warning disable ASPDEPR008, ASPDEPR004

/// <summary>
/// PE-04.06 Task 1 - Aggregate Dispatch Feasibility Proof.
/// </summary>
/// <remarks>
/// Proves, against the exact Ocelot <c>20.0.0</c> package, that each Aggregate
/// branch exposes its own branch-local <c>DownstreamRoute.Key</c> at the
/// <c>PreAuthentication</c> dispatch hook, that no branch can observe another
/// branch's identity, that concurrent requests do not share identity, that a
/// missing key fails closed, and that identity is not retained across requests.
/// </remarks>
public sealed class AggregateDispatchFeasibilityTests
{
    private static readonly HashSet<string> KnownPlans =
        new(StringComparer.Ordinal) { "route-a", "route-b" };

    [Fact]
    public async Task ScenarioA_And_B_AggregateBranches_ObserveOnlyTheirOwnRouteKey()
    {
        using var downstream = await StartDownstreamAsync();
        var recorder = new DispatchRecorder();
        using var gateway = new TestServer(CreateGateway(downstream.Port, recorder));

        var response = await gateway.CreateClient().GetAsync("/aggregate?rid=req-1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var observations = recorder.Observations;
        observations.Should().HaveCount(2);

        // Scenario A: each branch identifies its own route.
        observations.Select(o => o.RouteKey)
            .Should().BeEquivalentTo("route-a", "route-b");

        // Scenario B: no cross-branch leakage - one identity item per branch,
        // no parent holder inherited, and each branch ran exactly one plan.
        observations.Should().OnlyContain(o => o.DownstreamRouteItems == 1);
        observations.Should().OnlyContain(o => !o.ParentHolderPresent);
        observations.Should().OnlyContain(o => o.PlanSelected && o.Executed);
        observations.Select(o => o.ContextId).Should().OnlyHaveUniqueItems();
        observations.Should().OnlyContain(o => o.RequestId == "req-1");
    }

    [Fact]
    public async Task ScenarioC_ConcurrentAggregateRequests_DoNotShareOrOverwriteIdentity()
    {
        using var downstream = await StartDownstreamAsync();
        var recorder = new DispatchRecorder();
        using var gateway = new TestServer(CreateGateway(downstream.Port, recorder));
        var client = gateway.CreateClient();

        const int requests = 20;
        var responses = await Task.WhenAll(
            Enumerable.Range(0, requests)
                .Select(index => client.GetAsync($"/aggregate?rid=req-{index}")));

        responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.OK);

        var observations = recorder.Observations;
        observations.Should().HaveCount(requests * 2);

        // Every request gets exactly both branches, deterministically.
        for (var index = 0; index < requests; index++)
        {
            observations
                .Where(o => o.RequestId == $"req-{index}")
                .Select(o => o.RouteKey)
                .Should().BeEquivalentTo("route-a", "route-b");
        }

        // Every branch executed on its own cloned HttpContext.
        observations.Select(o => o.ContextId).Should().OnlyHaveUniqueItems();
        observations.Should().OnlyContain(o => o.PlanSelected);
    }

    [Fact]
    public async Task ScenarioD_MissingRouteKey_FailsClosedWithoutFallback()
    {
        using var downstream = await StartDownstreamAsync();
        var recorder = new DispatchRecorder();
        using var gateway = new TestServer(CreateGateway(downstream.Port, recorder));

        var response = await gateway.CreateClient().GetAsync("/no-key");

        // Route-aware dispatch refuses to select a plan without a branch-local
        // Route.Key, so no Plugin middleware executes at all.
        recorder.Observations.Should().BeEmpty();
        response.IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task ScenarioE_RouteIdentity_IsNotRetainedAcrossRequests()
    {
        using var downstream = await StartDownstreamAsync();
        var recorder = new DispatchRecorder();
        using var gateway = new TestServer(CreateGateway(downstream.Port, recorder));
        var client = gateway.CreateClient();

        foreach (var rid in new[] { "first", "second", "third" })
        {
            (await client.GetAsync($"/aggregate?rid={rid}")).StatusCode
                .Should().Be(HttpStatusCode.OK);
        }

        var observations = recorder.Observations;
        observations.Should().HaveCount(6);

        foreach (var rid in new[] { "first", "second", "third" })
        {
            observations
                .Where(o => o.RequestId == rid)
                .Select(o => o.RouteKey)
                .Should().BeEquivalentTo("route-a", "route-b");
        }

        // No context is reused between requests, and no parent identity leaks in.
        observations.Select(o => o.ContextId).Should().OnlyHaveUniqueItems();
        observations.Should().OnlyContain(o => !o.ParentHolderPresent);
    }

    private static IWebHostBuilder CreateGateway(int downstreamPort, DispatchRecorder recorder)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Routes:0:UpstreamPathTemplate"] = "/branch-a",
                ["Routes:0:DownstreamPathTemplate"] = "/a",
                ["Routes:0:DownstreamScheme"] = "http",
                ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Routes:0:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString(),
                ["Routes:0:UpstreamHttpMethod:0"] = "Get",
                ["Routes:0:Key"] = "route-a",

                ["Routes:1:UpstreamPathTemplate"] = "/branch-b",
                ["Routes:1:DownstreamPathTemplate"] = "/b",
                ["Routes:1:DownstreamScheme"] = "http",
                ["Routes:1:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Routes:1:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString(),
                ["Routes:1:UpstreamHttpMethod:0"] = "Get",
                ["Routes:1:Key"] = "route-b",

                ["Routes:2:UpstreamPathTemplate"] = "/no-key",
                ["Routes:2:DownstreamPathTemplate"] = "/a",
                ["Routes:2:DownstreamScheme"] = "http",
                ["Routes:2:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Routes:2:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString(),
                ["Routes:2:UpstreamHttpMethod:0"] = "Get",

                ["Aggregates:0:UpstreamPathTemplate"] = "/aggregate",
                ["Aggregates:0:UpstreamHttpMethod:0"] = "Get",
                ["Aggregates:0:RouteKeys:0"] = "route-a",
                ["Aggregates:0:RouteKeys:1"] = "route-b",

                ["GlobalConfiguration:BaseUrl"] = "http://localhost",
            })
            .Build();

        return new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(configuration);
                services.AddBitWriteGateway(configuration);
                services.AddLogging();
                services.AddSingleton(recorder);
            })
            .Configure(app =>
            {
                var registry = app.ApplicationServices
                    .GetRequiredService<RuntimeExtensionRegistry>();
                registry.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreAuthentication,
                    typeof(RecordingDispatchMiddleware)));

                // Each request runs under one captured release, as the Request
                // Gate provides in the deployed Gateway.
                var plan = PluginExecutionPlan.Create(
                    PluginExecutionPlan.CurrentContractVersion,
                    "gateway-deployment-1",
                    [],
                    [
                        new ServiceRoutePluginPlan("route-a", []),
                        new ServiceRoutePluginPlan("route-b", []),
                    ]);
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
    }

    private static async Task<DownstreamHost> StartDownstreamAsync()
    {
        var host = new WebHostBuilder()
            .UseKestrel(options => options.Listen(IPAddress.Loopback, 0))
            .Configure(app => app.Run(async context =>
            {
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    $"{{\"branch\":\"{context.Request.Path}\"}}");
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

    /// <summary>
    /// Test-only recorder. It is not an identity channel: the middleware reads
    /// identity from branch-local <see cref="HttpContext.Items"/> only.
    /// </summary>
    public sealed class DispatchRecorder
    {
        private readonly ConcurrentQueue<DispatchObservation> _observations = new();

        public IReadOnlyList<DispatchObservation> Observations => _observations.ToArray();

        public void Add(DispatchObservation observation) => _observations.Enqueue(observation);
    }

    public sealed record DispatchObservation
    {
        public required string RequestId { get; init; }

        public required string? RouteKey { get; init; }

        public required int ContextId { get; init; }

        public required bool ParentHolderPresent { get; init; }

        public required int DownstreamRouteItems { get; init; }

        public required bool PlanSelected { get; init; }

        public required bool Executed { get; init; }
    }

    /// <summary>
    /// Stands in for the future ServiceRoute dispatcher: it resolves identity
    /// from the branch-local singular <c>DownstreamRoute</c> item and "executes"
    /// a plan only when the key maps to a known plan.
    /// </summary>
    public sealed class RecordingDispatchMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly DispatchRecorder _recorder;

        public RecordingDispatchMiddleware(RequestDelegate next, DispatchRecorder recorder)
        {
            _next = next;
            _recorder = recorder;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var route = context.Items.DownstreamRoute();
            var holder = context.Items.DownstreamRouteHolder();
            var key = route?.Key;

            var planSelected = key is not null && KnownPlans.Contains(key);

            _recorder.Add(new DispatchObservation
            {
                RequestId = context.Request.Query["rid"].ToString(),
                RouteKey = key,
                ContextId = RuntimeHelpers.GetHashCode(context),
                ParentHolderPresent = holder is not null,
                DownstreamRouteItems = context.Items.Keys.Count(
                    item => string.Equals(item as string, "DownstreamRoute", StringComparison.Ordinal)),
                PlanSelected = planSelected,
                Executed = planSelected,
            });

            if (!planSelected)
            {
                // Fail closed: no Plugin chain executes, and the failure is
                // propagated through the branch-local Ocelot error channel.
                context.Items.SetError(new global::Ocelot.Infrastructure.RequestData.CannotFindDataError(
                    "No usable DownstreamRoute.Key is available for Plugin dispatch."));
                return;
            }

            await _next(context);
        }
    }
}
